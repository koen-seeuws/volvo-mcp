using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using Volvo.MCP.Configuration;

namespace Volvo.MCP.Services;

/// <summary>
/// Base class for the Volvo API services: sends requests through a named <see cref="HttpClient"/>
/// (which adds authentication), deserializes JSON responses and turns error responses into
/// <see cref="VolvoApiException"/>s with a readable message.
/// </summary>
internal abstract class VolvoApiClient
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    protected VolvoApiClient(IHttpClientFactory httpClientFactory, string clientName, IOptions<VolvoOptions> options)
    {
        HttpClient = httpClientFactory.CreateClient(clientName);
        Options = options.Value;
    }

    protected HttpClient HttpClient { get; }

    protected VolvoOptions Options { get; }

    /// <summary>Escapes a value for use as a single path segment.</summary>
    protected static string Segment(string value) => Uri.EscapeDataString(value);

    protected Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) =>
        SendAsync<T>(new HttpRequestMessage(HttpMethod.Get, path), cancellationToken);

    protected Task<T> PostAsync<T>(string path, object? body, CancellationToken cancellationToken) =>
        SendAsync<T>(CreateRequest(HttpMethod.Post, path, body), cancellationToken);

    protected Task SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        SendAsync<JsonElement?>(CreateRequest(method, path, body), cancellationToken);

    protected async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        using (var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false))
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new VolvoApiException(response.StatusCode, DescribeError(request, response, body));

            if (string.IsNullOrWhiteSpace(body))
                return default!;

            try
            {
                return JsonSerializer.Deserialize<T>(body, JsonOptions)!;
            }
            catch (JsonException ex)
            {
                throw new VolvoApiException(response.StatusCode,
                    $"{request.Method} {request.RequestUri?.AbsolutePath} returned a response that could not be read: {ex.Message}");
            }
        }
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, object? body)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonOptions);
        return request;
    }

    private static string DescribeError(HttpRequestMessage request, HttpResponseMessage response, string body)
    {
        var status = $"{(int)response.StatusCode} {response.ReasonPhrase}";
        var detail = ExtractErrorDetail(body);
        var hint = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => " Check the access token.",
            HttpStatusCode.Forbidden => " Check the API key and that the user granted the scopes this endpoint needs.",
            HttpStatusCode.NotFound => " Check the identifier; the vehicle or device may not be connected to this account.",
            HttpStatusCode.TooManyRequests => " The rate limit was hit; try again later.",
            _ => string.Empty,
        };

        return $"Volvo API request {request.Method} {request.RequestUri?.AbsolutePath} failed: {status}." +
               (detail is null ? string.Empty : $" {detail.TrimEnd('.')}.") + hint;
    }

    /// <summary>
    /// Pulls a message out of the error formats the Volvo APIs use, e.g.
    /// <c>{"error":{"message":"…","description":"…"}}</c> or <c>{"message":"…","code":"…"}</c>.
    /// </summary>
    private static string? ExtractErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Truncate(body);

            var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e : root;
            var parts = new[] { "code", "message", "description", "title", "detail" }
                .Select(name => error.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct()
                .ToList();

            return parts.Count > 0 ? string.Join(" - ", parts) : Truncate(body);
        }
        catch (JsonException)
        {
            return Truncate(body);
        }
    }

    private static string Truncate(string value) => value.Length <= 500 ? value : value[..500] + "…";
}
