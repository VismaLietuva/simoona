using System.ComponentModel;
using ModelContextProtocol.Server;
using Simoona.Mcp.Access;
using static Simoona.Mcp.JsonProjection;

namespace Simoona.Mcp.Tools;

/// <summary>Tools about the signed-in user, offered to everyone whatever SIMOONA_AREAS says.</summary>
[McpServerToolType]
[ToolArea(ToolAreaAttribute.Account)]
public sealed class AccountTools
{
    private readonly SimoonaApiClient _api;

    public AccountTools(SimoonaApiClient api)
    {
        _api = api;
    }

    [McpServerTool(Name = "whoami", Title = "Who am I", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows who the token signs in as: user, organization, roles, Simoona permissions and whether the token may change data (tokenScope ReadOnly or ReadWrite). Tools are offered only for what this user may do.")]
    public async Task<string> WhoAmI(CancellationToken cancellationToken)
    {
        var info = await _api.GetAsync("Account/UserInfo", null, cancellationToken);
        var result = Pick(info, "userId", "userName", "fullName", "organizationName", "roles", "permissions", "impersonated");
        result["tokenScope"] = Text(info?["personalAccessTokenScope"]);
        return result.ToJsonString();
    }
}
