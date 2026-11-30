using System.Diagnostics;
using System.Globalization;
using System.Text;
using McpStore.Application.Abstractions;
using McpStore.Application.Marketplace;
using McpStore.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.Marketplace;

/// <summary>
/// Materialises the marketplace as a bare git repository (<c>{DataDirectory}/marketplace.git</c>) and serves it read-only
/// over the git smart HTTP protocol through <c>git http-backend</c>, so <c>git clone {PublicUrl}/marketplace.git</c> works
/// for VS Code (<c>chat.plugins.marketplaces</c>) and Claude Code (<c>/plugin marketplace add</c>).
/// </summary>
public sealed partial class GitMarketplace(IOptions<StoreOptions> storeOptions, ILogger<GitMarketplace> logger) : IGitMarketplace, IDisposable
{
    private const string FingerprintFile = "mcp-store.fingerprint";
    private static readonly string[] PassthroughEnvironment = ["PATH", "HOME", "SYSTEMROOT", "TMPDIR", "TEMP", "TMP"];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _lastFingerprint;

    public string RepositoryPath { get; } = Path.GetFullPath(Path.Combine(storeOptions.Value.DataDirectory, MarketplaceBuilder.RepositoryName));

    public async Task EnsureSyncedAsync(IReadOnlyDictionary<string, byte[]> files, string fingerprint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        var fingerprintPath = Path.Combine(RepositoryPath, FingerprintFile);
        if (fingerprint == _lastFingerprint && File.Exists(Path.Combine(RepositoryPath, "HEAD")))
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var onDisk = File.Exists(fingerprintPath) ? (await File.ReadAllTextAsync(fingerprintPath, cancellationToken)).Trim() : null;
            if (fingerprint == onDisk && File.Exists(Path.Combine(RepositoryPath, "HEAD")))
            {
                _lastFingerprint = fingerprint;
                return;
            }

            await SyncAsync(files, fingerprint, cancellationToken);
            await File.WriteAllTextAsync(fingerprintPath, fingerprint, cancellationToken);
            _lastFingerprint = fingerprint;
            LogSynced(logger, fingerprint[..12], files.Count);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<GitHttpResponse> HandleAsync(GitHttpRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var env = BaseEnvironment();
        env["GIT_PROJECT_ROOT"] = Path.GetDirectoryName(RepositoryPath)!;
        env["GIT_HTTP_EXPORT_ALL"] = "1";
        env["PATH_INFO"] = $"/{MarketplaceBuilder.RepositoryName}/{request.Path.TrimStart('/')}";
        env["REQUEST_METHOD"] = request.Method;
        env["QUERY_STRING"] = request.QueryString.TrimStart('?');
        env["REMOTE_ADDR"] = "127.0.0.1";
        env["CONTENT_TYPE"] = request.ContentType ?? string.Empty;
        env["CONTENT_LENGTH"] = request.Body.Length.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(request.GitProtocol))
        {
            env["GIT_PROTOCOL"] = request.GitProtocol;
        }

        if (!string.IsNullOrEmpty(request.ContentEncoding))
        {
            env["HTTP_CONTENT_ENCODING"] = request.ContentEncoding;
        }

        var (exitCode, stdout, stderr) = await RunAsync(["http-backend"], env, null, request.Body, cancellationToken);
        if (exitCode != 0 && stdout.Length == 0)
        {
            return new GitHttpResponse(500, new Dictionary<string, string> { ["Content-Type"] = "text/plain" }, Encoding.UTF8.GetBytes(stderr));
        }

        var separator = IndexOf(stdout, "\r\n\r\n"u8, out var separatorLength);
        var head = separator < 0 ? string.Empty : Encoding.Latin1.GetString(stdout, 0, separator);
        var body = separator < 0 ? stdout : stdout[(separator + separatorLength)..];
        var status = 200;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in head.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Status", StringComparison.OrdinalIgnoreCase))
            {
                status = int.Parse(value.Split(' ')[0], CultureInfo.InvariantCulture);
            }
            else
            {
                headers[name] = value;
            }
        }

        return new GitHttpResponse(status, headers, body);
    }

    public void Dispose() => _lock.Dispose();

    private async Task SyncAsync(IReadOnlyDictionary<string, byte[]> files, string fingerprint, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RepositoryPath)!);
        if (!File.Exists(Path.Combine(RepositoryPath, "HEAD")))
        {
            await GitAsync(["init", "--bare", "-q", "-b", "main", RepositoryPath], BaseEnvironment(), null, ct);
        }

        var work = Directory.CreateTempSubdirectory("mcp-store-marketplace-").FullName;
        try
        {
            foreach (var (path, data) in files)
            {
                var target = Path.GetFullPath(Path.Combine(work, path));
                if (!target.StartsWith(work + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Illegal marketplace path '{path}'");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllBytesAsync(target, data, ct);
            }

            var env = BaseEnvironment();
            env["GIT_DIR"] = RepositoryPath;
            env["GIT_WORK_TREE"] = work;
            env["GIT_AUTHOR_NAME"] = env["GIT_COMMITTER_NAME"] = "MCP Store";
            env["GIT_AUTHOR_EMAIL"] = env["GIT_COMMITTER_EMAIL"] = "store@mcp-store.local";
            await GitAsync(["add", "-A"], env, work, ct);
            var changed = (await RunAsync(["diff", "--cached", "--quiet"], env, work, [], ct)).ExitCode != 0;
            var hasHead = (await RunAsync(["rev-parse", "--verify", "-q", "HEAD"], env, work, [], ct)).ExitCode == 0;
            if (changed || !hasHead)
            {
                await GitAsync(["commit", "-q", "--no-gpg-sign", "-m", $"Sync marketplace ({fingerprint[..12]})"], env, work, ct);
            }

            await GitAsync(["update-server-info"], env, work, ct);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // best effort
            }
        }
    }

    private static Dictionary<string, string> BaseEnvironment()
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_TERMINAL_PROMPT"] = "0",
        };
        foreach (var name in PassthroughEnvironment)
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                env[name] = value;
            }
        }

        return env;
    }

    private static async Task GitAsync(string[] args, Dictionary<string, string> env, string? cwd, CancellationToken ct)
    {
        var (exitCode, _, stderr) = await RunAsync(args, env, cwd, [], ct);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({exitCode}): {stderr.Trim()}");
        }
    }

    private static async Task<(int ExitCode, byte[] Stdout, string Stderr)> RunAsync(string[] args, Dictionary<string, string> env, string? cwd, byte[] stdin, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = cwd ?? Path.GetTempPath(),
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment.Clear();
        foreach (var (key, value) in env)
        {
            psi.Environment[key] = value;
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start git");
        var stdoutTask = CopyAsync(process.StandardOutput.BaseStream, ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.StandardInput.BaseStream.WriteAsync(stdin, ct);
        process.StandardInput.Close();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, stdout, stderr);
    }

    private static async Task<byte[]> CopyAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> crlfcrlf, out int length)
    {
        var index = data.AsSpan().IndexOf(crlfcrlf);
        if (index >= 0)
        {
            length = crlfcrlf.Length;
            return index;
        }

        length = 2;
        return data.AsSpan().IndexOf("\n\n"u8);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Marketplace repository synced ({Fingerprint}, {FileCount} files)")]
    private static partial void LogSynced(ILogger logger, string fingerprint, int fileCount);
}
