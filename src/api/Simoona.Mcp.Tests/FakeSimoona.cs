using System.Net;
using System.Text;

namespace Simoona.Mcp.Tests;

/// <summary>Answers API calls from a canned route table and records what was sent.</summary>
internal sealed class FakeSimoona : HttpMessageHandler
{
    private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _responses = new(StringComparer.Ordinal);

    public List<(HttpMethod Method, string PathAndQuery, string? Body)> Requests { get; } = [];

    public SimoonaApiClient Client => new(new HttpClient(this) { BaseAddress = new Uri("https://simoona.test/api/") });

    /// <summary>Key is "METHOD path" without the query, e.g. "GET Kudos/GetKudosLogs".</summary>
    public FakeSimoona On(string methodAndPath, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _responses[methodAndPath] = (status, body);
        return this;
    }

    public string LastQuery(string parameter)
    {
        var query = new Uri("https://simoona.test/" + Requests[^1].PathAndQuery).Query.TrimStart('?');
        return query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair[0] == parameter)
            .Select(pair => Uri.UnescapeDataString(pair[1]))
            .SingleOrDefault() ?? "<absent>";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath["/api/".Length..];
        var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, path + request.RequestUri.Query, body));

        var (status, responseBody) = _responses.TryGetValue($"{request.Method} {path}", out var canned)
            ? canned
            : (HttpStatusCode.NotFound, string.Empty);

        return new HttpResponseMessage(status) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
    }
}
