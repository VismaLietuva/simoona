using System.Reflection;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using NUnit.Framework;
using Simoona.Mcp.Access;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class ToolCatalogTests
{
    /// <summary>Tools every signed-in user is offered; anything else must say which permission it needs.</summary>
    private static readonly string[] OpenToEveryone = ["whoami"];

    private static readonly IReadOnlyList<ToolEntry> AllTools = ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly);

    [Test]
    public void Finds_Tools_With_Unique_Names()
    {
        Assert.That(AllTools, Is.Not.Empty);
        Assert.That(AllTools.Select(t => t.Name), Is.Unique);
        Assert.That(AllTools.All(t => System.Text.RegularExpressions.Regex.IsMatch(t.Name, "^[a-z][a-z0-9_]*$")), Is.True, "tool names are snake_case");
    }

    [Test]
    public void Every_Tool_Names_A_Permission_Unless_It_Is_Meant_For_Everyone()
    {
        var unbound = AllTools.Where(t => t.RequiredAnyOf.Count == 0).Select(t => t.Name).ToList();

        Assert.That(unbound, Is.EquivalentTo(OpenToEveryone));
    }

    [Test]
    public void Every_Permission_A_Tool_Names_Exists_In_Simoona()
    {
        var known = typeof(Shrooms.Contracts.Constants.BasicPermissions)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Concat(typeof(Shrooms.Contracts.Constants.AdministrationPermissions).GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

        var unknown = AllTools.SelectMany(t => t.RequiredAnyOf).Where(p => !known.Contains(p)).Distinct().ToList();

        Assert.That(unknown, Is.Empty);
    }

    [Test]
    public void The_Copied_Permission_Constants_Match_Simoona()
    {
        static Dictionary<string, string> Read(Type type) => type
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

        Assert.That(Read(typeof(Permissions.Basic)), Is.EquivalentTo(Read(typeof(Shrooms.Contracts.Constants.BasicPermissions))));
        Assert.That(Read(typeof(Permissions.Admin)), Is.EquivalentTo(Read(typeof(Shrooms.Contracts.Constants.AdministrationPermissions))));
    }

    [Test]
    public void A_Read_Only_Token_Gets_No_Write_Tools()
    {
        var identity = Identity(canWrite: false, AllPermissions());

        var offered = ToolCatalog.AvailableTo(AllTools, identity).ToList();

        Assert.That(offered, Is.Not.Empty);
        Assert.That(offered.Where(t => t.Writes), Is.Empty);
    }

    [Test]
    public void A_Read_Write_Token_Gets_Everything_Its_Owner_May_Use()
    {
        var offered = ToolCatalog.AvailableTo(AllTools, Identity(canWrite: true, AllPermissions())).ToList();

        Assert.That(offered.Count, Is.EqualTo(AllTools.Count));
    }

    [Test]
    public void A_User_Without_Permissions_Gets_Only_The_Open_Tools()
    {
        var offered = ToolCatalog.AvailableTo(AllTools, Identity(canWrite: true)).Select(t => t.Name);

        Assert.That(offered, Is.EquivalentTo(OpenToEveryone));
    }

    [Test]
    public void A_Tool_Is_Offered_When_The_User_Holds_Any_One_Of_Its_Permissions()
    {
        var tool = AllTools.First(t => t.RequiredAnyOf.Count > 0 && !t.Writes);

        var offered = ToolCatalog.AvailableTo([tool], Identity(canWrite: false, tool.RequiredAnyOf[^1].ToLowerInvariant()));

        Assert.That(offered, Is.EqualTo(new[] { tool }));
    }

    [Test]
    public void Creates_An_Mcp_Tool_For_Every_Entry()
    {
        var tools = ToolCatalog.Create(AllTools).ToList();

        Assert.That(tools.Select(t => t.ProtocolTool.Name), Is.EquivalentTo(AllTools.Select(t => t.Name)));
    }

    [Test]
    public void Every_Tool_Class_Names_Its_Area()
    {
        Assert.That(ToolCatalog.Areas(AllTools), Does.Contain(ToolAreaAttribute.Account).And.Contain("administration"));
        Assert.That(AllTools.All(t => System.Text.RegularExpressions.Regex.IsMatch(t.Area, "^[a-z][a-z-]*$")), Is.True, "areas are lowercase words");
    }

    [Test]
    public void An_Area_Filter_Keeps_Only_Those_Areas_And_The_Account_Tools()
    {
        var offered = ToolCatalog.AvailableTo(AllTools, Identity(canWrite: true, AllPermissions()), ["administration"]).ToList();

        Assert.That(offered.Select(t => t.Area).Distinct(), Is.EquivalentTo(new[] { "administration", ToolAreaAttribute.Account }));
        Assert.That(offered.Select(t => t.Name), Does.Contain("whoami"));
    }

    [Test]
    public void Identity_Reads_Permissions_And_Token_Scope_From_UserInfo()
    {
        var identity = SimoonaIdentity.FromUserInfo(JsonNode.Parse("""
            {"userId":"u1","userName":"ona@example.com","fullName":"Ona","organizationName":"visma",
             "permissions":["WALL_BASIC","KUDOS_BASIC"],"personalAccessTokenScope":"ReadWrite"}
            """));

        Assert.That(identity.UserId, Is.EqualTo("u1"));
        Assert.That(identity.Has("wall_basic"), Is.True);
        Assert.That(identity.Has("EVENT_BASIC"), Is.False);
        Assert.That(identity.CanWrite, Is.True);
    }

    [TestCase(null)]
    [TestCase("ReadOnly")]
    [TestCase("Admin")]
    public void Identity_Treats_Anything_But_ReadWrite_As_Read_Only(string? scope)
    {
        var node = new JsonObject { ["userId"] = "u1", ["permissions"] = new JsonArray(), ["personalAccessTokenScope"] = scope };

        Assert.That(SimoonaIdentity.FromUserInfo(node).CanWrite, Is.False);
    }

    [Test]
    public void Identity_Needs_A_User_Id()
    {
        Assert.Throws<McpException>(() => SimoonaIdentity.FromUserInfo(JsonNode.Parse("{}")));
    }

    private static string[] AllPermissions()
    {
        return AllTools.SelectMany(t => t.RequiredAnyOf).Distinct().ToArray();
    }

    private static SimoonaIdentity Identity(bool canWrite, params string[] permissions)
    {
        return new SimoonaIdentity("u1", "ona", "Ona", "visma", permissions, canWrite);
    }
}
