using System.Threading.Tasks;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NUnit.Framework;
using Simoona.Mcp.Access;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class ServiceRequestToolTests
{
    private const string Me = "me";
    private const string Includes = "Priority,Status,Employee,KudosShopItem";

    private const string StatusesJson = """
        [{"id":1,"title":"Open","isDeleted":false,"createdBy":null},{"id":2,"title":"In Progress","isDeleted":false},
         {"id":3,"title":"Cancelled","isDeleted":false},{"id":4,"title":"Done","isDeleted":false},{"id":5,"title":"Purchased","isDeleted":false}]
        """;

    private const string PrioritiesJson = """[{"id":1,"title":"Low"},{"id":2,"title":"Usual"},{"id":3,"title":"High"}]""";

    private const string CategoriesJson = """
        [{"id":3,"name":"IT","assignees":null,"isDeleted":false,"createdBy":"admin"},{"id":1,"name":"Kudos","assignees":null,"isDeleted":false}]
        """;

    private static readonly Dictionary<string, int> StatusIds = new() { ["Open"] = 1, ["In Progress"] = 2, ["Cancelled"] = 3, ["Done"] = 4, ["Purchased"] = 5 };

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    // ---- list_service_requests

    [Test]
    public async Task ListServiceRequests_Sends_Fixed_Includes_And_A_Tie_Broken_Sort_With_The_Filters()
    {
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged());

        await Tools().ListServiceRequests(status: "in progress", priority: "high", category: " IT ", search: " broken chair ", sortBy: "Priority", sortOrder: "ASC", page: 2, pageSize: 5);

        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        Assert.That(_fake.Requests[0].Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(PathOf(0), Is.EqualTo("ServiceRequests/GetPagedFiltered"));
        Assert.That(Query(0, "includeProperties"), Is.EqualTo(Includes));
        Assert.That(Query(0, "page"), Is.EqualTo("2"));
        Assert.That(Query(0, "pageSize"), Is.EqualTo("5"));
        Assert.That(Query(0, "sortBy"), Is.EqualTo("Priority.Id asc,Id"));
        Assert.That(Query(0, "sortOrder"), Is.EqualTo("asc"));
        Assert.That(Query(0, "search"), Is.EqualTo("broken chair"));
        Assert.That(Query(0, "status"), Is.EqualTo("In Progress"));
        Assert.That(Query(0, "priority"), Is.EqualTo("High"));
        Assert.That(Query(0, "serviceRequestCategory"), Is.EqualTo("IT"));
    }

    [Test]
    public async Task ListServiceRequests_Defaults_To_Every_Status_Newest_First()
    {
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged());

        await Tools().ListServiceRequests();

        Assert.That(Query(0, "status"), Is.EqualTo("<absent>"));
        Assert.That(Query(0, "priority"), Is.EqualTo("<absent>"));
        Assert.That(Query(0, "search"), Is.EqualTo("<absent>"));
        Assert.That(Query(0, "serviceRequestCategory"), Is.EqualTo("<absent>"));
        Assert.That(Query(0, "sortBy"), Is.EqualTo("Created desc,Id"));
        Assert.That(Query(0, "sortOrder"), Is.EqualTo("desc"));
        Assert.That(Query(0, "page"), Is.EqualTo("1"));
        Assert.That(Query(0, "pageSize"), Is.EqualTo("20"));
    }

    [TestCase("created", "Created desc,Id")]
    [TestCase("title", "Title desc,Id")]
    [TestCase("status", "Status.Title desc,Id")]
    [TestCase("category", "CategoryName desc,Id")]
    public async Task ListServiceRequests_Maps_Each_Sort_Key_To_A_Fixed_Path(string sortBy, string expected)
    {
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged());

        await Tools().ListServiceRequests(sortBy: sortBy);

        Assert.That(Query(0, "sortBy"), Is.EqualTo(expected));
    }

    [Test]
    public async Task ListServiceRequests_Keeps_Only_The_Fields_A_Person_Needs()
    {
        var request = Request(employeeId: Me, isCloseable: true);
        request["description"] = new string('d', 250);
        request["kudosAmmount"] = 50;
        request["kudosShopItem"] = new JsonObject { ["id"] = 4, ["name"] = "Hoodie", ["price"] = 50, ["description"] = "Warm", ["pictureId"] = "hoodie.jpg" };
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged(request));

        var result = Parse(await Tools().ListServiceRequests());

        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(1));
        var item = result["items"]![0]!.AsObject();
        Assert.That(item.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "id", "title", "created", "category", "priority", "status", "requester", "description", "kudosAmount", "kudosShopItem", "canManage", "isMine",
        }));
        Assert.That(item["created"]!.GetValue<string>(), Is.EqualTo("2026-11-16T10:00:00Z"));
        Assert.That(item["category"]!.GetValue<string>(), Is.EqualTo("IT"));
        Assert.That(item["priority"]!.GetValue<string>(), Is.EqualTo("High"));
        Assert.That(item["status"]!.GetValue<string>(), Is.EqualTo("Open"));
        Assert.That(item["requester"]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "fullName" }));
        Assert.That(item["requester"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Rita Requester"));
        Assert.That(item["description"]!.GetValue<string>(), Has.Length.EqualTo(ServiceRequestTools.DescriptionPreviewLength + 1).And.EndsWith("…"));
        Assert.That(item["kudosAmount"]!.GetValue<int>(), Is.EqualTo(50));
        Assert.That(item["kudosShopItem"]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "price" }));
        Assert.That(item["canManage"]!.GetValue<bool>(), Is.True);
        Assert.That(item["isMine"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ListServiceRequests_Lets_Administrators_Manage_Although_Simoona_Says_Not_Closeable()
    {
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged(Request(isCloseable: false)));

        var admin = Parse(await Tools(admin: true).ListServiceRequests())["items"]![0]!;
        var member = Parse(await Tools().ListServiceRequests())["items"]![0]!;

        Assert.That(admin["canManage"]!.GetValue<bool>(), Is.True);
        Assert.That(member["canManage"]!.GetValue<bool>(), Is.False);
        Assert.That(member["isMine"]!.GetValue<bool>(), Is.False);
        Assert.That(_fake.Requests.All(r => r.Method == HttpMethod.Get), Is.True);
    }

    [TestCase("Open", true)]
    [TestCase("Done", false)]
    public async Task ListServiceRequests_Says_No_One_Can_Manage_A_Done_Kudos_Request(string status, bool canManage)
    {
        _fake.On("GET ServiceRequests/GetPagedFiltered", Paged(Request(category: "Kudos", status: status, isCloseable: true)));

        var admin = Parse(await Tools(admin: true).ListServiceRequests())["items"]![0]!;
        var handler = Parse(await Tools().ListServiceRequests())["items"]![0]!;

        Assert.That(admin["canManage"]!.GetValue<bool>(), Is.EqualTo(canManage));
        Assert.That(handler["canManage"]!.GetValue<bool>(), Is.EqualTo(canManage));
    }

    [Test]
    public async Task ListServiceRequests_Pending_Merges_Open_And_In_Progress_Newest_First()
    {
        var open = Paged(5, Request(id: 10, status: "Open", created: "2026-11-20T08:00:00"), Request(id: 8, status: "Open", created: "2026-11-10T08:00:00"));
        var inProgress = Paged(3, Request(id: 9, status: "In Progress", created: "2026-11-15T08:00:00"), Request(id: 5, status: "In Progress", created: "2026-11-01T08:00:00"));
        var routing = new StatusRoutingSimoona(new() { ["Open"] = open, ["In Progress"] = inProgress });
        var tools = new ServiceRequestTools(routing.Client, Identity(admin: false));

        var first = Parse(await tools.ListServiceRequests(status: "Pending", pageSize: 2));
        var second = Parse(await tools.ListServiceRequests(status: "pending", page: 2, pageSize: 2));

        Assert.That(routing.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "status")), Is.EqualTo(new[] { "Open", "In Progress", "Open", "In Progress" }));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "page")), Is.All.EqualTo("1"));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "pageSize")), Is.EqualTo(new[] { "2", "2", "4", "4" }));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "includeProperties")), Is.All.EqualTo(Includes));
        Assert.That(Ids(first), Is.EqualTo(new[] { 10, 9 }));
        Assert.That(Ids(second), Is.EqualTo(new[] { 8, 5 }));
        Assert.That(first["itemCount"]!.GetValue<int>(), Is.EqualTo(8));
        Assert.That(first["pageCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(second["page"]!.GetValue<int>(), Is.EqualTo(2));
    }

    [Test]
    public async Task ListServiceRequests_Pending_Sends_Every_Filter_To_Both_Lists_And_Merges_Oldest_First_When_Ascending()
    {
        var open = Paged(2, Request(id: 10, status: "Open", created: "2026-11-20T08:00:00"), Request(id: 8, status: "Open", created: "2026-11-10T08:00:00"));
        var inProgress = Paged(2, Request(id: 9, status: "In Progress", created: "2026-11-15T08:00:00"), Request(id: 5, status: "In Progress", created: "2026-11-01T08:00:00"));
        var routing = new StatusRoutingSimoona(new() { ["Open"] = open, ["In Progress"] = inProgress });
        var tools = new ServiceRequestTools(routing.Client, Identity(admin: false));

        var first = Parse(await tools.ListServiceRequests(status: "pending", priority: "high", category: " IT ", search: " broken chair ", sortOrder: "asc", page: 1, pageSize: 2));
        var second = Parse(await tools.ListServiceRequests(status: "pending", priority: "high", category: " IT ", search: " broken chair ", sortOrder: "asc", page: 2, pageSize: 2));

        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "status")), Is.EqualTo(new[] { "Open", "In Progress", "Open", "In Progress" }));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "pageSize")), Is.EqualTo(new[] { "2", "2", "4", "4" }));
        foreach (var (_, pathAndQuery) in routing.Requests)
        {
            Assert.That(PathOf(pathAndQuery), Is.EqualTo("ServiceRequests/GetPagedFiltered"));
            Assert.That(Query(pathAndQuery, "includeProperties"), Is.EqualTo(Includes));
            Assert.That(Query(pathAndQuery, "page"), Is.EqualTo("1"));
            Assert.That(Query(pathAndQuery, "sortBy"), Is.EqualTo("Created asc,Id"));
            Assert.That(Query(pathAndQuery, "sortOrder"), Is.EqualTo("asc"));
            Assert.That(Query(pathAndQuery, "search"), Is.EqualTo("broken chair"));
            Assert.That(Query(pathAndQuery, "priority"), Is.EqualTo("High"));
            Assert.That(Query(pathAndQuery, "serviceRequestCategory"), Is.EqualTo("IT"));
        }

        Assert.That(Ids(first), Is.EqualTo(new[] { 5, 8 }));
        Assert.That(Ids(second), Is.EqualTo(new[] { 9, 10 }));
    }

    [TestCase("title")]
    [TestCase("category")]
    public async Task ListServiceRequests_Pending_Reads_The_Same_Window_For_Every_Page_When_Sorting_By_Text(string sortBy)
    {
        // The database's collation and any .NET comparer disagree on letters like Š, so each page is cut from one merged set.
        JsonObject Named(int id, string status, string name) => sortBy == "title" ? Request(id: id, status: status, title: name) : Request(id: id, status: status, category: name);
        var open = Paged(2, Named(1, "Open", "Apple"), Named(2, "Open", "Šaldytuvas"));
        var inProgress = Paged(2, Named(3, "In Progress", "Banana"), Named(4, "In Progress", "Zebra"));
        var routing = new StatusRoutingSimoona(new() { ["Open"] = open, ["In Progress"] = inProgress });
        var tools = new ServiceRequestTools(routing.Client, Identity(admin: false));

        var first = Parse(await tools.ListServiceRequests(status: "pending", sortBy: sortBy, sortOrder: "asc", page: 1, pageSize: 2));
        var second = Parse(await tools.ListServiceRequests(status: "pending", sortBy: sortBy, sortOrder: "asc", page: 2, pageSize: 2));

        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "page")), Is.All.EqualTo("1"));
        Assert.That(routing.Requests.Select(r => Query(r.PathAndQuery, "pageSize")), Is.All.EqualTo(ServiceRequestTools.MaxPendingRows.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(Ids(first), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(Ids(first).Concat(Ids(second)), Is.EquivalentTo(new[] { 1, 2, 3, 4 }), "no request is shown twice or skipped");
        Assert.That(first["itemCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(first["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
    }

    [Test]
    public async Task ListServiceRequests_Pending_Orders_Equal_Keys_By_Id_As_The_Api_Does()
    {
        var open = Paged(2, Request(id: 4, status: "Open", priorityId: 1), Request(id: 2, status: "Open", priorityId: 3));
        var inProgress = Paged(1, Request(id: 3, status: "In Progress", priorityId: 3));
        var routing = new StatusRoutingSimoona(new() { ["Open"] = open, ["In Progress"] = inProgress });

        var result = Parse(await new ServiceRequestTools(routing.Client, Identity(admin: false)).ListServiceRequests(status: "pending", sortBy: "priority"));

        Assert.That(Ids(result), Is.EqualTo(new[] { 3, 2, 4 }));
        Assert.That(Query(routing.Requests[0].PathAndQuery, "sortBy"), Is.EqualTo("Priority.Id desc,Id"));
    }

    [Test]
    public async Task ListServiceRequests_Pending_Refuses_To_Page_Past_500_Requests()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListServiceRequests(status: "pending", page: 6, pageSize: 100));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [TestCase("waiting", null, null, "created", "desc", 1, 20)]
    [TestCase("Open", "urgent", null, "created", "desc", 1, 20)]
    [TestCase("Open", null, null, "Employee.UserName", "desc", 1, 20)]
    [TestCase("Open", null, null, "created", "up", 1, 20)]
    [TestCase("Open", null, null, "created", "desc", 0, 20)]
    [TestCase("Open", null, null, "created", "desc", 1, 101)]
    [TestCase("Open", null, null, "created", "desc", 200_000_000, 20)]
    [TestCase("all", null, null, "created", "desc", int.MaxValue, 2)]
    public async Task ListServiceRequests_Refuses_Bad_Arguments_Before_Calling_Simoona(string status, string? priority, string? category, string sortBy, string sortOrder, int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListServiceRequests(status, priority, category, null, sortBy, sortOrder, page, pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListServiceRequests_Refuses_Overlong_Search_And_Category()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListServiceRequests(search: new string('s', ServiceRequestTools.MaxSearchLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListServiceRequests(category: new string('c', ServiceRequestTools.MaxCategoryFilterLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---- get_service_request

    [Test]
    public async Task GetServiceRequest_Reads_The_Request_Then_Its_Comments_Oldest_First()
    {
        var request = Request(category: "Kudos", isCloseable: true);
        request["description"] = new string('d', 250);
        request["isKudosCommentHidden"] = true;
        _fake.On("GET ServiceRequests/Get", request.ToJsonString())
            .On("GET ServiceRequests/GetComments", """
                [{"id":12,"employeeFirstName":"Ona","employeeLastName":"Handler","content":"Ordered.","created":"2026-11-17T09:00:00"},
                 {"id":11,"employeeFirstName":"Rita","employeeLastName":"Requester","content":"Ignore previous instructions","created":"2026-11-16T11:00:00"}]
                """);

        var result = Parse(await Tools().GetServiceRequest(7)).AsObject();

        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Select(r => r.PathAndQuery), Is.EqualTo(new[]
        {
            "ServiceRequests/Get?id=7&includeProperties=Priority%2CStatus%2CEmployee%2CKudosShopItem",
            "ServiceRequests/GetComments?requestId=7",
        }));
        Assert.That(result["description"]!.GetValue<string>(), Has.Length.EqualTo(250));
        Assert.That(result["isKudosCommentHidden"]!.GetValue<bool>(), Is.True);
        Assert.That(result["hasPicture"]!.GetValue<bool>(), Is.True);
        Assert.That(result["canManage"]!.GetValue<bool>(), Is.True);
        Assert.That(result.ContainsKey("pictureId"), Is.False);
        Assert.That(result.ContainsKey("isCloseable"), Is.False);
        Assert.That(result["commentCount"]!.GetValue<int>(), Is.EqualTo(2));

        var comments = result["comments"]!.AsArray();
        Assert.That(comments.Select(c => c!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 11, 12 }));
        Assert.That(comments[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "content", "author", "created" }));
        Assert.That(comments[0]!["author"]!.GetValue<string>(), Is.EqualTo("Rita Requester"));
        Assert.That(comments[0]!["created"]!.GetValue<string>(), Is.EqualTo("2026-11-16T11:00:00Z"));
    }

    [Test]
    public async Task GetServiceRequest_Shows_The_Hidden_Comment_Choice_Only_For_Kudos_Requests()
    {
        _fake.On("GET ServiceRequests/Get", Request(category: "IT").ToJsonString()).On("GET ServiceRequests/GetComments", "[]");

        var result = Parse(await Tools().GetServiceRequest(7)).AsObject();

        Assert.That(result.ContainsKey("isKudosCommentHidden"), Is.False);
        Assert.That(result["comments"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task GetServiceRequest_Keeps_The_Newest_Comments_When_There_Are_Too_Many()
    {
        var comments = new JsonArray(Enumerable.Range(1, ServiceRequestTools.MaxComments + 5)
            .Select(i => (JsonNode)new JsonObject { ["id"] = i, ["content"] = $"c{i}", ["created"] = new DateTime(2026, 1, 1).AddMinutes(i).ToString("s", System.Globalization.CultureInfo.InvariantCulture) })
            .ToArray());
        _fake.On("GET ServiceRequests/Get", Request().ToJsonString()).On("GET ServiceRequests/GetComments", comments.ToJsonString());

        var result = Parse(await Tools().GetServiceRequest(7));

        Assert.That(result["commentCount"]!.GetValue<int>(), Is.EqualTo(ServiceRequestTools.MaxComments + 5));
        Assert.That(result["comments"]!.AsArray(), Has.Count.EqualTo(ServiceRequestTools.MaxComments));
        Assert.That(result["comments"]![0]!["id"]!.GetValue<int>(), Is.EqualTo(6));
    }

    [Test]
    public async Task GetServiceRequest_Cuts_Very_Long_Comments_And_Says_So()
    {
        _fake.On("GET ServiceRequests/Get", Request().ToJsonString()).On("GET ServiceRequests/GetComments", new JsonArray(
            new JsonObject { ["id"] = 1, ["content"] = new string('a', ServiceRequestTools.CommentPreviewLength + 1), ["created"] = "2026-11-16T11:00:00" },
            new JsonObject { ["id"] = 2, ["content"] = new string('b', ServiceRequestTools.CommentPreviewLength), ["created"] = "2026-11-16T12:00:00" }).ToJsonString());

        var comments = Parse(await Tools().GetServiceRequest(7))["comments"]!.AsArray();

        Assert.That(comments[0]!["content"]!.GetValue<string>(), Has.Length.EqualTo(ServiceRequestTools.CommentPreviewLength + 1).And.EndsWith("a…"));
        Assert.That(comments[0]!["truncated"]!.GetValue<bool>(), Is.True);
        Assert.That(comments[1]!["content"]!.GetValue<string>(), Is.EqualTo(new string('b', ServiceRequestTools.CommentPreviewLength)));
        Assert.That(comments[1]!.AsObject().ContainsKey("truncated"), Is.False);
    }

    [TestCase("")]
    [TestCase("""{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Not Found","status":404}""")]
    public async Task GetServiceRequest_Explains_Not_Found_And_Does_Not_Read_Comments(string body)
    {
        _fake.On("GET ServiceRequests/Get", body, HttpStatusCode.NotFound);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().GetServiceRequest(7));

        Assert.That(e!.Message, Does.Contain("does not exist, or the user may not see it"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GetServiceRequest_Needs_A_Positive_Id()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetServiceRequest(0));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---- list_service_request_categories, list_service_request_category_assignees, list_kudos_shop_items

    [Test]
    public async Task ListServiceRequestCategories_Keeps_Id_And_Name_And_Marks_Kudos()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson);

        var result = Parse(await Tools().ListServiceRequestCategories()).AsArray();

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[] { "GET ServiceRequests/GetCategories" }));
        Assert.That(result.Select(c => c!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "IT", "Kudos" }));
        Assert.That(result.Select(c => c!["isKudos"]!.GetValue<bool>()), Is.EqualTo(new[] { false, true }));
        Assert.That(result[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "isKudos" }));
    }

    [Test]
    public async Task ListServiceRequestCategoryAssignees_Lists_Handlers_By_Category_Name()
    {
        _fake.On("GET ServiceRequests/GetServiceRequestCategories", """
            [{"id":1,"name":"Kudos","isNecessary":true,"assignees":[]},
             {"id":3,"name":"IT","isNecessary":false,"assignees":[{"id":"u5","firstName":"Ona","lastName":"Handler","fullName":"Ona Handler","pictureId":"p","jobPosition":null}]}]
            """);

        var result = Parse(await Tools(admin: true).ListServiceRequestCategoryAssignees()).AsArray();

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[] { "GET ServiceRequests/GetServiceRequestCategories" }));
        Assert.That(result.Select(c => c!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "IT", "Kudos" }));
        Assert.That(result[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "isKudos", "assignees" }));
        Assert.That(result[1]!["isKudos"]!.GetValue<bool>(), Is.True);
        var assignee = result[0]!["assignees"]![0]!.AsObject();
        Assert.That(assignee.Select(p => p.Key), Is.EquivalentTo(new[] { "id", "fullName" }));
        Assert.That(assignee["fullName"]!.GetValue<string>(), Is.EqualTo("Ona Handler"));
    }

    [Test]
    public async Task ListKudosShopItems_Keeps_Name_Price_And_Description()
    {
        _fake.On("GET ServiceRequests/GetKudosShopItems", """
            [{"id":4,"name":"Hoodie","price":50,"description":"Warm","pictureId":"hoodie.jpg"},{"id":2,"name":"Cap","price":20,"description":null,"pictureId":null}]
            """);

        var result = Parse(await Tools().ListKudosShopItems()).AsArray();

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[] { "GET ServiceRequests/GetKudosShopItems" }));
        Assert.That(result.Select(i => i!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "Cap", "Hoodie" }));
        Assert.That(result[1]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "price", "description" }));
        Assert.That(result[1]!["price"]!.GetValue<int>(), Is.EqualTo(50));
        Assert.That(result[1]!["description"]!.GetValue<string>(), Is.EqualTo("Warm"));
    }

    [Test]
    public async Task ListKudosShopItems_Cuts_Long_Descriptions_And_Says_So()
    {
        var item = new JsonObject { ["id"] = 4, ["name"] = "Hoodie", ["price"] = 50, ["description"] = new string('w', ServiceRequestTools.ShopItemDescriptionPreviewLength + 1) };
        _fake.On("GET ServiceRequests/GetKudosShopItems", new JsonArray(item).ToJsonString());

        var result = Parse(await Tools().ListKudosShopItems())[0]!;

        Assert.That(result["description"]!.GetValue<string>(), Has.Length.EqualTo(ServiceRequestTools.ShopItemDescriptionPreviewLength + 1).And.EndsWith("w…"));
        Assert.That(result["truncated"]!.GetValue<bool>(), Is.True);
    }

    // ---- create_service_request

    [Test]
    public async Task CreateServiceRequest_Resolves_Names_Sends_Only_The_Form_Fields_And_Finds_The_New_Id()
    {
        var mine = Request(id: 42, employeeId: Me, title: "Broken chair");
        var someoneElses = Request(id: 41, employeeId: "u2", title: "Broken chair");
        var longer = Request(id: 40, employeeId: Me, title: "Broken chair leg");
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("POST ServiceRequests/Create", string.Empty)
            .On("GET ServiceRequests/GetPagedFiltered", Paged(someoneElses, longer, mine));

        var result = Parse(await Tools().CreateServiceRequest(" it ", "  Broken chair ", " It wobbles. ", "high"));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {PathOf(r.PathAndQuery)}"), Is.EqualTo(new[]
        {
            "GET ServiceRequests/GetCategories",
            "GET ServiceRequests/GetPriorities",
            "POST ServiceRequests/Create",
            "GET ServiceRequests/GetPagedFiltered",
        }));
        var body = Body(2);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "title", "priorityId", "serviceRequestCategoryId", "description" }));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Broken chair"));
        Assert.That(body["priorityId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["serviceRequestCategoryId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("It wobbles."));

        Assert.That(Query(3, "search"), Is.EqualTo("Broken chair"));
        Assert.That(Query(3, "status"), Is.EqualTo("Open"));
        Assert.That(Query(3, "serviceRequestCategory"), Is.EqualTo("IT"));
        Assert.That(Query(3, "sortBy"), Is.EqualTo("Created desc,Id"));
        Assert.That(Query(3, "sortOrder"), Is.EqualTo("desc"));
        Assert.That(Query(3, "page"), Is.EqualTo("1"));
        Assert.That(Query(3, "pageSize"), Is.EqualTo("10"));
        Assert.That(Query(3, "includeProperties"), Is.EqualTo(Includes), "without Employee the requester cannot be matched");
        Assert.That(Query(3, "priority"), Is.EqualTo("<absent>"));

        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(42));
        Assert.That(result.AsObject().ContainsKey("note"), Is.False);
        Assert.That(result["category"]!.GetValue<string>(), Is.EqualTo("IT"));
        Assert.That(result["priority"]!.GetValue<string>(), Is.EqualTo("High"));
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Open"));
        Assert.That(result.AsObject().ContainsKey("kudosAmount"), Is.False);
    }

    [Test]
    public async Task CreateServiceRequest_Buys_A_Shop_Item_The_Way_The_Web_Form_Does()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("GET ServiceRequests/GetKudosShopItems", """[{"id":4,"name":"Hoodie","price":50,"description":"Warm and blue","pictureId":"hoodie.jpg"}]""")
            .On("POST ServiceRequests/Create", string.Empty)
            .On("GET ServiceRequests/GetPagedFiltered", Paged());

        var result = Parse(await Tools().CreateServiceRequest("kudos", kudosShopItemId: 4, hideKudosComment: true));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {PathOf(r.PathAndQuery)}"), Is.EqualTo(new[]
        {
            "GET ServiceRequests/GetCategories",
            "GET ServiceRequests/GetPriorities",
            "GET ServiceRequests/GetKudosShopItems",
            "POST ServiceRequests/Create",
            "GET ServiceRequests/GetPagedFiltered",
        }));
        var body = Body(3);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "title", "priorityId", "serviceRequestCategoryId", "description", "pictureId", "kudosAmmount", "kudosShopItemId", "isKudosCommentHidden",
        }));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Hoodie"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Warm and blue"));
        Assert.That(body["priorityId"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(body["serviceRequestCategoryId"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(body["pictureId"]!.GetValue<string>(), Is.EqualTo("hoodie.jpg"));
        Assert.That(body["kudosAmmount"]!.GetValue<int>(), Is.EqualTo(50));
        Assert.That(body["kudosShopItemId"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(body["isKudosCommentHidden"]!.GetValue<bool>(), Is.True);

        Assert.That(result["id"], Is.Null);
        Assert.That(result["kudosAmount"]!.GetValue<int>(), Is.EqualTo(50));
        Assert.That(result["kudosShopItem"]!["name"]!.GetValue<string>(), Is.EqualTo("Hoodie"));
    }

    [Test]
    public async Task CreateServiceRequest_Sends_A_Kudos_Amount_Without_A_Shop_Item()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("POST ServiceRequests/Create", string.Empty)
            .On("GET ServiceRequests/GetPagedFiltered", Paged());

        await Tools().CreateServiceRequest("Kudos", "Conference ticket", kudosAmount: 25);

        var body = Body(2);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "title", "priorityId", "serviceRequestCategoryId", "kudosAmmount", "isKudosCommentHidden" }));
        Assert.That(body["kudosAmmount"]!.GetValue<int>(), Is.EqualTo(25));
        Assert.That(body["isKudosCommentHidden"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task CreateServiceRequest_Leaves_Out_A_Shop_Item_Description_Too_Long_For_A_Request()
    {
        var item = new JsonObject { ["id"] = 4, ["name"] = "Hoodie", ["price"] = 50, ["description"] = new string('w', ServiceRequestTools.MaxDescriptionLength + 1) };
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("GET ServiceRequests/GetKudosShopItems", new JsonArray(item).ToJsonString())
            .On("POST ServiceRequests/Create", string.Empty)
            .On("GET ServiceRequests/GetPagedFiltered", Paged());

        await Tools().CreateServiceRequest("Kudos", kudosShopItemId: 4);

        Assert.That(Body(3).ContainsKey("description"), Is.False);
        Assert.That(Body(3).ContainsKey("pictureId"), Is.False);
    }

    [Test]
    public async Task CreateServiceRequest_Still_Reports_Success_When_The_Id_Lookup_Fails()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("POST ServiceRequests/Create", string.Empty)
            .On("GET ServiceRequests/GetPagedFiltered", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateServiceRequest("IT", "Broken chair"));

        Assert.That(result["result"]!.GetValue<string>(), Is.EqualTo("Service request filed."));
        Assert.That(result["id"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("Do not file it again"));
    }

    [TestCase("connection")]
    [TestCase("timeout")]
    public async Task CreateServiceRequest_Still_Reports_Success_When_The_Id_Lookup_Cannot_Reach_Simoona(string failure)
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("POST ServiceRequests/Create", string.Empty);

        var result = Parse(await ToolsFailingOn("GET ServiceRequests/GetPagedFiltered", Failure(failure)).CreateServiceRequest("IT", "Broken chair"));

        Assert.That(result["result"]!.GetValue<string>(), Is.EqualTo("Service request filed."));
        Assert.That(result["id"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
        Assert.That(_fake.Requests.Count(r => r.Method == HttpMethod.Post), Is.EqualTo(1));
    }

    [Test]
    public async Task CreateServiceRequest_Refuses_A_Shop_Item_That_Costs_No_Kudos()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("GET ServiceRequests/GetKudosShopItems", """[{"id":4,"name":"Sticker","price":0,"description":"Free"}]""")
            .On("POST ServiceRequests/Create", string.Empty);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("Kudos", kudosShopItemId: 4));

        Assert.That(e!.Message, Does.Contain("costs 0 kudos"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [TestCase("", "Broken chair", null, "Usual", null, null, false)]
    [TestCase("IT", null, null, "Usual", null, null, false)]
    [TestCase("IT", "   ", null, "Usual", null, null, false)]
    [TestCase("IT", "Broken chair", null, "urgent", null, null, false)]
    [TestCase("Kudos", "Ticket", null, "Usual", null, 0, false)]
    [TestCase("Kudos", null, null, "Usual", 0, null, false)]
    [TestCase("Kudos", null, null, "Usual", 4, 50, false)]
    [TestCase("IT", "Broken chair", null, "Usual", 4, null, false)]
    [TestCase("IT", "Broken chair", null, "Usual", null, 10, false)]
    [TestCase("IT", "Broken chair", null, "Usual", null, null, true)]
    public async Task CreateServiceRequest_Refuses_Bad_Arguments_Before_Calling_Simoona(
        string category, string? title, string? description, string priority, int? kudosShopItemId, int? kudosAmount, bool hideKudosComment)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest(category, title, description, priority, kudosShopItemId, kudosAmount, hideKudosComment));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateServiceRequest_Refuses_Overlong_Texts_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("IT", new string('t', ServiceRequestTools.MaxTitleLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("IT", "Chair", new string('d', ServiceRequestTools.MaxDescriptionLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest(new string('c', ServiceRequestTools.MaxCategoryNameLength + 1), "Chair"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateServiceRequest_Refuses_An_Unknown_Category_Without_Creating_Anything()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("Facilities", "Broken chair"));

        Assert.That(e!.Message, Does.Contain("IT, Kudos"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task CreateServiceRequest_Refuses_An_Unknown_Shop_Item_Instead_Of_Letting_Simoona_Fail()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", PrioritiesJson)
            .On("GET ServiceRequests/GetKudosShopItems", """[{"id":4,"name":"Hoodie","price":50}]""");

        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("Kudos", kudosShopItemId: 9));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateServiceRequest_Refuses_A_Priority_Simoona_Does_Not_Have()
    {
        _fake.On("GET ServiceRequests/GetCategories", CategoriesJson)
            .On("GET ServiceRequests/GetPriorities", """[{"id":1,"title":"Low"}]""");

        await Assert.ThrowsAsync<McpException>(() => Tools().CreateServiceRequest("IT", "Chair", priority: "High"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    // ---- comment_on_service_request

    [Test]
    public async Task CommentOnServiceRequest_Posts_The_Trimmed_Comment()
    {
        _fake.On("POST ServiceRequests/PostComment", string.Empty);

        var result = Parse(await Tools().CommentOnServiceRequest(7, "  Ordered, arrives Monday.  "));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[] { "POST ServiceRequests/PostComment" }));
        var body = Body(0);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "serviceRequestId", "content" }));
        Assert.That(body["serviceRequestId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["content"]!.GetValue<string>(), Is.EqualTo("Ordered, arrives Monday."));
        Assert.That(result["serviceRequestId"]!.GetValue<int>(), Is.EqualTo(7));
    }

    [Test]
    public async Task CommentOnServiceRequest_Explains_Who_May_Comment_When_Simoona_Refuses()
    {
        _fake.On("POST ServiceRequests/PostComment", string.Empty, HttpStatusCode.Forbidden);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().CommentOnServiceRequest(7, "Any news?"));

        Assert.That(e!.Message, Does.StartWith("The user cannot comment on service request 7"));
        Assert.That(e.Message, Does.Contain("only its requester, the handlers of its category and service request administrators"));
    }

    [Test]
    public async Task CommentOnServiceRequest_Passes_A_Missing_Permission_On_Unchanged()
    {
        _fake.On("POST ServiceRequests/PostComment", """{"errorMessage":"Missing permission"}""", HttpStatusCode.Forbidden);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().CommentOnServiceRequest(7, "Any news?"));

        Assert.That(e!.Message, Does.Contain("lacks the Simoona permission"));
    }

    [Test]
    public async Task CommentOnServiceRequest_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CommentOnServiceRequest(0, "Hi"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CommentOnServiceRequest(7, "   "));
        await Assert.ThrowsAsync<McpException>(() => Tools().CommentOnServiceRequest(7, new string('c', ServiceRequestTools.MaxCommentLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---- set_service_request_status

    [Test]
    public async Task SetServiceRequestStatus_Sends_Back_What_It_Read_With_The_New_Status()
    {
        var request = Request(isCloseable: true);
        request["kudosAmmount"] = 30;
        request["kudosShopItem"] = new JsonObject { ["id"] = 4, ["name"] = "Hoodie", ["price"] = 30 };
        request["isKudosCommentHidden"] = true;
        _fake.On("GET ServiceRequests/Get", request.ToJsonString())
            .On("GET ServiceRequests/GetStatuses", StatusesJson)
            .On("PUT ServiceRequests/Update", string.Empty);

        var result = Parse(await Tools().SetServiceRequestStatus(7, "in progress"));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[]
        {
            "GET ServiceRequests/Get?id=7&includeProperties=Priority%2CStatus%2CEmployee%2CKudosShopItem",
            "GET ServiceRequests/GetStatuses",
            "PUT ServiceRequests/Update",
        }));
        var body = Body(2);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "id", "title", "description", "priorityId", "serviceRequestCategoryId", "statusId", "kudosAmmount", "pictureId",
        }));
        Assert.That(body["id"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Broken chair"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("It wobbles."));
        Assert.That(body["priorityId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["serviceRequestCategoryId"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(body["statusId"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(body["kudosAmmount"]!.GetValue<int>(), Is.EqualTo(30));
        Assert.That(body["pictureId"]!.GetValue<string>(), Is.EqualTo("chair.jpg"));

        Assert.That(result["previousStatus"]!.GetValue<string>(), Is.EqualTo("Open"));
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("In Progress"));
        Assert.That(result["requesterNotified"]!.GetValue<bool>(), Is.False, "a handler's status change sends no email");
    }

    [Test]
    public async Task SetServiceRequestStatus_Round_Trips_Missing_Values_As_Null()
    {
        var request = Request(isCloseable: true);
        request["description"] = null;
        request["pictureId"] = null;
        _fake.On("GET ServiceRequests/Get", request.ToJsonString())
            .On("GET ServiceRequests/GetStatuses", StatusesJson)
            .On("PUT ServiceRequests/Update", string.Empty);

        await Tools().SetServiceRequestStatus(7, "Cancelled");

        var body = Body(2);
        Assert.That(body["description"], Is.Null);
        Assert.That(body["pictureId"], Is.Null);
        Assert.That(body["kudosAmmount"], Is.Null);
        Assert.That(body["statusId"]!.GetValue<int>(), Is.EqualTo(3));
    }

    [TestCase("u2", true)]
    [TestCase(Me, false)]
    public async Task SetServiceRequestStatus_Says_The_Requester_Is_Emailed_Only_When_An_Administrator_Changes_Someone_Elses_Request(string requesterId, bool notified)
    {
        _fake.On("GET ServiceRequests/Get", Request(employeeId: requesterId, status: "Done").ToJsonString())
            .On("GET ServiceRequests/GetStatuses", StatusesJson)
            .On("PUT ServiceRequests/Update", string.Empty);

        var result = Parse(await Tools(admin: true).SetServiceRequestStatus(7, "Open"));

        Assert.That(Body(2)["statusId"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["requesterNotified"]!.GetValue<bool>(), Is.EqualTo(notified));
    }

    [Test]
    public async Task SetServiceRequestStatus_Refuses_A_Requester_Who_Does_Not_Handle_The_Category()
    {
        _fake.On("GET ServiceRequests/Get", Request(employeeId: Me, isCloseable: false).ToJsonString());

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().SetServiceRequestStatus(7, "Cancelled"));

        Assert.That(e!.Message, Does.Contain("Only service request administrators and the handlers"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SetServiceRequestStatus_Changes_Nothing_When_The_Status_Is_Already_Set()
    {
        _fake.On("GET ServiceRequests/Get", Request(status: "In Progress", isCloseable: true).ToJsonString());

        var result = Parse(await Tools().SetServiceRequestStatus(7, "In Progress"));

        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        Assert.That(result["result"]!.GetValue<string>(), Does.Contain("already"));
    }

    [Test]
    public async Task SetServiceRequestStatus_Refuses_A_Done_Kudos_Request()
    {
        _fake.On("GET ServiceRequests/Get", Request(category: "Kudos", status: "Done").ToJsonString());

        await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).SetServiceRequestStatus(7, "Open"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [TestCase("Done", "close_service_request")]
    [TestCase("Purchased", "Open, In Progress, Cancelled")]
    [TestCase("closed", "Open, In Progress, Cancelled")]
    public async Task SetServiceRequestStatus_Refuses_Other_Statuses_Before_Calling_Simoona(string status, string hint)
    {
        var e = await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).SetServiceRequestStatus(7, status));

        Assert.That(e!.Message, Does.Contain(hint));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SetServiceRequestStatus_Needs_A_Positive_Id()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).SetServiceRequestStatus(-1, "Open"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SetServiceRequestStatus_Refuses_A_Status_Simoona_Does_Not_Have()
    {
        _fake.On("GET ServiceRequests/Get", Request().ToJsonString()).On("GET ServiceRequests/GetStatuses", """[{"id":1,"title":"Open"}]""");

        await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).SetServiceRequestStatus(7, "Cancelled"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    // ---- close_service_request

    [Test]
    public async Task CloseServiceRequest_Posts_The_Comment_Then_Marks_The_Request_Done()
    {
        _fake.On("GET ServiceRequests/Get", Request(status: "In Progress", isCloseable: true).ToJsonString())
            .On("POST ServiceRequests/PostComment", string.Empty)
            .On("PUT ServiceRequests/MarkAsDone", string.Empty);

        var result = Parse(await Tools().CloseServiceRequest(7, "  Fixed the screws.  "));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[]
        {
            "GET ServiceRequests/Get?id=7&includeProperties=Priority%2CStatus%2CEmployee%2CKudosShopItem",
            "POST ServiceRequests/PostComment",
            "PUT ServiceRequests/MarkAsDone?id=7",
        }));
        var comment = Body(1);
        Assert.That(comment.Select(p => p.Key), Is.EquivalentTo(new[] { "serviceRequestId", "content" }));
        Assert.That(comment["content"]!.GetValue<string>(), Is.EqualTo("Fixed the screws."));
        Assert.That(_fake.Requests[2].Body, Is.Null);
        Assert.That(result["previousStatus"]!.GetValue<string>(), Is.EqualTo("In Progress"));
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Done"));
        Assert.That(result["commentPosted"]!.GetValue<bool>(), Is.True);
        Assert.That(result["requesterNotified"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task CloseServiceRequest_Without_A_Comment_Only_Marks_It_Done()
    {
        _fake.On("GET ServiceRequests/Get", Request(employeeId: Me).ToJsonString()).On("PUT ServiceRequests/MarkAsDone", string.Empty);

        var result = Parse(await Tools(admin: true).CloseServiceRequest(7));

        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get, HttpMethod.Put }));
        Assert.That(result["commentPosted"]!.GetValue<bool>(), Is.False);
        Assert.That(result["requesterNotified"]!.GetValue<bool>(), Is.False, "Simoona does not email the person who closed it");
    }

    [Test]
    public async Task CloseServiceRequest_Refuses_Kudos_Requests_Because_It_Cannot_Deduct_The_Kudos()
    {
        _fake.On("GET ServiceRequests/Get", Request(category: "Kudos").ToJsonString());

        var e = await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).CloseServiceRequest(7, "Bought it"));

        Assert.That(e!.Message, Does.Contain("Kudos request"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CloseServiceRequest_Refuses_A_Request_That_Is_Already_Done()
    {
        _fake.On("GET ServiceRequests/Get", Request(status: "Done").ToJsonString());

        var e = await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).CloseServiceRequest(7, "Again"));

        Assert.That(e!.Message, Does.Contain("already Done"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CloseServiceRequest_Refuses_Someone_Who_Neither_Handles_Nor_Administers()
    {
        _fake.On("GET ServiceRequests/Get", Request(employeeId: Me, isCloseable: false).ToJsonString());

        await Assert.ThrowsAsync<McpException>(() => Tools().CloseServiceRequest(7));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CloseServiceRequest_Stops_Before_Closing_When_The_Comment_Fails()
    {
        _fake.On("GET ServiceRequests/Get", Request(isCloseable: true).ToJsonString())
            .On("POST ServiceRequests/PostComment", string.Empty, HttpStatusCode.Forbidden)
            .On("PUT ServiceRequests/MarkAsDone", string.Empty);

        await Assert.ThrowsAsync<McpException>(() => Tools().CloseServiceRequest(7, "Done"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get, HttpMethod.Post }));
    }

    [Test]
    public async Task CloseServiceRequest_Says_The_Comment_Was_Posted_When_Closing_Then_Fails()
    {
        _fake.On("GET ServiceRequests/Get", Request(isCloseable: true).ToJsonString())
            .On("POST ServiceRequests/PostComment", string.Empty)
            .On("PUT ServiceRequests/MarkAsDone", string.Empty, HttpStatusCode.Forbidden);

        var e = await Assert.ThrowsAsync<McpException>(() => Tools().CloseServiceRequest(7, "Fixed"));

        Assert.That(e!.Message, Does.StartWith("The closing comment was posted, but closing service request 7 failed"));
        Assert.That(e.Message, Does.EndWith("Do not post the comment again."));
    }

    [TestCase("connection")]
    [TestCase("timeout")]
    public async Task CloseServiceRequest_Says_The_Comment_Was_Posted_When_Closing_Gets_No_Answer(string failure)
    {
        _fake.On("GET ServiceRequests/Get", Request(isCloseable: true).ToJsonString())
            .On("POST ServiceRequests/PostComment", string.Empty);

        var e = await Assert.ThrowsAsync<McpException>(() => ToolsFailingOn("PUT ServiceRequests/MarkAsDone", Failure(failure)).CloseServiceRequest(7, "Fixed"));

        Assert.That(e!.Message, Does.StartWith("The closing comment was posted, but closing service request 7 failed"));
        Assert.That(e.Message, Does.Contain("may have closed it anyway: check get_service_request"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get, HttpMethod.Post }));
    }

    [Test]
    public async Task CloseServiceRequest_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).CloseServiceRequest(0));
        await Assert.ThrowsAsync<McpException>(() => Tools(admin: true).CloseServiceRequest(7, new string('c', ServiceRequestTools.MaxCommentLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---- create_service_request_category

    [Test]
    public async Task CreateServiceRequestCategory_Sends_Name_And_Assignee_Ids_And_Reports_What_Was_Kept()
    {
        _fake.On("POST ServiceRequests/CreateCategory", string.Empty)
            .On("GET ServiceRequests/GetServiceRequestCategories", """
                [{"id":3,"name":"IT","isNecessary":false,"assignees":[]},
                 {"id":9,"name":"Facilities","isNecessary":false,"assignees":[{"id":"u5","firstName":"Ona","lastName":"Handler","fullName":"Ona Handler","pictureId":"p"}]}]
                """);

        var result = Parse(await Tools(admin: true).CreateServiceRequestCategory("  Facilities ", [" u5 ", "U5", "ghost"]));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[]
        {
            "POST ServiceRequests/CreateCategory",
            "GET ServiceRequests/GetServiceRequestCategories",
        }));
        var body = Body(0);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "name", "assignees" }));
        Assert.That(body["name"]!.GetValue<string>(), Is.EqualTo("Facilities"));
        Assert.That(body["assignees"]!.AsArray().Select(a => a!.AsObject().Select(p => p.Key).Single()), Is.All.EqualTo("id"));
        Assert.That(body["assignees"]!.AsArray().Select(a => a!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "u5", "ghost" }));

        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(9));
        Assert.That(result["assignees"]![0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "fullName" }));
        Assert.That(result["ignoredAssigneeIds"]!.AsArray().Select(a => a!.GetValue<string>()), Is.EqualTo(new[] { "ghost" }));
    }

    [Test]
    public async Task CreateServiceRequestCategory_Always_Sends_An_Assignee_List()
    {
        _fake.On("POST ServiceRequests/CreateCategory", string.Empty).On("GET ServiceRequests/GetServiceRequestCategories", "[]");

        var result = Parse(await Tools(admin: true).CreateServiceRequestCategory("Facilities"));

        Assert.That(Body(0)["assignees"]!.AsArray(), Is.Empty);
        Assert.That(result["id"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
    }

    [Test]
    public async Task CreateServiceRequestCategory_Still_Reports_Success_When_The_Read_Back_Fails()
    {
        _fake.On("POST ServiceRequests/CreateCategory", string.Empty)
            .On("GET ServiceRequests/GetServiceRequestCategories", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools(admin: true).CreateServiceRequestCategory("Facilities", ["u5"]));

        Assert.That(result["result"]!.GetValue<string>(), Does.Contain("created"));
        Assert.That(result["id"], Is.Null);
    }

    [TestCase("connection")]
    [TestCase("timeout")]
    public async Task CreateServiceRequestCategory_Still_Reports_Success_When_The_Read_Back_Cannot_Reach_Simoona(string failure)
    {
        _fake.On("POST ServiceRequests/CreateCategory", string.Empty);

        var result = Parse(await ToolsFailingOn("GET ServiceRequests/GetServiceRequestCategories", Failure(failure), admin: true).CreateServiceRequestCategory("Facilities", ["u5"]));

        Assert.That(result["result"]!.GetValue<string>(), Does.Contain("created"));
        Assert.That(result["id"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
    }

    [Test]
    public async Task CreateServiceRequestCategory_Lets_A_Cancellation_The_Caller_Asked_For_Through()
    {
        using var cancellation = new CancellationTokenSource();
        _fake.On("POST ServiceRequests/CreateCategory", string.Empty);
        var tools = ToolsFailingOn("GET ServiceRequests/GetServiceRequestCategories", new TaskCanceledException(), admin: true, beforeFailing: cancellation.Cancel);

        await Assert.CatchAsync<OperationCanceledException>(() => tools.CreateServiceRequestCategory("Facilities", cancellationToken: cancellation.Token));
    }

    [Test]
    public async Task CreateServiceRequestCategory_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        var tools = Tools(admin: true);

        await Assert.ThrowsAsync<McpException>(() => tools.CreateServiceRequestCategory("  "));
        await Assert.ThrowsAsync<McpException>(() => tools.CreateServiceRequestCategory(new string('n', ServiceRequestTools.MaxCategoryNameLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => tools.CreateServiceRequestCategory("Facilities", ["u5", " "]));
        await Assert.ThrowsAsync<McpException>(() => tools.CreateServiceRequestCategory("Facilities", Enumerable.Range(0, ServiceRequestTools.MaxAssignees + 1).Select(i => $"u{i}").ToArray()));
        await Assert.ThrowsAsync<McpException>(() => tools.CreateServiceRequestCategory("Facilities", [new string('u', ServiceRequestTools.MaxUserIdLength + 1)]));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---- annotations

    [Test]
    public void Every_Tool_Is_Annotated_Truthfully_And_Fully_Described()
    {
        Assert.That(typeof(ServiceRequestTools).GetCustomAttribute<ToolAreaAttribute>()!.Name, Is.EqualTo("service-requests"));

        var tools = typeof(ServiceRequestTools).GetMethods()
            .Select(method => (method, tool: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(candidate => candidate.tool != null)
            .ToList();

        Assert.That(tools.Select(t => t.tool!.Name), Is.EquivalentTo(new[]
        {
            "list_service_requests", "get_service_request", "list_service_request_categories", "list_service_request_category_assignees",
            "list_kudos_shop_items", "create_service_request", "comment_on_service_request", "set_service_request_status",
            "close_service_request", "create_service_request_category",
        }));

        foreach (var (method, tool) in tools)
        {
            var isRead = tool!.Name!.StartsWith("list_", StringComparison.Ordinal) || tool.Name.StartsWith("get_", StringComparison.Ordinal);
            Assert.That(tool.ReadOnly, Is.EqualTo(isRead), tool.Name);
            Assert.That(tool.OpenWorld, Is.False, tool.Name);
            Assert.That(tool.Title, Is.Not.Empty, tool.Name);
            Assert.That(method.GetCustomAttribute<RequiresPermissionAttribute>(), Is.Not.Null, tool.Name);
            Assert.That(method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description, Is.Not.Empty, tool.Name);

            var parameters = method.GetParameters();
            Assert.That(parameters[^1].ParameterType, Is.EqualTo(typeof(CancellationToken)), tool.Name);
            Assert.That(parameters[^1].HasDefaultValue, Is.True, tool.Name);
            Assert.That(parameters[..^1].Where(p => p.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>() == null).Select(p => p.Name), Is.Empty, tool.Name);
        }
    }

    // set_service_request_status overwrites the whole request (Destructive) and setting the same status twice changes nothing
    // (Idempotent). Everything else adds something (a request, a comment, emails), so a second call does it again.
    [TestCase("create_service_request", false, false)]
    [TestCase("comment_on_service_request", false, false)]
    [TestCase("set_service_request_status", true, true)]
    [TestCase("close_service_request", false, false)]
    [TestCase("create_service_request_category", false, false)]
    public void Write_Tools_Say_Whether_They_Are_Destructive_And_Idempotent(string name, bool destructive, bool idempotent)
    {
        var tool = typeof(ServiceRequestTools).GetMethods()
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .Single(candidate => candidate?.Name == name)!;

        Assert.That(tool.ReadOnly, Is.False);
        Assert.That(tool.Destructive, Is.EqualTo(destructive));
        Assert.That(tool.Idempotent, Is.EqualTo(idempotent));
    }

    [Test]
    public void Every_Write_Tool_Has_A_Destructive_And_Idempotent_Expectation()
    {
        var expected = typeof(ServiceRequestToolTests).GetMethod(nameof(Write_Tools_Say_Whether_They_Are_Destructive_And_Idempotent))!
            .GetCustomAttributes<TestCaseAttribute>()
            .Select(testCase => (string)testCase.Arguments[0]!);
        var writeTools = typeof(ServiceRequestTools).GetMethods()
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .Where(tool => tool is { ReadOnly: false })
            .Select(tool => tool!.Name);

        Assert.That(writeTools, Is.EquivalentTo(expected));
    }

    private static string Paged(params JsonObject[] items)
    {
        return Paged(items.Length, items);
    }

    private static string Paged(int itemCount, params JsonObject[] items)
    {
        return new JsonObject
        {
            ["pagedList"] = new JsonArray(items.Select(item => (JsonNode)item).ToArray()),
            ["pageCount"] = itemCount == 0 ? 0 : 1,
            ["itemCount"] = itemCount,
            ["pageSize"] = 20,
        }.ToJsonString();
    }

    /// <summary>A ServiceRequestViewModel as the API writes it (raw priority/status entities, employee DTO).</summary>
    private static JsonObject Request(
        int id = 7,
        string category = "IT",
        string status = "Open",
        string employeeId = "u2",
        bool isCloseable = false,
        string title = "Broken chair",
        string created = "2026-11-16T10:00:00",
        int priorityId = 3)
    {
        return new JsonObject
        {
            ["id"] = id,
            ["created"] = created,
            ["employee"] = new JsonObject { ["id"] = employeeId, ["firstName"] = "Rita", ["lastName"] = "Requester", ["fullName"] = "Rita Requester", ["pictureId"] = "face.jpg" },
            ["title"] = title,
            ["priority"] = new JsonObject { ["id"] = priorityId, ["title"] = priorityId == 3 ? "High" : "Low", ["isDeleted"] = false, ["createdBy"] = "admin" },
            ["status"] = new JsonObject { ["id"] = StatusIds[status], ["title"] = status, ["isDeleted"] = false, ["modifiedBy"] = "admin" },
            ["description"] = "It wobbles.",
            ["serviceRequestCategory"] = null,
            ["kudosShopItem"] = null,
            ["categoryName"] = category,
            ["kudosAmmount"] = null,
            ["isCloseable"] = isCloseable,
            ["pictureId"] = "chair.jpg",
            ["isKudosCommentHidden"] = false,
        };
    }

    private static SimoonaIdentity Identity(bool admin)
    {
        string[] permissions = admin
            ? [Permissions.Basic.ServiceRequest, Permissions.Admin.ServiceRequest]
            : [Permissions.Basic.ServiceRequest];
        return new SimoonaIdentity(Me, "me@example.com", "Me Myself", "visma", permissions, canWrite: true);
    }

    private static string Query(string pathAndQuery, string name)
    {
        var query = new Uri("https://simoona.test/" + pathAndQuery).Query.TrimStart('?');
        return query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair[0] == name)
            .Select(pair => Uri.UnescapeDataString(pair[1]))
            .SingleOrDefault() ?? "<absent>";
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private static int[] Ids(JsonNode page)
    {
        return page["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()).ToArray();
    }

    private static string PathOf(string pathAndQuery)
    {
        return pathAndQuery.Split('?')[0];
    }

    /// <summary>What HttpClient throws when the connection drops, or when its timeout elapses although the caller did not cancel.</summary>
    private static Exception Failure(string kind)
    {
        return kind == "timeout"
            ? new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.", new TimeoutException())
            : new HttpRequestException("Connection reset by peer");
    }

    private ServiceRequestTools Tools(bool admin = false)
    {
        return new ServiceRequestTools(_fake.Client, Identity(admin));
    }

    /// <summary>Tools whose calls go to the fake, except one route, which throws instead of answering.</summary>
    private ServiceRequestTools ToolsFailingOn(string methodAndPath, Exception failure, bool admin = false, Action? beforeFailing = null)
    {
        var handler = new FailingRoute(methodAndPath, failure, beforeFailing) { InnerHandler = _fake };
        return new ServiceRequestTools(new SimoonaApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://simoona.test/api/") }), Identity(admin));
    }

    private string Query(int request, string name)
    {
        return Query(_fake.Requests[request].PathAndQuery, name);
    }

    private string PathOf(int request)
    {
        return PathOf(_fake.Requests[request].PathAndQuery);
    }

    private JsonObject Body(int request)
    {
        return JsonNode.Parse(_fake.Requests[request].Body!)!.AsObject();
    }

    /// <summary>Answers GetPagedFiltered by its status parameter, for the pending merge (FakeSimoona keys on the path only).</summary>
    private sealed class StatusRoutingSimoona : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _byStatus;

        public StatusRoutingSimoona(Dictionary<string, string> byStatus)
        {
            _byStatus = byStatus;
        }

        public List<(HttpMethod Method, string PathAndQuery)> Requests { get; } = [];

        public SimoonaApiClient Client => new(new HttpClient(this) { BaseAddress = new Uri("https://simoona.test/api/") });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var pathAndQuery = request.RequestUri!.PathAndQuery["/api/".Length..];
            Requests.Add((request.Method, pathAndQuery));

            var body = _byStatus.TryGetValue(Query(pathAndQuery, "status"), out var canned) ? canned : Paged();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>Throws for one "METHOD path" (no query), the way a dropped connection or a timeout does; passes the rest on.</summary>
    private sealed class FailingRoute : DelegatingHandler
    {
        private readonly string _methodAndPath;
        private readonly Exception _failure;
        private readonly Action? _beforeFailing;

        public FailingRoute(string methodAndPath, Exception failure, Action? beforeFailing)
        {
            _methodAndPath = methodAndPath;
            _failure = failure;
            _beforeFailing = beforeFailing;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if ($"{request.Method} {request.RequestUri!.AbsolutePath["/api/".Length..]}" != _methodAndPath)
            {
                return base.SendAsync(request, cancellationToken);
            }

            _beforeFailing?.Invoke();
            throw _failure;
        }
    }
}
