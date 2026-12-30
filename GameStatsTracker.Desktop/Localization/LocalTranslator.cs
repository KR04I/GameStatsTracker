using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.Tokenizers;

namespace GameStatsTracker.Desktop.Localization;

// Marian uses a shared vocabulary whose IDs differ from the IDs inside the source SentencePiece model.
internal sealed class LocalTranslator : IDisposable
{
    private readonly Tokenizer _tokenizer;
    private readonly Dictionary<string, int> _vocabulary;
    private readonly string[] _pieces;
    private readonly InferenceSession _encoder, _decoder;
    private readonly int _start;

    internal LocalTranslator(string path, ModelFiles model)
    {
        _start = model.StartId;
        using var spm = File.OpenRead(Path.Combine(path, "source.spm"));
        _tokenizer = SentencePieceTokenizer.Create(spm, false, false);
        _vocabulary = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllBytes(Path.Combine(path, "vocab.json")))!;
        _pieces = new string[_start + 1];
        foreach (var pair in _vocabulary) _pieces[pair.Value] = pair.Key;
        using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 3), InterOpNumThreads = 1 };
        _encoder = new InferenceSession(Path.Combine(path, "encoder_model_quantized.onnx"), options);
        try { _decoder = new InferenceSession(Path.Combine(path, "decoder_model_quantized.onnx"), options); }
        catch { _encoder.Dispose(); throw; }
    }

    internal string Translate(string source, CancellationToken token)
    {
        var output = new StringBuilder();
        foreach (string part in Regex.Split(source, @"(\r?\n|https?://\S+|`[^`\r\n]+`|(?<=[.!?])\s+)"))
        {
            token.ThrowIfCancellationRequested();
            if (!Languages.HasRussian(part) || part.StartsWith("http", StringComparison.Ordinal) || part.StartsWith('`'))
            { output.Append(part); continue; }
            string remaining = part;
            while (remaining.Length > 0)
            {
                int length = Math.Min(remaining.Length, 220);
                if (length < remaining.Length)
                {
                    int space = remaining.LastIndexOf(' ', length - 1);
                    if (space > 70) length = space + 1;
                    if (char.IsHighSurrogate(remaining[length - 1])) length--;
                }
                string chunk = remaining[..length];
                string text = chunk.Trim();
                if (!Languages.HasRussian(text)) output.Append(chunk);
                else
                {
                    int start = chunk.IndexOf(text, StringComparison.Ordinal);
                    output.Append(chunk.AsSpan(0, start)).Append(Sentence(text, token)).Append(chunk.AsSpan(start + text.Length));
                }
                remaining = remaining[length..];
            }
        }
        return output.ToString();
    }

    private string Sentence(string text, CancellationToken token)
    {
        long[] ids = _tokenizer.EncodeToTokens(text, out _).Select(t => (long)_vocabulary.GetValueOrDefault(t.Value, 1)).Append(0L).ToArray();
        using var run = new RunOptions();
        using var input = OrtValue.CreateTensorValueFromMemory(ids, [1, ids.Length]);
        using var mask = OrtValue.CreateTensorValueFromMemory(Enumerable.Repeat(1L, ids.Length).ToArray(), [1, ids.Length]);
        using var encoded = _encoder.Run(run, new Dictionary<string, OrtValue> { ["input_ids"] = input, ["attention_mask"] = mask }, ["last_hidden_state"]);
        var decoderInputs = new Dictionary<string, OrtValue> { ["encoder_hidden_states"] = encoded.First(), ["encoder_attention_mask"] = mask };
        var generated = new long[Math.Min(144, ids.Length * 2 + 12)];
        generated[0] = _start;
        var result = new StringBuilder();
        for (int count = 1; count < generated.Length; count++)
        {
            token.ThrowIfCancellationRequested();
            using var next = OrtValue.CreateTensorValueFromMemory(generated[..count], [1, count]);
            decoderInputs["input_ids"] = next;
            using var decoded = _decoder.Run(run, decoderInputs, ["logits"]);
            var logits = decoded.First().GetTensorDataAsSpan<float>()[^_pieces.Length..];
            int best = 0;
            for (int i = 2; i < _start; i++) if (logits[i] > logits[best]) best = i;
            if (best == 0)
            {
                string translated = result.ToString().Replace('▁', ' ').Trim();
                return translated.Length == 0 ? text : translated;
            }
            // A repeated phrase or a truncated decode is less useful than the intact instruction.
            if (count >= 5 && generated[count - 1] == best && generated[count - 2] == best && generated[count - 3] == best && generated[count - 4] == best)
                return text;
            generated[count] = best;
            result.Append(_pieces[best]);
        }
        return text;
    }

    public void Dispose() { _decoder.Dispose(); _encoder.Dispose(); }
}
