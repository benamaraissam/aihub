using System.Security.Cryptography;
using McpStore.Application.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>
/// The store's own RSA signing key, shared by every token the store issues (SPA session tokens and MCP access tokens)
/// and published at <c>/oauth/jwks</c>. Loaded from <c>Auth:SessionSigningKeyPem</c>, or generated once and kept under
/// <c>Store:DataDirectory</c> so tokens survive restarts (share it, or the data directory, between instances).
/// </summary>
public sealed class StoreSigningKey : IDisposable
{
    private readonly RSA _rsa;

    public StoreSigningKey(IOptions<StoreOptions> store, IOptions<AuthOptions> auth)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(auth);
        Issuer = store.Value.PublicBase;
        _rsa = LoadOrCreate(store.Value, auth.Value.SessionSigningKeyPem);
        var thumbprint = SHA256.HashData(_rsa.ExportRSAPublicKey());
        Key = new RsaSecurityKey(_rsa) { KeyId = "store-" + Convert.ToHexStringLower(thumbprint)[..12] };
    }

    /// <summary>The store itself (<c>Store:PublicUrl</c>): <c>iss</c> of every store token.</summary>
    public string Issuer { get; }

    public RsaSecurityKey Key { get; }

    public SigningCredentials Credentials => new(Key, SecurityAlgorithms.RsaSha256);

    /// <summary>The public key as a JWK set.</summary>
    public object Jwks()
    {
        var p = _rsa.ExportParameters(includePrivateParameters: false);
        return new
        {
            keys = new[]
            {
                new { kty = "RSA", use = "sig", alg = "RS256", kid = Key.KeyId, n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) },
            },
        };
    }

    public void Dispose() => _rsa.Dispose();

    private static RSA LoadOrCreate(StoreOptions store, string? pem)
    {
        var rsa = RSA.Create();
        if (!string.IsNullOrWhiteSpace(pem))
        {
            rsa.ImportFromPem(pem);
            return rsa;
        }

        Directory.CreateDirectory(store.DataDirectory);
        var path = Path.Combine(store.DataDirectory, "session-signing-key.pem");
        if (File.Exists(path))
        {
            rsa.ImportFromPem(File.ReadAllText(path));
        }
        else
        {
            rsa.KeySize = 2048;
            File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
        }

        return rsa;
    }
}
