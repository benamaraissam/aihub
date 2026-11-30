namespace McpStore.Application.Abstractions;

/// <summary>Encrypts secrets at rest (gateway environment / headers).</summary>
public interface ISecretProtector
{
    string Protect(IReadOnlyDictionary<string, string> secrets);

    IReadOnlyDictionary<string, string> Unprotect(string? protectedPayload);
}
