using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Simoona.Mcp;

/// <summary>
/// Calls the Simoona REST API with the personal access token. Simoona checks the token owner's
/// permissions on every call, so this client adds no authorization of its own. Failures become
/// McpExceptions whose message the model sees, so it can explain or correct the call.
/// </summary>
public sealed class SimoonaApiClient
{
    private const int MaxErrorTextLength = 300;

    private static readonly JsonSerializerOptions BodyOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public SimoonaApiClient(HttpClient http)
    {
        _http = http;
    }

    public Task<JsonNode?> GetAsync(string path, IEnumerable<KeyValuePair<string, string?>>? query, CancellationToken cancellationToken)
    {
        return SendAsync(HttpMethod.Get, path, query, body: null, cancellationToken);
    }

    public async Task<JsonNode?> SendAsync(
        HttpMethod method,
        string path,
        IEnumerable<KeyValuePair<string, string?>>? query,
        object? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, BuildRelativeUri(path, query));
        request.Headers.Accept.ParseAdd("application/json");
        if (body != null)
        {
            request.Content = JsonContent.Create(body, options: BodyOptions);
        }

        using var response = await _http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new McpException(DescribeFailure(response.StatusCode, text));
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    public static string BuildRelativeUri(string path, IEnumerable<KeyValuePair<string, string?>>? query)
    {
        var builder = new StringBuilder(path.TrimStart('/'));
        var separator = '?';
        foreach (var (key, value) in query ?? [])
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            builder.Append(separator).Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
            separator = '&';
        }

        return builder.ToString();
    }

    public static string DescribeFailure(HttpStatusCode status, string body)
    {
        var code = (int)status;
        var detail = ReadErrorDetail(body);

        return status switch
        {
            HttpStatusCode.Unauthorized =>
                "Simoona rejected the token (HTTP 401). It may have expired or been revoked, or its owner may no longer " +
                "have MCP access (Administration, Organization tab). Create a new token in Settings, AI assistant, and restart this server.",
            HttpStatusCode.Forbidden when detail == "Missing permission" =>
                "Not allowed (HTTP 403): the token's owner lacks the Simoona permission this needs.",
            HttpStatusCode.Forbidden =>
                $"Not allowed (HTTP 403){Suffix(detail)}",
            HttpStatusCode.NotFound =>
                $"Not found (HTTP 404){Suffix(detail)}",
            HttpStatusCode.BadRequest or HttpStatusCode.Conflict =>
                $"Simoona refused the request (HTTP {code}){Suffix(detail)}",

            // A 5xx body can be a developer exception page: never pass it on. Unknown ids end up here too.
            _ when code >= 500 =>
                $"Simoona failed with HTTP {code}. If the call named an id, check that it exists.",
            _ => $"Simoona answered HTTP {code}{Suffix(detail)}",
        };
    }

    private static string Suffix(string? detail)
    {
        return string.IsNullOrEmpty(detail) ? "." : $": {detail}";
    }

    /// <summary>Reads { errorMessage }, validation problem details, problem details or a bare string.</summary>
    private static string? ReadErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string? detail;
        try
        {
            detail = JsonNode.Parse(body) switch
            {
                JsonObject o when (Text(o, "errorMessage") ?? Text(o, "ErrorMessage")) is { } message => message,
                JsonObject o when o["errors"] is JsonObject errors => string.Join(
                    "; ",
                    errors.Select(e => $"{e.Key}: {string.Join(" ", (e.Value as JsonArray ?? []).Select(m => m?.ToString()))}")),
                JsonObject o when Text(o, "title") is { } title => title,
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                _ => null,
            };
        }
        catch (JsonException)
        {
            detail = body.TrimStart().StartsWith('<') ? null : body;
        }

        if (detail == null)
        {
            return null;
        }

        detail = detail.Trim();
        return detail.Length > MaxErrorTextLength ? detail[..MaxErrorTextLength] + "…" : detail;
    }

    private static string? Text(JsonObject node, string name)
    {
        return node[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;
    }
}
