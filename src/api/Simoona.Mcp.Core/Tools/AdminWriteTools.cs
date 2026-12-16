using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Simoona.Mcp.Access;
using static Simoona.Mcp.JsonProjection;

namespace Simoona.Mcp.Tools;

/// <summary>
/// Administration tools that change data. Offered only with a read-write token, to users holding the
/// permission. Each changes exactly one thing; none of them can remove data in bulk.
/// </summary>
[McpServerToolType]
[ToolArea("administration")]
public sealed class AdminWriteTools
{
    public const int MaxRejectionReasonLength = 300;

    private readonly SimoonaApiClient _api;

    public AdminWriteTools(SimoonaApiClient api)
    {
        _api = api;
    }

    [RequiresPermission(Permissions.Admin.Kudos)]
    [McpServerTool(Name = "approve_kudos", Title = "Approve kudos", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Approves one pending kudos, which gives the receiver its points. The approver cannot be its sender or receiver.")]
    public async Task<string> ApproveKudos(
        [Description("The kudos id, from list_kudos.")] int kudosId,
        CancellationToken cancellationToken = default)
    {
        await _api.SendAsync(HttpMethod.Post, "Kudos/ApproveKudos", [new("id", ToolArgs.Number(kudosId))], body: null, cancellationToken);
        return Done($"Kudos {kudosId} approved.");
    }

    [RequiresPermission(Permissions.Admin.Kudos)]
    [McpServerTool(Name = "reject_kudos", Title = "Reject kudos", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Rejects one pending kudos. The reason is shown to the employees involved. A rejection cannot be undone.")]
    public async Task<string> RejectKudos(
        [Description("The kudos id, from list_kudos.")] int kudosId,
        [Description("Why it is rejected, up to 300 characters.")] string reason,
        CancellationToken cancellationToken = default)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxRejectionReasonLength)
        {
            throw new McpException($"reason is required and must be at most {MaxRejectionReasonLength} characters.");
        }

        await _api.SendAsync(
            HttpMethod.Post,
            "Kudos/RejectKudos",
            null,
            new { id = kudosId, kudosRejectionMessage = trimmed },
            cancellationToken);
        return Done($"Kudos {kudosId} rejected.");
    }

    [RequiresPermission(Permissions.Admin.Vacation)]
    [McpServerTool(Name = "review_vacation_request", Title = "Approve or reject a vacation request", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Approves or rejects one vacation request as an administrator. The employee is notified. Simoona has no review comment for this.")]
    public async Task<string> ReviewVacationRequest(
        [Description("The request id, from list_vacation_requests.")] int requestId,
        [Description("approve or reject.")] string decision,
        CancellationToken cancellationToken = default)
    {
        var status = ToolArgs.OneOf(decision, ["approve", "reject"], nameof(decision)) == "approve" ? "approved" : "rejected";

        var updated = await _api.SendAsync(
            HttpMethod.Put,
            $"Vacations/Administration/Requests/{ToolArgs.Number(requestId)}",
            null,
            new { status },
            cancellationToken);

        var item = Pick(updated, "id", "type", "status", "dateFrom", "dateTo", "workingDays", "reviewedAt");
        item["employee"] = Person(updated?["employee"]);
        return item.ToJsonString();
    }

    [RequiresPermission(Permissions.Admin.ApplicationUser)]
    [McpServerTool(Name = "confirm_user", Title = "Confirm a new user", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Confirms a user waiting for confirmation (isNewUser in find_users): gives them the User role, sends the welcome email and welcome kudos, and adds them to the walls.")]
    public async Task<string> ConfirmUser(
        [Description("The user id, from find_users.")] string userId,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.Require(userId, nameof(userId));

        await _api.SendAsync(HttpMethod.Put, "ApplicationUser/ConfirmUser", [new("id", userId.Trim())], body: null, cancellationToken);
        return Done($"User {userId.Trim()} confirmed.");
    }

    [RequiresPermission(Permissions.Admin.Organization)]
    [McpServerTool(Name = "set_feature_flag", Title = "Turn a feature flag on or off", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Turns a feature flag on or off for the whole organization. Users who have the flag on individually keep it.")]
    public async Task<string> SetFeatureFlag(
        [Description("The flag name, from list_feature_flags.")] string name,
        [Description("true for on, false for off.")] bool enabled,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.Require(name, nameof(name));

        // The update replaces the flag's user list, so send back the users it already has.
        var flags = await _api.GetAsync("FeatureFlag/List", null, cancellationToken);
        var flag = Array(flags).FirstOrDefault(candidate => string.Equals(Text(candidate?["name"]), name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException($"There is no feature flag named '{name.Trim()}'.");

        var id = flag["id"]!.GetValue<int>();
        var userIds = Array(flag["users"]).Select(user => Text(user?["id"])).Where(userId => userId != null).ToArray();

        await _api.SendAsync(HttpMethod.Put, $"FeatureFlag/{ToolArgs.Number(id)}", null, new { isEnabled = enabled, userIds }, cancellationToken);
        return Done($"Feature flag {Text(flag["name"])} is now {(enabled ? "on" : "off")} for everyone; {userIds.Length} individually enabled users kept.");
    }

    private static string Done(string message)
    {
        return new JsonObject { ["result"] = message }.ToJsonString();
    }
}
