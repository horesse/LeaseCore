using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Same JSON shape as the API: web defaults and enums as strings.</summary>
internal static class TestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static Task<HttpResponseMessage> PostJson<T>(this HttpClient client, string url, T body) =>
        client.PostAsJsonAsync(url, body, Options, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> PutJson<T>(this HttpClient client, string url, T body) =>
        client.PutAsJsonAsync(url, body, Options, TestContext.Current.CancellationToken);

    public static async Task<T> Read<T>(this HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
        }

        return (await response.Content.ReadFromJsonAsync<T>(Options, TestContext.Current.CancellationToken))!;
    }

    public static async Task<T> Read<T>(this Task<HttpResponseMessage> response) => await (await response).Read<T>();

    public static async Task<T> GetJson<T>(this HttpClient client, string url) =>
        await (await client.GetAsync(url, TestContext.Current.CancellationToken)).Read<T>();

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>Unique suffix so tests sharing one database never collide on UNP or document numbers.</summary>
    public static string Unique(int digits) =>
        Random.Shared.NextInt64((long)Math.Pow(10, digits - 1), (long)Math.Pow(10, digits)).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
