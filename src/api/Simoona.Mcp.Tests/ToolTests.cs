using System.Threading.Tasks;
using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NUnit.Framework;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class ToolTests
{
    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    [Test]
    public async Task FindUsers_Always_Sends_A_Sort_And_Keeps_Only_Listing_Fields()
    {
        _fake.On("GET ApplicationUser/GetPaged", """
            {"pagedList":[{"id":"u1","firstName":"Ona","lastName":"Ona","userName":"ona","jobTitle":"Dev","isNewUser":true,"hasRoom":false,"projects":[{"name":"x"}]}],
             "pageCount":1,"itemCount":1,"pageSize":25}
            """);

        var result = Parse(await Read().FindUsers(search: " ona ", newUsersFirst: true));

        Assert.That(_fake.LastQuery("sort"), Is.EqualTo("NewUser"));
        Assert.That(_fake.LastQuery("dir"), Is.EqualTo("desc"));
        Assert.That(_fake.LastQuery("s"), Is.EqualTo("ona"));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(1));
        var user = result["items"]![0]!.AsObject();
        Assert.That(user["isNewUser"]!.GetValue<bool>(), Is.True);
        Assert.That(user.ContainsKey("projects"), Is.False);
    }

    [Test]
    public async Task FindUsers_Sorts_By_First_Name_By_Default()
    {
        _fake.On("GET ApplicationUser/GetPaged", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":25}""");

        await Read().FindUsers();

        Assert.That(_fake.LastQuery("sort"), Is.EqualTo("firstName"));
        Assert.That(_fake.LastQuery("s"), Is.EqualTo("<absent>"));
    }

    [TestCase(0, 10)]
    [TestCase(1, 0)]
    [TestCase(1, 101)]
    public async Task Paging_Outside_The_Limits_Is_Refused_Before_Calling_Simoona(int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Read().FindUsers(page: page, pageSize: pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListKudos_Asks_For_Pending_Newest_First_And_Works_Out_The_Page_Count()
    {
        _fake.On("GET Kudos/GetKudosLogs", """
            {"pagedList":[{"id":7,"status":"Pending","created":"2026-11-16T10:00:00","points":"10","multiplier":1,"comment":"Thanks!",
              "sender":{"id":"s","fullName":"Sam Sender","pictureId":"p"},"receiver":{"id":"r","fullName":"Rita Receiver"},
              "type":{"id":0,"name":"Help","value":"10","type":1}}],
             "pageCount":0,"itemCount":120,"pageSize":50}
            """);

        var result = Parse(await Read().ListKudos());

        Assert.That(_fake.LastQuery("status"), Is.EqualTo("Pending"));
        Assert.That(_fake.LastQuery("sortOrder"), Is.EqualTo("desc"));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(3));
        var kudos = result["items"]![0]!;
        Assert.That(kudos["sender"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Sam Sender"));
        Assert.That(kudos["sender"]!.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(kudos["type"]!.GetValue<string>(), Is.EqualTo("Help"));
        Assert.That(kudos["points"]!.GetValue<string>(), Is.EqualTo("10"));
    }

    [Test]
    public async Task ListKudos_Refuses_An_Unknown_Status_Instead_Of_Letting_Simoona_Fail()
    {
        await Assert.ThrowsAsync<McpException>(() => Read().ListKudos(status: "waiting"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListVacationRequests_Sends_No_Status_For_All_And_Checks_Dates()
    {
        _fake.On("GET Vacations/Administration/Requests", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":20}""");

        await Read().ListVacationRequests(status: "all", from: "2026-12-01");

        Assert.That(_fake.LastQuery("status"), Is.EqualTo("<absent>"));
        Assert.That(_fake.LastQuery("from"), Is.EqualTo("2026-12-01"));
        await Assert.ThrowsAsync<McpException>(() => Read().ListVacationRequests(from: "01/12/2026"));
    }

    [Test]
    public async Task GetRole_Lists_Only_Granted_Permission_Groups()
    {
        _fake.On("GET Role/Get", """
            {"id":"r1","name":"KudosAdmin","permissions":[{"name":"kudos","activeScope":"admin"},{"name":"wall","activeScope":""}],
             "users":[{"id":"u1","fullName":"Ona Ona"}]}
            """);

        var role = Parse(await Read().GetRole("r1"));

        Assert.That(role["permissions"]!.AsArray().Count, Is.EqualTo(1));
        Assert.That(role["permissions"]![0]!["group"]!.GetValue<string>(), Is.EqualTo("kudos"));
        Assert.That(role["userCount"]!.GetValue<int>(), Is.EqualTo(1));
    }

    [Test]
    public async Task RejectKudos_Sends_The_Trimmed_Reason()
    {
        _fake.On("POST Kudos/RejectKudos", string.Empty);

        await Write().RejectKudos(7, "  Not a real good deed  ");

        Assert.That(JsonNode.Parse(_fake.Requests[^1].Body!)!["kudosRejectionMessage"]!.GetValue<string>(), Is.EqualTo("Not a real good deed"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task RejectKudos_Needs_A_Reason(string reason)
    {
        await Assert.ThrowsAsync<McpException>(() => Write().RejectKudos(7, reason));
        await Assert.ThrowsAsync<McpException>(() => Write().RejectKudos(7, new string('x', AdminWriteTools.MaxRejectionReasonLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ReviewVacationRequest_Sets_Only_The_Status()
    {
        _fake.On("PUT Vacations/Administration/Requests/12", """{"id":12,"status":"approved","employee":{"id":"e","fullName":"Eve"}}""");

        var result = Parse(await Write().ReviewVacationRequest(12, "Approve"));

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "status" }));
        Assert.That(body["status"]!.GetValue<string>(), Is.EqualTo("approved"));
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("approved"));
    }

    [Test]
    public async Task SetFeatureFlag_Keeps_The_Users_Who_Have_It_Individually()
    {
        _fake.On("GET FeatureFlag/List", """[{"id":4,"name":"TimeRegistration","isEnabled":false,"users":[{"id":"u1"},{"id":"u2"}]}]""")
            .On("PUT FeatureFlag/4", string.Empty);

        await Write().SetFeatureFlag("timeregistration", true);

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!;
        Assert.That(body["isEnabled"]!.GetValue<bool>(), Is.True);
        Assert.That(body["userIds"]!.AsArray().Select(id => id!.GetValue<string>()), Is.EqualTo(new[] { "u1", "u2" }));
    }

    [Test]
    public async Task SetFeatureFlag_Refuses_An_Unknown_Flag_Without_Changing_Anything()
    {
        _fake.On("GET FeatureFlag/List", "[]");

        await Assert.ThrowsAsync<McpException>(() => Write().SetFeatureFlag("Nope", true));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public void Every_Read_Tool_Is_Marked_Read_Only_And_Every_Write_Tool_Is_Not()
    {
        var read = Tools(typeof(AdminReadTools)).ToList();
        var write = Tools(typeof(AdminWriteTools)).ToList();

        Assert.That(read, Is.Not.Empty);
        Assert.That(write, Is.Not.Empty);
        Assert.That(read.All(t => t.ReadOnly && !t.OpenWorld), Is.True);
        Assert.That(write.All(t => !t.ReadOnly && !t.OpenWorld), Is.True);
        Assert.That(read.Concat(write).Select(t => t.Name).Distinct().Count(), Is.EqualTo(read.Count + write.Count));
    }

    private static IEnumerable<McpServerToolAttribute> Tools(Type type)
    {
        return type.GetMethods().Select(m => m.GetCustomAttribute<McpServerToolAttribute>()).OfType<McpServerToolAttribute>();
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private AdminReadTools Read()
    {
        return new AdminReadTools(_fake.Client);
    }

    private AdminWriteTools Write()
    {
        return new AdminWriteTools(_fake.Client);
    }
}
