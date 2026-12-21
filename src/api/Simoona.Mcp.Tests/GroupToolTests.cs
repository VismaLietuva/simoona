using System.Threading.Tasks;
using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NUnit.Framework;
using Simoona.Mcp.Access;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class GroupToolTests
{
    /// <summary>GroupTypes/Types as a kudos administrator sees it; creationPolicy is the enum's number.</summary>
    private const string Types = """
        [{"id":1,"name":"Committee","sortOrder":0,"isTemporary":false,"hasGroupTag":true,"creationPolicy":0,"approvalQuestions":null,
          "kudosTypeId":5,"kudosTypeName":"Group","kudosTypeValue":"10","awardTemplate":"For {role}","groupCount":2},
         {"id":2,"name":"Club","sortOrder":1,"isTemporary":false,"hasGroupTag":false,"creationPolicy":1,"approvalQuestions":"Ignored?",
          "kudosTypeId":null,"kudosTypeName":null,"kudosTypeValue":null,"awardTemplate":null,"groupCount":0},
         {"id":3,"name":"Task force","sortOrder":2,"isTemporary":true,"hasGroupTag":false,"creationPolicy":2,"approvalQuestions":"Why?",
          "kudosTypeId":null,"kudosTypeName":null,"kudosTypeValue":null,"awardTemplate":null,"groupCount":1}]
        """;

    /// <summary>Groups/Get or one Groups/GetAll item: Ona is a current member, Sam left in 2001, Rita joins in 2999.</summary>
    private const string Group = """
        {"id":7,"name":"Runners","description":"We **run**.","pictureId":"pic.jpg","groupTypeId":1,"groupTypeName":"Committee",
         "groupType":{"id":1,"name":"Committee","sortOrder":0,"isTemporary":false,"hasGroupTag":true,"creationPolicy":1,"approvalQuestions":"Why?",
                      "kudosTypeId":5,"kudosTypeName":"Group","kudosTypeValue":"10","awardTemplate":null,"groupCount":0},
         "startDate":null,"endDate":null,"status":1,"isPending":false,"createdBy":"c1","approvalAnswers":"Because.","isExpired":false,
         "members":[
           {"membershipId":11,"id":"ona","firstName":"Ona","lastName":"Ona","fullName":"Ona Ona","pictureId":"p1","description":"Captain","startDate":"2000-01-01T00:00:00","endDate":null},
           {"membershipId":12,"id":"sam","firstName":"Sam","lastName":"Sender","fullName":"Sam Sender","pictureId":null,"description":null,"startDate":"2000-01-01T00:00:00","endDate":"2001-12-31T00:00:00"},
           {"membershipId":13,"id":"rita","firstName":"Rita","lastName":"Receiver","fullName":"Rita Receiver","pictureId":null,"description":"Coach","startDate":"2999-01-01T00:00:00","endDate":null}],
         "references":[{"id":3,"url":"https://runners.example","name":"Site","isPubliclyVisible":true}]}
        """;

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    [Test]
    public async Task ListGroupTypes_Names_The_Policy_And_Says_What_The_User_May_Do()
    {
        _fake.On("GET GroupTypes/Types", Types);
        Me("ona");

        var types = Parse(await Tools().ListGroupTypes()).AsArray();

        Assert.That(Calls(), Is.EqualTo(new[] { "GET GroupTypes/Types", "GET Account/UserInfo" }));
        Assert.That(types.Select(type => type!["creationPolicy"]!.GetValue<string>()), Is.EqualTo(new[] { "AdminOnly", "Open", "RequiresApproval" }));
        Assert.That(types.Select(type => type!["canCreate"]!.GetValue<bool>()), Is.EqualTo(new[] { false, true, true }));
        Assert.That(types.Select(type => type!["needsApproval"]!.GetValue<bool>()), Is.EqualTo(new[] { false, false, true }));
        Assert.That(types[1]!.AsObject().ContainsKey("approvalQuestions"), Is.False, "questions only matter on RequiresApproval types");
        Assert.That(types[2]!["approvalQuestions"]!.GetValue<string>(), Is.EqualTo("Why?"));
        Assert.That(types[0]!.AsObject().ContainsKey("kudos"), Is.False, "kudos settings are for kudos administrators");
        Assert.That(types[0]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "id", "name", "sortOrder", "isTemporary", "hasGroupTag", "creationPolicy", "canCreate", "needsApproval", "groupCount",
        }));
    }

    [Test]
    public async Task ListGroupTypes_Shows_Kudos_Settings_To_Kudos_Administrators_And_Everything_To_Group_Administrators()
    {
        _fake.On("GET GroupTypes/Types", Types);
        Me("ona", Permissions.Admin.Groups, Permissions.Admin.Kudos);

        var types = Parse(await Tools().ListGroupTypes()).AsArray();

        Assert.That(types.Select(type => type!["canCreate"]!.GetValue<bool>()), Is.All.True);
        Assert.That(types.Select(type => type!["needsApproval"]!.GetValue<bool>()), Is.All.False);
        var kudos = types[0]!["kudos"]!;
        Assert.That(kudos["kudosTypeName"]!.GetValue<string>(), Is.EqualTo("Group"));
        Assert.That(kudos["kudosTypeValue"]!.GetValue<string>(), Is.EqualTo("10"), "decimals stay strings");
        Assert.That(types[1]!.AsObject().ContainsKey("kudos"), Is.False);
    }

    [Test]
    public async Task ListGroups_Keeps_Only_Listing_Fields_And_Counts_Members_Active_Today()
    {
        _fake.On("GET Groups/GetAll", $"[{Group}]");
        Me("ona");

        var result = Parse(await Tools().ListGroups());

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/GetAll", "GET Account/UserInfo" }));
        var group = result["items"]![0]!.AsObject();
        Assert.That(group.Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "id", "name", "groupTypeId", "groupTypeName", "status", "isExpired", "startDate", "endDate", "currentMemberCount", "isMember", "isCreator",
        }));
        Assert.That(group["status"]!.GetValue<string>(), Is.EqualTo("Approved"));
        Assert.That(group["currentMemberCount"]!.GetValue<int>(), Is.EqualTo(1), "Sam has left and Rita has not started");
        Assert.That(group["isMember"]!.GetValue<bool>(), Is.True);
        Assert.That(group["isCreator"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task ListGroups_Filters_By_Name_Type_Status_Expiry_And_Membership()
    {
        var groups = new JsonArray(
            GroupJson(1, "Runners", typeId: 1, pending: false, expired: false, memberId: "ona"),
            GroupJson(2, "Readers", typeId: 2, pending: true, expired: false, memberId: "sam"),
            GroupJson(3, "Old runners", typeId: 1, pending: false, expired: true, memberId: "ona", endDate: "2001-01-31T00:00:00"));
        _fake.On("GET Groups/GetAll", groups.ToJsonString());
        Me("ona");

        Assert.That(await Ids(Tools().ListGroups()), Is.EqualTo(new[] { 1, 2 }), "expired groups are left out by default");
        Assert.That(await Ids(Tools().ListGroups(includeExpired: true)), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(await Ids(Tools().ListGroups(search: "RUN", includeExpired: true)), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(await Ids(Tools().ListGroups(groupTypeId: 2)), Is.EqualTo(new[] { 2 }));
        Assert.That(await Ids(Tools().ListGroups(status: "Pending")), Is.EqualTo(new[] { 2 }));
        Assert.That(await Ids(Tools().ListGroups(status: "approved")), Is.EqualTo(new[] { 1 }));
        Assert.That(await Ids(Tools().ListGroups(onlyMine: true)), Is.EqualTo(new[] { 1 }));

        var expired = Parse(await Tools().ListGroups(search: "old", includeExpired: true))["items"]![0]!;
        Assert.That(expired["endDate"]!.GetValue<string>(), Is.EqualTo("2001-01-31"));
        var paged = Parse(await Tools().ListGroups(page: 2, pageSize: 1));
        Assert.That(paged["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(paged["items"]![0]!["id"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task ListGroups_Counts_A_Group_As_Ended_Only_After_Its_Last_Day()
    {
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        // Simoona's isExpired compares the end date's midnight with the current time, so it already says true on the last day.
        var groups = new JsonArray(
            GroupJson(1, "Last day", typeId: 1, pending: false, expired: true, memberId: "ona", endDate: $"{today}T00:00:00"),
            GroupJson(2, "Ended", typeId: 1, pending: false, expired: true, memberId: "ona", endDate: $"{yesterday}T00:00:00"));
        _fake.On("GET Groups/GetAll", groups.ToJsonString());
        Me("ona");

        var result = Parse(await Tools().ListGroups());

        Assert.That(result["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 1 }));
        Assert.That(result["items"]![0]!["isExpired"]!.GetValue<bool>(), Is.False);
        Assert.That(result["items"]![0]!["isMember"]!.GetValue<bool>(), Is.True, "members still count as active on the last day");
        var all = Parse(await Tools().ListGroups(includeExpired: true))["items"]!.AsArray();
        Assert.That(all.Select(item => item!["isExpired"]!.GetValue<bool>()), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public async Task ListGroups_Answers_A_Page_Past_The_End_With_No_Items()
    {
        _fake.On("GET Groups/GetAll", $"[{Group}]");
        Me("ona");

        var result = Parse(await Tools().ListGroups(page: int.MaxValue));

        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(int.MaxValue));
        Assert.That(result["items"]!.AsArray(), Is.Empty);
    }

    [TestCase("waiting", null, 1)]
    [TestCase("all", 0, 1)]
    [TestCase("all", null, 0)]
    public async Task ListGroups_Refuses_Bad_Arguments_Before_Calling_Simoona(string status, int? groupTypeId, int page)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListGroups(status: status, groupTypeId: groupTypeId, page: page));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListGroups(search: new string('x', GroupTools.MaxSearchLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task GetGroup_Shows_Outsiders_Current_Members_Without_Answers_History_Or_Kudos()
    {
        _fake.On("GET Groups/Get", Group);
        Me("stranger");

        var group = Parse(await Tools().GetGroup(7));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "GET Account/UserInfo" }));
        Assert.That(group.AsObject().Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "id", "name", "description", "type", "status", "isExpired", "startDate", "endDate", "createdByUserId",
            "currentMembers", "upcomingMembers", "references", "canEdit", "canApprove", "canWithdraw",
        }));
        Assert.That(group["type"]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "id", "name", "isTemporary", "hasGroupTag", "creationPolicy" }));
        Assert.That(group["type"]!["creationPolicy"]!.GetValue<string>(), Is.EqualTo("Open"));
        var members = group["currentMembers"]!.AsArray();
        Assert.That(members.Select(member => member!["userId"]!.GetValue<string>()), Is.EqualTo(new[] { "ona" }), "the same rule as list_groups' currentMemberCount");
        Assert.That(group["upcomingMembers"]!.AsArray().Select(member => member!["userId"]!.GetValue<string>()), Is.EqualTo(new[] { "rita" }));
        Assert.That(members[0]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "membershipId", "userId", "fullName", "role", "startDate", "endDate" }));
        Assert.That(members[0]!["role"]!.GetValue<string>(), Is.EqualTo("Captain"));
        Assert.That(members[0]!["startDate"]!.GetValue<string>(), Is.EqualTo("2000-01-01"));
        Assert.That(group["references"]![0]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "url", "name", "isPubliclyVisible" }));
        Assert.That(group["canEdit"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task GetGroup_Shows_Members_The_Answers_And_Past_Members()
    {
        _fake.On("GET Groups/Get", Group);
        Me("ona");

        var group = Parse(await Tools().GetGroup(7));

        Assert.That(group["approvalAnswers"]!.GetValue<string>(), Is.EqualTo("Because."));
        Assert.That(group["previousMembers"]!.AsArray().Select(member => member!["userId"]!.GetValue<string>()), Is.EqualTo(new[] { "sam" }));
        Assert.That(group["previousMembers"]![0]!["endDate"]!.GetValue<string>(), Is.EqualTo("2001-12-31"));
        Assert.That(group["canEdit"]!.GetValue<bool>(), Is.True);
        Assert.That(group["canApprove"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task GetGroup_Shows_Administrators_Of_Groups_And_Kudos_What_They_Manage()
    {
        _fake.On("GET Groups/Get", Group.Replace("\"isPending\":false", "\"isPending\":true", StringComparison.Ordinal));
        Me("admin", Permissions.Admin.Groups, Permissions.Admin.Kudos);

        var group = Parse(await Tools().GetGroup(7));

        Assert.That(group["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
        Assert.That(group["canApprove"]!.GetValue<bool>(), Is.True);
        Assert.That(group["canWithdraw"]!.GetValue<bool>(), Is.False, "only the creator withdraws");
        Assert.That(group["approvalAnswers"], Is.Not.Null);
        Assert.That(group["type"]!["kudos"]!["kudosTypeValue"]!.GetValue<string>(), Is.EqualTo("10"));
    }

    [Test]
    public async Task GetGroup_Lets_The_Creator_Withdraw_A_Pending_Group()
    {
        _fake.On("GET Groups/Get", Group.Replace("\"isPending\":false", "\"isPending\":true", StringComparison.Ordinal));
        Me("c1");

        var group = Parse(await Tools().GetGroup(7));

        Assert.That(group["canWithdraw"]!.GetValue<bool>(), Is.True);
        Assert.That(group["approvalAnswers"]!.GetValue<string>(), Is.EqualTo("Because."));
    }

    [Test]
    public async Task GetGroup_Needs_A_Positive_Id_And_Passes_On_Not_Found()
    {
        _fake.On("GET Groups/Get", """{"errorCode":1700,"errorMessage":"Group does not exist"}""", HttpStatusCode.BadRequest);

        await Assert.ThrowsAsync<McpException>(() => Tools().GetGroup(0));
        Assert.That(_fake.Requests, Is.Empty);
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetGroup(8));
        Assert.That(error!.Message, Does.Contain("Group does not exist"));
    }

    [Test]
    public async Task CreateGroup_Sends_The_Group_With_Members_And_Links_And_Finds_It_By_Name()
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", """
                [{"id":4,"name":"Other","isPending":false,"members":[]},
                 {"id":9,"name":"sprinters","isPending":true,"members":[{"id":"ona"},{"id":"rita"}]}]
                """);

        var result = Parse(await Tools().CreateGroup(
            " Sprinters ",
            3,
            description: " Fast ",
            startDate: "2027-01-01",
            endDate: "2027-03-31",
            approvalAnswers: " We run. ",
            members: [new NewGroupMember { UserId = " rita ", Role = " Coach ", StartDate = "2027-01-01" }, new NewGroupMember { UserId = "ghost" }],
            references: [new GroupLink { Url = " https://sprint.example ", Name = " Site ", IsPubliclyVisible = true }, new GroupLink { Url = "https://plan.example" }]));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Account/UserInfo", "GET GroupTypes/Types", "POST Groups/Post", "GET Groups/GetAll" }));
        var body = Body(2);
        Assert.That(body.Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "name", "description", "groupTypeId", "startDate", "endDate", "approvalAnswers", "members", "references",
        }));
        Assert.That(body["name"]!.GetValue<string>(), Is.EqualTo("Sprinters"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Fast"));
        Assert.That(body["groupTypeId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["startDate"]!.GetValue<string>(), Is.EqualTo("2027-01-01"));
        Assert.That(body["endDate"]!.GetValue<string>(), Is.EqualTo("2027-03-31"));
        Assert.That(body["approvalAnswers"]!.GetValue<string>(), Is.EqualTo("We run."));
        var member = body["members"]![0]!.AsObject();
        Assert.That(member.Select(property => property.Key), Is.EquivalentTo(new[] { "membershipId", "id", "description", "startDate", "endDate" }));
        Assert.That(member["membershipId"], Is.Null);
        Assert.That(member["id"]!.GetValue<string>(), Is.EqualTo("rita"));
        Assert.That(member["description"]!.GetValue<string>(), Is.EqualTo("Coach"));
        Assert.That(member["startDate"]!.GetValue<string>(), Is.EqualTo("2027-01-01"));
        Assert.That(member["endDate"], Is.Null);
        Assert.That(body["references"]!.ToJsonString(), Is.EqualTo(
            """[{"url":"https://sprint.example","name":"Site","isPubliclyVisible":true},{"url":"https://plan.example","name":null,"isPubliclyVisible":false}]"""));

        Assert.That(result["groupId"]!.GetValue<int>(), Is.EqualTo(9));
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
        Assert.That(result["awaitingApproval"]!.GetValue<bool>(), Is.True);
        Assert.That(result["creatorAddedAsMember"]!.GetValue<bool>(), Is.True);
        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(Strings(result["unknownUserIds"]), Is.EqualTo(new[] { "ghost" }));
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("approval"));
    }

    [Test]
    public async Task CreateGroup_Lets_A_Groups_Administrator_Skip_The_Approval_Answers()
    {
        Me("admin", Permissions.Admin.Groups);
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", """[{"id":9,"name":"Board","isPending":false,"members":[]}]""");

        var result = Parse(await Tools().CreateGroup("Board", 1));

        var body = Body(2);
        Assert.That(body["approvalAnswers"], Is.Null);
        Assert.That(body["members"]!.AsArray(), Is.Empty);
        Assert.That(body["references"]!.AsArray(), Is.Empty);
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Approved"));
        Assert.That(result["creatorAddedAsMember"]!.GetValue<bool>(), Is.False);
        Assert.That(result.AsObject().ContainsKey("note"), Is.False);
    }

    [Test]
    public async Task CreateGroup_Lets_A_Groups_Administrator_Skip_The_Questions_Of_A_Type_That_Needs_Approval()
    {
        Me("admin", Permissions.Admin.Groups);
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", """[{"id":9,"name":"Squad","isPending":false,"members":[]}]""");

        var result = Parse(await Tools().CreateGroup("Squad", 3));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Account/UserInfo", "GET GroupTypes/Types", "POST Groups/Post", "GET Groups/GetAll" }));
        Assert.That(Body(2)["approvalAnswers"], Is.Null);
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Approved"));
        Assert.That(result["awaitingApproval"]!.GetValue<bool>(), Is.False);
        Assert.That(result.AsObject().ContainsKey("note"), Is.False);
    }

    [TestCase("2999-01-01", null)]
    [TestCase("2000-01-01", "2000-12-31")]
    public async Task CreateGroup_Refuses_A_Pending_Group_Its_Creator_Could_Not_See(string startDate, string? endDate)
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup(
            "Later",
            3,
            approvalAnswers: "We will.",
            members: [new NewGroupMember { UserId = "ona", StartDate = startDate, EndDate = endDate }]));

        Assert.That(error!.Message, Does.Contain("does not include today").And.Contain("Nothing was created"));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateGroup_Lets_The_Creator_Add_A_Later_Stint_Besides_A_Current_One()
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", """[{"id":9,"name":"Later","isPending":true,"members":[{"id":"ona"}]}]""");

        var result = Parse(await Tools().CreateGroup(
            "Later",
            3,
            approvalAnswers: "We will.",
            members: [new NewGroupMember { UserId = "ona", Role = "Lead" }, new NewGroupMember { UserId = "ona", StartDate = "2999-01-01" }]));

        Assert.That(result["groupId"]!.GetValue<int>(), Is.EqualTo(9));
        Assert.That(Body(2)["members"]!.AsArray().Count, Is.EqualTo(2));
    }

    [Test]
    public async Task CreateGroup_Allows_Separate_Stints_In_The_Same_Role()
    {
        Me("admin", Permissions.Admin.Groups);
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", """[{"id":9,"name":"Board","isPending":false,"members":[{"id":"u"},{"id":"u"}]}]""");

        await Tools().CreateGroup("Board", 1, members:
        [
            new NewGroupMember { UserId = "u", Role = "Coach", StartDate = "2027-01-01", EndDate = "2027-01-31" },
            new NewGroupMember { UserId = "u", Role = "coach", StartDate = "2027-03-01" },
        ]);

        Assert.That(Body(2)["members"]!.AsArray().Count, Is.EqualTo(2));
    }

    [Test]
    public async Task CreateGroup_Refuses_The_Same_Role_Twice_For_Overlapping_Periods()
    {
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("Board", 1, members:
        [
            new NewGroupMember { UserId = "u", Role = "Coach", StartDate = "2027-01-01", EndDate = "2027-01-31" },
            new NewGroupMember { UserId = "u", Role = " coach ", StartDate = "2027-01-31" },
        ]));

        Assert.That(error!.Message, Does.Contain("overlapping periods"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateGroup_Says_It_Was_Created_When_The_New_Group_Cannot_Be_Read()
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateGroup("Club night", 2));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["groupId"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("Do not create it again").And.Contain("HTTP 500"));
    }

    [Test]
    public async Task CreateGroup_Explains_A_Group_That_Is_Not_Listed()
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types)
            .On("POST Groups/Post", string.Empty)
            .On("GET Groups/GetAll", "[]");

        var result = Parse(await Tools().CreateGroup("Later", 3, approvalAnswers: "We will."));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["groupId"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("waiting for approval").And.Contain("Do not create it again"));
    }

    [TestCase(99, null, null, "no group type")]
    [TestCase(1, null, null, "Only a groups administrator")]
    [TestCase(2, "2027-01-01", null, "no start or end date")]
    [TestCase(2, null, "Answers", "need no approval")]
    [TestCase(3, null, null, "Why?")]
    [TestCase(3, null, " Why? ", "unchanged")]
    public async Task CreateGroup_Refuses_What_The_Type_Does_Not_Allow_Without_Creating_Anything(int typeId, string? startDate, string? answers, string expected)
    {
        Me("ona");
        _fake.On("GET GroupTypes/Types", Types);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("Sprinters", typeId, startDate: startDate, approvalAnswers: answers));

        Assert.That(error!.Message, Does.Contain(expected));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateGroup_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        var tooManyMembers = Enumerable.Range(0, GroupTools.MaxMembers + 1).Select(i => new NewGroupMember { UserId = $"u{i}" }).ToArray();
        var tooManyLinks = Enumerable.Range(0, GroupTools.MaxReferences + 1).Select(i => new GroupLink { Url = $"https://x.example/{i}" }).ToArray();
        var longUrl = "https://x.example/" + new string('a', 100);

        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup(" ", 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup(new string('x', GroupTools.MaxNameLength + 1), 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, description: new string('x', GroupTools.MaxDescriptionLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, startDate: "01/02/2027"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, startDate: "2027-02-01", endDate: "2027-01-31"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, approvalAnswers: new string('x', GroupTools.MaxApprovalTextLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: [new NewGroupMember { UserId = " " }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: [null!]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: [new NewGroupMember { UserId = "u", Role = new string('x', GroupTools.MaxRoleLength + 1) }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: [new NewGroupMember { UserId = "u", StartDate = "2027-02-01", EndDate = "2027-01-01" }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: [new NewGroupMember { UserId = "u", Role = "Coach" }, new NewGroupMember { UserId = "u", Role = "coach" }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, members: tooManyMembers));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, references: [new GroupLink { Url = "javascript:alert(1)" }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, references: [new GroupLink { Url = longUrl }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, references: [new GroupLink { Url = "https://x.example", Name = new string('x', GroupTools.MaxReferenceNameLength + 1) }]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroup("G", 1, references: tooManyLinks));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task AddGroupMember_Sends_The_Whole_Group_Back_With_One_New_Membership()
    {
        _fake.On("GET Groups/Get", Group).On("PUT Groups/Put", string.Empty);
        var tools = new GroupTools(ClientSwitchingAfter("PUT Groups/Put", () => _fake.On("GET Groups/Get", Group.Replace(
            "\"members\":[",
            "\"members\":[{\"membershipId\":20,\"id\":\"eve\",\"fullName\":\"Eve Evans\",\"description\":\"Treasurer\",\"startDate\":\"2026-12-01T00:00:00\",\"endDate\":null},",
            StringComparison.Ordinal))));

        var result = Parse(await tools.AddGroupMember(7, " eve ", role: " Treasurer ", startDate: "2026-12-01"));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "PUT Groups/Put", "GET Groups/Get?id=7" }));
        var body = Body(1);
        Assert.That(body.Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "id", "name", "description", "pictureId", "groupTypeId", "startDate", "endDate", "members", "references",
        }));
        Assert.That(body.ContainsKey("approvalAnswers"), Is.False, "Simoona keeps the stored answers when none are sent");
        Assert.That(body["id"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["name"]!.GetValue<string>(), Is.EqualTo("Runners"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("We **run**."));
        Assert.That(body["pictureId"]!.GetValue<string>(), Is.EqualTo("pic.jpg"));
        Assert.That(body["groupTypeId"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(body["members"]!.ToJsonString(), Is.EqualTo(
            """[{"membershipId":11,"id":"ona","description":"Captain","startDate":"2000-01-01","endDate":null},""" +
            """{"membershipId":12,"id":"sam","description":null,"startDate":"2000-01-01","endDate":"2001-12-31"},""" +
            """{"membershipId":13,"id":"rita","description":"Coach","startDate":"2999-01-01","endDate":null},""" +
            """{"membershipId":null,"id":"eve","description":"Treasurer","startDate":"2026-12-01","endDate":null}]"""));
        Assert.That(body["references"]!.ToJsonString(), Is.EqualTo("""[{"url":"https://runners.example","name":"Site","isPubliclyVisible":true}]"""));

        Assert.That(result.AsObject().Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "groupId", "membershipId", "userId", "fullName", "role", "startDate", "endDate",
        }));
        Assert.That(result["membershipId"]!.GetValue<int>(), Is.EqualTo(20));
        Assert.That(result["fullName"]!.GetValue<string>(), Is.EqualTo("Eve Evans"));
        Assert.That(result["startDate"]!.GetValue<string>(), Is.EqualTo("2026-12-01"));
    }

    [TestCase(null, null, "captain")]
    [TestCase("1999-01-01", "2000-06-30", " CAPTAIN ")]
    public async Task AddGroupMember_Refuses_A_Role_The_Person_Already_Holds_In_That_Period(string? startDate, string? endDate, string role)
    {
        _fake.On("GET Groups/Get", Group);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "ona", role: role, startDate: startDate, endDate: endDate));

        Assert.That(error!.Message, Does.Contain("membership 11"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7" }));
    }

    [Test]
    public async Task AddGroupMember_Allows_Another_Role_Or_A_Later_Stint()
    {
        _fake.On("GET Groups/Get", Group).On("PUT Groups/Put", string.Empty);
        var tools = new GroupTools(ClientSwitchingAfter("PUT Groups/Put", () => _fake.On("GET Groups/Get", Group.Replace(
            "\"members\":[",
            "\"members\":[{\"membershipId\":21,\"id\":\"sam\",\"fullName\":\"Sam Sender\",\"description\":null,\"startDate\":\"2027-01-01T00:00:00\",\"endDate\":null},",
            StringComparison.Ordinal))));

        var result = Parse(await tools.AddGroupMember(7, "sam", startDate: "2027-01-01"));

        Assert.That(result["membershipId"]!.GetValue<int>(), Is.EqualTo(21));
        Assert.That(result["role"], Is.Null);
    }

    [Test]
    public async Task AddGroupMember_Says_When_Simoona_Did_Not_Know_The_User()
    {
        _fake.On("GET Groups/Get", Group).On("PUT Groups/Put", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "ghost"));

        Assert.That(error!.Message, Does.Contain("does not know that user id"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "PUT Groups/Put", "GET Groups/Get?id=7" }));
    }

    [Test]
    public async Task AddGroupMember_Explains_A_Membership_Simoona_Hides()
    {
        _fake.On("GET Groups/Get", Group).On(
            "PUT Groups/Put",
            """{"errorCode":1715,"errorMessage":"A membership that has already started cannot be removed - set its end date instead"}""",
            HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "eve"));

        Assert.That(error!.Message, Does.Contain("deleted user account"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "PUT Groups/Put" }));
    }

    [Test]
    public async Task AddGroupMember_Passes_On_Other_Refusals()
    {
        _fake.On("GET Groups/Get", Group).On(
            "PUT Groups/Put",
            """{"errorCode":1703,"errorMessage":"Only a groups administrator or a member of the group can edit it"}""",
            HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "eve"));

        Assert.That(error!.Message, Does.Contain("member of the group can edit it"));
    }

    [Test]
    public async Task AddGroupMember_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(0, "eve"));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, " "));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, new string('x', GroupTools.MaxUserIdLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "eve", role: new string('x', GroupTools.MaxRoleLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "eve", startDate: "2027-13-01"));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddGroupMember(7, "eve", startDate: "2027-02-01", endDate: "2027-01-01"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ApproveGroup_Approves_A_Pending_Group_With_The_Id_In_The_Query()
    {
        _fake.On("GET Groups/Get", Group.Replace("\"isPending\":false", "\"isPending\":true", StringComparison.Ordinal))
            .On("POST Groups/Approve", string.Empty);

        var result = Parse(await Tools().ApproveGroup(7));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "POST Groups/Approve?id=7" }));
        Assert.That(_fake.Requests[1].Body, Is.Null);
        Assert.That(result.ToJsonString(), Is.EqualTo("""{"groupId":7,"name":"Runners","status":"Approved","createdByUserId":"c1"}"""));
    }

    [Test]
    public async Task ApproveGroup_Explains_That_Reading_The_Group_Needs_Groups_Basic()
    {
        _fake.On("GET Groups/Get", "\"Missing permission\"", HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ApproveGroup(7));

        Assert.That(error!.Message, Does.Contain("GROUPS_BASIC").And.Contain("Nothing was changed"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7" }));
    }

    [Test]
    public async Task ApproveGroup_Refuses_A_Group_That_Is_Already_Approved()
    {
        _fake.On("GET Groups/Get", Group);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ApproveGroup(7));

        Assert.That(error!.Message, Does.Contain("already approved"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7" }));
        await Assert.ThrowsAsync<McpException>(() => Tools().ApproveGroup(-1));
        Assert.That(_fake.Requests.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task WithdrawGroupRequest_Deletes_The_Callers_Own_Pending_Group()
    {
        _fake.On("GET Groups/Get", Group.Replace("\"isPending\":false", "\"isPending\":true", StringComparison.Ordinal))
            .On("DELETE Groups/Delete", string.Empty);
        Me("c1");

        var result = Parse(await Tools().WithdrawGroupRequest(7));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "GET Account/UserInfo", "DELETE Groups/Delete?id=7" }));
        Assert.That(_fake.Requests[2].Body, Is.Null);
        Assert.That(result.ToJsonString(), Is.EqualTo("""{"groupId":7,"name":"Runners","withdrawn":true}"""));
    }

    [TestCase(true, "admin", "someone else")]
    [TestCase(false, "c1", "already approved")]
    public async Task WithdrawGroupRequest_Deletes_Nothing_But_The_Callers_Own_Pending_Request(bool pending, string caller, string expected)
    {
        _fake.On("GET Groups/Get", Group.Replace("\"isPending\":false", $"\"isPending\":{(pending ? "true" : "false")}", StringComparison.Ordinal));
        Me(caller, Permissions.Admin.Groups);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().WithdrawGroupRequest(7));

        Assert.That(error!.Message, Does.Contain(expected));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task WithdrawGroupRequest_Asks_Simoona_Directly_When_The_Pending_Group_Is_Hidden_From_Its_Creator()
    {
        _fake.On("GET Groups/Get", """{"errorCode":1700,"errorMessage":"Group does not exist"}""", HttpStatusCode.BadRequest)
            .On("DELETE Groups/Delete", string.Empty);
        Me("c1");

        var result = Parse(await Tools().WithdrawGroupRequest(7));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Groups/Get?id=7", "GET Account/UserInfo", "DELETE Groups/Delete?id=7" }));
        Assert.That(result["withdrawn"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task WithdrawGroupRequest_Reports_A_Hidden_Group_Simoona_Will_Not_Let_The_Caller_Delete()
    {
        _fake.On("GET Groups/Get", """{"errorCode":1700,"errorMessage":"Group does not exist"}""", HttpStatusCode.BadRequest)
            .On("DELETE Groups/Delete", """{"errorCode":1716,"errorMessage":"Only a groups administrator, or the creator of a group still awaiting approval, can delete it"}""", HttpStatusCode.BadRequest);
        Me("c1");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().WithdrawGroupRequest(7));

        Assert.That(error!.Message, Does.Contain("no group request 7 of yours").And.Contain("Nothing was changed"));
    }

    [Test]
    public async Task WithdrawGroupRequest_Never_Deletes_A_Group_An_Administrator_Cannot_See()
    {
        _fake.On("GET Groups/Get", """{"errorCode":1700,"errorMessage":"Group does not exist"}""", HttpStatusCode.BadRequest);
        Me("admin", Permissions.Admin.Groups);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().WithdrawGroupRequest(7));

        Assert.That(error!.Message, Does.Contain("Group does not exist"));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task WithdrawGroupRequest_Needs_A_Positive_Id()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().WithdrawGroupRequest(0));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateGroupType_Sends_The_Policy_As_A_Number_And_Returns_The_New_Type()
    {
        _fake.On("POST GroupTypes/Create", string.Empty).On("GET GroupTypes/Types", Types.Replace("Task force", "Squad", StringComparison.Ordinal));

        var result = Parse(await Tools().CreateGroupType(" squad ", creationPolicy: "requiresapproval", sortOrder: 2, isTemporary: true, approvalQuestions: " Why? "));

        Assert.That(Calls(), Is.EqualTo(new[] { "POST GroupTypes/Create", "GET GroupTypes/Types" }));
        Assert.That(Body(0).ToJsonString(), Is.EqualTo(
            """{"name":"squad","sortOrder":2,"isTemporary":true,"hasGroupTag":false,"creationPolicy":2,"approvalQuestions":"Why?","kudosTypeId":null,"awardTemplate":null}"""));
        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(result["creationPolicy"]!.GetValue<string>(), Is.EqualTo("RequiresApproval"));
        Assert.That(result["canCreate"]!.GetValue<bool>(), Is.True);
        Assert.That(result["needsApproval"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task CreateGroupType_Checks_The_Kudos_Type_For_A_Kudos_Administrator()
    {
        Me("admin", Permissions.Admin.Groups, Permissions.Admin.Kudos);
        _fake.On("GET Kudos/GetKudosTypes", """[{"id":5,"name":"Group","value":"10","type":1,"hidden":false,"description":"x","isActive":true}]""")
            .On("POST GroupTypes/Create", string.Empty)
            .On("GET GroupTypes/Types", Types);

        var result = Parse(await Tools().CreateGroupType("committee", kudosTypeId: 5, awardTemplate: "For {role} in {month}"));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Account/UserInfo", "GET Kudos/GetKudosTypes", "POST GroupTypes/Create", "GET GroupTypes/Types" }));
        var body = Body(2);
        Assert.That(body["creationPolicy"]!.GetValue<int>(), Is.Zero);
        Assert.That(body["kudosTypeId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(body["awardTemplate"]!.GetValue<string>(), Is.EqualTo("For {role} in {month}"));
        Assert.That(result["kudos"]!["kudosTypeId"]!.GetValue<int>(), Is.EqualTo(5));
    }

    [Test]
    public async Task CreateGroupType_Finds_The_Kudos_Type_By_Name()
    {
        Me("admin", Permissions.Admin.Groups, Permissions.Admin.Kudos);
        _fake.On("GET Kudos/GetKudosTypes", """[{"id":4,"name":"Other"},{"id":5,"name":"Group","value":"10"}]""")
            .On("POST GroupTypes/Create", string.Empty)
            .On("GET GroupTypes/Types", Types);

        await Tools().CreateGroupType("committee", kudosTypeName: " group ");

        Assert.That(Body(2)["kudosTypeId"]!.GetValue<int>(), Is.EqualTo(5));
    }

    [Test]
    public async Task CreateGroupType_Lists_The_Kudos_Types_When_The_Name_Is_Unknown()
    {
        Me("admin", Permissions.Admin.Groups, Permissions.Admin.Kudos);
        _fake.On("GET Kudos/GetKudosTypes", """[{"id":5,"name":"Group","value":"10"}]""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("committee", kudosTypeName: "Team"));

        Assert.That(error!.Message, Does.Contain("named 'Team'").And.Contain("5 Group"));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateGroupType_Says_It_Was_Created_When_The_New_Type_Cannot_Be_Read()
    {
        // A role can hold GROUPS_ADMINISTRATION without GROUPS_BASIC, which GroupTypes/Types needs.
        _fake.On("POST GroupTypes/Create", string.Empty).On("GET GroupTypes/Types", "\"Missing permission\"", HttpStatusCode.Forbidden);

        var result = Parse(await Tools().CreateGroupType("Squad"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("Do not create it again"));
    }

    [Test]
    public async Task CreateGroupType_Lists_The_Kudos_Types_When_The_Id_Is_Unknown()
    {
        Me("admin", Permissions.Admin.Groups, Permissions.Admin.Kudos);
        _fake.On("GET Kudos/GetKudosTypes", """[{"id":5,"name":"Group","value":"10"}]""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("committee", kudosTypeId: 6));

        Assert.That(error!.Message, Does.Contain("5 Group"));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateGroupType_Refuses_A_Kudos_Type_Simoona_Would_Drop()
    {
        Me("admin", Permissions.Admin.Groups);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("committee", kudosTypeId: 5));

        Assert.That(error!.Message, Does.Contain("KUDOS_ADMINISTRATION"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Account/UserInfo" }));
    }

    [Test]
    public async Task CreateGroupType_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType(" "));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType(new string('x', GroupTools.MaxNameLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", creationPolicy: "Anyone"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", sortOrder: -1));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", sortOrder: GroupTools.MaxSortOrder + 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", creationPolicy: "Open", approvalQuestions: "Why?"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", creationPolicy: "RequiresApproval", approvalQuestions: new string('x', GroupTools.MaxApprovalTextLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", awardTemplate: "For {role}"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", kudosTypeId: 5, awardTemplate: new string('x', GroupTools.MaxAwardTemplateLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", kudosTypeId: 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", isTemporary: true, kudosTypeId: 5));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", isTemporary: true, kudosTypeName: "Group"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", kudosTypeId: 5, kudosTypeName: "Group"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateGroupType("t", kudosTypeName: new string('x', GroupTools.MaxNameLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public void Read_Tools_Are_Read_Only_And_Only_Withdrawing_Is_Destructive()
    {
        var tools = typeof(GroupTools).GetMethods()
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToDictionary(tool => tool.Name!);
        string[] reads = ["list_group_types", "list_groups", "get_group"];

        Assert.That(tools.Keys, Is.EquivalentTo(reads.Concat(new[]
        {
            "create_group", "add_group_member", "approve_group", "withdraw_group_request", "create_group_type",
        })));
        Assert.That(tools.Values.Where(tool => tool.ReadOnly).Select(tool => tool.Name), Is.EquivalentTo(reads));
        Assert.That(tools.Values.Where(tool => tool.Destructive).Select(tool => tool.Name), Is.EqualTo(new[] { "withdraw_group_request" }));
        Assert.That(tools.Values.Any(tool => tool.OpenWorld), Is.False);
        Assert.That(tools.Values.Where(tool => tool.Idempotent).Select(tool => tool.Name), Is.EquivalentTo(reads.Append("approve_group")));
    }

    [Test]
    public void Each_Tool_Is_Offered_On_The_Permission_Its_Endpoints_Need()
    {
        var permissions = typeof(GroupTools).GetMethods()
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() != null)
            .ToDictionary(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name!, method => method.GetCustomAttribute<RequiresPermissionAttribute>()?.AnyOf);
        string[] administration = ["approve_group", "create_group_type"];

        Assert.That(permissions.Keys, Has.Count.EqualTo(8));
        foreach (var (tool, anyOf) in permissions)
        {
            var expected = administration.Contains(tool) ? Permissions.Admin.Groups : Permissions.Basic.Groups;
            Assert.That(anyOf, Is.EqualTo(new[] { expected }), tool);
        }
    }

    [Test]
    public void The_Member_And_Link_Arguments_Are_Described_To_The_Model()
    {
        var tool = ToolCatalog.Create(ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly).Where(entry => entry.Name == "create_group")).Single();

        var schema = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!;

        var member = schema["properties"]!["members"]!["items"]!["properties"]!.AsObject();
        Assert.That(member.Select(property => property.Key), Is.EquivalentTo(new[] { "userId", "role", "startDate", "endDate" }));
        Assert.That(member["userId"]!["description"]!.GetValue<string>(), Does.Contain("find_users"));
        var link = schema["properties"]!["references"]!["items"]!["properties"]!.AsObject();
        Assert.That(link.Select(property => property.Key), Is.EquivalentTo(new[] { "url", "name", "isPubliclyVisible" }));
    }

    private static JsonObject GroupJson(int id, string name, int typeId, bool pending, bool expired, string memberId, string? endDate = null)
    {
        return new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["groupTypeId"] = typeId,
            ["groupTypeName"] = $"Type {typeId}",
            ["status"] = pending ? 0 : 1,
            ["isPending"] = pending,
            ["isExpired"] = expired,
            ["endDate"] = endDate,
            ["members"] = new JsonArray(new JsonObject { ["membershipId"] = id * 10, ["id"] = memberId, ["startDate"] = null, ["endDate"] = endDate }),
        };
    }

    private static async Task<int[]> Ids(Task<string> listing)
    {
        return Parse(await listing)["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()).ToArray();
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private static string[] Strings(JsonNode? array)
    {
        return array!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
    }

    private string[] Calls()
    {
        return _fake.Requests.Select(request => $"{request.Method} {request.PathAndQuery}").ToArray();
    }

    private JsonObject Body(int request)
    {
        return JsonNode.Parse(_fake.Requests[request].Body!)!.AsObject();
    }

    private void Me(string userId, params string[] permissions)
    {
        _fake.On("GET Account/UserInfo", new JsonObject
        {
            ["userId"] = userId,
            ["userName"] = userId,
            ["permissions"] = new JsonArray(permissions.Select(permission => (JsonNode?)permission).ToArray()),
        }.ToJsonString());
    }

    private GroupTools Tools()
    {
        return new GroupTools(_fake.Client);
    }

    /// <summary>A client on the same FakeSimoona that calls <paramref name="change"/> once the given request has been answered.</summary>
    private SimoonaApiClient ClientSwitchingAfter(string methodAndPath, Action change)
    {
        var handler = new AfterRequest(_fake, request =>
        {
            if ($"{request.Method} {request.RequestUri!.AbsolutePath["/api/".Length..]}" == methodAndPath)
            {
                change();
            }
        });

        return new SimoonaApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://simoona.test/api/") });
    }

    private sealed class AfterRequest(HttpMessageHandler inner, Action<HttpRequestMessage> after) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            after(request);
            return response;
        }
    }
}
