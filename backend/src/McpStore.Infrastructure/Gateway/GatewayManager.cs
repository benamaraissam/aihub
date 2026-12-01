using System.Collections.Concurrent;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Application.Registry;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;
using McpStore.Infrastructure.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace McpStore.Infrastructure.Gateway;

/// <summary>A connected upstream MCP server (hosted stdio process or wrapped remote endpoint).</summary>
public sealed class GatewayUpstream(string key, string slug, McpClient client, IReadOnlyList<string> tools, TimeProvider clock) : IAsyncDisposable
{
    private long _lastUsedTicks = clock.GetUtcNow().UtcTicks;

    /// <summary><c>slug</c>, or <c>slug|userId</c> when the upstream uses the caller's own credential.</summary>
    public string Key { get; } = key;

    public string Slug { get; } = slug;

    public McpClient Client { get; } = client;

    public IReadOnlyList<string> Tools { get; } = tools;

    public DateTimeOffset LastUsed => new(Interlocked.Read(ref _lastUsedTicks), TimeSpan.Zero);

    public void Touch(DateTimeOffset now) => Interlocked.Exchange(ref _lastUsedTicks, now.UtcTicks);

    public ValueTask DisposeAsync() => Client.DisposeAsync();
}

/// <summary>
/// Starts upstreams lazily on the first request to <c>/gateway/{slug}/mcp</c>, keeps one MCP client session per server,
/// evicts idle ones and restarts them after a configuration change. Secrets (environment / headers) are decrypted only
/// here, at start time, and never leave the server. Remote connection credentials (API key, OAuth tokens) are added to
/// every upstream request; when they belong to the caller (per-user API key / OAuth) each user gets their own session.
/// </summary>
public sealed partial class GatewayManager(
    IServiceScopeFactory scopes,
    IOptions<GatewayOptions> options,
    TimeProvider clock,
    ILoggerFactory loggerFactory) : BackgroundService, IGatewayRuntime
{
    private readonly ConcurrentDictionary<string, GatewayUpstream> _running = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _errors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly ILogger _logger = loggerFactory.CreateLogger<GatewayManager>();

    public GatewayRuntimeStatus Status(string slug)
    {
        var upstream = _running.Values.FirstOrDefault(u => u.Slug == slug);
        return upstream is not null
            ? new GatewayRuntimeStatus(true, null, upstream.Tools)
            : new GatewayRuntimeStatus(false, _errors.GetValueOrDefault(slug), []);
    }

    /// <summary>Returns the running upstream, starting it if needed.</summary>
    /// <param name="slug">Server slug.</param>
    /// <param name="userId">The caller, when the upstream authenticates with the caller's own credential.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="NotFoundException">Unknown, unapproved or not gateway-enabled server.</exception>
    /// <exception cref="ConflictException">The caller has not connected their own credential yet.</exception>
    /// <exception cref="UpstreamException">The upstream could not be started.</exception>
    public async Task<GatewayUpstream> GetAsync(string slug, Guid? userId, CancellationToken cancellationToken)
    {
        var key = userId is { } uid ? $"{slug}|{uid:N}" : slug;
        if (_running.TryGetValue(key, out var existing))
        {
            existing.Touch(clock.GetUtcNow());
            return existing;
        }

        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (_running.TryGetValue(key, out existing))
            {
                return existing;
            }

            var transport = await CreateTransportAsync(slug, userId, cancellationToken);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(options.Value.StartTimeout);
                var client = await McpClient.CreateAsync(
                    transport,
                    new McpClientOptions { ClientInfo = new() { Name = "mcp-store-gateway", Version = "1.0.0" } },
                    loggerFactory,
                    timeout.Token);
                IReadOnlyList<string> tools = [];
                if (client.ServerCapabilities.Tools is not null)
                {
                    tools = (await client.ListToolsAsync(cancellationToken: timeout.Token)).Select(t => t.Name).ToList();
                }

                var upstream = new GatewayUpstream(key, slug, client, tools, clock);
                _running[key] = upstream;
                _errors.TryRemove(slug, out _);
                LogStarted(_logger, slug, tools.Count);
                return upstream;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _errors[slug] = ex.Message;
                LogStartFailed(_logger, slug, ex);
                throw new UpstreamException($"Failed to start upstream server for '{slug}': {ex.Message}");
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(string slug, Guid? userId, CancellationToken cancellationToken)
    {
        var upstream = await GetAsync(slug, userId, cancellationToken);
        try
        {
            return await McpToolDefinitions.ListAsync(upstream.Client, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await ReportFailureAsync(upstream, ex);
            throw new UpstreamException($"'{slug}' did not list its tools: {ex.Message}");
        }
    }

    /// <summary>Drops a broken upstream so the next request starts a fresh one.</summary>
    public async Task ReportFailureAsync(GatewayUpstream upstream, Exception error)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        _errors[upstream.Slug] = error.Message;
        await StopAsync(upstream.Key);
    }

    /// <summary>Stops every session of the server (shared and per-user).</summary>
    public async Task EvictAsync(string slug)
    {
        foreach (var key in _running.Keys.Where(k => k == slug || k.StartsWith(slug + "|", StringComparison.Ordinal)).ToList())
        {
            await StopAsync(key);
        }
    }

    private async Task StopAsync(string key)
    {
        if (_running.TryRemove(key, out var upstream))
        {
            try
            {
                await upstream.DisposeAsync();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or ObjectDisposedException)
            {
                LogStopFailed(_logger, upstream.Slug, ex);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var cutoff = clock.GetUtcNow() - options.Value.IdleTimeout;
                foreach (var upstream in _running.Values.Where(u => u.LastUsed < cutoff).ToList())
                {
                    LogIdle(_logger, upstream.Slug);
                    await StopAsync(upstream.Key);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        foreach (var key in _running.Keys.ToList())
        {
            await StopAsync(key);
        }
    }

    public override void Dispose()
    {
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }

        base.Dispose();
    }

    private async Task<IClientTransport> CreateTransportAsync(string slug, Guid? userId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IStoreDbContext>();
        var secrets = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        var server = await db.Servers.AsNoTracking().Include(s => s.Versions).FirstOrDefaultAsync(s => s.Slug == slug, ct);
        if (server is null || server.Status != PublicationStatus.Approved)
        {
            throw new NotFoundException("Unknown server");
        }

        if (!server.GatewayEnabled)
        {
            throw new NotFoundException("The gateway is not enabled for this server");
        }

        var version = server.LatestVersion ?? throw new NotFoundException("Server has no version");
        var configured = secrets.Unprotect(server.GatewaySecretsProtected);
        if (version.IsRemote)
        {
            if (string.IsNullOrEmpty(version.RemoteUrl))
            {
                throw new ConflictException("Remote server has no URL");
            }

            // Fail fast (409) when the caller still has to connect their own credential.
            var credentials = scope.ServiceProvider.GetRequiredService<IConnectionCredentials>();
            await credentials.HeadersAsync(server.Id, userId, ct);

            // Every configured entry is sent upstream as an HTTP header (X-API-Key, Authorization: Bearer …); the
            // connection credential is resolved per request so refreshed OAuth tokens are picked up.
            var http = new HttpClient(new ConnectionCredentialHandler(scopes, server.Id, userId, clock));
            return new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(version.RemoteUrl),
                    Name = slug,
                    TransportMode = version.Transport == TransportType.Sse ? HttpTransportMode.Sse : HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string>(configured, StringComparer.OrdinalIgnoreCase),
                    ConnectionTimeout = options.Value.StartTimeout,
                },
                http,
                loggerFactory,
                ownsHttpClient: true);
        }

        var launch = RegistryExport.StdioLaunchFor(version);
        if (launch is null || string.IsNullOrWhiteSpace(launch.Command))
        {
            throw new ConflictException("Unsupported distribution for the gateway");
        }

        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in options.Value.PassthroughEnvironment)
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                env[name] = value;
            }
        }

        foreach (var (key, value) in configured)
        {
            env[key] = value;
        }

        var stderr = loggerFactory.CreateLogger($"McpStore.Gateway.{slug}");
        return new StdioClientTransport(
            new StdioClientTransportOptions
            {
                Command = launch.Command,
                Arguments = [.. launch.Args],
                Name = slug,
                InheritEnvironmentVariables = false,
                EnvironmentVariables = env,
                StandardErrorLines = line => LogUpstreamStderr(stderr, line),
            },
            loggerFactory);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gateway upstream {Slug} ready ({ToolCount} tools)")]
    private static partial void LogStarted(ILogger logger, string slug, int toolCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gateway upstream {Slug} failed to start")]
    private static partial void LogStartFailed(ILogger logger, string slug, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Gateway upstream {Slug} did not stop cleanly")]
    private static partial void LogStopFailed(ILogger logger, string slug, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gateway upstream {Slug} idle, stopping")]
    private static partial void LogIdle(ILogger logger, string slug);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Line}")]
    private static partial void LogUpstreamStderr(ILogger logger, string line);
}
