using System.Threading.Tasks;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using NUnit.Framework;
using Simoona.Mcp.Access;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class KudosToolTests
{
    private const string UserKudos = """
        {"firstName":"Ona","lastName":"Onaite","pictureId":"pic-1","totalKudos":"120","remainingKudos":"80","spentKudos":"40",
         "sentKudos":"5","availableKudos":"15"}
        """;

    private const string KudosTypes = """
        [{"id":1,"name":"Send","value":"1","type":2,"hidden":false,"isNecessary":true,"description":"kudos.typeSend","isActive":true},
         {"id":2,"name":"Minus","value":"1","type":3,"hidden":false,"isNecessary":true,"description":"Minus","isActive":true},
         {"id":3,"name":"Other","value":"1","type":4,"hidden":false,"isNecessary":true,"description":"Other","isActive":true},
         {"id":4,"name":"Welcome","value":"3","type":5,"hidden":false,"isNecessary":false,"description":"Welcome!","isActive":true},
         {"id":5,"name":"Refund","value":"1","type":6,"hidden":false,"isNecessary":false,"description":"Refund","isActive":true},
         {"id":7,"name":"Help","value":"10","type":1,"hidden":false,"isNecessary":false,"description":"Helped a colleague","isActive":true},
         {"id":8,"name":"Retired","value":"5","type":1,"hidden":false,"isNecessary":false,"description":null,"isActive":false}]
        """;

    private const string UserInfo = """{"userId":"me","userName":"me@example.com","permissions":["KUDOS_BASIC"],"personalAccessTokenScope":"ReadWrite"}""";

    private const string AdminUserInfo = """{"userId":"me","userName":"me@example.com","permissions":["KUDOS_BASIC","kudos_administration"],"personalAccessTokenScope":"ReadWrite"}""";

    private static readonly string[] AllKudosTools =
    [
        "get_kudos_balance", "list_kudos_types", "list_kudos_history", "list_recent_kudos", "get_kudos_leaderboard", "get_kudos_by_type",
        "give_kudos", "request_kudos", "create_kudos_type", "get_kudos_basket", "donate_to_kudos_basket",
    ];

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    // ---------- get_kudos_balance ----------

    [Test]
    public async Task GetKudosBalance_For_Yourself_Sends_No_Id_And_Keeps_Only_The_Amounts()
    {
        _fake.On("GET Kudos/GetUserKudosInformationById", UserKudos);

        var result = Parse(await Tools().GetKudosBalance()).AsObject();

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetUserKudosInformationById" }));
        Assert.That(_fake.Requests[0].PathAndQuery, Does.Not.Contain("?"));
        Assert.That(result.Select(p => p.Key), Is.EquivalentTo(new[] { "fullName", "totalKudos", "spentKudos", "remainingKudos", "sentThisMonth", "leftToSendThisMonth" }));
        Assert.That(result["fullName"]!.GetValue<string>(), Is.EqualTo("Ona Onaite"));
        Assert.That(result["remainingKudos"]!.GetValue<string>(), Is.EqualTo("80"));
        Assert.That(result["sentThisMonth"]!.GetValue<string>(), Is.EqualTo("5"));
        Assert.That(result["leftToSendThisMonth"]!.GetValue<string>(), Is.EqualTo("15"));
    }

    [Test]
    public async Task GetKudosBalance_For_A_Colleague_Sends_The_Trimmed_Id()
    {
        _fake.On("GET Kudos/GetUserKudosInformationById", UserKudos);

        await Tools().GetKudosBalance(" u-2 ");

        Assert.That(Query(0, "id"), Is.EqualTo(new[] { "u-2" }));
        AssertOnlyGets();
    }

    [Test]
    public async Task GetKudosBalance_Explains_An_Unknown_User_Instead_Of_A_Bare_500()
    {
        _fake.On("GET Kudos/GetUserKudosInformationById", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetKudosBalance("nope"));

        Assert.That(error!.Message, Does.Contain("'nope'").And.Contain("find_users").And.Contain("get_kudos_leaderboard"), "find_users may not be offered");
    }

    [Test]
    public async Task GetKudosBalance_Refuses_Something_That_Is_Not_A_User_Id()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetKudosBalance(new string('x', KudosTools.MaxUserIdLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- list_kudos_types ----------

    [Test]
    public async Task ListKudosTypes_Hides_Inactive_Types_And_Says_Which_Tool_Uses_Each()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes);

        var items = Parse(await Tools().ListKudosTypes())["items"]!.AsArray();

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetKudosTypes" }));
        Assert.That(items.Select(i => i!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 7 }));
        Assert.That(UsableWith(items, 1), Is.EqualTo("give_kudos"));
        Assert.That(UsableWith(items, 3), Is.EqualTo("request_kudos"));
        Assert.That(UsableWith(items, 7), Is.EqualTo("request_kudos"));
        Assert.That(UsableWith(items, 2), Is.EqualTo("none"));
        Assert.That(UsableWith(items, 4), Is.EqualTo("none"));
        Assert.That(UsableWith(items, 5), Is.EqualTo("none"));

        var help = items.Single(i => i!["id"]!.GetValue<int>() == 7)!.AsObject();
        Assert.That(help["kind"]!.GetValue<string>(), Is.EqualTo("Ordinary"));
        Assert.That(help["pointsPerUnit"]!.GetValue<string>(), Is.EqualTo("10"));
        Assert.That(help["description"]!.GetValue<string>(), Is.EqualTo("Helped a colleague"));
        Assert.That(help.ContainsKey("hidden"), Is.False);
        Assert.That(help.ContainsKey("isNecessary"), Is.False);
        Assert.That(help.ContainsKey("type"), Is.False);
    }

    [Test]
    public async Task ListKudosTypes_Lists_Inactive_Types_On_Request()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes);

        var items = Parse(await Tools().ListKudosTypes(includeInactive: true))["items"]!.AsArray();

        var retired = items.Single(i => i!["id"]!.GetValue<int>() == 8)!;
        Assert.That(retired["isActive"]!.GetValue<bool>(), Is.False);
        Assert.That(retired["usableWith"]!.GetValue<string>(), Is.EqualTo("request_kudos (kudos administrators only)"), "what request_kudos enforces");
        Assert.That(UsableWith(items, 7), Is.EqualTo("request_kudos"));
        AssertOnlyGets();
    }

    [Test]
    public async Task ListKudosTypes_Always_Lists_The_Send_Type_Because_Giving_Works_Even_When_It_Is_Inactive()
    {
        _fake.On("GET Kudos/GetKudosTypes", """[{"id":1,"name":"Send","value":"1","type":2,"isActive":false}]""");

        var items = Parse(await Tools().ListKudosTypes())["items"]!.AsArray();

        Assert.That(items.Count, Is.EqualTo(1));
    }

    // ---------- list_kudos_history ----------

    [Test]
    public async Task ListKudosHistory_For_Yourself_Looks_Up_Your_Id_First()
    {
        _fake.On("GET Account/UserInfo", UserInfo)
            .On("GET Kudos/GetUserKudosLogs", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":50}""");

        await Tools().ListKudosHistory();

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Account/UserInfo", "GET Kudos/GetUserKudosLogs" }));
        Assert.That(Query(1, "userId"), Is.EqualTo(new[] { "me" }));
        Assert.That(Query(1, "page"), Is.EqualTo(new[] { "1" }));
        Assert.That(Query(1, "filteringType"), Is.Empty);
    }

    [Test]
    public async Task ListKudosHistory_For_A_Colleague_Sends_Each_Type_Filter_Once()
    {
        _fake.On("GET Kudos/GetUserKudosLogs", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":50}""");

        await Tools().ListKudosHistory(" u-2 ", [" Send ", "Minus", "Send", "  "], page: 2);

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetUserKudosLogs" }));
        Assert.That(Query(0, "userId"), Is.EqualTo(new[] { "u-2" }));
        Assert.That(Query(0, "page"), Is.EqualTo(new[] { "2" }));
        Assert.That(Query(0, "filteringType"), Is.EqualTo(new[] { "Send", "Minus" }));
    }

    [Test]
    public async Task ListKudosHistory_Labels_Each_Entry_And_Keeps_Only_What_A_Person_Needs()
    {
        _fake.On("GET Kudos/GetUserKudosLogs", """
            {"pagedList":[
              {"id":11,"comment":"For the demo","points":"3","multiplier":"3","status":"Approved","created":"2026-11-16T10:00:00.123",
               "sender":{"id":"me","fullName":"Ona Onaite","pictureId":"p"},"sentTo":{"id":"u-3","fullName":"Rita Receiver","pictureId":"p3"},
               "kudosBasketId":null,"type":{"id":0,"name":"Minus","value":"1","type":3},"pictureId":"img","isCommentHidden":false,
               "likes":[{"userId":"x","fullName":"X","pictureId":null,"type":0,"emojiName":null}]},
              {"id":12,"comment":"","points":"20","multiplier":"20","status":"Approved","created":"2026-11-15T09:00:00",
               "sender":{"id":"admin","fullName":"Ada Admin","pictureId":null},"sentTo":{"id":"","fullName":"","pictureId":null},
               "kudosBasketId":null,"type":{"id":0,"name":"Minus","value":"1","type":3},"pictureId":null,"isCommentHidden":true,"likes":[]},
              {"id":13,"comment":"Donation to kudos basket: Charity","points":"5","multiplier":"1","status":"Approved","created":"2026-11-14T09:00:00",
               "sender":{"id":"me","fullName":"Ona Onaite","pictureId":null},"sentTo":{"id":"","fullName":"","pictureId":null},
               "kudosBasketId":4,"type":{"id":0,"name":"Other","value":"1","type":4},"pictureId":null,"isCommentHidden":false,"likes":[]},
              {"id":14,"comment":"Welcome!","points":"3","multiplier":"1","status":"Pending","created":"2026-11-13T09:00:00",
               "sender":{"id":"","fullName":"","pictureId":null},"sentTo":{"id":"","fullName":"","pictureId":null},
               "kudosBasketId":null,"type":{"id":0,"name":"Welcome","value":"3","type":5},"pictureId":null,"isCommentHidden":false,"likes":[]}],
             "pageCount":0,"itemCount":120,"pageSize":50}
            """);

        var result = Parse(await Tools().ListKudosHistory("u-2"));

        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(120));
        var items = result["items"]!.AsArray();
        Assert.That(items.Select(i => i!["entry"]!.GetValue<string>()), Is.EqualTo(new[] { "given", "deduction", "donatedToBasket", "received" }));

        var given = items[0]!.AsObject();
        Assert.That(given["created"]!.GetValue<string>(), Is.EqualTo("2026-11-16T10:00:00Z"));
        Assert.That(given["kind"]!.GetValue<string>(), Is.EqualTo("Minus"));
        Assert.That(given["points"]!.GetValue<string>(), Is.EqualTo("3"));
        Assert.That(given["sentTo"]!["id"]!.GetValue<string>(), Is.EqualTo("u-3"));
        Assert.That(given["sentTo"]!.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(given["comment"]!.GetValue<string>(), Is.EqualTo("For the demo"));
        Assert.That(given["likeCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(given.ContainsKey("likes"), Is.False);
        Assert.That(given.ContainsKey("pictureId"), Is.False);
        Assert.That(given.ContainsKey("commentHidden"), Is.False);

        var deduction = items[1]!.AsObject();
        Assert.That(deduction["commentHidden"]!.GetValue<bool>(), Is.True);
        Assert.That(deduction.ContainsKey("comment"), Is.False);
        Assert.That(deduction.ContainsKey("sentTo"), Is.False);

        var welcome = items[3]!.AsObject();
        Assert.That(welcome["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
        Assert.That(welcome["from"], Is.Null);
    }

    [Test]
    public async Task ListKudosHistory_Keeps_A_Private_Comment_Simoona_Shows_And_Still_Marks_It()
    {
        _fake.On("GET Kudos/GetUserKudosLogs", """
            {"pagedList":[
              {"id":12,"comment":"Bought a hoodie","points":"20","multiplier":"20","status":"Approved","created":"2026-11-15T09:00:00",
               "sender":{"id":"admin","fullName":"Ada Admin"},"sentTo":{"id":"","fullName":""},
               "kudosBasketId":null,"type":{"id":0,"name":"Minus","value":"1","type":3},"isCommentHidden":true,"likes":[]}],
             "pageCount":1,"itemCount":1,"pageSize":50}
            """);

        var item = Parse(await Tools().ListKudosHistory("u-2"))["items"]![0]!.AsObject();

        Assert.That(item["comment"]!.GetValue<string>(), Is.EqualTo("Bought a hoodie"));
        Assert.That(item["commentHidden"]!.GetValue<bool>(), Is.True, "the model must know not to repeat it");
    }

    [TestCase(0)]
    [TestCase(KudosTools.MaxHistoryPage + 1)]
    public async Task ListKudosHistory_Refuses_A_Page_Simoona_Cannot_Serve(int page)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListKudosHistory("u-2", page: page));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListKudosHistory_Refuses_Too_Many_Or_Too_Long_Type_Names()
    {
        var tooMany = Enumerable.Range(1, KudosTools.MaxTypeFilters + 1).Select(i => $"Type{i}").ToArray();

        await Assert.ThrowsAsync<McpException>(() => Tools().ListKudosHistory("u-2", tooMany));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListKudosHistory("u-2", [new string('x', KudosTools.MaxTypeFilterLength + 1)]));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListKudosHistory_Explains_An_Unknown_Colleague()
    {
        _fake.On("GET Kudos/GetUserKudosLogs", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ListKudosHistory("nope"));

        Assert.That(error!.Message, Does.Contain("'nope'"));
    }

    // ---------- list_recent_kudos ----------

    [Test]
    public async Task ListRecentKudos_Asks_For_Ten_And_Ends_When_Fewer_Come_Back()
    {
        _fake.On("GET Kudos/GetLastKudosLogRecords", """
            [{"id":30,"sender":{"id":null,"fullName":"Sam Requester","pictureId":null},"receiver":{"id":"r","fullName":"Rita Receiver","pictureId":"p"},
              "points":"10","comment":"Great talk","created":"2026-12-01T08:30:00","pictureId":"img","likes":[]},
             {"id":29,"sender":{"id":"g","fullName":"Gina Giver","pictureId":"pg"},"receiver":{"id":"r","fullName":"Rita Receiver","pictureId":"p"},
              "points":"2","comment":"Thanks","created":"2026-11-30T08:30:00","pictureId":null,
              "likes":[{"userId":"a","fullName":"A","pictureId":null,"type":1,"emojiName":null},{"userId":"b","fullName":"B","pictureId":null,"type":0,"emojiName":null}]}]
            """);

        var result = Parse(await Tools().ListRecentKudos());

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetLastKudosLogRecords" }));
        Assert.That(Query(0, "take"), Is.EqualTo(new[] { "10" }));
        Assert.That(Query(0, "beforeId"), Is.Empty);
        Assert.That(result["nextBeforeId"], Is.Null);

        var requested = result["items"]![0]!.AsObject();
        Assert.That(requested["created"]!.GetValue<string>(), Is.EqualTo("2026-12-01T08:30:00Z"));
        Assert.That(requested["from"]!.AsObject().ContainsKey("id"), Is.False);
        Assert.That(requested["from"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Sam Requester"));
        Assert.That(requested["to"]!["id"]!.GetValue<string>(), Is.EqualTo("r"));
        Assert.That(requested["to"]!.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(requested["points"]!.GetValue<string>(), Is.EqualTo("10"));
        Assert.That(requested.ContainsKey("pictureId"), Is.False);
        Assert.That(requested.ContainsKey("likes"), Is.False);

        var given = result["items"]![1]!;
        Assert.That(given["from"]!["id"]!.GetValue<string>(), Is.EqualTo("g"));
        Assert.That(given["likeCount"]!.GetValue<int>(), Is.EqualTo(2));
    }

    [Test]
    public async Task ListRecentKudos_Passes_The_Cursor_And_Offers_The_Next_One_After_A_Full_Page()
    {
        _fake.On("GET Kudos/GetLastKudosLogRecords", """
            [{"id":20,"sender":{"fullName":"A"},"receiver":{"id":"r","fullName":"R"},"points":"1","comment":"x","created":"2026-12-01T08:30:00","likes":[]},
             {"id":18,"sender":{"fullName":"A"},"receiver":{"id":"r","fullName":"R"},"points":"1","comment":"y","created":"2026-12-01T08:00:00","likes":[]}]
            """);

        var result = Parse(await Tools().ListRecentKudos(take: 2, beforeId: 25));

        Assert.That(Query(0, "take"), Is.EqualTo(new[] { "2" }));
        Assert.That(Query(0, "beforeId"), Is.EqualTo(new[] { "25" }));
        Assert.That(result["nextBeforeId"]!.GetValue<int>(), Is.EqualTo(18));
        AssertOnlyGets();
    }

    [TestCase(0, null)]
    [TestCase(KudosTools.MaxRecentKudos + 1, null)]
    [TestCase(10, 0)]
    public async Task ListRecentKudos_Refuses_Arguments_Outside_The_Limits(int take, int? beforeId)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListRecentKudos(take, beforeId));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- get_kudos_leaderboard ----------

    [Test]
    public async Task GetKudosLeaderboard_Asks_For_The_Top_Ten_Of_Three_Months_And_Ranks_Them()
    {
        _fake.On("GET Kudos/GetKudosStats", """
            [{"id":"u1","name":"Ona Onaite","pictureId":"p1","kudosAmount":"50"},{"id":"u2","name":"Jonas Jonaitis","pictureId":null,"kudosAmount":"42.5"}]
            """);

        var result = Parse(await Tools().GetKudosLeaderboard());

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetKudosStats" }));
        Assert.That(Query(0, "months"), Is.EqualTo(new[] { "3" }));
        Assert.That(Query(0, "amount"), Is.EqualTo(new[] { "10" }));
        Assert.That(result["months"]!.GetValue<int>(), Is.EqualTo(3));
        var second = result["items"]![1]!.AsObject();
        Assert.That(second.Select(p => p.Key), Is.EquivalentTo(new[] { "rank", "userId", "fullName", "kudos" }));
        Assert.That(second["rank"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(second["userId"]!.GetValue<string>(), Is.EqualTo("u2"));
        Assert.That(second["kudos"]!.GetValue<string>(), Is.EqualTo("42.5"));
    }

    [Test]
    public async Task GetKudosLeaderboard_Sends_The_Chosen_Window_And_Size()
    {
        _fake.On("GET Kudos/GetKudosStats", "[]");

        await Tools().GetKudosLeaderboard(months: 12, top: 5);

        Assert.That(Query(0, "months"), Is.EqualTo(new[] { "12" }));
        Assert.That(Query(0, "amount"), Is.EqualTo(new[] { "5" }));
        AssertOnlyGets();
    }

    [TestCase(0, 10)]
    [TestCase(KudosTools.MaxLeaderboardMonths + 1, 10)]
    [TestCase(3, 0)]
    [TestCase(3, KudosTools.MaxLeaderboardSize + 1)]
    public async Task GetKudosLeaderboard_Refuses_Values_Simoona_Answers_With_A_500(int months, int top)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetKudosLeaderboard(months, top));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- get_kudos_by_type ----------

    [Test]
    public async Task GetKudosByType_For_Yourself_Sends_No_User_And_Keeps_The_Stored_Type_Name()
    {
        _fake.On("GET Kudos/KudosPieChartData", """[{"name":"Siųsti","typeName":"Send","value":"12"},{"name":"Help","value":"30"}]""");

        var items = Parse(await Tools().GetKudosByType())["items"]!.AsArray();

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/KudosPieChartData" }));
        Assert.That(Query(0, "userId"), Is.Empty);
        Assert.That(items[0]!["typeName"]!.GetValue<string>(), Is.EqualTo("Send"));
        Assert.That(items[0]!["displayName"]!.GetValue<string>(), Is.EqualTo("Siųsti"));
        Assert.That(items[0]!["points"]!.GetValue<string>(), Is.EqualTo("12"));
        Assert.That(items[1]!["typeName"]!.GetValue<string>(), Is.EqualTo("Help"), "falls back to the name when typeName is missing");
    }

    [Test]
    public async Task GetKudosByType_For_A_Colleague_Sends_The_Id_And_Explains_An_Unknown_One()
    {
        _fake.On("GET Kudos/KudosPieChartData", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetKudosByType(" nope "));

        Assert.That(Query(0, "userId"), Is.EqualTo(new[] { "nope" }));
        Assert.That(error!.Message, Does.Contain("'nope'"));
        AssertOnlyGets();
    }

    // ---------- give_kudos ----------

    [Test]
    public async Task GiveKudos_Checks_The_Budget_And_Every_Receiver_Then_Sends_Only_The_Needed_Fields()
    {
        _fake.On("GET Kudos/GetSendKudosType", """{"id":1,"name":"Send","value":"1","type":2,"isNecessary":true,"description":"kudos.typeSend","isActive":true}""")
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", string.Empty);

        var result = Parse(await Tools().GiveKudos([" u1 ", "u2", "U1", ""], 3, "  Thanks for the help!  "));

        Assert.That(Sent(), Is.EqualTo(new[]
        {
            "GET Kudos/GetSendKudosType", "GET Kudos/GetUserKudosInformationById", "GET Kudos/GetUserKudosInformationById",
            "GET Kudos/GetUserKudosInformationById", "POST Kudos/AddKudosLog",
        }));
        Assert.That(Query(1, "id"), Is.Empty, "the budget is the caller's");
        Assert.That(Query(2, "id"), Is.EqualTo(new[] { "u1" }));
        Assert.That(Query(3, "id"), Is.EqualTo(new[] { "u2" }));

        var body = Body(4);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "receivingUserIds", "pointsTypeId", "multiplyBy", "comment" }));
        Assert.That(body["receivingUserIds"]!.AsArray().Select(id => id!.GetValue<string>()), Is.EqualTo(new[] { "u1", "u2" }));
        Assert.That(body["pointsTypeId"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(body["multiplyBy"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["comment"]!.GetValue<string>(), Is.EqualTo("Thanks for the help!"));

        Assert.That(result["pointsPerReceiver"]!.GetValue<string>(), Is.EqualTo("3"));
        Assert.That(result["totalPoints"]!.GetValue<string>(), Is.EqualTo("6"));
        Assert.That(result["leftToSendThisMonth"]!.GetValue<string>(), Is.EqualTo("9"));
        Assert.That(result["receivers"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "u1", "u2" }));
        Assert.That(result["receivers"]![0]!["fullName"]!.GetValue<string>(), Is.EqualTo("Ona Onaite"));
        Assert.That(result["receivers"]![0]!.AsObject().ContainsKey("remainingKudos"), Is.False, "a colleague's balance is not passed on");
    }

    [Test]
    public async Task GiveKudos_Refuses_More_Than_Is_Left_This_Month_Before_Sending_Anything()
    {
        _fake.On("GET Kudos/GetSendKudosType", """{"id":1,"name":"Send","value":"2","type":2}""")
            .On("GET Kudos/GetUserKudosInformationById", UserKudos);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1", "u2"], 4, "Thanks"));

        Assert.That(error!.Message, Does.Contain("needs 16").And.Contain("only 15"));
        Assert.That(error.Message, Does.Contain("monthly giving allowance is the limit").And.Contain("1st (UTC)"), "balance 80 is not what is short");
        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetSendKudosType", "GET Kudos/GetUserKudosInformationById" }));
    }

    [Test]
    public async Task GiveKudos_Says_When_The_Balance_Rather_Than_The_Allowance_Is_Short()
    {
        _fake.On("GET Kudos/GetSendKudosType", """{"id":1,"name":"Send","value":"1","type":2}""")
            .On("GET Kudos/GetUserKudosInformationById", """{"firstName":"Ona","lastName":"Onaite","remainingKudos":"4","sentKudos":"0","availableKudos":"4"}""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], 5, "Thanks"));

        Assert.That(error!.Message, Does.Contain("only 4").And.Contain("balance is the limit"));
        Assert.That(error.Message, Does.Not.Contain("1st (UTC)"), "waiting for the next month would not help");
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task GiveKudos_Leaves_The_Budget_To_Simoona_When_It_Does_Not_Report_One()
    {
        _fake.On("GET Kudos/GetSendKudosType", """{"id":1,"name":"Send","value":"1","type":2}""")
            .On("GET Kudos/GetUserKudosInformationById", """{"firstName":"Ona","lastName":"Onaite","remainingKudos":"4"}""")
            .On("POST Kudos/AddKudosLog", string.Empty);

        var result = Parse(await Tools().GiveKudos(["u1"], 500, "Thanks")).AsObject();

        Assert.That(Sent()[^1], Is.EqualTo("POST Kudos/AddKudosLog"));
        Assert.That(result["totalPoints"]!.GetValue<string>(), Is.EqualTo("500"));
        Assert.That(result.ContainsKey("leftToSendThisMonth"), Is.False);
    }

    [Test]
    public async Task GiveKudos_Stops_At_An_Unknown_Receiver_Before_Giving_Anything()
    {
        var simoona = new QueryAwareSimoona()
            .On("GET Kudos/GetSendKudosType", """{"id":1,"name":"Send","value":"1","type":2}""")
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("GET Kudos/GetUserKudosInformationById?id=u1", UserKudos)
            .On("GET Kudos/GetUserKudosInformationById?id=ghost", string.Empty, HttpStatusCode.InternalServerError)
            .On("POST Kudos/AddKudosLog", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => new KudosTools(simoona.Client).GiveKudos(["u1", "ghost"], 1, "Thanks"));

        Assert.That(error!.Message, Does.Contain("'ghost'").And.Contain("find_users"));
        Assert.That(simoona.Requests, Is.EqualTo(new[]
        {
            "GET Kudos/GetSendKudosType", "GET Kudos/GetUserKudosInformationById", "GET Kudos/GetUserKudosInformationById?id=u1",
            "GET Kudos/GetUserKudosInformationById?id=ghost",
        }));
    }

    [Test]
    public async Task GiveKudos_Explains_A_Missing_Send_Type()
    {
        _fake.On("GET Kudos/GetSendKudosType", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], 1, "Thanks"));

        Assert.That(error!.Message, Does.Contain("no Send kudos type"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task GiveKudos_Passes_On_Simoona_Refusing_A_Gift_To_Yourself()
    {
        _fake.On("GET Kudos/GetSendKudosType", """{"id":1,"value":"1","type":2}""")
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", """{"errorCode":302,"errorMessage":"Kudos receiver can not be a sender"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["me"], 1, "Me!"));

        Assert.That(error!.Message, Does.Contain("Kudos receiver can not be a sender"));
    }

    [Test]
    public async Task GiveKudos_Validates_Its_Arguments_Before_Calling_Simoona()
    {
        var tooMany = Enumerable.Range(1, KudosTools.MaxReceivers + 1).Select(i => $"u{i}").ToArray();

        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos([], 1, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(null!, 1, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["  "], 1, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(tooMany, 1, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], 0, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], KudosTools.MaxUnits + 1, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], 1, "   "));
        await Assert.ThrowsAsync<McpException>(() => Tools().GiveKudos(["u1"], 1, new string('x', KudosTools.MaxCommentLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- request_kudos ----------

    [Test]
    public async Task RequestKudos_Checks_The_Type_And_Receivers_Then_Files_It_Without_Ignored_Fields()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", string.Empty);

        var result = Parse(await Tools().RequestKudos(["u1"], 7, " Ran the retro ", multiplier: 2));

        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetKudosTypes", "GET Kudos/GetUserKudosInformationById", "POST Kudos/AddKudosLog" }));
        Assert.That(Query(1, "id"), Is.EqualTo(new[] { "u1" }));
        var body = Body(2);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "receivingUserIds", "pointsTypeId", "multiplyBy", "comment" }));
        Assert.That(body["receivingUserIds"]!.AsArray().Select(id => id!.GetValue<string>()), Is.EqualTo(new[] { "u1" }));
        Assert.That(body["pointsTypeId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["multiplyBy"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(body["comment"]!.GetValue<string>(), Is.EqualTo("Ran the retro"));

        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Pending"));
        Assert.That(result["type"]!.GetValue<string>(), Is.EqualTo("Help"));
        Assert.That(result["pointsPerReceiver"]!.GetValue<string>(), Is.EqualTo("20"));
        Assert.That(result["receivers"]![0]!["id"]!.GetValue<string>(), Is.EqualTo("u1"));
    }

    [Test]
    public async Task RequestKudos_Looks_Up_And_Files_Each_Receiver_Once_Trimmed()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", string.Empty);

        var result = Parse(await Tools().RequestKudos([" u1 ", "U1", "u2", "  "], 7, "Ran the retro"));

        Assert.That(Sent(), Is.EqualTo(new[]
        {
            "GET Kudos/GetKudosTypes", "GET Kudos/GetUserKudosInformationById", "GET Kudos/GetUserKudosInformationById", "POST Kudos/AddKudosLog",
        }));
        Assert.That(Query(1, "id"), Is.EqualTo(new[] { "u1" }));
        Assert.That(Query(2, "id"), Is.EqualTo(new[] { "u2" }));
        Assert.That(Body(3)["receivingUserIds"]!.AsArray().Select(id => id!.GetValue<string>()), Is.EqualTo(new[] { "u1", "u2" }));
        Assert.That(result["receivers"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "u1", "u2" }));
    }

    [TestCase(1, "give_kudos")]
    [TestCase(2, "cannot be requested")]
    [TestCase(4, "cannot be requested")]
    [TestCase(5, "cannot be requested")]
    [TestCase(99, "list_kudos_types")]
    public async Task RequestKudos_Refuses_Types_That_Are_Not_For_Requests(int kudosTypeId, string hint)
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], kudosTypeId, "Thanks"));

        Assert.That(error!.Message, Does.Contain(hint));
        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetKudosTypes" }));
    }

    [Test]
    public async Task RequestKudos_Accepts_The_Other_Type()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", string.Empty);

        await Tools().RequestKudos(["u1"], 3, "Thanks");

        Assert.That(Body(2)["pointsTypeId"]!.GetValue<int>(), Is.EqualTo(3));
    }

    [Test]
    public async Task RequestKudos_Refuses_An_Inactive_Type_To_Someone_Who_Is_Not_A_Kudos_Administrator()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes).On("GET Account/UserInfo", UserInfo);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 8, "Thanks"));

        Assert.That(error!.Message, Does.Contain("inactive"));
        Assert.That(Sent(), Is.EqualTo(new[] { "GET Kudos/GetKudosTypes", "GET Account/UserInfo" }));
    }

    [Test]
    public async Task RequestKudos_Lets_A_Kudos_Administrator_Use_An_Inactive_Type_And_Set_The_Points()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Account/UserInfo", AdminUserInfo)
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", string.Empty);

        var result = Parse(await Tools().RequestKudos(["u1"], 8, "Thanks", totalPointsPerReceiver: 50));

        Assert.That(Sent()[^1], Is.EqualTo("POST Kudos/AddKudosLog"));
        Assert.That(Body(_fake.Requests.Count - 1)["totalPointsPerReceiver"]!.GetValue<int>(), Is.EqualTo(50));
        Assert.That(result["pointsPerReceiver"]!.GetValue<string>(), Is.EqualTo("50"));
    }

    [Test]
    public async Task RequestKudos_Refuses_A_Point_Override_Simoona_Would_Silently_Ignore()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes).On("GET Account/UserInfo", UserInfo);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks", totalPointsPerReceiver: 50));

        Assert.That(error!.Message, Does.Contain("administrators only"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task RequestKudos_Explains_A_Refusal_That_Comes_Without_A_Message()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Kudos/GetUserKudosInformationById", UserKudos)
            .On("POST Kudos/AddKudosLog", """{"errorCode":303,"errorMessage":null}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks"));

        Assert.That(error!.Message, Does.Contain("kudos type 7").And.Contain("list_kudos_types"));
    }

    [Test]
    public async Task RequestKudos_Stops_At_An_Unknown_Receiver_Before_Filing_Anything()
    {
        _fake.On("GET Kudos/GetKudosTypes", KudosTypes)
            .On("GET Kudos/GetUserKudosInformationById", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["ghost"], 7, "Thanks"));

        Assert.That(error!.Message, Does.Contain("'ghost'").And.Contain("find_users"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task RequestKudos_Validates_Its_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos([], 7, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 0, "Thanks"));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks", multiplier: 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks", multiplier: KudosTools.MaxUnits + 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks", totalPointsPerReceiver: 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, "Thanks", totalPointsPerReceiver: KudosTools.MaxUnits + 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, ""));
        await Assert.ThrowsAsync<McpException>(() => Tools().RequestKudos(["u1"], 7, new string('x', KudosTools.MaxCommentLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- create_kudos_type ----------

    [Test]
    public async Task CreateKudosType_Sends_The_Form_Fields_And_Finds_The_New_Id()
    {
        _fake.On("POST Kudos/CreateType", string.Empty)
            .On("GET Kudos/GetKudosTypes", """
                [{"id":1,"name":"Send","value":"1","type":2,"isActive":true},
                 {"id":9,"name":"Mentoring","value":"15","type":1,"description":"Mentored a newcomer","isActive":true}]
                """);

        var result = Parse(await Tools().CreateKudosType("  Mentoring ", 15, "  Mentored a newcomer  "));

        Assert.That(Sent(), Is.EqualTo(new[] { "POST Kudos/CreateType", "GET Kudos/GetKudosTypes" }));
        var body = Body(0);
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "name", "multiplier", "description", "isActive" }));
        Assert.That(body["name"]!.GetValue<string>(), Is.EqualTo("Mentoring"));
        Assert.That(body["multiplier"]!.GetValue<int>(), Is.EqualTo(15));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Mentored a newcomer"));
        Assert.That(body["isActive"]!.GetValue<bool>(), Is.True);

        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(9));
        Assert.That(result["pointsPerUnit"]!.GetValue<string>(), Is.EqualTo("15"));
    }

    [Test]
    public async Task CreateKudosType_Sends_No_Description_When_Empty_And_Can_Create_It_Inactive()
    {
        _fake.On("POST Kudos/CreateType", string.Empty).On("GET Kudos/GetKudosTypes", "[]");

        var result = Parse(await Tools().CreateKudosType("Mentoring", 15, "   ", isActive: false));

        var body = Body(0);
        Assert.That(body["description"], Is.Null);
        Assert.That(body["isActive"]!.GetValue<bool>(), Is.False);
        Assert.That(result["id"], Is.Null);
        Assert.That(result["pointsPerUnit"]!.GetValue<string>(), Is.EqualTo("15"));
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_kudos_types"));
    }

    [Test]
    public async Task CreateKudosType_Reports_The_Type_As_Created_When_Looking_Up_Its_Id_Fails()
    {
        _fake.On("POST Kudos/CreateType", string.Empty).On("GET Kudos/GetKudosTypes", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateKudosType("Mentoring", 15));

        Assert.That(Sent(), Is.EqualTo(new[] { "POST Kudos/CreateType", "GET Kudos/GetKudosTypes" }));
        Assert.That(result["result"]!.GetValue<string>(), Is.EqualTo("Created kudos type Mentoring."));
        Assert.That(result["id"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_kudos_types").And.Contain("do not create it again"));
    }

    [Test]
    public async Task CreateKudosType_Passes_On_A_Duplicate_Name_And_Looks_Nothing_Up()
    {
        _fake.On("POST Kudos/CreateType", """{"errorCode":308,"errorMessage":"Kudos type name should be unique"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType("Help", 10));

        Assert.That(error!.Message, Does.Contain("should be unique"));
        Assert.That(Sent(), Is.EqualTo(new[] { "POST Kudos/CreateType" }));
    }

    [Test]
    public async Task CreateKudosType_Validates_Its_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType("  ", 10));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType(new string('x', KudosTools.MaxTypeNameLength + 1), 10));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType("Mentoring", 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType("Mentoring", KudosTools.MaxTypePointsPerUnit + 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateKudosType("Mentoring", 10, new string('x', KudosTools.MaxTypeDescriptionLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- get_kudos_basket ----------

    [Test]
    public async Task GetKudosBasket_Shows_The_Active_Basket()
    {
        _fake.On("GET KudosBasket/GetKudosBasketWidget", """{"title":"Charity","description":"For the shelter","kudosDonated":"340","kudosLogs":[{"id":1}]}""");

        var result = Parse(await Tools().GetKudosBasket()).AsObject();

        Assert.That(Sent(), Is.EqualTo(new[] { "GET KudosBasket/GetKudosBasketWidget" }));
        Assert.That(result.Select(p => p.Key), Is.EquivalentTo(new[] { "active", "title", "description", "kudosDonated" }));
        Assert.That(result["active"]!.GetValue<bool>(), Is.True);
        Assert.That(result["title"]!.GetValue<string>(), Is.EqualTo("Charity"));
        Assert.That(result["kudosDonated"]!.GetValue<string>(), Is.EqualTo("340"));
    }

    [Test]
    public async Task GetKudosBasket_Says_So_When_There_Is_None()
    {
        _fake.On("GET KudosBasket/GetKudosBasketWidget", string.Empty, HttpStatusCode.NoContent);

        var result = Parse(await Tools().GetKudosBasket());

        Assert.That(result["active"]!.GetValue<bool>(), Is.False);
        AssertOnlyGets();
    }

    // ---------- donate_to_kudos_basket ----------

    [Test]
    public async Task DonateToKudosBasket_Checks_The_Basket_Then_Sends_Only_The_Amount()
    {
        _fake.On("GET KudosBasket/GetKudosBasketWidget", """{"title":"Charity","description":"For the shelter","kudosDonated":"340"}""")
            .On("POST KudosBasket/MakeDonation", string.Empty);

        var result = Parse(await Tools().DonateToKudosBasket(5));

        Assert.That(Sent(), Is.EqualTo(new[] { "GET KudosBasket/GetKudosBasketWidget", "POST KudosBasket/MakeDonation" }));
        var body = Body(1);
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "donationAmount" }));
        Assert.That(body["donationAmount"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(result["basket"]!.GetValue<string>(), Is.EqualTo("Charity"));
        Assert.That(result["donated"]!.GetValue<string>(), Is.EqualTo("5"));
    }

    [Test]
    public async Task DonateToKudosBasket_Refuses_When_There_Is_No_Active_Basket()
    {
        _fake.On("GET KudosBasket/GetKudosBasketWidget", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().DonateToKudosBasket(5));

        Assert.That(error!.Message, Does.Contain("no active kudos basket"));
        Assert.That(Sent(), Is.EqualTo(new[] { "GET KudosBasket/GetKudosBasketWidget" }));
    }

    [Test]
    public async Task DonateToKudosBasket_Passes_On_A_Balance_That_Is_Too_Low()
    {
        _fake.On("GET KudosBasket/GetKudosBasketWidget", """{"title":"Charity","kudosDonated":"0"}""")
            .On("POST KudosBasket/MakeDonation", "\"You do not have enough kudos points\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().DonateToKudosBasket(500));

        Assert.That(error!.Message, Does.Contain("You do not have enough kudos points"));
    }

    [TestCase(0)]
    [TestCase(KudosTools.MaxUnits + 1)]
    public async Task DonateToKudosBasket_Refuses_An_Amount_Outside_The_Limits(int amount)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().DonateToKudosBasket(amount));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- annotations and catalog ----------

    [TestCase("get_kudos_balance", true, false, true, new[] { Permissions.Basic.Kudos })]
    [TestCase("list_kudos_types", true, false, true, new[] { Permissions.Basic.Kudos, Permissions.Admin.Kudos })]
    [TestCase("list_kudos_history", true, false, true, new[] { Permissions.Basic.Kudos })]
    [TestCase("list_recent_kudos", true, false, true, new[] { Permissions.Basic.Kudos })]
    [TestCase("get_kudos_leaderboard", true, false, true, new[] { Permissions.Basic.Kudos })]
    [TestCase("get_kudos_by_type", true, false, true, new[] { Permissions.Basic.Kudos })]
    [TestCase("give_kudos", false, true, false, new[] { Permissions.Basic.Kudos })]
    [TestCase("request_kudos", false, false, false, new[] { Permissions.Basic.Kudos })]
    [TestCase("create_kudos_type", false, false, false, new[] { Permissions.Admin.Kudos })]
    [TestCase("get_kudos_basket", true, false, true, new[] { Permissions.Basic.KudosBasket })]
    [TestCase("donate_to_kudos_basket", false, true, false, new[] { Permissions.Basic.KudosBasket })]
    public void Each_Kudos_Tool_Is_Annotated_And_Bound_To_Its_Permissions(string name, bool readOnly, bool destructive, bool idempotent, string[] permissions)
    {
        var tool = KudosCatalog().Single(t => t.Name == name);

        Assert.That(tool.Tool.ReadOnly, Is.EqualTo(readOnly));
        Assert.That(tool.Tool.Destructive, Is.EqualTo(destructive));
        Assert.That(tool.Tool.Idempotent, Is.EqualTo(idempotent));
        Assert.That(tool.Tool.OpenWorld, Is.False);
        Assert.That(tool.RequiredAnyOf, Is.EquivalentTo(permissions));
        Assert.That(tool.Area, Is.EqualTo("kudos"));
    }

    [Test]
    public void The_Kudos_Area_Holds_Exactly_The_Planned_Tools()
    {
        Assert.That(KudosCatalog().Select(t => t.Name), Is.EquivalentTo(AllKudosTools));
    }

    [Test]
    public void A_Read_Only_Token_Gets_Only_The_Kudos_Tools_That_Make_Get_Requests()
    {
        var identity = new SimoonaIdentity("u1", "ona", "Ona", "visma", [Permissions.Basic.Kudos, Permissions.Admin.Kudos, Permissions.Basic.KudosBasket], canWrite: false);

        var offered = ToolCatalog.AvailableTo(KudosCatalog(), identity).Select(t => t.Name);

        Assert.That(offered, Is.EquivalentTo(new[]
        {
            "get_kudos_balance", "list_kudos_types", "list_kudos_history", "list_recent_kudos", "get_kudos_leaderboard", "get_kudos_by_type", "get_kudos_basket",
        }));
    }

    private static List<ToolEntry> KudosCatalog()
    {
        return ToolCatalog.Discover(typeof(KudosTools).Assembly).Where(t => t.ToolType == typeof(KudosTools)).ToList();
    }

    private static string? UsableWith(JsonArray items, int id)
    {
        return items.Single(i => i!["id"]!.GetValue<int>() == id)!["usableWith"]!.GetValue<string>();
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private KudosTools Tools()
    {
        return new KudosTools(_fake.Client);
    }

    /// <summary>"METHOD path" of each request, in order.</summary>
    private List<string> Sent()
    {
        return _fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery.Split('?')[0]}").ToList();
    }

    /// <summary>Every value of a query parameter of the request at that index; repeated keys give several.</summary>
    private string[] Query(int index, string parameter)
    {
        var pathAndQuery = _fake.Requests[index].PathAndQuery;
        var start = pathAndQuery.IndexOf('?');
        var query = start < 0 ? string.Empty : pathAndQuery[(start + 1)..];

        return query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair[0] == parameter)
            .Select(pair => Uri.UnescapeDataString(pair[1]))
            .ToArray();
    }

    private JsonObject Body(int index)
    {
        return JsonNode.Parse(_fake.Requests[index].Body!)!.AsObject();
    }

    private void AssertOnlyGets()
    {
        Assert.That(_fake.Requests, Is.Not.Empty);
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Select(r => r.Body), Is.All.Null);
    }

    /// <summary>
    /// Answers by "METHOD path?query". FakeSimoona keys on the path alone, so it cannot answer the caller's own budget
    /// (GetUserKudosInformationById with no id) differently from a receiver lookup (?id=...).
    /// </summary>
    private sealed class QueryAwareSimoona : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _responses = new(StringComparer.Ordinal);

        /// <summary>"METHOD path?query" of each request, in order.</summary>
        public List<string> Requests { get; } = [];

        public SimoonaApiClient Client => new(new HttpClient(this) { BaseAddress = new Uri("https://simoona.test/api/") });

        public QueryAwareSimoona On(string methodAndPathAndQuery, string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            _responses[methodAndPathAndQuery] = (status, body);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = $"{request.Method} {request.RequestUri!.PathAndQuery["/api/".Length..]}";
            Requests.Add(key);

            var (status, body) = _responses.TryGetValue(key, out var canned) ? canned : (HttpStatusCode.NotFound, string.Empty);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
