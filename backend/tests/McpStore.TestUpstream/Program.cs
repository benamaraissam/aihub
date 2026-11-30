using System.ComponentModel;
using ModelContextProtocol.Server;

if (args.Length > 0 && args[0] == "http")
{
    var port = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
    var expectedKey = args.Length > 2 ? args[2] : "secret";
    var web = WebApplication.CreateSlimBuilder();
    web.Logging.ClearProviders();
    web.WebHost.UseUrls($"http://127.0.0.1:{port}");
    web.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "remote-echo", Version = "1.0.0" })
        .WithHttpTransport(o => o.Stateless = true)
        .WithTools<RemoteEchoTools>();
    var app = web.Build();
    app.Use(async (context, next) =>
    {
        if (context.Request.Headers["X-API-Key"] != expectedKey)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { detail = "missing or invalid X-API-Key" });
            return;
        }

        await next();
    });
    app.MapMcp("/mcp");
    await app.RunAsync();
    return;
}

var builder = Host.CreateEmptyApplicationBuilder(settings: null);
builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "echo-upstream", Version = "1.0.0" };
        o.ServerInstructions = "Echo things back.";
    })
    .WithStdioServerTransport()
    .WithTools<EchoTools>()
    .WithResources<EchoResources>();
await builder.Build().RunAsync();

/// <summary>Stdio echo tool.</summary>
[McpServerToolType]
internal sealed class EchoTools
{
    [McpServerTool(Name = "echo"), Description("Echo the input back, prefixed with the GREETING env var.")]
    public static string Echo(string text) => $"{Environment.GetEnvironmentVariable("GREETING") ?? "hi"}: {text}";
}

/// <summary>Stdio echo resource.</summary>
[McpServerResourceType]
internal sealed class EchoResources
{
    [McpServerResource(UriTemplate = "echo://info", Name = "info", MimeType = "text/plain"), Description("Static info")]
    public static string Info() => "echo upstream";
}

/// <summary>Remote echo tool.</summary>
[McpServerToolType]
internal sealed class RemoteEchoTools
{
    [McpServerTool(Name = "remote_echo"), Description("Echo back text.")]
    public static string RemoteEcho(string text) => $"remote: {text}";
}
