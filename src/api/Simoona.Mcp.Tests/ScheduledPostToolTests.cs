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
public class ScheduledPostToolTests
{
    private const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    // Times exactly as Simoona writes them: UTC with a Z, as many fraction digits as the value has.
    private const string FutureTime = "2099-01-02T07:00:00.1234567Z";
    private const string PastTime = "2000-01-01T08:30:00Z";

    // The same moments as the web app shows them, in Europe/Vilnius (winter, +02:00).
    private const string FutureTimeInVilnius = "2099-01-02T09:00:00+02:00";
    private const string PastTimeInVilnius = "2000-01-01T10:30:00+02:00";

    private const string UserToken = "@[Ona Ona](user:9f3e4c7a-1b2d-4e5f-8a9b-0c1d2e3f4a5b)";

    private static readonly string TwoPosts = $$"""
        [{"id":7,"wallId":3,"wallName":"Vilnius office","messageBody":"Pizza on Friday @[Ona Ona](user:9f3e4c7a-1b2d-4e5f-8a9b-0c1d2e3f4a5b)",
          "images":["picture-1.jpg","https://media.example.com/cat.gif"],"scheduledFor":"{{FutureTime}}","jobId":"42","authorId":"u1"},
         {"id":8,"wallId":5,"wallName":"Christmas party","messageBody":null,"images":["picture-2.jpg"],"scheduledFor":"{{PastTime}}"}]
        """;

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    [Test]
    public async Task ListMyScheduledPosts_Gets_Every_Wall_And_Keeps_Only_Listing_Fields()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts);

        var result = Parse(await Tools().ListMyScheduledPosts());

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Get, "ScheduledPost/List", (string?)null) }));
        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(2));

        var first = result["items"]![0]!.AsObject();
        Assert.That(first.Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "wallName", "messageBody", "scheduledFor", "scheduledForVilnius", "imageCount", "isDue" }));
        Assert.That(first["id"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(first["wallName"]!.GetValue<string>(), Is.EqualTo("Vilnius office"));
        Assert.That(first["messageBody"]!.GetValue<string>(), Does.StartWith("Pizza on Friday"));
        Assert.That(first["scheduledFor"]!.GetValue<string>(), Is.EqualTo(FutureTime));
        Assert.That(first["scheduledForVilnius"]!.GetValue<string>(), Is.EqualTo(FutureTimeInVilnius));
        Assert.That(first["imageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(first["isDue"]!.GetValue<bool>(), Is.False);

        var second = result["items"]![1]!.AsObject();
        Assert.That(second.ContainsKey("messageBody"), Is.False, "a null text is left out");
        Assert.That(second["imageCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(second["scheduledForVilnius"]!.GetValue<string>(), Is.EqualTo(PastTimeInVilnius));
        Assert.That(second["isDue"]!.GetValue<bool>(), Is.True, "its time has passed, so it is being published");
    }

    [Test]
    public async Task ListMyScheduledPosts_Shows_Each_Time_In_Vilnius_With_The_Offset_Of_That_Day()
    {
        // Summer time began at 01:00 UTC on Sunday 28 March 2027 and ends at 01:00 UTC on Sunday 31 October 2027.
        _fake.On("GET ScheduledPost/List", """
            [{"id":1,"wallId":3,"scheduledFor":"2027-03-28T00:59:59Z"},
             {"id":2,"wallId":3,"scheduledFor":"2027-03-29T06:00:00Z"},
             {"id":3,"wallId":3,"scheduledFor":"2027-10-31T00:30:00Z"},
             {"id":4,"wallId":3,"scheduledFor":"2027-10-31T01:30:00Z"}]
            """);

        var result = Parse(await Tools().ListMyScheduledPosts());

        Assert.That(result["items"]!.AsArray().Select(item => item!["scheduledForVilnius"]!.GetValue<string>()), Is.EqualTo(new[]
        {
            "2027-03-28T02:59:59+02:00",
            "2027-03-29T09:00:00+03:00",
            "2027-10-31T03:30:00+03:00",
            "2027-10-31T03:30:00+02:00",
        }));
    }

    [Test]
    public async Task ListMyScheduledPosts_Holds_10_Posts_A_Page_By_Default()
    {
        var posts = Enumerable.Range(1, 12).Select(id => $$"""{"id":{{id}},"wallId":3,"messageBody":"Post {{id}}","scheduledFor":"2099-01-01T00:00:00Z"}""");
        _fake.On("GET ScheduledPost/List", "[" + string.Join(",", posts) + "]");

        var result = Parse(await Tools().ListMyScheduledPosts());

        Assert.That(result["items"]!.AsArray(), Has.Count.EqualTo(10));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(12));
    }

    [Test]
    public async Task ListMyScheduledPosts_Filters_By_Wall()
    {
        _fake.On("GET ScheduledPost/List", "[]");

        var result = Parse(await Tools().ListMyScheduledPosts(wallId: 5));

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("ScheduledPost/List?wallId=5"));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(result["items"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task ListMyScheduledPosts_Pages_The_Unpaged_List_Itself()
    {
        _fake.On("GET ScheduledPost/List", """
            [{"id":1,"wallId":3,"scheduledFor":"2099-01-01T00:00:00Z"},
             {"id":2,"wallId":3,"scheduledFor":"2099-01-02T00:00:00Z"},
             {"id":3,"wallId":3,"scheduledFor":"2099-01-03T00:00:00Z"}]
            """);

        var second = Parse(await Tools().ListMyScheduledPosts(page: 2, pageSize: 2));
        var beyond = Parse(await Tools().ListMyScheduledPosts(page: int.MaxValue, pageSize: 100));

        Assert.That(second["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(second["itemCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(second["items"]!.AsArray().Select(item => item!["id"]!.GetValue<int>()), Is.EqualTo(new[] { 3 }));
        Assert.That(beyond["items"]!.AsArray(), Is.Empty);
        Assert.That(_fake.Requests.All(r => r.Method == HttpMethod.Get), Is.True);
    }

    [TestCase(0, 1, 20)]
    [TestCase(-3, 1, 20)]
    [TestCase(null, 0, 20)]
    [TestCase(null, 1, 0)]
    [TestCase(null, 1, 101)]
    public async Task ListMyScheduledPosts_Refuses_Bad_Arguments_Before_Calling_Simoona(int? wallId, int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListMyScheduledPosts(wallId, page, pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SchedulePost_Sends_Only_Wall_Text_And_The_Time_In_Utc()
    {
        _fake.On("POST ScheduledPost/Create", $$"""
            {"id":11,"wallId":3,"wallName":"Vilnius office","messageBody":"Pizza on Friday","images":[],"scheduledFor":"{{FutureTime}}"}
            """);
        var vilnius = InSeconds(DateTimeOffset.UtcNow.AddDays(2)).ToOffset(TimeSpan.FromHours(2));

        var result = Parse(await Tools().SchedulePost(3, "  Pizza on Friday  ", vilnius.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)));

        var request = _fake.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.PathAndQuery, Is.EqualTo("ScheduledPost/Create"));
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "wallId", "messageBody", "scheduledFor" }), "no images, userId or organizationId");
        Assert.That(body["wallId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(body["messageBody"]!.GetValue<string>(), Is.EqualTo("Pizza on Friday"));
        Assert.That(body["scheduledFor"]!.GetValue<string>(), Is.EqualTo(vilnius.UtcDateTime.ToString(UtcFormat, CultureInfo.InvariantCulture)));

        Assert.That(result.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "wallName", "scheduledFor", "scheduledForVilnius", "imageCount" }));
        Assert.That(result["id"]!.GetValue<int>(), Is.EqualTo(11));
        Assert.That(result["scheduledFor"]!.GetValue<string>(), Is.EqualTo(FutureTime));
        Assert.That(result["scheduledForVilnius"]!.GetValue<string>(), Is.EqualTo(FutureTimeInVilnius));
        Assert.That(result["imageCount"]!.GetValue<int>(), Is.EqualTo(0));
    }

    [Test]
    public async Task SchedulePost_Sends_Whole_Seconds_And_Accepts_A_Time_Without_Seconds()
    {
        _fake.On("POST ScheduledPost/Create", """{"id":11,"wallId":3,"wallName":"w","images":[],"scheduledFor":"2099-01-01T00:00:00Z"}""");
        var day = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(2)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var expected = DateTimeOffset.ParseExact(day + "T09:00:00+02:00", "yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

        await Tools().SchedulePost(3, "Hello", day + "T09:00:00.750+02:00");
        var withFraction = JsonNode.Parse(_fake.Requests[^1].Body!)!["scheduledFor"]!.GetValue<string>();
        await Tools().SchedulePost(3, "Hello", day + "T09:00+02:00");
        var withoutSeconds = JsonNode.Parse(_fake.Requests[^1].Body!)!["scheduledFor"]!.GetValue<string>();

        Assert.That(withFraction, Is.EqualTo(Utc(expected)).And.EndsWith("T07:00:00Z"), "the fraction is cut, not rounded");
        Assert.That(withoutSeconds, Is.EqualTo(Utc(expected)));
    }

    [Test]
    public async Task SchedulePost_Sends_Mention_Tokens_Unchanged_Up_To_The_Limit()
    {
        _fake.On("POST ScheduledPost/Create", """{"id":11,"wallId":3,"wallName":"w","images":[],"scheduledFor":"2099-01-01T00:00:00Z"}""");
        var text = "Party! @[Marketing](group:12) " + string.Join(" ", Enumerable.Repeat(UserToken, ScheduledPostTools.MaxMentions - 1));

        await Tools().SchedulePost(3, text, Utc(DateTimeOffset.UtcNow.AddDays(1)));

        Assert.That(JsonNode.Parse(_fake.Requests.Single().Body!)!["messageBody"]!.GetValue<string>(), Is.EqualTo(text));
    }

    [TestCase("Hi @[Ona Ona](user:12345)", "will not recognise")]
    [TestCase("Hi @[Ona Ona](User:9f3e4c7a-1b2d-4e5f-8a9b-0c1d2e3f4a5b)", "will not recognise")]
    [TestCase("Hi @[](user:9f3e4c7a-1b2d-4e5f-8a9b-0c1d2e3f4a5b)", "will not recognise")]
    [TestCase("Hi @[Marketing](group:team)", "will not recognise")]
    [TestCase("Hi @[Marketing](group: 12)", "will not recognise")]
    public async Task SchedulePost_Refuses_A_Malformed_Mention_Before_Calling_Simoona(string messageBody, string expected)
    {
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(3, messageBody, Utc(DateTimeOffset.UtcNow.AddDays(1))));

        Assert.That(error!.Message, Does.Contain(expected).And.Contain("find_mention_targets"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SchedulePost_Refuses_More_Mentions_Than_Simoona_Notifies()
    {
        var text = string.Join(" ", Enumerable.Repeat(UserToken, ScheduledPostTools.MaxMentions + 1));

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(3, text, Utc(DateTimeOffset.UtcNow.AddDays(1))));

        Assert.That(error!.Message, Does.Contain($"{ScheduledPostTools.MaxMentions + 1} mentions"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task A_Us_Style_Date_Is_Read_By_The_Lenient_Parser_So_Only_The_Iso_Check_Stops_It()
    {
        var usStyle = UsStyle(DateTimeOffset.UtcNow.AddDays(30));

        Assert.That(ToolArgs.Moment(usStyle, "scheduledFor"), Is.Not.Null, "without the ISO check this would be scheduled");
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(3, "Hello", usStyle));

        Assert.That(error!.Message, Does.Contain("ISO 8601"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SchedulePost_Accepts_Text_Of_Exactly_The_Maximum_Length()
    {
        _fake.On("POST ScheduledPost/Create", """{"id":11,"wallId":3,"wallName":"w","images":[],"scheduledFor":"2099-01-01T00:00:00Z"}""");
        var text = new string('x', ScheduledPostTools.MaxMessageLength);

        await Tools().SchedulePost(3, $" {text} ", Utc(DateTimeOffset.UtcNow.AddHours(3)));

        Assert.That(JsonNode.Parse(_fake.Requests.Single().Body!)!["messageBody"]!.GetValue<string>(), Is.EqualTo(text));
    }

    [TestCaseSource(nameof(BadSchedules))]
    public async Task SchedulePost_Refuses_Bad_Arguments_Before_Calling_Simoona(int wallId, string messageBody, string scheduledFor)
    {
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(wallId, messageBody, scheduledFor));

        Assert.That(error!.Message, Is.Not.Empty);
        Assert.That(_fake.Requests, Is.Empty);
    }

    [TestCase("")]
    [TestCase("""{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.4","title":"Forbidden","status":403,"traceId":"00-1"}""")]
    public async Task SchedulePost_Explains_A_Plain_403_As_The_Wall_Type_Rule(string body)
    {
        _fake.On("POST ScheduledPost/Create", body, HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(1, "Hello", Utc(DateTimeOffset.UtcNow.AddDays(1))));

        Assert.That(error!.Message, Does.Contain("HTTP 403").And.Contain("only on event and poll walls"));
    }

    [Test]
    public async Task SchedulePost_Passes_On_A_403_That_Has_Its_Own_Message()
    {
        _fake.On("POST ScheduledPost/Create", """{"errorCode":2204,"errorMessage":"This personal access token is read-only"}""", HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(1, "Hello", Utc(DateTimeOffset.UtcNow.AddDays(1))));

        Assert.That(error!.Message, Does.Contain("read-only").And.Not.Contain("event and poll walls"));
    }

    [Test]
    public async Task SchedulePost_Passes_On_Simoona_Validation_Errors()
    {
        _fake.On("POST ScheduledPost/Create", """{"errorCode":602,"errorMessage":"Wall not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().SchedulePost(999, "Hello", Utc(DateTimeOffset.UtcNow.AddDays(1))));

        Assert.That(error!.Message, Does.Contain("Wall not found"));
    }

    [Test]
    public async Task UpdateScheduledPost_Changes_The_Text_And_Sends_Back_The_Images_And_The_Exact_Time()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts)
            .On("PUT ScheduledPost/Edit", $$"""
                {"id":7,"wallId":3,"wallName":"Vilnius office","messageBody":"Pizza on Thursday","images":["picture-1.jpg","https://media.example.com/cat.gif"],"scheduledFor":"{{FutureTime}}"}
                """);

        var result = Parse(await Tools().UpdateScheduledPost(7, messageBody: "  Pizza on Thursday "));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "ScheduledPost/List"),
            (HttpMethod.Put, "ScheduledPost/Edit"),
        }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "id", "messageBody", "images", "scheduledFor" }), "no userId or organizationId");
        Assert.That(body["id"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["messageBody"]!.GetValue<string>(), Is.EqualTo("Pizza on Thursday"));
        Assert.That(body["images"]!.AsArray().Select(image => image!.GetValue<string>()), Is.EqualTo(new[] { "picture-1.jpg", "https://media.example.com/cat.gif" }));
        Assert.That(body["scheduledFor"]!.GetValue<string>(), Is.EqualTo(FutureTime), "an unchanged time must not count as a reschedule");

        Assert.That(result.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "wallName", "scheduledFor", "scheduledForVilnius", "imageCount" }));
        Assert.That(result["scheduledForVilnius"]!.GetValue<string>(), Is.EqualTo(FutureTimeInVilnius));
        Assert.That(result["imageCount"]!.GetValue<int>(), Is.EqualTo(2));
    }

    [Test]
    public async Task UpdateScheduledPost_Moves_The_Time_And_Keeps_The_Text()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts)
            .On("PUT ScheduledPost/Edit", """{"id":7,"wallId":3,"wallName":"Vilnius office","images":[],"scheduledFor":"2099-01-01T00:00:00Z"}""");
        var later = InSeconds(DateTimeOffset.UtcNow.AddDays(10)).ToOffset(TimeSpan.FromHours(3));

        await Tools().UpdateScheduledPost(7, scheduledFor: later.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));

        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!;
        Assert.That(body["messageBody"]!.GetValue<string>(), Does.StartWith("Pizza on Friday @[Ona Ona](user:"));
        Assert.That(body["images"]!.AsArray().Count, Is.EqualTo(2));
        Assert.That(body["scheduledFor"]!.GetValue<string>(), Is.EqualTo(later.UtcDateTime.ToString(UtcFormat, CultureInfo.InvariantCulture)));
    }

    [Test]
    public async Task UpdateScheduledPost_Keeps_A_Missing_Text_And_Sends_No_Images_When_There_Are_None()
    {
        _fake.On("GET ScheduledPost/List", $$"""
                [{"id":8,"wallId":5,"wallName":"Christmas party","messageBody":null,"images":["picture-2.jpg"],"scheduledFor":"{{FutureTime}}"},
                 {"id":9,"wallId":5,"wallName":"Christmas party","messageBody":"Bring a gift","images":[],"scheduledFor":"{{FutureTime}}"}]
                """)
            .On("PUT ScheduledPost/Edit", """{"id":8,"wallId":5,"wallName":"Christmas party","images":["picture-2.jpg"],"scheduledFor":"2099-01-01T00:00:00Z"}""");

        await Tools().UpdateScheduledPost(8, scheduledFor: Utc(DateTimeOffset.UtcNow.AddDays(1)));
        var imageOnly = JsonNode.Parse(_fake.Requests[^1].Body!)!;
        await Tools().UpdateScheduledPost(9, messageBody: "Bring a small gift");
        var textOnly = JsonNode.Parse(_fake.Requests[^1].Body!)!;

        Assert.That(imageOnly["messageBody"], Is.Null);
        Assert.That(imageOnly["images"]!.AsArray().Select(image => image!.GetValue<string>()), Is.EqualTo(new[] { "picture-2.jpg" }));
        Assert.That(textOnly.AsObject().ContainsKey("images"), Is.True);
        Assert.That(textOnly["images"], Is.Null);
    }

    [Test]
    public async Task UpdateScheduledPost_Changes_Nothing_When_The_Post_Is_Not_Pending()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().UpdateScheduledPost(70, messageBody: "Hello"));

        Assert.That(error!.Message, Does.Contain("no pending scheduled post with id 70").And.Contain("its wall was deleted"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [TestCaseSource(nameof(BadUpdates))]
    public async Task UpdateScheduledPost_Refuses_Bad_Arguments_Before_Calling_Simoona(int id, string? messageBody, string? scheduledFor)
    {
        _fake.On("GET ScheduledPost/List", TwoPosts);

        await Assert.ThrowsAsync<McpException>(() => Tools().UpdateScheduledPost(id, messageBody, scheduledFor));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task UpdateScheduledPost_Passes_On_A_Conflict_With_The_Publisher()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts)
            .On("PUT ScheduledPost/Edit", """{"errorCode":603,"errorMessage":"The scheduled post was changed or published in the meantime"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().UpdateScheduledPost(7, messageBody: "Hello"));

        Assert.That(error!.Message, Does.Contain("changed or published in the meantime"));
    }

    [Test]
    public async Task CancelScheduledPost_Deletes_By_Id_And_Says_What_Was_Cancelled()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts).On("DELETE ScheduledPost/Delete", string.Empty);

        var result = Parse(await Tools().CancelScheduledPost(7));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "ScheduledPost/List", (string?)null),
            (HttpMethod.Delete, "ScheduledPost/Delete?id=7", (string?)null),
        }));
        Assert.That(result.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "wallName", "scheduledFor", "scheduledForVilnius", "cancelled" }));
        Assert.That(result["cancelled"]!.GetValue<bool>(), Is.True);
        Assert.That(result["wallName"]!.GetValue<string>(), Is.EqualTo("Vilnius office"));
        Assert.That(result["scheduledFor"]!.GetValue<string>(), Is.EqualTo(FutureTime));
        Assert.That(result["scheduledForVilnius"]!.GetValue<string>(), Is.EqualTo(FutureTimeInVilnius));
    }

    [Test]
    public async Task CancelScheduledPost_Deletes_Nothing_When_The_Post_Is_Not_Pending()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts).On("DELETE ScheduledPost/Delete", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CancelScheduledPost(70));

        Assert.That(error!.Message, Does.Contain("published or cancelled already"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task CancelScheduledPost_Passes_On_Losing_A_Race_With_The_Publisher()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts)
            .On("DELETE ScheduledPost/Delete", """{"errorCode":602,"errorMessage":"Scheduled post not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CancelScheduledPost(8));

        Assert.That(error!.Message, Does.Contain("Scheduled post not found"));
    }

    [Test]
    public async Task PublishScheduledPostNow_Sends_The_Id_Without_A_Body_And_Says_Where_It_Went()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts).On("POST ScheduledPost/SendNow", string.Empty);

        var result = Parse(await Tools().PublishScheduledPostNow(7));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "ScheduledPost/List", (string?)null),
            (HttpMethod.Post, "ScheduledPost/SendNow?id=7", (string?)null),
        }));
        Assert.That(result.AsObject().Select(p => p.Key), Is.EquivalentTo(new[] { "id", "wallId", "wallName", "published" }));
        Assert.That(result["published"]!.GetValue<bool>(), Is.True);
        Assert.That(result["wallId"]!.GetValue<int>(), Is.EqualTo(3));
    }

    [Test]
    public async Task PublishScheduledPostNow_Publishes_Nothing_When_The_Post_Is_Not_Pending()
    {
        _fake.On("GET ScheduledPost/List", "[]").On("POST ScheduledPost/SendNow", string.Empty);

        await Assert.ThrowsAsync<McpException>(() => Tools().PublishScheduledPostNow(7));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task PublishScheduledPostNow_Passes_On_A_Deleted_Wall()
    {
        _fake.On("GET ScheduledPost/List", TwoPosts)
            .On("POST ScheduledPost/SendNow", """{"errorCode":602,"errorMessage":"Wall not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().PublishScheduledPostNow(7));

        Assert.That(error!.Message, Does.Contain("Wall not found"));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public async Task Cancel_And_Publish_Refuse_A_Bad_Id_Before_Calling_Simoona(int id)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CancelScheduledPost(id));
        await Assert.ThrowsAsync<McpException>(() => Tools().PublishScheduledPostNow(id));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public void Only_The_Listing_Is_Read_Only_And_Every_Tool_Needs_Post_Or_Event_Basic()
    {
        var tools = ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly).Where(t => t.ToolType == typeof(ScheduledPostTools)).ToList();

        Assert.That(tools.Select(t => t.Name), Is.EquivalentTo(new[]
        {
            "list_my_scheduled_posts", "schedule_post", "update_scheduled_post", "cancel_scheduled_post", "publish_scheduled_post_now",
        }));
        Assert.That(tools.All(t => t.Area == "posts" && !t.Tool.OpenWorld), Is.True);
        Assert.That(tools.All(t => t.RequiredAnyOf.SequenceEqual(new[] { Permissions.Basic.Post, Permissions.Basic.Event })), Is.True);
        Assert.That(tools.Where(t => t.Tool.ReadOnly).Select(t => t.Name), Is.EqualTo(new[] { "list_my_scheduled_posts" }));

        // One-shot transitions are not idempotent, as approve_kudos and confirm_user: a repeat is refused, not repeated.
        var hints = tools.ToDictionary(t => t.Name, t => (t.Tool.ReadOnly, t.Tool.Destructive, t.Tool.Idempotent));
        Assert.That(hints, Is.EquivalentTo(new Dictionary<string, (bool ReadOnly, bool Destructive, bool Idempotent)>
        {
            ["list_my_scheduled_posts"] = (true, false, true),
            ["schedule_post"] = (false, false, false),
            ["update_scheduled_post"] = (false, true, true),
            ["cancel_scheduled_post"] = (false, true, false),
            ["publish_scheduled_post_now"] = (false, true, false),
        }));
    }

    [Test]
    public void Every_Tool_And_Parameter_Is_Described_And_Takes_A_Cancellation_Token_Last()
    {
        var methods = typeof(ScheduledPostTools).GetMethods().Where(m => m.GetCustomAttribute<McpServerToolAttribute>() != null).ToList();

        Assert.That(methods, Has.Count.EqualTo(5));
        foreach (var method in methods)
        {
            var parameters = method.GetParameters();
            Assert.That(method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, method.Name);
            Assert.That(parameters[^1].ParameterType, Is.EqualTo(typeof(CancellationToken)), method.Name);
            Assert.That(parameters[^1].HasDefaultValue, Is.True, method.Name);
            Assert.That(
                parameters[..^1].All(p => p.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>() != null),
                Is.True,
                method.Name);
        }
    }

    private static IEnumerable<TestCaseData> BadSchedules()
    {
        var tomorrow = Utc(DateTimeOffset.UtcNow.AddDays(1));
        yield return new TestCaseData(0, "Hello", tomorrow).SetName("wall id 0");
        yield return new TestCaseData(-2, "Hello", tomorrow).SetName("negative wall id");
        yield return new TestCaseData(3, "", tomorrow).SetName("empty text");
        yield return new TestCaseData(3, " \n ", tomorrow).SetName("whitespace text");
        yield return new TestCaseData(3, new string('x', ScheduledPostTools.MaxMessageLength + 1), tomorrow).SetName("text too long");
        yield return new TestCaseData(3, "Hello", "").SetName("no time");
        yield return new TestCaseData(3, "Hello", "2099-12-24T09:00").SetName("time without offset");
        yield return new TestCaseData(3, "Hello", "next Monday 9:00 +02:00").SetName("time not ISO");
        yield return new TestCaseData(3, "Hello", UsStyle(DateTimeOffset.UtcNow.AddDays(30))).SetName("time in US date order");
        yield return new TestCaseData(3, "Hello", DateTimeOffset.UtcNow.AddDays(30).ToString("MMM d yyyy H:mm '+02:00'", CultureInfo.InvariantCulture)).SetName("time with a month name");
        yield return new TestCaseData(3, "Hello", "02/01/2027 09:00 +02:00").SetName("time 02/01/2027 09:00 +02:00");
        yield return new TestCaseData(3, "Hello", "2026-02-30T09:00:00Z").SetName("date that does not exist");
        yield return new TestCaseData(3, "Hello", Utc(DateTimeOffset.UtcNow.AddMinutes(-5))).SetName("time in the past");
        yield return new TestCaseData(3, "Hello", Utc(DateTimeOffset.UtcNow.AddSeconds(20))).SetName("time too soon");
        yield return new TestCaseData(3, "Hello", Utc(DateTimeOffset.UtcNow.AddDays(ScheduledPostTools.MaximumLeadDays + 1))).SetName("time too far ahead");
    }

    private static IEnumerable<TestCaseData> BadUpdates()
    {
        var tomorrow = Utc(DateTimeOffset.UtcNow.AddDays(1));
        yield return new TestCaseData(0, "Hello", null).SetName("update id 0");
        yield return new TestCaseData(7, null, null).SetName("update without changes");
        yield return new TestCaseData(7, "   ", "").SetName("update with blank changes");
        yield return new TestCaseData(7, new string('x', ScheduledPostTools.MaxMessageLength + 1), null).SetName("update text too long");
        yield return new TestCaseData(7, null, "2099-12-24T09:00:00").SetName("update time without offset");
        yield return new TestCaseData(7, null, Utc(DateTimeOffset.UtcNow.AddHours(-1))).SetName("update time in the past");
        yield return new TestCaseData(7, null, Utc(DateTimeOffset.UtcNow.AddSeconds(20))).SetName("update time too soon");
        yield return new TestCaseData(7, null, UsStyle(DateTimeOffset.UtcNow.AddDays(30))).SetName("update time in US date order");
        yield return new TestCaseData(7, "Hi @[Ona Ona](user:12345)", null).SetName("update text with a malformed mention");
        yield return new TestCaseData(7, string.Join(" ", Enumerable.Repeat(UserToken, ScheduledPostTools.MaxMentions + 1)), null).SetName("update text with too many mentions");
        yield return new TestCaseData(7, "Hello", Utc(DateTimeOffset.UtcNow.AddDays(ScheduledPostTools.MaximumLeadDays + 1))).SetName("update time too far ahead");
        yield return new TestCaseData(7, "Hello", tomorrow + "x").SetName("update time unreadable");
    }

    private static DateTimeOffset InSeconds(DateTimeOffset moment)
    {
        return new DateTimeOffset(moment.Ticks - (moment.Ticks % TimeSpan.TicksPerSecond), moment.Offset);
    }

    /// <summary>Month/day/year, which DateTimeOffset.TryParse with the invariant culture reads without complaint.</summary>
    private static string UsStyle(DateTimeOffset moment)
    {
        return moment.ToOffset(TimeSpan.FromHours(2)).ToString("MM'/'dd'/'yyyy HH:mm '+02:00'", CultureInfo.InvariantCulture);
    }

    private static string Utc(DateTimeOffset moment)
    {
        return moment.UtcDateTime.ToString(UtcFormat, CultureInfo.InvariantCulture);
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private ScheduledPostTools Tools()
    {
        return new ScheduledPostTools(_fake.Client);
    }
}
