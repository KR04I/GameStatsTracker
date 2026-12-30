using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace GameStatsTracker.Desktop.Localization;

internal sealed record ModelFiles(string Revision, int StartId, ModelFiles.Asset[] Assets)
{
    internal sealed record Asset(string Path, int Bytes, string Hash);

    internal static readonly ModelFiles English = new("Xenova/opus-mt-ru-en/resolve/afe8c6c738ec81b6d033fd8f44f9678a639a7c67", 62517,
    [
        new("source.spm", 1080169, "745998E51BA5B058E38B7AC7765C25C43ED5C1C39CC92B27163B9B2E323C9D7C"),
        new("vocab.json", 2726796, "5CF0D95D930D8D3E783C9E2F46A72F08B43A18060DAB4DDEFBCB66A733EFEDCB"),
        new("onnx/encoder_model_quantized.onnx", 51628446, "C10DF0466540534BB70C4402D539C349B8BFA9968184CAD89F51408CF13E7EB7"),
        new("onnx/decoder_model_quantized.onnx", 58560874, "D880ABF58612013815554EF55C98D0F28B68190B2CB6F65C39D6E834F51DDA8C")
    ]);

    // Only pinned public model files are requested. Neither source text nor account information leaves the device.
    internal async Task PrepareAsync(string directory, HttpClient http, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        foreach (var file in Assets)
        {
            var path = Path.Combine(directory, Path.GetFileName(file.Path));
            async Task<bool> Matches(string candidate)
            {
                if (new FileInfo(candidate) is not { Exists: true } info || info.Length != file.Bytes) return false;
                using var stream = File.OpenRead(candidate);
                return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)) == file.Hash;
            }
            if (await Matches(path)) continue;
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                using var response = await http.GetAsync($"https://huggingface.co/{Revision}/{file.Path}", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                using (var output = File.Create(tmp))
                {
                    var buffer = new byte[81920];
                    int count;
                    while ((count = await input.ReadAsync(buffer, timeout.Token)) != 0)
                    {
                        if (output.Length + count > file.Bytes) throw new InvalidDataException("Unexpected model size.");
                        await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                    }
                }
                if (!await Matches(tmp)) throw new InvalidDataException("Model verification failed.");
                File.Move(tmp, path, true);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
