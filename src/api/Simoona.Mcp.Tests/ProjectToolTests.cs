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
public class ProjectToolTests
{
    private const string ProjectList = """
        [{"id":3,"name":"Zeta","isCurrentUserAMember":false,"attributes":["go"],"members":["Ona Ona"]},
         {"id":1,"name":"alpha","isCurrentUserAMember":true,"attributes":["react","c#"],"members":["Rita Receiver","Sam Sender"]},
         {"id":2,"name":"Beta","isCurrentUserAMember":false,"attributes":null,"members":null}]
        """;

    private const string Details = """
        {"name":"Alpha","desc":"Our app","logoId":"logo.png","wallId":44,
         "owner":{"id":"o1","firstName":"Olga","lastName":"Owner","fullName":"Olga Owner","email":null,"pictureId":"p1","jobPosition":"Lead"},
         "members":[{"id":"u1","firstName":"Ona","lastName":"Ona","fullName":"Ona Ona","email":null,"pictureId":"p2","jobPosition":"Dev"}],
         "attributes":["react","c#"]}
        """;

    /// <summary>Wall/Members for the project's wall: the owner moderates it and Ona is a project member, so a save drops nobody.</summary>
    private const string WallMembers = """
        [{"id":"o1","fullName":"Olga Owner","jobTitle":"Lead","isModerator":true,"profilePicture":null,"isCurrentUser":false},
         {"id":"u1","fullName":"Ona Ona","jobTitle":"Dev","isModerator":false,"profilePicture":null,"isCurrentUser":false}]
        """;

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    [Test]
    public async Task ListProjects_Sorts_By_Name_And_Keeps_Only_Listing_Fields()
    {
        _fake.On("GET Project/List", ProjectList);

        var result = Parse(await Tools().ListProjects());

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/List" }));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(1));
        var items = result["items"]!.AsArray();
        Assert.That(items.Select(item => item!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "alpha", "Beta", "Zeta" }));
        var alpha = items[0]!.AsObject();
        Assert.That(alpha.Select(property => property.Key), Is.EquivalentTo(new[] { "id", "name", "isMember", "attributes", "memberCount", "memberNames" }));
        Assert.That(alpha["isMember"]!.GetValue<bool>(), Is.True);
        Assert.That(alpha["memberCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(alpha["memberNames"]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "Rita Receiver", "Sam Sender" }));
        Assert.That(items[1]!["attributes"]!.AsArray(), Is.Empty, "null collections become empty lists");
        Assert.That(items[1]!["memberCount"]!.GetValue<int>(), Is.Zero);
    }

    [Test]
    public async Task ListProjects_Needs_Every_Word_To_Match_The_Name_An_Attribute_Or_A_Member()
    {
        _fake.On("GET Project/List", ProjectList);

        var result = Parse(await Tools().ListProjects(search: " REACT sam "));

        Assert.That(result["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 1 }));
        Assert.That(Parse(await Tools().ListProjects(search: "react zeta"))["itemCount"]!.GetValue<int>(), Is.Zero);
    }

    [Test]
    public async Task ListProjects_Filters_To_My_Projects_And_Pages_Locally()
    {
        _fake.On("GET Project/List", ProjectList);

        var mine = Parse(await Tools().ListProjects(onlyMine: true));
        var second = Parse(await Tools().ListProjects(page: 2, pageSize: 2));

        Assert.That(mine["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 1 }));
        Assert.That(second["page"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(second["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(second["itemCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(second["items"]!.AsArray().Select(item => item!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "Zeta" }));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task ListProjects_Answers_A_Page_Past_The_End_With_No_Items()
    {
        _fake.On("GET Project/List", ProjectList);

        var result = Parse(await Tools().ListProjects(page: int.MaxValue, pageSize: 25));

        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(int.MaxValue));
        Assert.That(result["items"]!.AsArray(), Is.Empty, "the offset must not overflow back to the first page");
    }

    [Test]
    public async Task ListProjects_Shows_At_Most_Ten_Member_Names()
    {
        var names = new JsonArray(Enumerable.Range(1, 12).Select(i => (JsonNode?)$"Person {i}").ToArray());
        _fake.On("GET Project/List", new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Big", ["members"] = names }).ToJsonString());

        var item = Parse(await Tools().ListProjects())["items"]![0]!;

        Assert.That(item["memberCount"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(item["memberNames"]!.AsArray().Count, Is.EqualTo(ProjectTools.MemberNamesShown));
    }

    [TestCase(0, 10, null)]
    [TestCase(1, 101, null)]
    [TestCase(1, 10, "long")]
    public async Task ListProjects_Refuses_Bad_Arguments_Before_Calling_Simoona(int page, int pageSize, string? search)
    {
        var text = search == null ? null : new string('x', ProjectTools.MaxSearchLength + 1);

        await Assert.ThrowsAsync<McpException>(() => Tools().ListProjects(search: text, page: page, pageSize: pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task GetProject_Asks_For_The_Details_And_Drops_Pictures_And_Emails()
    {
        _fake.On("GET Project/Details", Details);
        Me("o1");

        var result = Parse(await Tools().GetProject(5));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/Details?projectId=5", "GET Account/UserInfo" }));
        Assert.That(result.AsObject().Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "id", "name", "description", "owner", "attributes", "memberCount", "members", "wallId", "isOwner", "canEdit",
        }));
        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(result["description"]!.GetValue<string>(), Is.EqualTo("Our app"));
        Assert.That(result["owner"]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "id", "fullName", "jobPosition" }));
        Assert.That(result["members"]![0]!["jobPosition"]!.GetValue<string>(), Is.EqualTo("Dev"));
        Assert.That(result["members"]![0]!.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(result["wallId"]!.GetValue<int>(), Is.EqualTo(44));
        Assert.That(result["isOwner"]!.GetValue<bool>(), Is.True);
        Assert.That(result["canEdit"]!.GetValue<bool>(), Is.True);
        Assert.That(result.AsObject().ContainsKey("editNote"), Is.False, "the owner's save always reaches the wall");
    }

    [Test]
    public async Task GetProject_Lets_A_Project_Administrator_Edit_Someone_Elses_Project()
    {
        _fake.On("GET Project/Details", Details);

        Me("u9");
        var stranger = Parse(await Tools().GetProject(5));
        Me("u9", Permissions.Admin.Project);
        var admin = Parse(await Tools().GetProject(5));
        Me("u9", Permissions.Admin.Project, Permissions.Admin.Wall);
        var wallAdmin = Parse(await Tools().GetProject(5));

        Assert.That(stranger["isOwner"]!.GetValue<bool>(), Is.False);
        Assert.That(stranger["canEdit"]!.GetValue<bool>(), Is.False);
        Assert.That(stranger.AsObject().ContainsKey("editNote"), Is.False);
        Assert.That(admin["canEdit"]!.GetValue<bool>(), Is.True);
        Assert.That(admin["editNote"]!.GetValue<string>(), Does.Contain("WALL_ADMINISTRATION"));
        Assert.That(wallAdmin["canEdit"]!.GetValue<bool>(), Is.True);
        Assert.That(wallAdmin.AsObject().ContainsKey("editNote"), Is.False);
    }

    [Test]
    public async Task GetProject_Says_When_The_Project_Does_Not_Exist()
    {
        _fake.On("GET Project/Details", """{"errorCode":602,"errorMessage":null}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetProject(5));

        Assert.That(error!.Message, Does.Contain("no project with id 5"));
    }

    [Test]
    public async Task GetProject_Needs_A_Positive_Id()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetProject(0));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateProject_Sends_Clean_Attributes_And_Members_And_Finds_The_New_Id()
    {
        _fake.On("POST Project/Create", string.Empty)
            .On("GET Project/List", """[{"id":1,"name":"Alpha"},{"id":9,"name":"Alpha"},{"id":4,"name":"Other"}]""")
            .On("GET Project/Details", """{"name":"Alpha","owner":{"id":"o1"},"members":[{"id":"u1"}],"attributes":["react","c#"]}""");

        var result = Parse(await Tools().CreateProject(
            "  Alpha ",
            " o1 ",
            memberUserIds: ["u1", " u1 ", "ghost"],
            attributes: [" React ", "", "   ", "react", "C#"],
            description: "  Our app  "));

        Assert.That(Calls(), Is.EqualTo(new[] { "POST Project/Create", "GET Project/List", "GET Project/Details?projectId=9" }));
        var body = Body(0);
        Assert.That(body.Select(property => property.Key), Is.EquivalentTo(new[] { "title", "description", "owningUserId", "membersIds", "attributes" }));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Alpha"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Our app"));
        Assert.That(body["owningUserId"]!.GetValue<string>(), Is.EqualTo("o1"));
        Assert.That(Strings(body["membersIds"]), Is.EqualTo(new[] { "u1", "ghost" }));
        Assert.That(Strings(body["attributes"]), Is.EqualTo(new[] { "react", "c#" }));

        Assert.That(result["projectId"]!.GetValue<int>(), Is.EqualTo(9), "the newest project with the name");
        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(Strings(result["unknownMemberUserIds"]), Is.EqualTo(new[] { "ghost" }));
        Assert.That(result["warning"]!.GetValue<string>(), Does.Contain("2 projects"));
        Assert.That(result["wallNote"], Is.Not.Null);
    }

    [Test]
    public async Task CreateProject_Sends_Empty_Lists_And_No_Logo_By_Default()
    {
        _fake.On("POST Project/Create", string.Empty)
            .On("GET Project/List", """[{"id":7,"name":"Solo"}]""")
            .On("GET Project/Details", """{"name":"Solo","owner":{"id":"o1"},"members":[]}""");

        var result = Parse(await Tools().CreateProject("Solo", "o1"));

        var body = Body(0);
        Assert.That(body["membersIds"]!.AsArray(), Is.Empty);
        Assert.That(body["attributes"]!.AsArray(), Is.Empty);
        Assert.That(body["description"], Is.Null);
        Assert.That(body.ContainsKey("logo"), Is.False);
        Assert.That(result["projectId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(result.AsObject().ContainsKey("warning"), Is.False);
        Assert.That(result.AsObject().ContainsKey("wallNote"), Is.False, "no members, so nobody is missing from the wall");
    }

    [Test]
    public async Task CreateProject_Does_Not_Note_The_Wall_When_The_Only_Member_Is_The_Owner()
    {
        _fake.On("POST Project/Create", string.Empty)
            .On("GET Project/List", """[{"id":7,"name":"Solo"}]""")
            .On("GET Project/Details", """{"name":"Solo","owner":{"id":"o1"},"members":[{"id":"O1"}]}""");

        var result = Parse(await Tools().CreateProject("Solo", "o1", memberUserIds: ["O1"]));

        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["unknownMemberUserIds"]!.AsArray(), Is.Empty, "Simoona found the id ignoring case");
        Assert.That(result.AsObject().ContainsKey("wallNote"), Is.False, "the owner moderates the wall");
    }

    [Test]
    public async Task CreateProject_Says_It_Was_Created_When_The_New_Project_Cannot_Be_Read()
    {
        // A role can hold PROJECT_ADMINISTRATION without PROJECT_BASIC, which Project/List needs.
        _fake.On("POST Project/Create", string.Empty).On("GET Project/List", "\"Missing permission\"", HttpStatusCode.Forbidden);

        var result = Parse(await Tools().CreateProject("Solo", "o1"));

        Assert.That(Calls(), Is.EqualTo(new[] { "POST Project/Create", "GET Project/List" }));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["projectId"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("Do not create it again").And.Contain("HTTP 403"));
    }

    [Test]
    public async Task CreateProject_Keeps_The_Id_When_The_Members_Cannot_Be_Read()
    {
        _fake.On("POST Project/Create", string.Empty)
            .On("GET Project/List", """[{"id":7,"name":"Solo"}]""")
            .On("GET Project/Details", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateProject("Solo", "o1", memberUserIds: ["u1"]));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["projectId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("Do not create it again"));
        Assert.That(result.AsObject().ContainsKey("memberCount"), Is.False);
    }

    [Test]
    public async Task CreateProject_Reports_No_Id_When_The_List_Does_Not_Show_The_Project()
    {
        _fake.On("POST Project/Create", string.Empty).On("GET Project/List", "[]");

        var result = Parse(await Tools().CreateProject("Solo", "o1"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["projectId"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
        Assert.That(Calls(), Is.EqualTo(new[] { "POST Project/Create", "GET Project/List" }));
    }

    [Test]
    public async Task CreateProject_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        var tooManyAttributes = Enumerable.Range(0, ProjectTools.MaxAttributes + 1).Select(i => $"a{i}").ToArray();
        var tooManyMembers = Enumerable.Range(0, ProjectTools.MaxMembersOnCreate + 1).Select(i => $"u{i}").ToArray();

        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("  ", "o1"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject(new string('x', ProjectTools.MaxTitleLength + 1), "o1"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", " "));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", "o1", memberUserIds: ["u1", " "]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", "o1", memberUserIds: tooManyMembers));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", "o1", attributes: tooManyAttributes));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", "o1", attributes: [new string('x', ProjectTools.MaxAttributeLength + 1)]));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateProject("Alpha", "o1", description: new string('x', ProjectTools.MaxDescriptionLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task AddProjectMembers_Sends_Every_Stored_Field_Back_With_The_New_Members()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty);
        var tools = new ProjectTools(ClientSwitchingAfter("PUT Project/Edit", () => _fake.On("GET Project/Details", """
            {"name":"Alpha","owner":{"id":"o1"},
             "members":[{"id":"u1","fullName":"Ona Ona"},{"id":"u2","fullName":"Rita Receiver","pictureId":"p"}],"attributes":["react","c#"]}
            """)));

        var result = Parse(await tools.AddProjectMembers(5, ["u1", "u2", " u3 ", "u2"]));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/Details?projectId=5", "GET Wall/Members?wallId=44", "PUT Project/Edit", "GET Project/Details?projectId=5" }));
        var body = Body(2);
        Assert.That(body.Select(property => property.Key), Is.EquivalentTo(new[] { "id", "title", "description", "owningUserId", "membersIds", "attributes", "logo" }));
        Assert.That(body["id"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Alpha"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Our app"));
        Assert.That(body["owningUserId"]!.GetValue<string>(), Is.EqualTo("o1"));
        Assert.That(body["logo"]!.GetValue<string>(), Is.EqualTo("logo.png"));
        Assert.That(Strings(body["attributes"]), Is.EqualTo(new[] { "react", "c#" }));
        Assert.That(Strings(body["membersIds"]), Is.EqualTo(new[] { "u1", "u2", "u3" }));

        Assert.That(result["projectId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(result["added"]!.AsArray().Count, Is.EqualTo(1));
        Assert.That(result["added"]![0]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "id", "fullName" }));
        Assert.That(result["added"]![0]!["fullName"]!.GetValue<string>(), Is.EqualTo("Rita Receiver"));
        Assert.That(Strings(result["alreadyMembers"]), Is.EqualTo(new[] { "u1" }));
        Assert.That(Strings(result["notFound"]), Is.EqualTo(new[] { "u3" }), "Simoona drops unknown ids without saying so");
        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result.AsObject().ContainsKey("warning"), Is.False);
        Assert.That(result["wall"]!["droppedFollowers"]!.AsArray(), Is.Empty);
        Assert.That(result["wall"]!["note"]!.GetValue<string>(), Does.Contain("name, description and logo"));
    }

    [Test]
    public async Task AddProjectMembers_Matches_User_Ids_Ignoring_Case_As_Simoona_Does()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty);
        var tools = new ProjectTools(ClientSwitchingAfter("PUT Project/Edit", () => _fake.On("GET Project/Details", """
            {"name":"Alpha","owner":{"id":"o1"},"members":[{"id":"u1","fullName":"Ona Ona"},{"id":"u2","fullName":"Rita Receiver"}]}
            """)));

        var result = Parse(await tools.AddProjectMembers(5, ["U1", "U2", "u2"]));

        Assert.That(Strings(Body(2)["membersIds"]), Is.EqualTo(new[] { "u1", "U2" }));
        Assert.That(Strings(result["alreadyMembers"]), Is.EqualTo(new[] { "U1" }));
        Assert.That(result["added"]![0]!["id"]!.GetValue<string>(), Is.EqualTo("u2"), "Simoona stores the casing it found");
        Assert.That(result["notFound"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task AddProjectMembers_Changes_Nothing_When_The_Save_Would_Drop_Wall_Followers_Or_Moderators()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", """
            [{"id":"o1","fullName":"Olga Owner","isModerator":true},
             {"id":"u1","fullName":"Ona Ona","isModerator":false},
             {"id":"f1","fullName":"Fay Follower","isModerator":false},
             {"id":"U2","fullName":"Rita Receiver","isModerator":false},
             {"id":"m1","fullName":"Max Moderator","isModerator":true}]
            """);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u2"]));

        Assert.That(error!.Message, Does.Contain("stop following it: Fay Follower").And.Contain("Max Moderator").And.Contain("confirmWallChanges"));
        Assert.That(error.Message, Does.Not.Contain("Rita Receiver"), "a follower who is being added stays");
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/Details?projectId=5", "GET Wall/Members?wallId=44" }));
    }

    [Test]
    public async Task AddProjectMembers_Reports_The_Followers_It_Dropped_Once_Confirmed()
    {
        _fake.On("GET Project/Details", Details)
            .On("GET Wall/Members", """[{"id":"o1","fullName":"Olga Owner","isModerator":true},{"id":"f1","fullName":"Fay Follower","isModerator":false}]""")
            .On("PUT Project/Edit", string.Empty);
        var tools = new ProjectTools(ClientSwitchingAfter("PUT Project/Edit", () => _fake.On("GET Project/Details", """
            {"name":"Alpha","owner":{"id":"o1"},"members":[{"id":"u1","fullName":"Ona Ona"},{"id":"u2","fullName":"Rita Receiver"}]}
            """)));

        var result = Parse(await tools.AddProjectMembers(5, ["u2"], confirmWallChanges: true));

        var dropped = result["wall"]!["droppedFollowers"]!.AsArray();
        Assert.That(dropped.Select(person => person!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "f1" }));
        Assert.That(dropped[0]!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "id", "fullName" }));
    }

    [Test]
    public async Task AddProjectMembers_Says_When_The_Wall_Followers_Could_Not_Be_Checked()
    {
        _fake.On("GET Project/Details", Details)
            .On("GET Wall/Members", "\"Missing permission\"", HttpStatusCode.Forbidden)
            .On("PUT Project/Edit", string.Empty);

        var result = Parse(await Tools().AddProjectMembers(5, ["u2"]));

        Assert.That(Calls(), Has.Member("PUT Project/Edit"));
        Assert.That(result["wall"]!.AsObject().ContainsKey("droppedFollowers"), Is.False);
        Assert.That(result["wall"]!["note"]!.GetValue<string>(), Does.Contain("could not be read beforehand"));
    }

    [Test]
    public async Task AddProjectMembers_Changes_Nothing_When_Everyone_Is_Already_A_Member()
    {
        _fake.On("GET Project/Details", Details);

        var result = Parse(await Tools().AddProjectMembers(5, ["u1"]));

        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/Details?projectId=5" }));
        Assert.That(result["added"]!.AsArray(), Is.Empty);
        Assert.That(Strings(result["alreadyMembers"]), Is.EqualTo(new[] { "u1" }));
    }

    [Test]
    public async Task AddProjectMembers_Explains_A_Refusal_That_Changed_Nothing()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty, HttpStatusCode.Forbidden);
        Me("u9");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u2"]));

        Assert.That(error!.Message, Does.Contain("owner or a PROJECT_ADMINISTRATION holder").And.Contain("Nothing was changed"));
        Assert.That(Calls(), Is.EqualTo(new[]
        {
            "GET Project/Details?projectId=5", "GET Wall/Members?wallId=44", "PUT Project/Edit", "GET Project/Details?projectId=5", "GET Account/UserInfo",
        }));
    }

    [Test]
    public async Task AddProjectMembers_Reports_Members_Simoona_Saved_Before_Refusing_The_Wall_Update()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty, HttpStatusCode.Forbidden);
        Me("u9", Permissions.Admin.Project);
        var tools = new ProjectTools(ClientSwitchingAfter("PUT Project/Edit", () => _fake.On("GET Project/Details", """
            {"name":"Alpha","owner":{"id":"o1"},"members":[{"id":"u1","fullName":"Ona Ona"},{"id":"u2","fullName":"Rita Receiver"}]}
            """)));

        var result = Parse(await tools.AddProjectMembers(5, ["u2"]));

        Assert.That(Calls(), Is.EqualTo(new[]
        {
            "GET Project/Details?projectId=5", "GET Wall/Members?wallId=44", "PUT Project/Edit", "GET Project/Details?projectId=5", "GET Account/UserInfo",
        }), "the read after the failure is reused");
        Assert.That(result["added"]![0]!["id"]!.GetValue<string>(), Is.EqualTo("u2"));
        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["warning"]!.GetValue<string>(), Does.Contain("WALL_ADMINISTRATION"));
        Assert.That(result["wall"]!["note"]!.GetValue<string>(), Does.Contain("not its name"));
    }

    [Test]
    public async Task AddProjectMembers_Blames_The_Wall_For_A_Project_Administrators_Refusal_Even_When_No_Id_Was_Known()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty, HttpStatusCode.Forbidden);
        Me("u9", Permissions.Admin.Project);

        var result = Parse(await Tools().AddProjectMembers(5, ["ghost"]));

        Assert.That(result["added"]!.AsArray(), Is.Empty);
        Assert.That(Strings(result["notFound"]), Is.EqualTo(new[] { "ghost" }));
        Assert.That(result["warning"]!.GetValue<string>(), Does.Contain("WALL_ADMINISTRATION"));
    }

    [Test]
    public async Task AddProjectMembers_Passes_On_Other_Failures()
    {
        _fake.On("GET Project/Details", Details)
            .On("GET Wall/Members", WallMembers)
            .On("PUT Project/Edit", """{"errorCode":602,"errorMessage":"User not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u2"]));

        Assert.That(error!.Message, Does.Contain("User not found"));
        Assert.That(Calls(), Is.EqualTo(new[] { "GET Project/Details?projectId=5", "GET Wall/Members?wallId=44", "PUT Project/Edit", "GET Project/Details?projectId=5" }));
    }

    [Test]
    public async Task AddProjectMembers_Passes_On_A_Failure_After_The_Members_Landed_Without_Blaming_The_Wall()
    {
        _fake.On("GET Project/Details", Details).On("GET Wall/Members", WallMembers).On("PUT Project/Edit", string.Empty, HttpStatusCode.InternalServerError);
        var tools = new ProjectTools(ClientSwitchingAfter("PUT Project/Edit", () => _fake.On("GET Project/Details", """
            {"name":"Alpha","owner":{"id":"o1"},"members":[{"id":"u1","fullName":"Ona Ona"},{"id":"u2","fullName":"Rita Receiver"}]}
            """)));

        var result = Parse(await tools.AddProjectMembers(5, ["u2"]));

        Assert.That(result["added"]![0]!["id"]!.GetValue<string>(), Is.EqualTo("u2"));
        Assert.That(result["warning"]!.GetValue<string>(), Does.Contain("HTTP 500").And.Not.Contain("WALL_ADMINISTRATION"));
        Assert.That(Calls().Count(call => call.StartsWith("GET Project/Details", StringComparison.Ordinal)), Is.EqualTo(2));
    }

    [Test]
    public async Task AddProjectMembers_Changes_Nothing_When_Simoona_Reports_No_Owner()
    {
        _fake.On("GET Project/Details", """{"name":"Alpha","owner":{"id":null},"members":[]}""");

        await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u2"]));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task AddProjectMembers_Says_When_The_Project_Does_Not_Exist()
    {
        _fake.On("GET Project/Details", """{"errorCode":602,"errorMessage":null}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u2"]));

        Assert.That(error!.Message, Does.Contain("no project with id 5"));
        Assert.That(_fake.Requests.Select(request => request.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task AddProjectMembers_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        var tooMany = Enumerable.Range(0, ProjectTools.MaxMembersToAdd + 1).Select(i => $"u{i}").ToArray();

        await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(0, ["u1"]));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, []));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, ["u1", ""]));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddProjectMembers(5, tooMany));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public void Read_Tools_Are_Read_Only_And_Write_Tools_Are_Not()
    {
        var tools = typeof(ProjectTools).GetMethods()
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToDictionary(tool => tool.Name!);

        Assert.That(tools.Keys, Is.EquivalentTo(new[] { "list_projects", "get_project", "create_project", "add_project_members" }));
        Assert.That(tools["list_projects"].ReadOnly && tools["get_project"].ReadOnly, Is.True);
        Assert.That(tools["create_project"].ReadOnly || tools["add_project_members"].ReadOnly, Is.False);
        Assert.That(tools.Values.Where(tool => tool.Destructive).Select(tool => tool.Name), Is.EqualTo(new[] { "add_project_members" }), "a save drops wall followers");
        Assert.That(tools.Values.Any(tool => tool.OpenWorld), Is.False);
        Assert.That(tools["create_project"].Idempotent, Is.False);
        Assert.That(tools["add_project_members"].Idempotent, Is.True);
    }

    [Test]
    public void Each_Tool_Is_Offered_On_The_Permission_Its_Endpoints_Need()
    {
        var permissions = typeof(ProjectTools).GetMethods()
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() != null)
            .ToDictionary(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name!, method => method.GetCustomAttribute<RequiresPermissionAttribute>()?.AnyOf);

        Assert.That(permissions["create_project"], Is.EqualTo(new[] { Permissions.Admin.Project }));
        Assert.That(permissions["list_projects"], Is.EqualTo(new[] { Permissions.Basic.Project }));
        Assert.That(permissions["get_project"], Is.EqualTo(new[] { Permissions.Basic.Project }));
        Assert.That(permissions["add_project_members"], Is.EqualTo(new[] { Permissions.Basic.Project }));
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

    private ProjectTools Tools()
    {
        return new ProjectTools(_fake.Client);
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
