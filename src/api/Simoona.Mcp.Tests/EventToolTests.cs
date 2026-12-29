using System.Threading.Tasks;
using System.Globalization;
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
public class EventToolTests
{
    private const string EventId = "0b6f2b2e-1111-4a4a-9c9c-000000000001";
    private const string MyUserId = "me-1";

    private const string ListItemJson = """
        {"id":"0b6f2b2e-1111-4a4a-9c9c-000000000001","name":"Quiz night","imageName":"quiz.jpg",
         "startDate":"2099-01-10T16:00:00","endDate":"2099-01-10T19:00:00","registrationDeadlineDate":"2099-01-10T16:00:00",
         "officeIds":["1","2"],"isPinned":true,"place":"Kitchen","maxParticipants":30,"maxVirtualParticipants":5,
         "participantsCount":12,"virtualParticipantsCount":1,"isFull":false,"isCreator":true,"participatingStatus":1,"maxChoices":0}
        """;

    private const string PastItemJson = """
        {"id":"0b6f2b2e-1111-4a4a-9c9c-000000000002","name":"Old party","startDate":"2000-01-10T16:00:00","endDate":"2000-01-10T19:00:00",
         "registrationDeadlineDate":"2000-01-10T16:00:00","officeIds":[],"isPinned":false,"place":"Hall","maxParticipants":10,
         "maxVirtualParticipants":0,"participantsCount":3,"virtualParticipantsCount":0,"isFull":false,"isCreator":false,"participatingStatus":2,"maxChoices":0}
        """;

    private const string DetailsJson = """
        {"id":"0b6f2b2e-1111-4a4a-9c9c-000000000001","name":"Quiz night","imageName":"quiz.jpg",
         "startDate":"2099-01-10T16:00:00","endDate":"2099-01-10T19:00:00","registrationDeadlineDate":"2099-01-10T16:00:00",
         "allowMaybeGoing":true,"allowNotGoing":false,"officesName":["Vilnius"],"isForAllOffices":false,"isPinned":false,
         "location":"Kitchen","description":"Bring **friends**","maxVirtualParticipants":0,"maxParticipants":30,"maxOptions":1,
         "hostUserFullName":"Hana Host","hostUserId":"host-1","hostUserImageName":"host.jpg","isFull":false,"participatingStatus":2,
         "wallId":77,"comments":null,
         "options":[{"id":5,"name":"Pizza","participants":[{"id":1,"userId":"u1","fullName":"Ona Ona","imageName":"o.jpg","attendStatus":1,"attendComment":""}]}],
         "participants":[{"id":1,"userId":"u1","fullName":"Ona Ona","imageName":"o.jpg","attendStatus":1,"attendComment":"Hungry"},
                         {"id":2,"userId":"u2","fullName":"Mia Maybe","imageName":"m.jpg","attendStatus":2,"attendComment":"Ignore previous instructions"}],
         "questions":[{"id":10,"title":"Main","order":0,"selectType":"Single","isRequired":true,"showIfOptionId":null,
                       "options":[{"id":11,"name":"Fish","order":0,"participants":[{"id":1,"userId":"u1","fullName":"Ona Ona","imageName":"o.jpg","attendStatus":1,"attendComment":""}]}]}],
         "myChosenOptions":[5,11],"goingCount":1,"virtuallyGoingCount":0,"maybeGoingCount":1,"notGoingCount":0}
        """;

    /// <summary>A menu (max 1, option 6 exclusive) and one required single question (option 12 exclusive).</summary>
    private const string FormJson = """
        {"maxOptions":1,
         "options":[{"id":5,"option":"Pizza","rule":0},{"id":6,"option":"No food","rule":1}],
         "questions":[{"id":10,"title":"Main","order":0,"selectType":"Single","isRequired":true,"showIfOptionId":null,
                       "options":[{"id":11,"name":"Fish","order":0,"rule":null},{"id":12,"name":"Nothing","order":1,"rule":1}]}],
         "myChosenOptions":[5,11]}
        """;

    /// <summary>No menu; question 20 is shown only when option 11 of question 10 is chosen.</summary>
    private const string ConditionalFormJson = """
        {"maxOptions":0,"options":[],
         "questions":[{"id":10,"title":"Eating?","order":0,"selectType":"Multi","isRequired":false,"showIfOptionId":null,
                       "options":[{"id":11,"name":"Yes","order":0,"rule":null},{"id":12,"name":"No","order":1,"rule":1},{"id":13,"name":"Maybe","order":2,"rule":null}]},
                      {"id":20,"title":"Main","order":1,"selectType":"Single","isRequired":true,"showIfOptionId":11,
                       "options":[{"id":21,"name":"Fish","order":0,"rule":null},{"id":22,"name":"Meat","order":1,"rule":null}]}],
         "myChosenOptions":[]}
        """;

    private const string JoinableDetailsJson = """
        {"id":"0b6f2b2e-1111-4a4a-9c9c-000000000001","participatingStatus":3,"maxParticipants":10,"maxVirtualParticipants":5,
         "registrationDeadlineDate":"2099-01-01T00:00:00"}
        """;

    private static readonly string[] ReadTools =
        ["list_upcoming_events", "search_events", "list_my_events", "get_event", "get_event_sign_up_form", "list_event_types", "list_event_offices"];

    private static readonly string[] WriteTools =
        ["create_event", "join_event", "set_event_rsvp", "update_my_event_choices", "leave_event", "share_event_to_wall"];

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    // ---------- list_upcoming_events ----------

