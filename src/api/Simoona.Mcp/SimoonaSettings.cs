using System.Net;

namespace Simoona.Mcp;

/// <summary>
/// Read from the environment the MCP client starts the server with: SIMOONA_API_URL
/// (e.g. https://simoona.example.com/api) and SIMOONA_TOKEN (a personal access token). Which tools are
/// offered follows from the token itself: its owner's permissions and its read-only or read-write scope.
/// SIMOONA_AREAS (optional, e.g. "posts,events") limits the tools to some areas.
/// </summary>
public sealed record SimoonaSettings(Uri ApiBaseUrl, string Token, IReadOnlyCollection<string>? Areas = null)
{
    public const string ApiUrlVariable = "SIMOONA_API_URL";
    public const string TokenVariable = "SIMOONA_TOKEN";
    public const string AreasVariable = "SIMOONA_AREAS";

    private const string TokenPrefix = "smn_pat_";

    public static SimoonaSettings FromEnvironment(Func<string, string?> getVariable)
    {
        var url = getVariable(ApiUrlVariable)?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            throw new InvalidOperationException($"{ApiUrlVariable} is not set. Set it to the API address, for example https://simoona.example.com/api.");
        }

        if (!Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out var baseUrl) ||
            (baseUrl.Scheme != Uri.UriSchemeHttps && baseUrl.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException($"{ApiUrlVariable} must be an absolute http(s) address, got '{url}'.");
        }

        // The token goes in every request header: plain http only to this machine.
        if (baseUrl.Scheme == Uri.UriSchemeHttp && !IsLoopback(baseUrl))
        {
            throw new InvalidOperationException($"{ApiUrlVariable} must use https unless it points at this machine.");
        }

        var token = getVariable(TokenVariable)?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException($"{TokenVariable} is not set. Create a personal access token in Simoona and put it there.");
        }

        if (!token.StartsWith(TokenPrefix, StringComparison.Ordinal) || token.Any(char.IsWhiteSpace))
        {
            throw new InvalidOperationException($"{TokenVariable} must be a Simoona personal access token (it starts with {TokenPrefix}); session tokens copied from the browser are not accepted.");
        }

        var areas = getVariable(AreasVariable)?
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(area => area.ToLowerInvariant())
            .Distinct()
            .ToList();

        return new SimoonaSettings(baseUrl, token, areas is { Count: > 0 } ? areas : null);
    }

    private static bool IsLoopback(Uri url)
    {
        return url.IsLoopback || (IPAddress.TryParse(url.Host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
    }
}
