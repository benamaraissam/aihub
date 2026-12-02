using System.Net;
using System.Text;
using McpStore.Application.OAuth;

namespace McpStore.Api.OAuth;

/// <summary>
/// The few HTML pages of the authorization server: the consent / sign-in provider choice page and the error page.
/// Server-rendered, no script, every value HTML-encoded, framing forbidden.
/// </summary>
internal static class OAuthPages
{
    /// <summary>No script, no external resources, no framing (clickjacking of the consent button).</summary>
    public const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src https: data:; frame-ancestors 'none'; base-uri 'none'";

    public static string Consent(string appName, string issuer, AuthorizationPrompt prompt, IReadOnlyDictionary<string, string> request, string antiforgeryField, string antiforgeryToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(request);
        var hidden = new StringBuilder();
        foreach (var (key, value) in request.Where(kv => kv.Key is not ("provider" or "__af")))
        {
            hidden.Append(System.Globalization.CultureInfo.InvariantCulture, $"<input type=\"hidden\" name=\"{E(key)}\" value=\"{E(value)}\">");
        }

        hidden.Append(System.Globalization.CultureInfo.InvariantCulture, $"<input type=\"hidden\" name=\"{E(antiforgeryField)}\" value=\"{E(antiforgeryToken)}\">");
        var buttons = new StringBuilder();
        foreach (var provider in prompt.Providers)
        {
            buttons.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"<button type=\"submit\" name=\"provider\" value=\"{E(provider.Name)}\" data-provider=\"{E(provider.Name)}\">Continue with {E(provider.DisplayName)}</button>");
        }

        var resource = prompt.Resource.EndsWith("/mcp", StringComparison.Ordinal) && prompt.Resource.Contains("/gateway/", StringComparison.Ordinal)
            ? $"the MCP server <b>{E(prompt.Resource.Split('/')[^2])}</b> (through the {E(appName)} gateway)"
            : prompt.Resource.EndsWith("/mcp/saved", StringComparison.Ordinal)
                ? $"the <b>{E(appName)}</b> MCP endpoint (your saved skills)"
                : $"the <b>{E(appName)}</b> MCP endpoint";
        var logo = prompt.LogoUri is null ? string.Empty : $"<img class=\"logo\" src=\"{E(prompt.LogoUri)}\" alt=\"\">";
        var site = prompt.ClientUri is null ? string.Empty : $" · <a href=\"{E(prompt.ClientUri)}\" rel=\"noreferrer\">{E(new Uri(prompt.ClientUri).Host)}</a>";
        var body = $"""
            <form class="card" method="post" action="authorize">
            <div class="head">{logo}<div><h1>{E(prompt.ClientName)}</h1><p class="muted">wants to use {E(appName)} on your behalf{site}</p></div></div>
            <ul class="facts">
            <li>Access {resource} with your permissions</li>
            <li>Stay signed in until you or an administrator revoke it</li>
            <li>You will return to <code>{E(prompt.RedirectHost)}</code></li>
            </ul>
            <p class="muted small">Client id <code>{E(prompt.ClientId)}</code>. Only continue if you started this connection yourself.</p>
            {hidden}<div class="buttons">{buttons}</div>
            <a class="cancel" href="{E(CancelUrl(request, issuer))}">Cancel</a>
            </form>
            """;
        return Layout($"Connect {prompt.ClientName}", body);
    }

    public static string Error(string title, string message) =>
        Layout(title, $"""<div class="card"><h1>{E(title)}</h1><p>{E(message)}</p><p class="muted small">You can close this window.</p></div>""");

    /// <summary>Cancel = <c>access_denied</c> back to the client (its redirect URI was validated before the page was shown).</summary>
    private static string CancelUrl(IReadOnlyDictionary<string, string> request, string issuer) =>
        AuthorizationResponse.Build(request.GetValueOrDefault("redirect_uri") ?? "about:blank", new Dictionary<string, string?>
        {
            ["error"] = OAuthErrors.AccessDenied,
            ["error_description"] = "The user cancelled the sign-in",
            ["state"] = request.GetValueOrDefault("state"),
            ["iss"] = issuer,
        }).AbsoluteUri;

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string Layout(string title, string body) => $$$"""
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>{{{E(title)}}}</title>
        <meta name="viewport" content="width=device-width,initial-scale=1"><meta name="referrer" content="no-referrer">
        <style>
        :root{color-scheme:light dark;--bg:#f8fafc;--card:#fff;--text:#0f172a;--muted:#64748b;--line:#e2e8f0;--accent:#4f46e5;--button:#4f46e5}
        @media (prefers-color-scheme:dark){:root{--bg:#0a0a0f;--card:#12121a;--text:#f8fafc;--muted:#94a3b8;--line:rgba(255,255,255,.1);--accent:#818cf8}}
        *{box-sizing:border-box}body{margin:0;min-height:100vh;display:grid;place-items:center;padding:16px;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Inter,Roboto,sans-serif;background:var(--bg);color:var(--text)}
        .card{width:min(460px,100%);background:var(--card);border:1px solid var(--line);border-radius:14px;padding:28px;box-shadow:0 10px 40px -12px rgba(0,0,0,.2)}
        .head{display:flex;gap:14px;align-items:center;margin-bottom:18px}.logo{width:48px;height:48px;border-radius:10px;object-fit:contain}
        h1{margin:0 0 4px;font-size:1.3rem;letter-spacing:-.02em}p{margin:0 0 12px;line-height:1.5}.muted{color:var(--muted)}.small{font-size:.8rem}
        .facts{margin:0 0 16px;padding-left:1.1rem;line-height:1.7;font-size:.92rem}code{font-family:ui-monospace,Menlo,Consolas,monospace;font-size:.85em;word-break:break-all}
        a{color:var(--accent)}.buttons{display:grid;gap:10px;margin-top:8px}
        button{width:100%;padding:.72rem;border:0;border-radius:8px;background:var(--button);color:#fff;font-weight:600;font-size:.95rem;cursor:pointer}
        button:focus-visible{outline:3px solid var(--accent);outline-offset:2px}.cancel{display:block;text-align:center;margin-top:14px;font-size:.9rem}
        </style></head><body>{{{body}}}</body></html>
        """;
}
