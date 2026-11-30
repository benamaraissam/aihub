using System.Text.Json;
using McpStore.Application.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace McpStore.Infrastructure.Security;

/// <summary>Encrypts gateway secrets with ASP.NET Core Data Protection (keys persisted in the database).</summary>
internal sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("McpStore.GatewaySecrets.v1");

    public string Protect(IReadOnlyDictionary<string, string> secrets) =>
        _protector.Protect(JsonSerializer.Serialize(secrets));

    public IReadOnlyDictionary<string, string> Unprotect(string? protectedPayload)
    {
        if (string.IsNullOrEmpty(protectedPayload))
        {
            return new Dictionary<string, string>();
        }

        var json = _protector.Unprotect(protectedPayload);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
    }
}
