using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GatewayClient;

/// <summary>Tokens of this client app for the store's API.</summary>
public sealed record EntraTokens(string AccessToken, string? RefreshToken);

/// <summary>
/// Signs the user in with Microsoft Entra ID as a public client (no secret): Authorization Code + PKCE with a loopback
/// redirect (<c>http://127.0.0.1:{port}</c>) in the system browser. With an existing Microsoft session in the browser
/// and the app pre-authorized on the store's API, it completes without any prompt.
/// </summary>
public sealed class EntraSignIn(string tenantId, string clientId, HttpClient http)
{
    private string Authority => $"https://login.microsoftonline.com/{tenantId}/oauth2/v2.0";

    public async Task<EntraTokens> SignInAsync(string scope, CancellationToken ct)
    {
        var port = FreePort();
        var redirectUri = $"http://127.0.0.1:{port}";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        using var listener = new HttpListener();
        listener.Prefixes.Add($"{redirectUri}/");
        listener.Start();

        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["response_mode"] = "query",
            ["scope"] = $"{scope} openid profile offline_access",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state,
        };
        var url = $"{Authority}/authorize?{string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"))}";
        Console.WriteLine("Opening the browser to sign in with Microsoft...");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5), ct);
        var parameters = context.Request.QueryString;
        var ok = parameters["state"] == state && parameters["code"] is not null;
        await RespondAsync(context.Response, ok
            ? "Signed in. You can close this tab and go back to the terminal."
            : $"Sign-in failed: {parameters["error"]} {parameters["error_description"]}");
        if (!ok)
        {
            throw new InvalidOperationException($"Sign-in failed: {parameters["error"] ?? "state mismatch"} {parameters["error_description"]}");
        }

        return await RedeemAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = parameters["code"]!,
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = verifier,
            ["scope"] = $"{scope} openid profile offline_access",
        }, ct);
    }

    /// <summary>A new access token from the refresh token (no browser).</summary>
    public Task<EntraTokens> RefreshAsync(string refreshToken, string scope, CancellationToken ct) =>
        RedeemAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = $"{scope} offline_access",
        }, ct);

    private async Task<EntraTokens> RedeemAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = clientId;
        using var response = await http.PostAsync(new Uri($"{Authority}/token"), new FormUrlEncodedContent(form), ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!response.IsSuccessStatusCode)
        {
            var error = json.RootElement.TryGetProperty("error_description", out var d) ? d.GetString() : response.StatusCode.ToString();
            throw new InvalidOperationException($"Entra ID refused the token request: {error}");
        }

        return new EntraTokens(
            json.RootElement.GetProperty("access_token").GetString()!,
            json.RootElement.TryGetProperty("refresh_token", out var r) ? r.GetString() : null);
    }

    private static async Task RespondAsync(HttpListenerResponse response, string message)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=\"utf-8\"><title>MCP Store gateway client</title><p style=\"font-family:sans-serif\">{WebUtility.HtmlEncode(message)}</p>");
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body);
        response.Close();
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
