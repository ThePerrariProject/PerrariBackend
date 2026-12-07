using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Perrari.Api.IntegrationTests.Infrastructure;

/// <summary>Detalle de un error de la API (ProblemDetails + errors por campo cuando es un 400).</summary>
public sealed record ProblemInfo(int Status, string Title, IReadOnlyDictionary<string, string[]> Errors)
{
    public bool HasErrorFor(string field)
        => Errors.Keys.Any(k => string.Equals(k, field, StringComparison.OrdinalIgnoreCase));
}

public static class HttpExtensions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string url, T body)
        => client.PostAsJsonAsync(url, body, Json);

    public static Task<HttpResponseMessage> PutJsonAsync<T>(this HttpClient client, string url, T body)
        => client.PutAsJsonAsync(url, body, Json);

    /// <summary>POST sin cuerpo (lock, unlock, deactivate...).</summary>
    public static Task<HttpResponseMessage> PostEmptyAsync(this HttpClient client, string url)
        => client.PostAsync(url, content: null);

    /// <summary>Falla la prueba mostrando metodo, ruta y cuerpo de la respuesta si el codigo no es el esperado.</summary>
    public static async Task<HttpResponseMessage> ExpectAsync(this Task<HttpResponseMessage> pending, HttpStatusCode expected)
    {
        var response = await pending;
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail(
                $"Se esperaba {(int)expected} {expected} pero llego {(int)response.StatusCode} {response.StatusCode} " +
                $"en {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery}. Cuerpo: {body}");
        }

        return response;
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<T>(Json);
        return value ?? throw new InvalidOperationException("La respuesta no trae cuerpo JSON.");
    }

    /// <summary>Lee el cuerpo como JSON generico (para propiedades sueltas).</summary>
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    public static async Task<ProblemInfo> ReadProblemAsync(this HttpResponseMessage response)
    {
        var root = await response.ReadJsonAsync();

        var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        var errors = new Dictionary<string, string[]>();

        if (root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in e.EnumerateObject())
                errors[field.Name] = field.Value.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
        }

        return new ProblemInfo((int)response.StatusCode, title, errors);
    }
}
