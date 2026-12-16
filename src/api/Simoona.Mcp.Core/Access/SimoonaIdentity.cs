using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Simoona.Mcp.Access;

/// <summary>Who the token signs in as, read once at startup from Account/UserInfo.</summary>
public sealed class SimoonaIdentity
{
    private readonly HashSet<string> _permissions;

    public SimoonaIdentity(string userId, string userName, string fullName, string organizationName, IEnumerable<string> permissions, bool canWrite)
    {
        UserId = userId;
        UserName = userName;
        FullName = fullName;
        OrganizationName = organizationName;
        _permissions = new HashSet<string>(permissions, StringComparer.OrdinalIgnoreCase);
        CanWrite = canWrite;
    }

    public string UserId { get; }

    public string UserName { get; }

    public string FullName { get; }

    public string OrganizationName { get; }

    public IReadOnlyCollection<string> Permissions => _permissions;

    /// <summary>True for a read-write token. Read-only tokens can only make GET requests.</summary>
    public bool CanWrite { get; }

    public bool Has(string permission)
    {
        return _permissions.Contains(permission);
    }

    public static async Task<SimoonaIdentity> LoadAsync(SimoonaApiClient api, CancellationToken cancellationToken)
    {
        var info = await api.GetAsync("Account/UserInfo", null, cancellationToken);
        return FromUserInfo(info);
    }

    public static SimoonaIdentity FromUserInfo(JsonNode? info)
    {
        var userId = JsonProjection.Text(info?["userId"]);
        if (string.IsNullOrEmpty(userId))
        {
            throw new McpException("Simoona did not say who the token belongs to.");
        }

        var permissions = JsonProjection.Array(info?["permissions"])
            .Select(JsonProjection.Text)
            .Where(permission => !string.IsNullOrEmpty(permission))
            .Select(permission => permission!);

        return new SimoonaIdentity(
            userId,
            JsonProjection.Text(info?["userName"]) ?? string.Empty,
            JsonProjection.Text(info?["fullName"]) ?? string.Empty,
            JsonProjection.Text(info?["organizationName"]) ?? string.Empty,
            permissions,
            string.Equals(JsonProjection.Text(info?["personalAccessTokenScope"]), "ReadWrite", StringComparison.OrdinalIgnoreCase));
    }
}
