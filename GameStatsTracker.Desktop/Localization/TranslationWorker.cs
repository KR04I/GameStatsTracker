using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace GameStatsTracker.Desktop.Localization;

// One background reader bounds inference concurrency. Only the UI thread enqueues strings or publishes changes.
internal sealed class TranslationWorker(string directory, ModelFiles model) : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<string> _requests = Channel.CreateBounded<string>(2048);
    private readonly HashSet<string> _pending = [];
    private readonly Dictionary<string, string> _ready = [];
    internal event Action<string?>? Translated;
    internal event Action? Changed;
    internal bool Loading { get; private set; }
    internal bool Failed { get; private set; }
    private string Cache => Path.Combine(directory, "translations-v1.jsonl");
    private static string Key(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal string Lookup(string text, bool request)
    {
        if (_ready.TryGetValue(Key(text), out var cached)) return cached;
        if (request && !Failed && text.Length is > 0 and <= 32768 && _pending.Add(text) && !_requests.Writer.TryWrite(text))
            _pending.Remove(text);
        return text;
    }

    internal void Start()
    {
        if (Loading || _stop.IsCancellationRequested) return;
        Loading = true; Failed = false; Changed?.Invoke();
        var token = _stop.Token;
        _ = Task.Run(() => RunAsync(token));
    }

    private async Task RunAsync(CancellationToken token)
    {
        void Post(Action action) => Dispatcher.UIThread.Post(() => { if (!token.IsCancellationRequested) action(); }, DispatcherPriority.Background);
        try
        {
            var cached = ReadCache();
            if (cached.Count > 0)
            {
                var initial = cached.ToArray();
                Post(() => { foreach (var entry in initial) _ready[entry.Key] = entry.Value; Translated?.Invoke(null); });
            }
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            await model.PrepareAsync(directory, http, token);
            using var translator = new LocalTranslator(directory, model);
            Post(() => { Loading = false; Changed?.Invoke(); });
            await foreach (var text in _requests.Reader.ReadAllAsync(token))
            {
                string key = Key(text);
                if (!cached.TryGetValue(key, out var result))
                {
                    try { result = translator.Translate(text, token); }
                    catch (Exception ex) when (ex is ArgumentException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
                    {
                        // A problematic sentence must not disable automatic translation for other guides.
                        result = text;
                    }
                    if (cached.Count < 10000 && result != text)
                    {
                        cached[key] = result;
                        WriteCache(key, result);
                    }
                }
                Post(() =>
                {
                    _pending.Remove(text);
                    if (_ready.Count >= 12000) _ready.Remove(_ready.Keys.First());
                    _ready[key] = result;
                    Translated?.Invoke(text);
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Translation: {ex.GetType().Name}: {ex.Message}");
            Post(() => { Loading = false; Failed = true; _pending.Clear(); Changed?.Invoke(); });
        }
    }

    private Dictionary<string, string> ReadCache()
    {
        var entries = new Dictionary<string, string>();
        try
        {
            if (new FileInfo(Cache) is not { Exists: true, Length: <= 8388608 }) return entries;
            foreach (var line in File.ReadLines(Cache))
            {
                if (entries.Count >= 10000) break;
                if (JsonSerializer.Deserialize<string[]>(line) is [{ Length: 64 } key, { Length: > 0 and <= 65536 } value]) entries[key] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return entries;
    }

    private void WriteCache(string key, string value)
    {
        try
        {
            if (new FileInfo(Cache) is { Exists: true, Length: > 8000000 }) return;
            File.AppendAllText(Cache, JsonSerializer.Serialize(new[] { key, value }) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() { _stop.Cancel(); _requests.Writer.TryComplete(); }
}
