using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Locates and runs the <c>McpStore.TestUpstream</c> fixture servers.</summary>
public static class TestUpstream
{
    public static string Dotnet => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";

    public static string Dll
    {
        get
        {
            var path = AppContext.BaseDirectory.Replace("McpStore.Api.Tests", "McpStore.TestUpstream", StringComparison.Ordinal);
            var dll = Path.Combine(path, "McpStore.TestUpstream.dll");
            return File.Exists(dll) ? dll : throw new FileNotFoundException("Build McpStore.TestUpstream first", dll);
        }
    }

    /// <summary>
    /// Starts the API-key protected Streamable HTTP upstream on a free port: the key in <c>X-API-Key</c>, or with
    /// <paramref name="bearer"/> as <c>Authorization: Bearer {key}</c>.
    /// </summary>
    public static async Task<(Process Process, string Url)> StartHttpAsync(string apiKey, bool bearer = false)
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        var process = Process.Start(new ProcessStartInfo(Dotnet, [Dll, "http", port.ToString(System.Globalization.CultureInfo.InvariantCulture), apiKey, bearer ? "bearer" : "key"])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var url = $"http://127.0.0.1:{port}/mcp";
        using var http = new HttpClient();
        for (var i = 0; i < 150; i++)
        {
            try
            {
                using var response = await http.GetAsync(new Uri(url));
                if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    return (process, url);
                }
            }
            catch (HttpRequestException)
            {
                // not listening yet
            }

            await Task.Delay(100);
        }

        process.Kill(entireProcessTree: true);
        throw new TimeoutException("Remote echo upstream did not start");
    }
}
