using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Raw JSON-RPC over Streamable HTTP, as a conformance client would send it.</summary>
public static class McpRpc
{
    public const string V2025 = "2025-06-18";
    public const string V2026 = "2026-07-28";

    public static JsonObject Request(string method, JsonObject? @params = null, int id = 1) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["method"] = method,
        ["params"] = @params ?? new JsonObject(),
    };

    /// <summary>Posts a legacy (initialize-era) request.</summary>
    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, JsonObject body, string protocolVersion = V2025, IDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.Add("MCP-Protocol-Version", protocolVersion);
        foreach (var (k, v) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(k, v);
        }

        return await client.SendAsync(request, HttpJson.Ct);
    }

    /// <summary>One 2026-07-28 request: envelope in <c>params._meta</c> plus the routing headers.</summary>
    public static Task<HttpResponseMessage> Post2026Async(HttpClient client, string path, string method, JsonObject? @params = null, int id = 1, IDictionary<string, string>? extraHeaders = null)
    {
        var p = @params?.DeepClone().AsObject() ?? new JsonObject();
        p["_meta"] = new JsonObject
        {
            ["io.modelcontextprotocol/protocolVersion"] = V2026,
            ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "conformance", ["version"] = "1" },
            ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
        };
        var headers = new Dictionary<string, string> { ["mcp-method"] = method };
        var nameKey = method switch
        {
            "tools/call" or "prompts/get" => "name",
            "resources/read" => "uri",
            _ => null,
        };
        if (nameKey is not null && p[nameKey] is { } value)
        {
            headers["mcp-name"] = value.GetValue<string>();
        }

        foreach (var (k, v) in extraHeaders ?? new Dictionary<string, string>())
        {
            headers[k] = v;
        }

        return PostAsync(client, path, Request(method, p, id), V2026, headers);
    }

    /// <summary>Reads the JSON-RPC response from a JSON or SSE body.</summary>
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(HttpJson.Ct);
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            foreach (var line in text.Split('\n'))
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var doc = JsonDocument.Parse(line[5..].Trim()).RootElement.Clone();
                if (doc.TryGetProperty("result", out _) || doc.TryGetProperty("error", out _))
                {
                    return doc;
                }
            }

            throw new InvalidOperationException("No JSON-RPC response in SSE stream: " + text);
        }

        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<JsonElement> ResultAsync(HttpResponseMessage response)
    {
        var body = await ReadAsync(response);
        if (!body.TryGetProperty("result", out var result))
        {
            throw new InvalidOperationException("Expected a result: " + body);
        }

        return result;
    }
}
