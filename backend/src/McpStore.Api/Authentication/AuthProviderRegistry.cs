using McpStore.Application.Options;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>The enabled sign-in providers, resolved once from <c>Auth</c> settings.</summary>
public sealed class AuthProviderRegistry(IOptions<AuthOptions> auth, IOptions<StoreOptions> store)
{
    private readonly Lazy<IReadOnlyList<AuthProvider>> _all = new(() => auth.Value.ResolveProviders(store.Value));

    /// <summary>Providers in button order.</summary>
    public IReadOnlyList<AuthProvider> All => _all.Value;

    /// <summary>First provider: advertised first to MCP clients and used for the legacy single-provider fields.</summary>
    public AuthProvider Primary => All[0];

    /// <summary>The embedded development issuer, when enabled.</summary>
    public AuthProvider? Dev => All.FirstOrDefault(p => p.IsDev);

    public AuthProvider? Find(string name) => All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public AuthProvider? ForIssuer(string? issuer) => string.IsNullOrEmpty(issuer) ? null : All.FirstOrDefault(p => p.Accepts(issuer));
}
