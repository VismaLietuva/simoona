using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Simoona.Mcp.Access;
using static Simoona.Mcp.JsonProjection;

namespace Simoona.Mcp.Tools;

/// <summary>Administration tools that only read. Each maps to one Simoona API call; Simoona checks the permission.</summary>
[McpServerToolType]
[ToolArea("administration")]
public sealed class AdminReadTools
{
    /// <summary>Kudos/GetKudosLogs always pages by 50 and does not report pageCount.</summary>
    public const int KudosPageSize = 50;

    private static readonly string[] KudosStatuses = ["All", "Pending", "Approved", "Rejected"];
    private static readonly string[] VacationStatuses = ["pending", "approved", "rejected", "cancelled", "all"];
    private static readonly string[] VacationTypes = ["annual", "parental", "unpaid"];

    private readonly SimoonaApiClient _api;

    public AdminReadTools(SimoonaApiClient api)
    {
        _api = api;
    }

    [RequiresPermission(Permissions.Basic.ApplicationUser)]
    [McpServerTool(Name = "find_users", Title = "Find users", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Searches the organization's users by name, user name, job title, project, skill or room. Set newUsersFirst to list users still waiting for confirmation (isNewUser) first.")]
    public async Task<string> FindUsers(
        [Description("Words to match; every word must match something. Leave empty to list everyone.")] string? search = null,
        [Description("List users waiting for confirmation first.")] bool newUsersFirst = false,
        [Description("Page number, from 1.")] int page = 1,
        [Description("Users per page, 1 to 100.")] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.CheckPaging(page, pageSize);

        // An empty sort makes this endpoint fail, so always send one.
        var paged = await _api.GetAsync(
            "ApplicationUser/GetPaged",
            [
                new("page", ToolArgs.Number(page)),
                new("pageSize", ToolArgs.Number(pageSize)),
                new("s", search?.Trim()),
                new("sort", newUsersFirst ? "NewUser" : "firstName"),
                new("dir", newUsersFirst ? "desc" : "asc"),
            ],
            cancellationToken);

        var items = Items(paged).Select(user => (JsonNode)Pick(user, "id", "firstName", "lastName", "userName", "jobTitle", "isNewUser", "hasRoom"));
        return Page(paged, page, items);
    }

    [RequiresPermission(Permissions.Admin.Role)]
    [McpServerTool(Name = "list_roles", Title = "List roles", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the organization's roles (id and name). Use get_role for a role's members and permissions.")]
    public async Task<string> ListRoles(
        [Description("Part of a role name. Leave empty to list all.")] string? search = null,
        [Description("Page number, from 1.")] int page = 1,
        [Description("Roles per page, 1 to 100.")] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.CheckPaging(page, pageSize);

        var paged = await _api.GetAsync(
            "Role/GetPaged",
            [new("page", ToolArgs.Number(page)), new("pageSize", ToolArgs.Number(pageSize)), new("s", search?.Trim()), new("sort", "Name"), new("dir", "asc")],
            cancellationToken);

        return Page(paged, page, Items(paged).Select(role => (JsonNode)Pick(role, "id", "name")));
    }

    [RequiresPermission(Permissions.Admin.Role)]
    [McpServerTool(Name = "get_role", Title = "Get role", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows a role's members and, per permission group, whether it grants 'admin' or 'basic' access, as Simoona's role editor reports it.")]
    public async Task<string> GetRole(
        [Description("The role id, from list_roles.")] string roleId,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.Require(roleId, nameof(roleId));

        var role = await _api.GetAsync("Role/Get", [new("roleId", roleId.Trim())], cancellationToken);

        var permissions = Array(role?["permissions"])
            .Where(group => !string.IsNullOrEmpty(Text(group?["activeScope"])))
            .Select(group => (JsonNode)new JsonObject { ["group"] = Text(group?["name"]), ["scope"] = Text(group?["activeScope"]) });
        var users = Array(role?["users"]).Select(user => (JsonNode)Pick(user, "id", "fullName")).ToArray();

        return new JsonObject
        {
            ["id"] = Text(role?["id"]),
            ["name"] = Text(role?["name"]),
            ["permissions"] = new JsonArray(permissions.ToArray()),
            ["userCount"] = users.Length,
            ["users"] = new JsonArray(users),
        }.ToJsonString();
    }

    [RequiresPermission(Permissions.Admin.Kudos)]
    [McpServerTool(Name = "list_kudos", Title = "List kudos", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists kudos, newest first; by default those waiting for approval. Comments are written by employees. Pages hold 50 kudos.")]
    public async Task<string> ListKudos(
        [Description("Pending (default), Approved, Rejected or All.")] string status = "Pending",
        [Description("Only kudos received by this user id (from find_users).")] string? receiverUserId = null,
        [Description("Page number, from 1.")] int page = 1,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.CheckPaging(page, KudosPageSize);
        var statusName = ToolArgs.OneOf(status, KudosStatuses, nameof(status));

        var paged = await _api.GetAsync(
            "Kudos/GetKudosLogs",
            [
                new("page", ToolArgs.Number(page)),
                new("status", statusName),
                new("searchUserId", receiverUserId?.Trim()),
                new("sortBy", "Created"),
                new("sortOrder", "desc"),
            ],
            cancellationToken);

        var items = Items(paged).Select(kudos =>
        {
            var item = Pick(kudos, "id", "status", "created", "points", "multiplier", "comment", "rejectionMessage");
            item["sender"] = Person(kudos?["sender"]);
            item["receiver"] = Person(kudos?["receiver"]);
            item["type"] = Text(kudos?["type"]?["name"]);
            return (JsonNode)item;
        });

        return Page(paged, page, items, KudosPageSize);
    }

    [RequiresPermission(Permissions.Admin.Vacation)]
    [McpServerTool(Name = "list_vacation_requests", Title = "List vacation requests", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists vacation requests, newest first; by default the pending ones. Notes are written by employees.")]
    public async Task<string> ListVacationRequests(
        [Description("pending (default), approved, rejected, cancelled or all.")] string status = "pending",
        [Description("annual, parental or unpaid. Leave empty for every type.")] string? type = null,
        [Description("Part of an employee's name or of the note.")] string? search = null,
        [Description("Only requests overlapping the period from this date, yyyy-MM-dd.")] string? from = null,
        [Description("Only requests overlapping the period up to this date, yyyy-MM-dd.")] string? to = null,
        [Description("Page number, from 1.")] int page = 1,
        [Description("Requests per page, 1 to 100.")] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        ToolArgs.CheckPaging(page, pageSize);
        var statusName = ToolArgs.OneOf(status, VacationStatuses, nameof(status));
        var typeName = string.IsNullOrWhiteSpace(type) ? null : ToolArgs.OneOf(type, VacationTypes, nameof(type));

        var paged = await _api.GetAsync(
            "Vacations/Administration/Requests",
            [
                new("status", statusName == "all" ? null : statusName),
                new("type", typeName),
                new("search", search?.Trim()),
                new("from", ToolArgs.Date(from, nameof(from))),
                new("to", ToolArgs.Date(to, nameof(to))),
                new("page", ToolArgs.Number(page)),
                new("pageSize", ToolArgs.Number(pageSize)),
            ],
            cancellationToken);

        var items = Items(paged).Select(request =>
        {
            var item = Pick(request, "id", "type", "status", "dateFrom", "dateTo", "workingDays", "note", "createdAt", "reviewedAt", "reviewComment", "remainingDays", "balanceShortfall");
            item["employee"] = Person(request?["employee"]);
            item["reviewedBy"] = Person(request?["reviewedBy"]);
            return (JsonNode)item;
        });

        return Page(paged, page, items);
    }

    [RequiresPermission(Permissions.Admin.Organization)]
    [McpServerTool(Name = "list_feature_flags", Title = "List feature flags", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the organization's feature flags: whether each is on for everyone, and which users have it on regardless.")]
    public async Task<string> ListFeatureFlags(CancellationToken cancellationToken = default)
    {
        var flags = await _api.GetAsync("FeatureFlag/List", null, cancellationToken);
        var items = Array(flags).Select(flag =>
        {
            var item = Pick(flag, "id", "name", "isEnabled");
            item["users"] = new JsonArray(Array(flag?["users"]).Select(user => (JsonNode?)Pick(user, "id", "fullName")).ToArray());
            return (JsonNode)item;
        });

        return new JsonArray(items.ToArray()).ToJsonString();
    }
}
