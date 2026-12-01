using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Small JSON helpers for API tests.</summary>
public static class HttpJson
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<JsonElement> Json(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    public static Task<JsonElement> GetJson(this HttpClient client, string url) =>
        client.GetFromJsonAsync<JsonElement>(url, Ct);

    public static Task<HttpResponseMessage> Get(this HttpClient client, string url) =>
        client.GetAsync(new Uri(url, UriKind.Relative), Ct);

    public static Task<HttpResponseMessage> Delete(this HttpClient client, string url) =>
        client.DeleteAsync(new Uri(url, UriKind.Relative), Ct);

    public static Task<HttpResponseMessage> Post(this HttpClient client, string url, object? body = null) =>
        client.PostAsJsonAsync(new Uri(url, UriKind.Relative), body ?? new { }, Ct);

    public static Task<HttpResponseMessage> Put(this HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(new Uri(url, UriKind.Relative), body, Ct);

    public static Task<HttpResponseMessage> Patch(this HttpClient client, string url, object body) =>
        client.PatchAsJsonAsync(new Uri(url, UriKind.Relative), body, Ct);

    /// <summary>Deep copy of a JSON object with overrides applied.</summary>
    public static JsonObject With(this JsonObject source, params (string Key, JsonNode? Value)[] overrides)
    {
        var copy = source.DeepClone().AsObject();
        foreach (var (key, value) in overrides)
        {
            copy[key] = value?.DeepClone();
        }

        return copy;
    }
}
