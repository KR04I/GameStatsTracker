using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace GameStatsTracker.Core.Steam;

public sealed class SteamOpenId(HttpClient http)
{
    public const string Endpoint = "https://steamcommunity.com/openid/login";
    private const string Identifier = "http://specs.openid.net/auth/2.0/identifier_select";

    public async Task<string> SignInAsync(CancellationToken token)
    {
        // Bind only loopback, use an unpredictable callback and independently verify with Steam.
        var portProbe = new TcpListener(IPAddress.Loopback, 0);
        portProbe.Start();
        int port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
        portProbe.Stop();
        string realm = $"http://127.0.0.1:{port}/";
        string callback = realm + "steam/" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) + "/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(realm);
        listener.Start();
        var parameters = new Dictionary<string, string>
        {
            ["openid.ns"] = "http://specs.openid.net/auth/2.0",
            ["openid.mode"] = "checkid_setup", ["openid.return_to"] = callback,
            ["openid.realm"] = realm, ["openid.identity"] = Identifier, ["openid.claimed_id"] = Identifier
        };
        string url = Endpoint + "?" + string.Join("&", parameters.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
            if (context.Request.Url?.GetLeftPart(UriPartial.Path) != callback)
            {
                context.Response.StatusCode = 404; context.Response.Close(); continue;
            }
            try
            {
                var fields = context.Request.QueryString.AllKeys.Where(k => k is not null)
                    .ToDictionary(k => k!, k => context.Request.QueryString[k!] ?? "");
                string id = await VerifyAsync(fields, callback, timeout.Token);
                await ReplyAsync(context.Response, "Steam sign-in complete. You can return to GameStatsTracker.");
                return id;
            }
            catch
            {
                await ReplyAsync(context.Response, "Steam sign-in failed or cancelled. Please return to GameStatsTracker and try again.");
                throw;
            }
        }
    }

    public async Task<string> VerifyAsync(IReadOnlyDictionary<string, string> fields, string callback, CancellationToken token)
    {
        string Get(string name) => fields.TryGetValue("openid." + name, out var value) ? value : "";
        string claimed = Get("claimed_id");
        const string prefix = "https://steamcommunity.com/openid/id/";
        var signed = Get("signed").Split(',').ToHashSet(StringComparer.Ordinal);
        if (Get("ns") != "http://specs.openid.net/auth/2.0" || Get("mode") != "id_res" ||
            Get("op_endpoint") != Endpoint || Get("return_to") != callback || Get("identity") != claimed ||
            !claimed.StartsWith(prefix, StringComparison.Ordinal) || !IsSteamId(claimed[prefix.Length..]) ||
            !new[] { "op_endpoint", "claimed_id", "identity", "return_to", "response_nonce", "assoc_handle" }.All(signed.Contains) ||
            Get("response_nonce").Length == 0)
            throw new InvalidDataException("Steam не подтвердил вход. Повторите авторизацию.");
        var verification = fields.Where(p => p.Key.StartsWith("openid.", StringComparison.Ordinal)).ToDictionary();
        verification["openid.mode"] = "check_authentication";
        using var response = await http.PostAsync(Endpoint, new FormUrlEncodedContent(verification), token);
        string body = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode || !body.Split('\n').Any(line => line.TrimEnd('\r') == "is_valid:true"))
            throw new InvalidDataException("Проверка подписи Steam не пройдена.");
        return claimed[prefix.Length..];
    }

    public static bool IsSteamId(string value) => value.Length == 17 && value.All(char.IsAsciiDigit) &&
        ulong.TryParse(value, out var id) && id > 76561197960265728;

    private static async Task ReplyAsync(HttpListenerResponse response, string message)
    {
        response.ContentType = "text/plain; charset=utf-8";
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(message);
        response.ContentLength64 = bytes.Length;
        try { await response.OutputStream.WriteAsync(bytes); }
        catch (IOException) { /* Browser may have closed the tab. */ }
        finally { response.Close(); }
    }
}