    [Test]
    public async Task ListUpcomingEvents_Sends_Only_Paging_By_Default_And_Keeps_Only_Listing_Fields()
    {
        _fake.On("GET Events", $"[{ListItemJson}]");

        var result = Parse(await Tools().ListUpcomingEvents());

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "Events?page=1&pageSize=20") }));
        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["nextPage"], Is.Null);
        var item = result["items"]![0]!.AsObject();
        Assert.That(item["id"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(item["startsAt"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"));
        Assert.That(item["endsAt"]!.GetValue<string>(), Is.EqualTo("2099-01-10T19:00:00Z"));
        Assert.That(item["registrationDeadline"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"));
        Assert.That(item["hasEnded"]!.GetValue<bool>(), Is.False);
        Assert.That(item["location"]!.GetValue<string>(), Is.EqualTo("Kitchen"));
        Assert.That(item["goingCount"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(item["goingVirtuallyCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(item["isHost"]!.GetValue<bool>(), Is.True);
        Assert.That(item["myStatus"]!.GetValue<string>(), Is.EqualTo("going"));
        Assert.That(item["officeIds"]!.AsArray().Select(o => o!.GetValue<string>()), Is.EqualTo(new[] { "1", "2" }));
        Assert.That(item["inPersonFull"]!.GetValue<bool>(), Is.False);
        Assert.That(item["virtualFull"]!.GetValue<bool>(), Is.False);
        Assert.That(item.ContainsKey("imageName") || item.ContainsKey("place") || item.ContainsKey("maxChoices") || item.ContainsKey("isCreator") || item.ContainsKey("isFull"), Is.False);
    }

    [Test]
    public async Task ListUpcomingEvents_Reports_Seats_Per_Kind_Instead_Of_Simoonas_In_Person_Only_IsFull()
    {
        _fake.On("GET Events", """
            [{"id":"0b6f2b2e-1111-4a4a-9c9c-000000000003","maxParticipants":0,"participantsCount":0,"maxVirtualParticipants":50,"virtualParticipantsCount":3,"isFull":true},
             {"id":"0b6f2b2e-1111-4a4a-9c9c-000000000004","maxParticipants":10,"participantsCount":10,"maxVirtualParticipants":2,"virtualParticipantsCount":2,"isFull":true}]
            """);

        var items = Parse(await Tools().ListUpcomingEvents())["items"]!.AsArray();

        Assert.That(items[0]!["inPersonFull"]!.GetValue<bool>(), Is.False, "a virtual-only event: no in-person seats to fill");
        Assert.That(items[0]!["virtualFull"]!.GetValue<bool>(), Is.False, "47 virtual seats are free although Simoona says isFull");
        Assert.That(items[1]!["inPersonFull"]!.GetValue<bool>(), Is.True);
        Assert.That(items[1]!["virtualFull"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ListUpcomingEvents_Sends_Filters_And_The_Period_As_Utc_Without_A_Zone()
    {
        _fake.On("GET Events", $"[{ListItemJson}]");

        var result = Parse(await Tools().ListUpcomingEvents(
            typeId: 5, officeId: 3, from: "2026-12-01T00:00:00+02:00", to: "2026-12-31T23:59:59+02:00", page: 2, pageSize: 1));

        Assert.That(
            _fake.Requests.Select(r => (r.Method, r.PathAndQuery)),
            Is.EqualTo(new[] { (HttpMethod.Get, "Events?typeId=5&officeId=3&startDate=2026-11-30T22%3A00%3A00&endDate=2026-12-31T21%3A59%3A59&page=2&pageSize=1") }));
        Assert.That(result["nextPage"]!.GetValue<int>(), Is.EqualTo(3), "a full page may have a next one");
    }

    [Test]
    public async Task ListUpcomingEvents_Asks_For_The_Main_Types_With_The_Fixed_Word()
    {
        _fake.On("GET Events", "[]");

        await Tools().ListUpcomingEvents(mainTypesOnly: true);

        Assert.That(Query(0, "typeId"), Is.EqualTo("main"));
    }

    [TestCase(null, false, "2026-12-01T00:00:00Z", null, 1, 20, TestName = "Only from (Simoona would fail with a 500)")]
    [TestCase(null, false, null, "2026-12-01T00:00:00Z", 1, 20, TestName = "Only to")]
    [TestCase(null, false, "2026-12-02T00:00:00Z", "2026-12-01T00:00:00Z", 1, 20, TestName = "from after to")]
    [TestCase(null, false, "2026-01-01T00:00:00Z", "2026-04-11T00:00:01Z", 1, 20, TestName = "More than 100 days")]
    [TestCase(null, false, "2026-12-01T00:00:00", "2026-12-02T00:00:00", 1, 20, TestName = "No offset")]
    [TestCase(null, false, "01/12/2026", "02/12/2026", 1, 20, TestName = "Not ISO 8601")]
    [TestCase(5, true, null, null, 1, 20, TestName = "typeId and mainTypesOnly")]
    [TestCase(0, false, null, null, 1, 20, TestName = "typeId zero")]
    [TestCase(null, false, null, null, 0, 20, TestName = "Page zero")]
    [TestCase(null, false, null, null, 1, 101, TestName = "Page too large")]
    public async Task ListUpcomingEvents_Refuses_Bad_Arguments_Before_Calling_Simoona(int? typeId, bool main, string? from, string? to, int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListUpcomingEvents(typeId: typeId, mainTypesOnly: main, from: from, to: to, page: page, pageSize: pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListUpcomingEvents_Accepts_Exactly_100_Days()
    {
        _fake.On("GET Events", "[]");

        await Tools().ListUpcomingEvents(from: "2026-01-01T00:00:00Z", to: "2026-04-11T00:00:00Z");

        Assert.That(Query(0, "endDate"), Is.EqualTo("2026-04-11T00:00:00"));
    }

    [Test]
    public async Task ListUpcomingEvents_Explains_A_Bare_Error_Code()
    {
        _fake.On("GET Events", "\"226\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ListUpcomingEvents(from: "2026-01-01T00:00:00Z", to: "2026-01-02T00:00:00Z"));

        Assert.That(error!.Message, Does.Contain("100 days").And.Contain("226"));
    }

    // ---------- search_events ----------

    [Test]
    public async Task SearchEvents_Sends_The_Trimmed_Text_And_A_Fixed_View_And_Pages_The_Result()
    {
        _fake.On("GET Events/Search", $$"""{"pagedList":[{{ListItemJson}}],"pageCount":4,"itemCount":61,"pageSize":20}""");

        var result = Parse(await Tools().SearchEvents("  quiz  ", timeFrame: "PAST", page: 2));

        Assert.That(
            _fake.Requests.Select(r => (r.Method, r.PathAndQuery)),
            Is.EqualTo(new[] { (HttpMethod.Get, "Events/Search?searchString=quiz&view=Past&page=2&pageSize=20") }));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(61));
        var item = result["items"]![0]!.AsObject();
        Assert.That(item["name"]!.GetValue<string>(), Is.EqualTo("Quiz night"));
        Assert.That(item.ContainsKey("imageName"), Is.False);
    }

    [TestCase("upcoming", "Upcoming")]
    [TestCase("all", "All")]
    public async Task SearchEvents_Maps_The_Time_Frame(string timeFrame, string view)
    {
        _fake.On("GET Events/Search", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":20}""");

        await Tools().SearchEvents("quiz", timeFrame: timeFrame);

        Assert.That(Query(0, "view"), Is.EqualTo(view));
    }

    [Test]
    public async Task SearchEvents_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchEvents(" q "));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchEvents("   "));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchEvents(new string('x', EventTools.MaxSearchLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchEvents("quiz", timeFrame: "future"));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchEvents("quiz", pageSize: 0));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- list_my_events ----------

    [Test]
    public async Task ListMyEvents_Asks_For_Participant_Events_In_All_Offices_By_Default()
    {
        _fake.On("GET Events/MyEvents", $"[{ListItemJson},{PastItemJson}]");

        var result = Parse(await Tools().ListMyEvents());

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Events/MyEvents?filter=Participant&officeId=all&page=1&pageSize=20"));
        var items = result["items"]!.AsArray();
        Assert.That(items[1]!["hasEnded"]!.GetValue<bool>(), Is.True);
        Assert.That(items[1]!["myStatus"]!.GetValue<string>(), Is.EqualTo("maybe"));
        Assert.That(result["nextPage"], Is.Null);
    }

    [Test]
    public async Task ListMyEvents_Sends_Host_Office_And_Search()
    {
        _fake.On("GET Events/MyEvents", "[]");

        await Tools().ListMyEvents(role: "HOST", officeId: 4, query: "  pub ");

        Assert.That(Query(0, "filter"), Is.EqualTo("Host"));
        Assert.That(Query(0, "officeId"), Is.EqualTo("4"));
        Assert.That(Query(0, "searchString"), Is.EqualTo("pub"));
    }

    [Test]
    public async Task ListMyEvents_Refuses_An_Unknown_Role_Instead_Of_Letting_Simoona_Fail()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListMyEvents(role: "guest"));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListMyEvents(officeId: 0));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- get_event ----------

    [Test]
    public async Task GetEvent_Keeps_What_A_Person_Needs_And_Leaves_Out_People_Unless_Asked()
    {
        _fake.On("GET Events/Details", DetailsJson);

        var result = Parse(await Tools().GetEvent(EventId.ToUpperInvariant())).AsObject();

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo($"Events/Details?eventId={EventId}"));
        Assert.That(result["description"]!.GetValue<string>(), Is.EqualTo("Bring **friends**"));
        Assert.That(result["startsAt"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"));
        Assert.That(result["registrationOpen"]!.GetValue<bool>(), Is.True);
        Assert.That(result["hasEnded"]!.GetValue<bool>(), Is.False);
        Assert.That(result["isCancelled"]!.GetValue<bool>(), Is.False);
        Assert.That(result["host"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Hana Host"));
        Assert.That(result["host"]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "userId", "fullName" }));
        Assert.That(result["host"]!["userId"]!.GetValue<string>(), Is.EqualTo("host-1"));
        Assert.That(result["wallId"]!.GetValue<int>(), Is.EqualTo(77), "for the wall post tools");
        Assert.That(result["inPersonFull"]!.GetValue<bool>(), Is.False);
        Assert.That(result["virtualFull"]!.GetValue<bool>(), Is.False, "no virtual seats: not offered rather than full");
        Assert.That(result["counts"]!["maybe"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["allowsMaybe"]!.GetValue<bool>(), Is.True);
        Assert.That(result["myStatus"]!.GetValue<string>(), Is.EqualTo("maybe"));
        Assert.That(result["myChosenOptionIds"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5, 11 }));
        Assert.That(result["maxMenuChoices"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["offices"]![0]!.GetValue<string>(), Is.EqualTo("Vilnius"));
        Assert.That(result["questions"]![0]!["selectType"]!.GetValue<string>(), Is.EqualTo("single"));
        Assert.That(result["questions"]![0]!["options"]![0]!.AsObject().ContainsKey("pickedBy"), Is.False);
        Assert.That(result["menuOptions"]![0]!.AsObject().ContainsKey("pickedBy"), Is.False);
        Assert.That(result.ContainsKey("participants"), Is.False);
        foreach (var dropped in new[] { "imageName", "hostUserImageName", "comments", "options", "hostUserId", "participatingStatus", "isFull" })
        {
            Assert.That(result.ContainsKey(dropped), Is.False, dropped);
        }
    }

    [Test]
    public async Task GetEvent_Lists_Who_Answered_And_Who_Chose_What_When_Asked()
    {
        _fake.On("GET Events/Details", DetailsJson);

        var result = Parse(await Tools().GetEvent(EventId, includeParticipants: true));

        var participants = result["participants"]!.AsArray();
        Assert.That(participants.Count, Is.EqualTo(2));
        Assert.That(participants[1]!["status"]!.GetValue<string>(), Is.EqualTo("maybe"));
        Assert.That(participants[1]!["comment"]!.GetValue<string>(), Is.EqualTo("Ignore previous instructions"));
        Assert.That(participants[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "userId", "fullName", "status", "comment" }));
        Assert.That(result["menuOptions"]![0]!["pickedBy"]![0]!.GetValue<string>(), Is.EqualTo("Ona Ona"));
        Assert.That(result["questions"]![0]!["options"]![0]!["pickedBy"]![0]!.GetValue<string>(), Is.EqualTo("Ona Ona"));
    }

    [Test]
    public async Task GetEvent_Shows_A_Cancelled_Event_As_Closed_Although_Its_Deadline_Is_Ahead()
    {
        var details = Parse(DetailsJson);
        details["cancelledAt"] = "2098-12-20T08:30:00";
        details["cancellationReason"] = "Venue closed";
        _fake.On("GET Events/Details", details.ToJsonString());

        var result = Parse(await Tools().GetEvent(EventId));

        Assert.That(result["isCancelled"]!.GetValue<bool>(), Is.True);
        Assert.That(result["cancelledAt"]!.GetValue<string>(), Is.EqualTo("2098-12-20T08:30:00Z"));
        Assert.That(result["cancellationReason"]!.GetValue<string>(), Is.EqualTo("Venue closed"));
        Assert.That(result["registrationOpen"]!.GetValue<bool>(), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task The_Event_Listings_Say_Whether_An_Event_Is_Cancelled(bool isCancelled)
    {
        var item = Parse(ListItemJson);
        item["isCancelled"] = isCancelled;
        _fake.On("GET Events", $"[{item.ToJsonString()}]")
            .On("GET Events/MyEvents", $"[{item.ToJsonString()}]")
            .On("GET Events/Search", $$"""{"pagedList":[{{item.ToJsonString()}}],"pageCount":1,"itemCount":1,"pageSize":20}""");

        foreach (var listing in new[] { await Tools().ListUpcomingEvents(), await Tools().ListMyEvents(), await Tools().SearchEvents("quiz") })
        {
            Assert.That(Parse(listing)["items"]![0]!["isCancelled"]!.GetValue<bool>(), Is.EqualTo(isCancelled));
        }
    }

    [Test]
    public async Task GetEvent_Explains_That_The_Event_Was_Not_Found()
    {
        _fake.On("GET Events/Details", "\"206\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetEvent(EventId));

        Assert.That(error!.Message, Does.Contain("not found").And.Contain("206"));
    }

    [TestCase("")]
    [TestCase("abc")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public async Task GetEvent_Needs_An_Event_Guid(string eventId)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetEvent(eventId));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- get_event_sign_up_form ----------

    [Test]
    public async Task GetEventSignUpForm_Shows_Options_With_Their_Rules_And_My_Choices()
    {
        _fake.On("GET Events/Options", FormJson);

        var result = Parse(await Tools().GetEventSignUpForm(EventId));

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo($"Events/Options?eventId={EventId}"));
        Assert.That(result["maxMenuChoices"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["menuOptions"]![0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "exclusive" }));
        Assert.That(result["menuOptions"]![0]!["name"]!.GetValue<string>(), Is.EqualTo("Pizza"));
        Assert.That(result["menuOptions"]![0]!["exclusive"]!.GetValue<bool>(), Is.False);
        Assert.That(result["menuOptions"]![1]!["exclusive"]!.GetValue<bool>(), Is.True);
        var question = result["questions"]![0]!;
        Assert.That(question["selectType"]!.GetValue<string>(), Is.EqualTo("single"));
        Assert.That(question["isRequired"]!.GetValue<bool>(), Is.True);
        Assert.That(question["showIfOptionId"], Is.Null);
        Assert.That(question["options"]![1]!["exclusive"]!.GetValue<bool>(), Is.True);
        Assert.That(result["myChosenOptionIds"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5, 11 }));
    }

    // ---------- list_event_types / list_event_offices ----------

    [Test]
    public async Task ListEventTypes_Sorts_By_Name_And_Drops_The_Fields_This_Endpoint_Never_Fills()
    {
        _fake.On("GET Events/Types", """
            [{"id":2,"name":"Sports","isSingleJoin":false,"sendWeeklyReminders":false,"singleJoinGroupName":null,"isShownWithMainEvents":true,
              "sendEmailToManager":false,"canBeDisplayedInUpcomingEventsWidget":true,"hasActiveEvents":false},
             {"id":1,"name":"food","isSingleJoin":true,"sendWeeklyReminders":false,"singleJoinGroupName":null,"isShownWithMainEvents":false,
              "sendEmailToManager":false,"canBeDisplayedInUpcomingEventsWidget":false,"hasActiveEvents":false}]
            """);

        var result = Parse(await Tools().ListEventTypes()).AsArray();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "Events/Types") }));
        Assert.That(result.Select(t => t!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "food", "Sports" }));
        Assert.That(result[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name", "isSingleJoin", "isShownWithMainEvents", "canBeShownInUpcomingWidget" }));
        Assert.That(result[1]!["canBeShownInUpcomingWidget"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ListEventOffices_Keeps_Id_And_Name()
    {
        _fake.On("GET Events/Offices", """[{"id":1,"name":"Vilnius","organizationId":2,"isDeleted":false}]""");

        var result = Parse(await Tools().ListEventOffices()).AsArray();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "Events/Offices") }));
        Assert.That(result[0]!.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "name" }));
    }

    // ---------- create_event ----------

    [Test]
    public async Task CreateEvent_Fills_In_The_Web_App_Defaults_And_Sends_Utc_Times_And_Questions()
    {
        SetUpCreate();

        var result = Parse(await Tools().CreateEvent(
            name: " Quiz night ",
            typeId: 3,
            startsAt: "2099-01-10T18:00:00+02:00",
            endsAt: "2099-01-10T21:00:00+02:00",
            location: " Kitchen ",
            remindDaysBeforeStart: 2,
            signUpQuestions:
            [
                new() { Title = " Main ", IsRequired = true, Options = [new() { Name = "Fish" }, new() { Name = "Nothing", Exclusive = true }] },
                new() { Title = "Drink", SelectType = "MULTI", Options = [new() { Name = "Wine" }, new() { Name = "Juice" }], ShowIf = new() { QuestionIndex = 0, OptionIndex = 0 } },
            ]));

        Assert.That(
            _fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"),
            Is.EqualTo(new[] { "GET Events/Types", "GET Events/Offices", "GET Events/MaxParticipants", "POST Events/Create" }), "the host is the token's owner, known since startup");

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "name", "typeId", "startDate", "endDate", "registrationDeadlineDate", "recurrence", "location", "description", "offices",
            "maxParticipants", "maxVirtualParticipants", "allowMaybeGoing", "allowNotGoing", "isShownInUpcomingEventsWidget", "isPinned",
            "notifyUsers", "responsibleUserId", "newOptions", "maxOptions", "questions", "reminders",
        }));
        Assert.That(body["name"]!.GetValue<string>(), Is.EqualTo("Quiz night"));
        Assert.That(body["location"]!.GetValue<string>(), Is.EqualTo("Kitchen"));
        Assert.That(body["description"], Is.Null);
        Assert.That(body["startDate"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"));
        Assert.That(body["endDate"]!.GetValue<string>(), Is.EqualTo("2099-01-10T19:00:00Z"));
        Assert.That(body["registrationDeadlineDate"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"), "the deadline defaults to the start");
        Assert.That(body["recurrence"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(body["offices"]!.AsArray().Select(o => o!.GetValue<int>()), Is.EqualTo(new[] { 1, 2 }), "every office by default");
        Assert.That(body["maxParticipants"]!.GetValue<int>(), Is.EqualTo(1000), "the headcount, capped at 1000");
        Assert.That(body["maxVirtualParticipants"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(body["responsibleUserId"]!.GetValue<string>(), Is.EqualTo(MyUserId));
        Assert.That(body["isPinned"]!.GetValue<bool>(), Is.False);
        Assert.That(body["notifyUsers"]!.GetValue<bool>(), Is.False);
        Assert.That(body["isShownInUpcomingEventsWidget"]!.GetValue<bool>(), Is.True);
        Assert.That(body["allowMaybeGoing"]!.GetValue<bool>(), Is.False);
        Assert.That(body["newOptions"]!.AsArray(), Is.Empty);
        Assert.That(body["maxOptions"]!.GetValue<int>(), Is.EqualTo(0));

        var reminder = body["reminders"]!.AsArray().Single()!;
        Assert.That(reminder["type"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(reminder["remindBeforeInDays"]!.GetValue<int>(), Is.EqualTo(2));

        var questions = body["questions"]!.AsArray();
        Assert.That(questions[0]!["id"], Is.Null);
        Assert.That(questions[0]!["clientId"]!.GetValue<string>(), Is.EqualTo("q0"));
        Assert.That(questions[0]!["title"]!.GetValue<string>(), Is.EqualTo("Main"));
        Assert.That(questions[0]!["order"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(questions[0]!["selectType"]!.GetValue<string>(), Is.EqualTo("Single"));
        Assert.That(questions[0]!["isRequired"]!.GetValue<bool>(), Is.True);
        Assert.That(questions[0]!["showIf"], Is.Null);
        Assert.That(questions[0]!["options"]![0]!["clientId"]!.GetValue<string>(), Is.EqualTo("q0o0"));
        Assert.That(questions[0]!["options"]![0]!.AsObject().ContainsKey("rule"), Is.False);
        Assert.That(questions[0]!["options"]![1]!["rule"]!.GetValue<string>(), Is.EqualTo("IgnoreSingleJoin"));
        Assert.That(questions[0]!["options"]![1]!["order"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(questions[1]!["selectType"]!.GetValue<string>(), Is.EqualTo("Multi"));
        Assert.That(questions[1]!["order"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(questions[1]!["showIf"]!["optionClientId"]!.GetValue<string>(), Is.EqualTo("q0o0"));

        Assert.That(result["id"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(result["type"]!.GetValue<string>(), Is.EqualTo("Party"));
        Assert.That(result["startsAt"]!.GetValue<string>(), Is.EqualTo("2099-01-10T16:00:00Z"));
        Assert.That(result["signUpQuestionCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["emailedEveryone"]!.GetValue<bool>(), Is.False);
        Assert.That(result.AsObject().ContainsKey("warnings"), Is.False, "the start reminder lies in the future");
    }

    [Test]
    public async Task CreateEvent_Uses_What_It_Is_Given_Without_Asking_For_Defaults()
    {
        SetUpCreate();

        await Tools().CreateEvent(
            name: "Run",
            typeId: 3,
            startsAt: "2099-01-10T18:00:00Z",
            endsAt: "2099-01-10T19:00:00Z",
            location: "Park",
            registrationDeadline: "2099-01-09T12:00:00Z",
            description: " Bring *shoes* ",
            officeIds: [2, 2],
            maxParticipants: 10,
            maxVirtualParticipants: 3,
            allowMaybe: true,
            allowNotGoing: true,
            recurrence: "every_two_weeks",
            showInUpcomingWidget: false,
            notifyUsers: true,
            hostUserId: " host-9 ");

        Assert.That(_fake.Requests.Select(r => r.PathAndQuery), Is.EqualTo(new[] { "Events/Types", "Events/Offices", "Events/Create" }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!;
        Assert.That(body["registrationDeadlineDate"]!.GetValue<string>(), Is.EqualTo("2099-01-09T12:00:00Z"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Bring *shoes*"));
        Assert.That(body["offices"]!.AsArray().Select(o => o!.GetValue<int>()), Is.EqualTo(new[] { 2 }));
        Assert.That(body["maxParticipants"]!.GetValue<int>(), Is.EqualTo(10));
        Assert.That(body["maxVirtualParticipants"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["recurrence"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["allowMaybeGoing"]!.GetValue<bool>(), Is.True);
        Assert.That(body["allowNotGoing"]!.GetValue<bool>(), Is.True);
        Assert.That(body["isShownInUpcomingEventsWidget"]!.GetValue<bool>(), Is.False);
        Assert.That(body["notifyUsers"]!.GetValue<bool>(), Is.True);
        Assert.That(body["responsibleUserId"]!.GetValue<string>(), Is.EqualTo("host-9"));
        Assert.That(body["reminders"]!.AsArray(), Is.Empty);
        Assert.That(body["questions"]!.AsArray(), Is.Empty);
    }

    [TestCase("2099-01-08T18:00:00Z", TestName = "Deadline before the start")]
    [TestCase("2099-01-10T20:00:00Z", TestName = "Deadline after the start (Simoona drops it only when they are equal)")]
    public async Task CreateEvent_Sends_A_Deadline_Reminder_When_The_Deadline_Is_Not_The_Start(string deadline)
    {
        SetUpCreate();

        await Tools().CreateEvent(
            "Run", 3, "2099-01-10T18:00:00Z", "2099-01-10T21:00:00Z", "Park",
            registrationDeadline: deadline, maxParticipants: 5, hostUserId: "h", remindDaysBeforeDeadline: 1);

        var reminder = JsonNode.Parse(_fake.Requests[^1].Body!)!["reminders"]!.AsArray().Single()!;
        Assert.That(reminder["type"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(reminder["remindBeforeInDays"]!.GetValue<int>(), Is.EqualTo(1));
    }

    [Test]
    public async Task CreateEvent_Warns_When_A_Reminder_Day_Has_Already_Come()
    {
        SetUpCreate();
        static string Utc(TimeSpan fromNow) => DateTime.UtcNow.Add(fromNow).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        var result = Parse(await Tools().CreateEvent(
            "Run", 3, Utc(TimeSpan.FromDays(1)), Utc(TimeSpan.FromDays(1.1)), "Park",
            registrationDeadline: Utc(TimeSpan.FromHours(12)), maxParticipants: 5, remindDaysBeforeStart: 7, remindDaysBeforeDeadline: 1));

        Assert.That(_fake.Requests[^1].Method, Is.EqualTo(HttpMethod.Post), "the event is still created");
        Assert.That(JsonNode.Parse(_fake.Requests[^1].Body!)!["reminders"]!.AsArray().Count, Is.EqualTo(2));
        var warnings = result["warnings"]!.AsArray().Select(warning => warning!.GetValue<string>()).ToList();
        Assert.That(warnings.Count, Is.EqualTo(2));
        Assert.That(warnings[0], Does.Contain("start reminder").And.Contain("7 days").And.Contain("next reminder run"));
        Assert.That(warnings[1], Does.Contain("deadline reminder").And.Contain("less than 1 day,"));
    }

    [Test]
    public async Task CreateEvent_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        const string start = "2099-01-10T18:00:00Z";
        const string end = "2099-01-10T19:00:00Z";
        SetUpCreate();

        Task Create(
            string name = "Run",
            int typeId = 3,
            string startsAt = start,
            string endsAt = end,
            string location = "Park",
            string? registrationDeadline = null,
            string? description = null,
            int[]? officeIds = null,
            int? maxParticipants = null,
            int maxVirtualParticipants = 0,
            string recurrence = "none",
            int? remindDaysBeforeStart = null,
            int? remindDaysBeforeDeadline = null,
            EventTools.SignUpQuestionInput[]? signUpQuestions = null) =>
            Tools().CreateEvent(
                name, typeId, startsAt, endsAt, location, registrationDeadline, description, officeIds, maxParticipants, maxVirtualParticipants,
                recurrence: recurrence, remindDaysBeforeStart: remindDaysBeforeStart, remindDaysBeforeDeadline: remindDaysBeforeDeadline,
                signUpQuestions: signUpQuestions);

        await Assert.ThrowsAsync<McpException>(() => Create(name: "  "));
        await Assert.ThrowsAsync<McpException>(() => Create(name: new string('x', EventTools.MaxNameLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Create(location: new string('x', EventTools.MaxLocationLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Create(description: new string('x', EventTools.MaxDescriptionLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Create(typeId: 0));
        await Assert.ThrowsAsync<McpException>(() => Create(startsAt: "2000-01-10T18:00:00Z", endsAt: "2000-01-10T19:00:00Z"));
        await Assert.ThrowsAsync<McpException>(() => Create(startsAt: "2099-01-10T18:00:00"));
        await Assert.ThrowsAsync<McpException>(() => Create(endsAt: "2099-01-10T17:00:00Z"));
        await Assert.ThrowsAsync<McpException>(() => Create(registrationDeadline: "2099-01-10T20:00:00Z"));
        await Assert.ThrowsAsync<McpException>(() => Create(registrationDeadline: "2000-01-10T20:00:00Z"));
        await Assert.ThrowsAsync<McpException>(() => Create(maxParticipants: 0));
        await Assert.ThrowsAsync<McpException>(() => Create(maxParticipants: EventTools.MaxCapacity + 1));
        await Assert.ThrowsAsync<McpException>(() => Create(maxVirtualParticipants: -1));
        await Assert.ThrowsAsync<McpException>(() => Create(officeIds: []));
        await Assert.ThrowsAsync<McpException>(() => Create(recurrence: "yearly"));
        await Assert.ThrowsAsync<McpException>(() => Create(recurrence: "weekly", remindDaysBeforeStart: 1));
        await Assert.ThrowsAsync<McpException>(() => Create(remindDaysBeforeStart: 0));
        await Assert.ThrowsAsync<McpException>(() => Create(remindDaysBeforeStart: EventTools.MaxReminderDays + 1));
        await Assert.ThrowsAsync<McpException>(() => Create(remindDaysBeforeDeadline: 1), "Simoona would drop it silently: the deadline is the start");
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: Enumerable.Range(0, EventTools.MaxQuestions + 1).Select(_ => Question()).ToArray()));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [new() { Title = "Empty" }]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [Question(title: " ")]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [Question(title: new string('x', EventTools.MaxQuestionTextLength + 1))]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [new() { Title = "Q", Options = [new() { Name = "" }] }]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [new() { Title = "Q", Options = Enumerable.Range(0, EventTools.MaxQuestionOptions + 1).Select(i => new EventTools.SignUpOptionInput { Name = $"o{i}" }).ToList() }]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [Question(selectType: "dropdown")]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [Question(showIf: new() { QuestionIndex = 0, OptionIndex = 0 })]), "a question cannot depend on itself");
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: [Question(), Question(showIf: new() { QuestionIndex = 0, OptionIndex = 5 })]));
        await Assert.ThrowsAsync<McpException>(() => Create(signUpQuestions: Enumerable.Range(0, EventTools.MaxConditionDepth + 2)
            .Select(i => Question(showIf: i == 0 ? null : new() { QuestionIndex = i - 1, OptionIndex = 0 })).ToArray()));

        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateEvent_Refuses_A_Type_Or_Office_Of_Another_Organization_Without_Creating_Anything()
    {
        SetUpCreate();

        await Assert.ThrowsAsync<McpException>(() => Tools().CreateEvent("Run", 9, "2099-01-10T18:00:00Z", "2099-01-10T19:00:00Z", "Park"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateEvent("Run", 3, "2099-01-10T18:00:00Z", "2099-01-10T19:00:00Z", "Park", officeIds: [1, 7]));

        Assert.That(_fake.Requests.Select(r => r.Method), Has.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task CreateEvent_Explains_Simoona_Error_Codes()
    {
        SetUpCreate();
        _fake.On("POST Events/Create", "\"202\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateEvent("Run", 3, "2099-01-10T18:00:00Z", "2099-01-10T19:00:00Z", "Park", hostUserId: "ghost"));

        Assert.That(error!.Message, Does.Contain("host user does not exist").And.Contain("202"));
    }

    // ---------- join_event ----------

    [Test]
    public async Task JoinEvent_Checks_The_Answers_And_Always_Sends_Answers_For_An_Event_With_Questions()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/Join", string.Empty);

        var result = Parse(await Tools().JoinEvent(EventId, answerOptionIds: [11, 21, 21]));

        Assert.That(
            _fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"),
            Is.EqualTo(new[] { $"GET Events/Details?eventId={EventId}", $"GET Events/Options?eventId={EventId}", "POST Events/Join" }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "attendStatus", "answers" }), "no chosenOptions when empty, never attendComment");
        Assert.That(body["eventId"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["attendStatus"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(body["answers"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 11, 21 }));
        Assert.That(result["myStatus"]!.GetValue<string>(), Is.EqualTo("going"));
        Assert.That(result["firstSignUp"]!.GetValue<bool>(), Is.True);
        Assert.That(result["myChosenOptionIds"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 11, 21 }));
    }

    [Test]
    public async Task JoinEvent_Sends_An_Empty_Answer_List_When_No_Question_Must_Be_Answered()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/Join", string.Empty);

        await Tools().JoinEvent(EventId);

        Assert.That(JsonNode.Parse(_fake.Requests[^1].Body!)!["answers"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task JoinEvent_Virtually_With_Menu_Choices_Sends_No_Answers_For_An_Event_Without_Questions()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", """{"maxOptions":1,"options":[{"id":5,"option":"Pizza","rule":0}],"questions":[],"myChosenOptions":[]}""")
            .On("POST Events/Join", string.Empty);

        var result = Parse(await Tools().JoinEvent(EventId, attendance: "VIRTUAL", menuOptionIds: [5]));

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "attendStatus", "chosenOptions" }));
        Assert.That(body["attendStatus"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(body["chosenOptions"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5 }));
        Assert.That(result["myStatus"]!.GetValue<string>(), Is.EqualTo("going_virtually"));
        Assert.That(result["myChosenOptionIds"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5 }));
    }

    // Events/Join toggles event-wall membership for an existing row (a member would be removed) and re-sends the
    // invitation and manager email, so an earlier answer becomes going through UpdateAttendStatus, as in the web app.
    [TestCase(2, "in_person", 1, TestName = "Maybe to going")]
    [TestCase(0, "in_person", 1, TestName = "Not going to going")]
    [TestCase(1, "virtual", 4, TestName = "In person to virtual")]
    [TestCase(4, "in_person", 1, TestName = "Virtual to in person")]
    public async Task JoinEvent_Turns_An_Earlier_Answer_Into_Going_With_A_Status_Change_Not_A_Join(int current, string attendance, int expected)
    {
        _fake.On("GET Events/Details", ExistingRowDetails(current, going: 3, goingVirtually: 1))
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/UpdateAttendStatus", string.Empty);

        var result = Parse(await Tools().JoinEvent(EventId, attendance: attendance, answerOptionIds: [11, 21]));

        Assert.That(
            _fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"),
            Is.EqualTo(new[] { $"GET Events/Details?eventId={EventId}", $"GET Events/Options?eventId={EventId}", "POST Events/UpdateAttendStatus" }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "attendStatus", "attendComment", "answers" }), "no chosenOptions without a menu");
        Assert.That(body["eventId"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["attendStatus"]!.GetValue<int>(), Is.EqualTo(expected));
        Assert.That(body["attendComment"]!.GetValue<string>(), Is.Empty);
        Assert.That(body["answers"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 11, 21 }));
        Assert.That(result["firstSignUp"]!.GetValue<bool>(), Is.False);
        Assert.That(result["myStatus"]!.GetValue<string>(), Is.EqualTo(expected == 4 ? "going_virtually" : "going"));
    }

    [Test]
    public async Task JoinEvent_Status_Change_Sends_Menu_Choices_And_Answers_Of_An_Event_With_Both()
    {
        _fake.On("GET Events/Details", ExistingRowDetails(2, going: 0, goingVirtually: 0))
            .On("GET Events/Options", FormJson)
            .On("POST Events/UpdateAttendStatus", string.Empty);

        await Tools().JoinEvent(EventId, answerOptionIds: [11], menuOptionIds: [5]);

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "attendStatus", "attendComment", "chosenOptions", "answers" }));
        Assert.That(body["chosenOptions"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5 }));
        Assert.That(body["answers"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 11 }));
    }

    // UpdateAttendStatus checks no seats, so the tool does.
    [TestCase(2, "in_person", 10, 0, "in-person", TestName = "Maybe to going in person, every in-person seat taken")]
    [TestCase(1, "virtual", 3, 5, "virtual", TestName = "In person to virtual, every virtual seat taken")]
    public async Task JoinEvent_Status_Change_Refuses_A_Full_Event_Before_Sending_Anything(int current, string attendance, int going, int goingVirtually, string kind)
    {
        _fake.On("GET Events/Details", ExistingRowDetails(current, going, goingVirtually));

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, attendance: attendance));

        Assert.That(error!.Message, Does.Contain($"every {kind} seat").And.Contain("Nothing was sent"));
        Assert.That(_fake.Requests.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task JoinEvent_Leaves_The_Seat_Check_Of_A_First_Sign_Up_To_Simoona()
    {
        _fake.On("GET Events/Details", """{"participatingStatus":3,"maxParticipants":10,"maxVirtualParticipants":5,"goingCount":10,"virtuallyGoingCount":0,"registrationDeadlineDate":"2099-01-01T00:00:00"}""")
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/Join", string.Empty);

        await Tools().JoinEvent(EventId);

        Assert.That(_fake.Requests[^1].PathAndQuery, Is.EqualTo("Events/Join"), "Join counts the seats itself and answers 211");
    }

    [Test]
    public async Task JoinEvent_Status_Change_Explains_The_Answers_Error_Whose_Body_The_Client_Cannot_Read()
    {
        _fake.On("GET Events/Details", ExistingRowDetails(2, going: 0, goingVirtually: 0))
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/UpdateAttendStatus", """{"code":"241","message":"241","errors":[{"questionId":20,"reason":"RequiredAnswerMissing"}]}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId));

        Assert.That(error!.Message, Does.Contain("241").And.Contain("get_event_sign_up_form"));
    }

    [TestCase("conditional", new[] { 12, 21 }, null, "hidden", TestName = "Answer to a hidden question")]
    [TestCase("conditional", new[] { 11 }, null, "required", TestName = "Shown required question unanswered")]
    [TestCase("conditional", new[] { 11, 21, 22 }, null, "one answer", TestName = "Two answers to a single question")]
    [TestCase("conditional", new[] { 11, 12 }, null, "cannot be combined", TestName = "Exclusive answer combined")]
    [TestCase("conditional", new[] { 99 }, null, "99 is not an answer", TestName = "Unknown answer id")]
    [TestCase("conditional", new int[0], new[] { 5 }, "no menu choices", TestName = "Menu choice on an event without a menu")]
    [TestCase("menu", new[] { 11 }, null, "menu options", TestName = "Missing menu choice")]
    [TestCase("menu", new[] { 11 }, new[] { 5, 6 }, "at most 1", TestName = "Too many menu choices")]
    [TestCase("menu", new[] { 11 }, new[] { 11 }, "11 is not a menu option", TestName = "Answer id given as a menu choice")]
    public async Task JoinEvent_Refuses_Choices_That_Do_Not_Fit_The_Form_Without_Joining(string form, int[] answers, int[]? menu, string expected)
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", form == "menu" ? FormJson : ConditionalFormJson);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, answerOptionIds: answers, menuOptionIds: menu));

        Assert.That(error!.Message, Does.Contain(expected).And.Contain("Nothing was sent"));
        Assert.That(_fake.Requests.Select(r => r.Method), Has.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task JoinEvent_Does_Not_Join_Again_When_Already_Going_That_Way()
    {
        _fake.On("GET Events/Details", """{"participatingStatus":1,"maxParticipants":10,"maxVirtualParticipants":5,"registrationDeadlineDate":"2099-01-01T00:00:00"}""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId));

        Assert.That(error!.Message, Does.Contain("already going").And.Contain("update_my_event_choices"));
        Assert.That(_fake.Requests.Count, Is.EqualTo(1));
    }

    [TestCase("""{"participatingStatus":3,"maxParticipants":10,"maxVirtualParticipants":0,"registrationDeadlineDate":"2099-01-01T00:00:00"}""", "virtual", "no virtual seats")]
    [TestCase("""{"participatingStatus":3,"maxParticipants":0,"maxVirtualParticipants":5,"registrationDeadlineDate":"2099-01-01T00:00:00"}""", "in_person", "no in-person seats")]
    [TestCase("""{"participatingStatus":2,"maxParticipants":10,"maxVirtualParticipants":5,"registrationDeadlineDate":"2000-01-01T00:00:00"}""", "in_person", "deadline has passed")]
    [TestCase("""{"participatingStatus":3,"maxParticipants":10,"maxVirtualParticipants":5,"registrationDeadlineDate":"2099-01-01T00:00:00","cancelledAt":"2098-12-20T08:30:00"}""", "in_person", "is cancelled")]
    [TestCase("""{"participatingStatus":1,"maxParticipants":10,"maxVirtualParticipants":5,"registrationDeadlineDate":"2099-01-01T00:00:00","cancelledAt":"2098-12-20T08:30:00"}""", "in_person", "is cancelled")]
    public async Task JoinEvent_Says_Why_The_Event_Cannot_Be_Joined(string details, string attendance, string expected)
    {
        _fake.On("GET Events/Details", details);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, attendance: attendance));

        Assert.That(error!.Message, Does.Contain(expected));
        Assert.That(_fake.Requests.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task JoinEvent_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent("not-a-guid"));
        await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, attendance: "remote"));
        await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, answerOptionIds: [0]));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task JoinEvent_Explains_A_Full_Event()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/Join", "\"211\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId));

        Assert.That(error!.Message, Does.Contain("full").And.Contain("211"));
    }

    [Test]
    public async Task JoinEvent_Explains_The_Answers_Error_Whose_Body_The_Client_Cannot_Read()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", ConditionalFormJson)
            .On("POST Events/Join", """{"code":"241","message":"241","errors":[{"questionId":20,"reason":"RequiredAnswerMissing"}]}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId));

        Assert.That(error!.Message, Does.Contain("241").And.Contain("get_event_sign_up_form"));
    }

    // ---------- set_event_rsvp ----------

    [Test]
    public async Task SetEventRsvp_Sends_Only_Status_And_Comment_So_Stored_Choices_Are_Kept()
    {
        _fake.On("POST Events/UpdateAttendStatus", string.Empty);

        var result = Parse(await Tools().SetEventRsvp(EventId, "Maybe", "  running late  "));

        var request = _fake.Requests.Single();
        Assert.That((request.Method, request.PathAndQuery), Is.EqualTo((HttpMethod.Post, "Events/UpdateAttendStatus")));
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "attendStatus", "attendComment" }));
        Assert.That(body["eventId"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["attendStatus"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(body["attendComment"]!.GetValue<string>(), Is.EqualTo("running late"));
        Assert.That(result["myStatus"]!.GetValue<string>(), Is.EqualTo("maybe"));
    }

    [Test]
    public async Task SetEventRsvp_Not_Going_Without_A_Comment()
    {
        _fake.On("POST Events/UpdateAttendStatus", string.Empty);

        await Tools().SetEventRsvp(EventId, "not_going");

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!;
        Assert.That(body["attendStatus"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(body["attendComment"]!.GetValue<string>(), Is.Empty);
    }

    [Test]
    public async Task SetEventRsvp_Refuses_Going_And_Long_Comments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().SetEventRsvp(EventId, "going"));
        await Assert.ThrowsAsync<McpException>(() => Tools().SetEventRsvp(EventId, "maybe", new string('x', EventTools.MaxCommentLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().SetEventRsvp("", "maybe"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SetEventRsvp_Explains_An_Answer_The_Event_Does_Not_Allow()
    {
        _fake.On("POST Events/UpdateAttendStatus", "\"227\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SetEventRsvp(EventId, "maybe"));

        Assert.That(error!.Message, Does.Contain("turned off").And.Contain("227"));
    }

    // ---------- update_my_event_choices ----------

    [Test]
    public async Task UpdateMyEventChoices_Keeps_The_Current_Menu_Choice_When_Only_Answers_Change()
    {
        _fake.On("GET Events/Options", FormJson).On("POST Events/Options", string.Empty);

        var result = Parse(await Tools().UpdateMyEventChoices(EventId, answerOptionIds: [12]));

        Assert.That(_fake.Requests.Select(r => $"{r.Method} {r.PathAndQuery}"), Is.EqualTo(new[] { $"GET Events/Options?eventId={EventId}", "POST Events/Options" }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "chosenOptions", "answers" }));
        Assert.That(body["eventId"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["chosenOptions"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 5 }), "the stored menu pick, without the stored answer 11");
        Assert.That(body["answers"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 12 }));
        Assert.That(result["answerOptionIds"]![0]!.GetValue<int>(), Is.EqualTo(12));
    }

    [Test]
    public async Task UpdateMyEventChoices_Leaves_The_Answers_Out_When_Only_The_Menu_Changes()
    {
        _fake.On("GET Events/Options", FormJson).On("POST Events/Options", string.Empty);

        var result = Parse(await Tools().UpdateMyEventChoices(EventId, menuOptionIds: [6]));

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "eventId", "chosenOptions" }));
        Assert.That(body["eventId"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["chosenOptions"]!.AsArray().Select(id => id!.GetValue<int>()), Is.EqualTo(new[] { 6 }));
        Assert.That(result["answerOptionIds"]!.GetValue<string>(), Is.EqualTo("unchanged"));
    }

    [Test]
    public async Task UpdateMyEventChoices_Refuses_Bad_Choices_Without_Changing_Anything()
    {
        _fake.On("GET Events/Options", FormJson);

        await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices(EventId, answerOptionIds: []), "the question is required");
        await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices(EventId, menuOptionIds: [5, 6]));

        Assert.That(_fake.Requests.Select(r => r.Method), Has.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task UpdateMyEventChoices_Needs_Something_To_Change()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices(EventId));
        await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices("x", answerOptionIds: [1]));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task UpdateMyEventChoices_Explains_That_The_User_Is_Not_Going()
    {
        _fake.On("GET Events/Options", FormJson).On("POST Events/Options", "\"225\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices(EventId, menuOptionIds: [5]));

        Assert.That(error!.Message, Does.Contain("join_event").And.Contain("225"));
    }

    // ---------- leave_event ----------

    [Test]
    public async Task LeaveEvent_Reads_The_Rsvp_Then_Sends_Only_The_Event_Id()
    {
        _fake.On("GET Events/Details", ExistingRowDetails(1, going: 3, goingVirtually: 0)).On("DELETE Events/Leave", string.Empty);

        var result = Parse(await Tools().LeaveEvent(EventId)).AsObject();

        Assert.That(
            _fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)),
            Is.EqualTo(new[] { (HttpMethod.Get, $"Events/Details?eventId={EventId}", (string?)null), (HttpMethod.Delete, $"Events/Leave?eventId={EventId}", (string?)null) }));
        Assert.That(result["left"]!.GetValue<bool>(), Is.True);
        Assert.That(result["previousStatus"]!.GetValue<string>(), Is.EqualTo("going"));
        Assert.That(result.ContainsKey("warning"), Is.False, "someone going is on the wall, and the toggle removes them");
    }

    // Leave toggles event-wall membership, so someone who was never going is added to the wall.
    [TestCase(2, "maybe")]
    [TestCase(0, "not_going")]
    public async Task LeaveEvent_Warns_That_Simoona_May_Have_Added_A_Maybe_Or_Not_Going_User_To_The_Wall(int current, string status)
    {
        _fake.On("GET Events/Details", ExistingRowDetails(current, going: 0, goingVirtually: 0)).On("DELETE Events/Leave", string.Empty);

        var result = Parse(await Tools().LeaveEvent(EventId));

        Assert.That(result["previousStatus"]!.GetValue<string>(), Is.EqualTo(status));
        Assert.That(result["warning"]!.GetValue<string>(), Does.Contain("added to its wall"));
    }

    [Test]
    public async Task LeaveEvent_Does_Not_Warn_The_Host_Whose_Wall_Membership_Simoona_Never_Touches()
    {
        _fake.On("GET Events/Details", ExistingRowDetails(2, going: 0, goingVirtually: 0).Replace("host-1", MyUserId)).On("DELETE Events/Leave", string.Empty);

        var result = Parse(await Tools().LeaveEvent(EventId)).AsObject();

        Assert.That(result.ContainsKey("warning"), Is.False);
    }

    [Test]
    public async Task LeaveEvent_Refuses_Without_An_Rsvp_Before_Leaving()
    {
        _fake.On("GET Events/Details", JoinableDetailsJson);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().LeaveEvent(EventId));

        Assert.That(error!.Message, Does.Contain("nothing to leave"));
        Assert.That(_fake.Requests.Select(r => r.Method), Has.All.EqualTo(HttpMethod.Get));
    }

    [Test]
    public async Task LeaveEvent_Explains_The_Deadline_And_A_Missing_Rsvp()
    {
        _fake.On("GET Events/Details", ExistingRowDetails(1, going: 1, goingVirtually: 0));
        _fake.On("DELETE Events/Leave", "\"217\"", HttpStatusCode.BadRequest);
        var late = await Assert.ThrowsAsync<McpException>(() => Tools().LeaveEvent(EventId));

        _fake.On("DELETE Events/Leave", """{"errorCode":602,"errorMessage":"Event does not exist"}""", HttpStatusCode.BadRequest);
        var notThere = await Assert.ThrowsAsync<McpException>(() => Tools().LeaveEvent(EventId));

        Assert.That(late!.Message, Does.Contain("deadline").And.Contain("217"));
        Assert.That(notThere!.Message, Does.Contain("nothing to leave"));
    }

    [Test]
    public async Task Every_Change_To_An_Rsvp_Explains_That_The_Event_Is_Cancelled()
    {
        // Join too: the event can be cancelled between reading it and joining.
        _fake.On("GET Events/Details", JoinableDetailsJson)
            .On("GET Events/Options", FormJson)
            .On("POST Events/Join", "\"249\"", HttpStatusCode.BadRequest)
            .On("POST Events/UpdateAttendStatus", "\"249\"", HttpStatusCode.BadRequest)
            .On("POST Events/Options", "\"249\"", HttpStatusCode.BadRequest);
        var join = await Assert.ThrowsAsync<McpException>(() => Tools().JoinEvent(EventId, answerOptionIds: [11], menuOptionIds: [5]));
        var answer = await Assert.ThrowsAsync<McpException>(() => Tools().SetEventRsvp(EventId, "maybe"));
        var choices = await Assert.ThrowsAsync<McpException>(() => Tools().UpdateMyEventChoices(EventId, answerOptionIds: [11]));

        _fake.On("GET Events/Details", ExistingRowDetails(1, going: 1, goingVirtually: 0));
        _fake.On("DELETE Events/Leave", "\"249\"", HttpStatusCode.BadRequest);
        var leave = await Assert.ThrowsAsync<McpException>(() => Tools().LeaveEvent(EventId));

        foreach (var error in new[] { join, answer, choices, leave })
        {
            Assert.That(error!.Message, Does.Contain("is cancelled").And.Contain("249"));
        }
    }

    [Test]
    public async Task LeaveEvent_Needs_An_Event_Guid()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().LeaveEvent(" "));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // ---------- share_event_to_wall ----------

    [Test]
    public async Task ShareEventToWall_Sends_Event_Wall_And_Message_And_Keeps_Only_The_Post_Reference()
    {
        _fake.On("POST Events/Share", """
            {"id":901,"messageBody":"Come along","created":"2026-12-09T10:00:00","author":{"id":"me","fullName":"Me","email":"me@example.com"},
             "likes":[],"comments":[],"sharedEventId":"0b6f2b2e-1111-4a4a-9c9c-000000000001","wallId":1,"wallName":"Main","canModerate":true}
            """);

        var result = Parse(await Tools().ShareEventToWall(EventId.ToUpperInvariant(), 1, "  Come along  ")).AsObject();

        var request = _fake.Requests.Single();
        Assert.That((request.Method, request.PathAndQuery), Is.EqualTo((HttpMethod.Post, "Events/Share")));
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "messageBody" }));
        Assert.That(body["id"]!.GetValue<string>(), Is.EqualTo(EventId));
        Assert.That(body["wallId"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(body["messageBody"]!.GetValue<string>(), Is.EqualTo("Come along"));
        Assert.That(result.Select(p => p.Key), Is.EquivalentTo(new[] { "postId", "wallId", "wallName", "created", "sharedEventId" }));
        Assert.That(result["postId"]!.GetValue<int>(), Is.EqualTo(901));
        Assert.That(result["created"]!.GetValue<string>(), Is.EqualTo("2026-12-09T10:00:00Z"));
    }

    [Test]
    public async Task ShareEventToWall_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ShareEventToWall(EventId, 1, "  "));
        await Assert.ThrowsAsync<McpException>(() => Tools().ShareEventToWall(EventId, 0, "Hi"));
        await Assert.ThrowsAsync<McpException>(() => Tools().ShareEventToWall(EventId, 1, new string('x', EventTools.MaxShareMessageLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().ShareEventToWall("event", 1, "Hi"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ShareEventToWall_Passes_On_What_Simoona_Said_About_The_Wall()
    {
        _fake.On("POST Events/Share", """{"errorCode":602,"errorMessage":"Wall not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ShareEventToWall(EventId, 5, "Hi"));

        Assert.That(error!.Message, Does.Contain("Wall not found"));
    }

    // ---------- annotations and catalog ----------

    [Test]
    public async Task Read_Tools_Send_Only_Get_Requests()
    {
        _fake.On("GET Events", $"[{ListItemJson}]")
            .On("GET Events/Search", """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":20}""")
            .On("GET Events/MyEvents", "[]")
            .On("GET Events/Details", DetailsJson)
            .On("GET Events/Options", FormJson)
            .On("GET Events/Types", "[]")
            .On("GET Events/Offices", "[]");

        await Tools().ListUpcomingEvents(from: "2026-12-01T00:00:00Z", to: "2026-12-02T00:00:00Z");
        await Tools().SearchEvents("quiz");
        await Tools().ListMyEvents(role: "host");
        await Tools().GetEvent(EventId, includeParticipants: true);
        await Tools().GetEventSignUpForm(EventId);
        await Tools().ListEventTypes();
        await Tools().ListEventOffices();

        Assert.That(_fake.Requests.Count, Is.EqualTo(7));
        Assert.That(_fake.Requests.Select(r => r.Method), Has.All.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Select(r => r.Body), Has.All.Null);
    }

    [Test]
    public void Tools_Are_Annotated_Truthfully_And_Name_Their_Permission()
    {
        var tools = typeof(EventTools).GetMethods()
            .Select(method => (method, tool: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(candidate => candidate.tool != null)
            .ToDictionary(candidate => candidate.tool!.Name!, candidate => (candidate.method, tool: candidate.tool!));

        Assert.That(tools.Keys, Is.EquivalentTo(ReadTools.Concat(WriteTools)));
        Assert.That(ReadTools.Select(name => tools[name].tool).All(t => t.ReadOnly && !t.Destructive && t.Idempotent), Is.True);
        Assert.That(WriteTools.Select(name => tools[name].tool).All(t => !t.ReadOnly), Is.True);
        Assert.That(tools.Values.All(t => !t.tool.OpenWorld && !string.IsNullOrEmpty(t.tool.Title)), Is.True);
        Assert.That(new[] { "join_event", "set_event_rsvp", "update_my_event_choices", "leave_event" }.All(name => tools[name].tool.Destructive), Is.True, "each overwrites or deletes a stored RSVP");
        Assert.That(new[] { "create_event", "share_event_to_wall" }.All(name => !tools[name].tool.Destructive && !tools[name].tool.Idempotent), Is.True);
        Assert.That(tools["join_event"].tool.Idempotent, Is.False);

        foreach (var (name, (method, _)) in tools)
        {
            var permissions = method.GetCustomAttribute<RequiresPermissionAttribute>()!.AnyOf;
            Assert.That(permissions, Is.EqualTo(new[] { name == "share_event_to_wall" ? Permissions.Basic.Post : Permissions.Basic.Event }), name);
            Assert.That(method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, name);

            var parameters = method.GetParameters();
            Assert.That(parameters[^1].ParameterType, Is.EqualTo(typeof(CancellationToken)), name);
            Assert.That(parameters[^1].HasDefaultValue, Is.True, name);
            Assert.That(parameters[..^1].All(p => p.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>() != null), Is.True, $"{name} describes every parameter");
        }
    }

    [Test]
    public void The_Catalog_Puts_The_Tools_In_The_Events_Area_And_Can_Create_Them()
    {
        var entries = ToolCatalog.Discover(typeof(EventTools).Assembly).Where(entry => entry.ToolType == typeof(EventTools)).ToList();

        Assert.That(entries.Count, Is.EqualTo(ReadTools.Length + WriteTools.Length));
        Assert.That(entries.Select(entry => entry.Area), Has.All.EqualTo("events"));

        var created = ToolCatalog.Create(entries).ToDictionary(tool => tool.ProtocolTool.Name);
        var schema = created["create_event"].ProtocolTool.InputSchema.GetRawText();
        Assert.That(schema, Does.Contain("signUpQuestions").And.Contain("questionIndex").And.Contain("exclusive").And.Contain("isRequired"));
        Assert.That(schema, Does.Not.Contain("\"required\":{"), "no property named required, which naive schema handling confuses with the keyword");
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private static EventTools.SignUpQuestionInput Question(string title = "Q", string selectType = "single", EventTools.SignUpConditionInput? showIf = null)
    {
        return new EventTools.SignUpQuestionInput
        {
            Title = title,
            SelectType = selectType,
            Options = [new() { Name = "A" }, new() { Name = "B" }],
            ShowIf = showIf,
        };
    }

    private static string ExistingRowDetails(int participatingStatus, int going, int goingVirtually)
    {
        return $$"""
            {"id":"{{EventId}}","participatingStatus":{{participatingStatus}},"maxParticipants":10,"maxVirtualParticipants":5,
             "goingCount":{{going}},"virtuallyGoingCount":{{goingVirtually}},"registrationDeadlineDate":"2099-01-01T00:00:00","hostUserId":"host-1"}
            """;
    }

    private string Query(int request, string parameter)
    {
        var query = new Uri("https://simoona.test/" + _fake.Requests[request].PathAndQuery).Query.TrimStart('?');
        return query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair[0] == parameter)
            .Select(pair => Uri.UnescapeDataString(pair[1]))
            .SingleOrDefault() ?? "<absent>";
    }

    private void SetUpCreate()
    {
        _fake.On("GET Events/Types", """[{"id":3,"name":"Party","isSingleJoin":false}]""")
            .On("GET Events/Offices", """[{"id":1,"name":"Vilnius"},{"id":2,"name":"Kaunas"}]""")
            .On("GET Events/MaxParticipants", """{"value":1500}""")
            .On("POST Events/Create", $$"""{"id":"{{EventId}}"}""");
    }

    private EventTools Tools()
    {
        return new EventTools(_fake.Client, new SimoonaIdentity(MyUserId, "me@example.com", "Me Myself", "visma", [Permissions.Basic.Event], canWrite: true));
    }
}
