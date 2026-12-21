using System.Threading.Tasks;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using NUnit.Framework;
using Simoona.Mcp.Access;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class VideoToolTests
{
    private const string EmptyPage = """{"pagedList":[],"pageCount":0,"itemCount":0,"pageSize":24}""";

    private const string OneVideoPage = """
        {"pagedList":[{"id":5,"title":"Tech talk 2026-11-20","url":"https://drive.google.com/file/d/abc/view","description":"About MCP",
          "pictureId":"blob-key.jpg","recordedOn":"2026-11-20","videoTypeId":3,"videoTypeTitle":"Tech talks","created":"2026-11-21T08:15:30.1234567",
          "isNew":true,"canEdit":false,"materials":[{"title":"Slides","url":"https://example.com/slides","sortOrder":0}]},
         {"id":6,"title":"Retro","url":"https://youtu.be/x","description":null,"pictureId":null,"recordedOn":"2026-10-01","videoTypeId":null,
          "videoTypeTitle":null,"created":"2026-10-02T09:00:00","isNew":false,"canEdit":true,"materials":[]}],
         "pageCount":3,"itemCount":250,"pageSize":100}
        """;

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    [Test]
    public async Task ListVideos_Sends_Only_Paging_By_Default()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        await Tools().ListVideos();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "VideoLibrary/List?page=1&pageSize=24") }));
        Assert.That(_fake.Requests[0].Body, Is.Null);
    }

    [Test]
    public async Task ListVideos_Sends_Every_Filter_With_The_Api_Names()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        await Tools().ListVideos(search: "  tech talk ", videoTypeId: 3, recentOnly: true, recordedFrom: "2026-01-01", recordedTo: "2026-06-30", page: 2, pageSize: 50);

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(
            _fake.Requests[0].PathAndQuery,
            Is.EqualTo("VideoLibrary/List?page=2&pageSize=50&search=tech%20talk&videoTypeId=3&recent=true&from=2026-01-01&to=2026-06-30"));
    }

    [Test]
    public async Task ListVideos_Asks_For_Videos_Without_A_Type()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        await Tools().ListVideos(uncategorised: true);

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("VideoLibrary/List?page=1&pageSize=24&uncategorised=true"));
    }

    [Test]
    public async Task ListVideos_Keeps_Only_What_A_Person_Needs()
    {
        _fake.On("GET VideoLibrary/List", OneVideoPage);

        var result = Parse(await Tools().ListVideos());

        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(250));

        var video = result["items"]![0]!.AsObject();
        Assert.That(
            video.Select(p => p.Key),
            Is.EqualTo(new[] { "id", "title", "url", "description", "recordedOn", "videoType", "addedAt", "isNew", "canEdit", "materials" }));
        Assert.That(video["id"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(video["recordedOn"]!.GetValue<string>(), Is.EqualTo("2026-11-20"));
        Assert.That(video["videoType"]!["id"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(video["videoType"]!["title"]!.GetValue<string>(), Is.EqualTo("Tech talks"));
        Assert.That(video["addedAt"]!.GetValue<string>(), Is.EqualTo("2026-11-21T08:15:30Z"));
        Assert.That(video["isNew"]!.GetValue<bool>(), Is.True);
        Assert.That(video["canEdit"]!.GetValue<bool>(), Is.False);
        Assert.That(video.ContainsKey("pictureId"), Is.False);
        Assert.That(video.ContainsKey("created"), Is.False);
        Assert.That(video.ContainsKey("videoTypeId"), Is.False);
        var material = video["materials"]![0]!.AsObject();
        Assert.That(material.Select(p => p.Key), Is.EqualTo(new[] { "title", "url" }));
        Assert.That(material["url"]!.GetValue<string>(), Is.EqualTo("https://example.com/slides"));

        var untyped = result["items"]![1]!.AsObject();
        Assert.That(untyped["videoType"], Is.Null);
        Assert.That(untyped.ContainsKey("videoType"), Is.True);
        Assert.That(untyped["description"], Is.Null);
        Assert.That(untyped.Select(p => p.Key), Is.EqualTo(video.Select(p => p.Key)), "every video has the same keys");
        Assert.That(untyped["materials"]!.AsArray(), Is.Empty);
    }

    private static IEnumerable<TestCaseData> InvalidListArguments()
    {
        yield return new TestCaseData(new string('x', VideoTools.MaxSearchLength + 1), null, false, null, null, 1, 24).SetName("Search too long");
        yield return new TestCaseData(null, 0, false, null, null, 1, 24).SetName("Type id zero");
        yield return new TestCaseData(null, 3, true, null, null, 1, 24).SetName("Type id with uncategorised");
        yield return new TestCaseData(null, null, false, "01/12/2026", null, 1, 24).SetName("From not yyyy-MM-dd");
        yield return new TestCaseData(null, null, false, null, "2026-02-30", 1, 24).SetName("To not a real day");
        yield return new TestCaseData(null, null, false, "2026-07-01", "2026-06-30", 1, 24).SetName("From after to");
        yield return new TestCaseData(null, null, false, null, null, 0, 24).SetName("Page zero");
        yield return new TestCaseData(null, null, false, null, null, 1, 0).SetName("Page size zero");
        yield return new TestCaseData(null, null, false, null, null, 1, 101).SetName("Page size over 100");
        yield return new TestCaseData(null, null, false, null, null, int.MaxValue, 100).SetName("Offset overflows int");
        yield return new TestCaseData(null, null, false, null, null, 21474838, 100).SetName("Offset just past int.MaxValue");
    }

    [TestCaseSource(nameof(InvalidListArguments))]
    public async Task ListVideos_Refuses_Bad_Arguments_Before_Calling_Simoona(string? search, int? videoTypeId, bool uncategorised, string? from, string? to, int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListVideos(search, videoTypeId, uncategorised, recordedFrom: from, recordedTo: to, page: page, pageSize: pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListVideos_Sends_The_Last_Page_Whose_Offset_Fits_In_An_Int()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        // (21474837 - 1) * 100 = 2147483600, which Simoona's Skip((page - 1) * pageSize) can still compute.
        await Tools().ListVideos(page: 21474837, pageSize: 100);

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("VideoLibrary/List?page=21474837&pageSize=100"));
    }

    [Test]
    public async Task ListVideos_Accepts_A_Single_Day_Range()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        await Tools().ListVideos(recordedFrom: "2026-06-30", recordedTo: "2026-06-30");

        Assert.That(_fake.LastQuery("from"), Is.EqualTo("2026-06-30"));
        Assert.That(_fake.LastQuery("to"), Is.EqualTo("2026-06-30"));
    }

    [Test]
    public async Task GetVideo_Stops_At_The_Page_That_Has_The_Video()
    {
        _fake.On("GET VideoLibrary/List", OneVideoPage);

        var video = Parse(await Tools().GetVideo(6));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "VideoLibrary/List?page=1&pageSize=100") }));
        Assert.That(video["id"]!.GetValue<int>(), Is.EqualTo(6));
        Assert.That(video["title"]!.GetValue<string>(), Is.EqualTo("Retro"));
        Assert.That(video.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(video["addedAt"]!.GetValue<string>(), Is.EqualTo("2026-10-02T09:00:00Z"));
    }

    [TestCase(3, TestName = "GetVideo finds a video on page 2 of 3")]
    [TestCase(2, TestName = "GetVideo finds a video on the last page")]
    public async Task GetVideo_Reads_On_To_The_Page_That_Has_The_Video(int pageCount)
    {
        var simoona = new ScriptedSimoona((request, _) => Task.FromResult(ScriptedSimoona.Ok(
            request.RequestUri!.Query.StartsWith("?page=2&", StringComparison.Ordinal)
                ? $$"""{"pagedList":[{"id":98,"title":"Demo"},{"id":99,"title":"Tech talk about MCP","url":"https://youtu.be/m","materials":[]}],"pageCount":{{pageCount}},"itemCount":250,"pageSize":100}"""
                : $$"""{"pagedList":[{"id":5,"title":"Retro"},{"id":6,"title":"Kickoff"}],"pageCount":{{pageCount}},"itemCount":250,"pageSize":100}""")));

        var video = Parse(await new VideoTools(simoona.Client()).GetVideo(99));

        Assert.That(simoona.Requests, Is.EqualTo(new[] { "GET VideoLibrary/List?page=1&pageSize=100", "GET VideoLibrary/List?page=2&pageSize=100" }));
        Assert.That(video["id"]!.GetValue<int>(), Is.EqualTo(99));
        Assert.That(video["title"]!.GetValue<string>(), Is.EqualTo("Tech talk about MCP"));
        Assert.That(video["url"]!.GetValue<string>(), Is.EqualTo("https://youtu.be/m"));
    }

    [Test]
    public async Task GetVideo_Reads_Every_Page_Then_Says_The_Video_Does_Not_Exist()
    {
        _fake.On("GET VideoLibrary/List", OneVideoPage);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(99));

        Assert.That(error!.Message, Does.Contain("no video with id 99"));
        Assert.That(_fake.Requests.All(r => r.Method == HttpMethod.Get), Is.True);
        Assert.That(
            _fake.Requests.Select(r => r.PathAndQuery),
            Is.EqualTo(new[] { "VideoLibrary/List?page=1&pageSize=100", "VideoLibrary/List?page=2&pageSize=100", "VideoLibrary/List?page=3&pageSize=100" }));
    }

    [Test]
    public async Task GetVideo_Gives_Up_After_The_Page_Limit_And_Suggests_A_Hint()
    {
        _fake.On("GET VideoLibrary/List", """{"pagedList":[{"id":1,"title":"a"}],"pageCount":500,"itemCount":50000,"pageSize":100}""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(99));

        Assert.That(_fake.Requests, Has.Count.EqualTo(VideoTools.MaxScanPages));
        Assert.That(error!.Message, Does.Contain("titleHint"));
    }

    [Test]
    public async Task GetVideo_Searches_With_The_Title_Hint()
    {
        _fake.On("GET VideoLibrary/List", OneVideoPage);

        await Tools().GetVideo(5, titleHint: " Tech talk ");

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("VideoLibrary/List?page=1&pageSize=100&search=Tech%20talk"));
    }

    [Test]
    public async Task GetVideo_With_A_Wrong_Hint_Says_So()
    {
        _fake.On("GET VideoLibrary/List", EmptyPage);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(5, titleHint: "nothing like it"));

        Assert.That(error!.Message, Does.Contain("without titleHint"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GetVideo_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(0));
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(-3));
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideo(5, titleHint: new string('x', VideoTools.MaxSearchLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task GetVideoLibrarySummary_Sends_The_Filters_And_Keeps_The_Counts()
    {
        _fake.On("GET VideoLibrary/Filters", """
            {"types":[{"id":3,"title":"Tech talks","videoCount":4,"extra":"x"},{"id":7,"title":"Onboarding","videoCount":0}],
             "uncategorisedCount":2,"hasUncategorised":true,"recentCount":1,"hasRecent":true,"totalCount":6}
            """);

        var result = Parse(await Tools().GetVideoLibrarySummary(search: " talk ", recordedFrom: "2026-01-01", recordedTo: "2026-12-31")).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "VideoLibrary/Filters?search=talk&from=2026-01-01&to=2026-12-31") }));
        Assert.That(result.Select(p => p.Key), Is.EqualTo(new[] { "totalCount", "uncategorisedCount", "recentCount", "types" }));
        Assert.That(result["totalCount"]!.GetValue<int>(), Is.EqualTo(6));
        Assert.That(result["uncategorisedCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["recentCount"]!.GetValue<int>(), Is.EqualTo(1));
        var type = result["types"]![0]!.AsObject();
        Assert.That(type.Select(p => p.Key), Is.EqualTo(new[] { "id", "title", "videoCount" }));
        Assert.That(result["types"]![1]!["videoCount"]!.GetValue<int>(), Is.EqualTo(0));
    }

    [Test]
    public async Task GetVideoLibrarySummary_Sends_No_Query_Without_Filters()
    {
        _fake.On("GET VideoLibrary/Filters", """{"types":[],"uncategorisedCount":0,"recentCount":0,"totalCount":0}""");

        var result = Parse(await Tools().GetVideoLibrarySummary(search: "   "));

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("VideoLibrary/Filters"));
        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(result["types"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task GetVideoLibrarySummary_Refuses_Bad_Arguments_Before_Calling_Simoona()
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideoLibrarySummary(search: new string('x', VideoTools.MaxSearchLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideoLibrarySummary(recordedFrom: "2026-13-01"));
        await Assert.ThrowsAsync<McpException>(() => Tools().GetVideoLibrarySummary(recordedFrom: "2026-05-02", recordedTo: "2026-05-01"));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListVideoTypes_Lists_Every_Type_With_Its_Count()
    {
        _fake.On("GET VideoType/Types", """[{"id":7,"title":"Onboarding","videoCount":0,"createdBy":"u1"},{"id":3,"title":"Tech talks","videoCount":4}]""");

        var result = Parse(await Tools().ListVideoTypes());

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Get, "VideoType/Types") }));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(2));
        var first = result["items"]![0]!.AsObject();
        Assert.That(first.Select(p => p.Key), Is.EqualTo(new[] { "id", "title", "videoCount" }));
        Assert.That(first["title"]!.GetValue<string>(), Is.EqualTo("Onboarding"));
    }

    [Test]
    public async Task CreateVideo_Sends_Trimmed_Fields_Without_A_Picture_And_Returns_The_New_Video()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty)
            .On("GET VideoLibrary/List", """
                {"pagedList":[
                  {"id":40,"title":"Tech talk","url":"https://drive.google.com/other","recordedOn":"2026-11-20","canEdit":true,"created":"2026-12-09T10:00:00","materials":[]},
                  {"id":41,"title":"Tech talk","url":"https://drive.google.com/file/d/abc/view","recordedOn":"2026-11-20","canEdit":false,"created":"2026-12-09T10:00:00","materials":[]},
                  {"id":42,"title":"Tech talk","url":"https://drive.google.com/file/d/abc/view","description":"About MCP","pictureId":null,
                   "recordedOn":"2026-11-20","videoTypeId":3,"videoTypeTitle":"Tech talks","created":"2026-12-09T09:59:00","isNew":true,"canEdit":true,
                   "materials":[{"title":"Slides","url":"https://example.com/slides"}]}],
                 "pageCount":1,"itemCount":3,"pageSize":100}
                """);

        var result = Parse(await Tools().CreateVideo(
            "  Tech talk ",
            " https://drive.google.com/file/d/abc/view ",
            description: "  About MCP  ",
            recordedOn: "2026-11-20",
            videoTypeId: 3,
            materials:
            [
                new VideoMaterialInput { Title = " Slides ", Url = " https://example.com/slides " },
                new VideoMaterialInput { Title = "  ", Url = "" },
                null!,
                new VideoMaterialInput { Title = "Code", Url = "http://git.example.com/repo" },
            ]));

        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Post, HttpMethod.Get }));
        Assert.That(_fake.Requests[0].PathAndQuery, Is.EqualTo("VideoLibrary/Create"));
        var body = JsonNode.Parse(_fake.Requests[0].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "title", "url", "description", "recordedOn", "videoTypeId", "materials" }));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Tech talk"));
        Assert.That(body["url"]!.GetValue<string>(), Is.EqualTo("https://drive.google.com/file/d/abc/view"));
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("About MCP"));
        Assert.That(body["recordedOn"]!.GetValue<string>(), Is.EqualTo("2026-11-20"));
        Assert.That(body["videoTypeId"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(
            body["materials"]!.AsArray().Select(m => (m!["title"]!.GetValue<string>(), m["url"]!.GetValue<string>())),
            Is.EqualTo(new[] { ("Slides", "https://example.com/slides"), ("Code", "http://git.example.com/repo") }));
        Assert.That(body["materials"]![0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "title", "url" }));

        Assert.That(_fake.Requests[1].PathAndQuery, Is.EqualTo("VideoLibrary/List?page=1&pageSize=100&search=Tech%20talk&recent=true"));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        var video = result["video"]!.AsObject();
        Assert.That(video["id"]!.GetValue<int>(), Is.EqualTo(42), "same title and link, and editable by the caller");
        Assert.That(video["videoType"]!["title"]!.GetValue<string>(), Is.EqualTo("Tech talks"));
        Assert.That(video.ContainsKey("pictureId"), Is.False);
        Assert.That(result.AsObject().ContainsKey("note"), Is.False);
    }

    [Test]
    public async Task CreateVideo_Sends_Nulls_And_No_Materials_When_Left_Out_And_Today_In_Vilnius()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", EmptyPage);

        // 00:30 on 10 December in Vilnius, still 9 December in UTC and on this (UTC) computer.
        await Tools(At("2026-12-09T22:30:00Z")).CreateVideo("Retro", "https://youtu.be/x");

        var body = JsonNode.Parse(_fake.Requests[0].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "title", "url", "description", "recordedOn", "videoTypeId", "materials" }));
        Assert.That(body["description"], Is.Null);
        Assert.That(body["videoTypeId"], Is.Null);
        Assert.That(body["materials"]!.AsArray(), Is.Empty);
        Assert.That(body["recordedOn"]!.GetValue<string>(), Is.EqualTo("2026-12-10"), "today in Vilnius, not the UTC date");
    }

    [TestCase("2026-12-09T21:59:59Z", "2026-12-09", TestName = "Winter, before midnight in Vilnius (UTC+2)")]
    [TestCase("2026-12-09T22:00:00Z", "2026-12-10", TestName = "Winter, after midnight in Vilnius")]
    [TestCase("2026-07-01T20:59:59Z", "2026-07-01", TestName = "Summer, before midnight in Vilnius (UTC+3)")]
    [TestCase("2026-07-01T21:00:00Z", "2026-07-02", TestName = "Summer, after midnight in Vilnius")]
    public void TodayInAppZone_Uses_Vilnius_Time(string now, string expected)
    {
        Assert.That(VideoTools.TodayInAppZone(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)), Is.EqualTo(expected));
    }

    [TestCase("2026-12-09T22:30:00Z", 0, null, "2026-12-10", TestName = "Left out: today in Vilnius, a day after the UTC date")]
    [TestCase("2026-12-09T10:00:00Z", 0, null, "2026-12-09", TestName = "Left out: today in Vilnius, the same as the UTC date")]
    [TestCase("2026-12-09T10:00:00Z", 14, null, "2026-12-09", TestName = "Left out: Vilnius even when this computer is a day ahead")]
    [TestCase("2026-12-09T10:00:00Z", 0, "2026-12-09", "2026-12-09", TestName = "Today in Vilnius and here")]
    [TestCase("2026-12-09T10:00:00Z", 0, "2019-03-01", "2019-03-01", TestName = "Any past day")]
    [TestCase("2026-12-09T22:30:00Z", 0, "2026-12-10", "2026-12-10", TestName = "Today in Vilnius while UTC is a day behind")]
    [TestCase("2026-12-09T10:00:00Z", 14, "2026-12-10", "2026-12-10", TestName = "Today on a computer ahead of Vilnius")]
    [TestCase("2026-12-09T05:00:00Z", -10, "2026-12-09", "2026-12-09", TestName = "Today in Vilnius on a computer a day behind")]
    public void RecordingDay_Allows_Up_To_Today_In_Vilnius_Or_Here(string now, int localOffsetHours, string? recordedOn, string expected)
    {
        Assert.That(VideoTools.RecordingDay(recordedOn, Instant(now), Zone(localOffsetHours)), Is.EqualTo(expected));
    }

    [TestCase("2026-12-09T10:00:00Z", 0, "2026-12-10", TestName = "Tomorrow in Vilnius and here, although Simoona allows UTC + 1")]
    [TestCase("2026-12-09T22:30:00Z", 0, "2026-12-11", TestName = "UTC + 2, the first day Simoona refuses")]
    [TestCase("2026-12-09T10:00:00Z", 14, "2026-12-11", TestName = "UTC + 2 on a computer ahead of Vilnius")]
    [TestCase("2026-12-09T05:00:00Z", -10, "2026-12-10", TestName = "Tomorrow in Vilnius on a computer a day behind")]
    public void RecordingDay_Refuses_A_Day_After_Today_In_Vilnius_And_Here(string now, int localOffsetHours, string recordedOn)
    {
        var error = Assert.Throws<McpException>(() => VideoTools.RecordingDay(recordedOn, Instant(now), Zone(localOffsetHours)));

        Assert.That(error!.Message, Does.Contain("future"));
    }

    [Test]
    public async Task CreateVideo_Sends_Today_In_Vilnius_And_Refuses_The_Day_After_Before_Calling_Simoona()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", EmptyPage);
        var tools = Tools(At("2026-12-09T22:30:00Z"));

        await tools.CreateVideo("Retro", "https://youtu.be/x", recordedOn: "2026-12-10");
        var error = await Assert.ThrowsAsync<McpException>(() => tools.CreateVideo("Retro", "https://youtu.be/x", recordedOn: "2026-12-11"));

        Assert.That(JsonNode.Parse(_fake.Requests[0].Body!)!["recordedOn"]!.GetValue<string>(), Is.EqualTo("2026-12-10"));
        Assert.That(error!.Message, Does.Contain("2026-12-10"), "names the latest day allowed");
        Assert.That(_fake.Requests.Count(r => r.Method == HttpMethod.Post), Is.EqualTo(1));
    }

    private static IEnumerable<TestCaseData> InvalidVideos()
    {
        var inThreeDays = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        static VideoMaterialInput[] Rows(int count) => Enumerable.Range(1, count).Select(i => new VideoMaterialInput { Title = $"M{i}", Url = $"https://example.com/{i}" }).ToArray();

        yield return new TestCaseData("   ", "https://youtu.be/x", null, null, null, null).SetName("No title");
        yield return new TestCaseData(new string('t', VideoTools.MaxTitleLength + 1), "https://youtu.be/x", null, null, null, null).SetName("Title too long");
        yield return new TestCaseData("Retro", "", null, null, null, null).SetName("No url");
        yield return new TestCaseData("Retro", "/videos/1", null, null, null, null).SetName("Relative url");
        yield return new TestCaseData("Retro", "ftp://example.com/x", null, null, null, null).SetName("Not http");
        yield return new TestCaseData("Retro", "javascript:alert(1)", null, null, null, null).SetName("Script url");
        yield return new TestCaseData("Retro", "https://example.com/" + new string('a', VideoTools.MaxUrlLength), null, null, null, null).SetName("Url too long");
        yield return new TestCaseData("Retro", "https://youtu.be/x", new string('d', VideoTools.MaxDescriptionLength + 1), null, null, null).SetName("Description too long");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, "2026-11-20T00:00:00Z", null, null).SetName("Recorded on with a time");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, "20.11.2026", null, null).SetName("Recorded on not yyyy-MM-dd");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, inThreeDays, null, null).SetName("Recorded in the future");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, 0, null).SetName("Type id zero");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, null, Rows(VideoTools.MaxMaterials + 1)).SetName("Too many materials");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, null, new[] { new VideoMaterialInput { Title = "Slides" } }).SetName("Material without url");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, null, new[] { new VideoMaterialInput { Url = "https://example.com" } }).SetName("Material without title");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, null, new[] { new VideoMaterialInput { Title = "Slides", Url = "slides.pdf" } }).SetName("Material url relative");
        yield return new TestCaseData("Retro", "https://youtu.be/x", null, null, null, new[] { new VideoMaterialInput { Title = new string('m', VideoTools.MaxMaterialTitleLength + 1), Url = "https://example.com" } }).SetName("Material title too long");
    }

    [TestCaseSource(nameof(InvalidVideos))]
    public async Task CreateVideo_Refuses_Bad_Arguments_Before_Calling_Simoona(string title, string url, string? description, string? recordedOn, int? videoTypeId, VideoMaterialInput[]? materials)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateVideo(title, url, description, recordedOn, videoTypeId, materials));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateVideo_Allows_Ten_Materials_After_Dropping_Empty_Rows()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", EmptyPage);
        var rows = Enumerable.Range(1, VideoTools.MaxMaterials)
            .Select(i => new VideoMaterialInput { Title = $"M{i}", Url = $"https://example.com/{i}" })
            .Append(new VideoMaterialInput())
            .ToArray();

        await Tools().CreateVideo("Retro", "https://youtu.be/x", materials: rows);

        Assert.That(JsonNode.Parse(_fake.Requests[0].Body!)!["materials"]!.AsArray(), Has.Count.EqualTo(VideoTools.MaxMaterials));
    }

    [Test]
    public async Task CreateVideo_Names_The_Material_Row_That_Is_Wrong()
    {
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateVideo(
            "Retro",
            "https://youtu.be/x",
            materials: [new VideoMaterialInput(), new VideoMaterialInput { Title = "Slides", Url = "nope" }]));

        Assert.That(error!.Message, Does.Contain("materials[1].url"));
    }

    [Test]
    public async Task CreateVideo_Reports_Success_With_A_Note_When_The_Lookup_Finds_Nothing()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", EmptyPage);

        var result = Parse(await Tools().CreateVideo("Retro", "https://youtu.be/x"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["video"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_videos"));
    }

    [Test]
    public async Task CreateVideo_Reports_Success_When_The_Lookup_Fails()
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", "<html>boom</html>", HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateVideo("Retro", "https://youtu.be/x"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["video"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
    }

    [TestCase("<html><body>Sign in</body></html>", TestName = "CreateVideo lookup gets an HTML page")]
    [TestCase("[]", TestName = "CreateVideo lookup gets an array")]
    [TestCase("""{"pagedList":["Retro",1,null],"pageCount":1}""", TestName = "CreateVideo lookup gets items that are not objects")]
    public async Task CreateVideo_Reports_Success_When_The_Lookup_Gets_Something_Other_Than_A_Page(string answer)
    {
        _fake.On("POST VideoLibrary/Create", string.Empty).On("GET VideoLibrary/List", answer);

        var result = Parse(await Tools().CreateVideo("Retro", "https://youtu.be/x"));

        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Post, HttpMethod.Get }));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["video"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_videos"));
    }

    [Test]
    public async Task CreateVideo_Reports_Success_When_The_Lookup_Times_Out()
    {
        var simoona = ScriptedSimoona.AnswersPostThenHangs(EmptyPage);

        var result = Parse(await new VideoTools(simoona.Client(TimeSpan.FromMilliseconds(200))).CreateVideo("Retro", "https://youtu.be/x"));

        Assert.That(simoona.Requests, Is.EqualTo(new[] { "POST VideoLibrary/Create", "GET VideoLibrary/List?page=1&pageSize=100&search=Retro&recent=true" }));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["video"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("instead of adding it again"));
    }

    [Test]
    public async Task CreateVideo_Stops_When_The_Caller_Cancels_During_The_Lookup()
    {
        using var cancel = new CancellationTokenSource();
        var simoona = ScriptedSimoona.AnswersPostThenHangs(EmptyPage, onHang: cancel.Cancel);

        await Assert.CatchAsync<OperationCanceledException>(() => new VideoTools(simoona.Client()).CreateVideo("Retro", "https://youtu.be/x", cancellationToken: cancel.Token));
        Assert.That(simoona.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task CreateVideo_Passes_On_Simoonas_Reason_And_Does_Not_Look_Up()
    {
        _fake.On("POST VideoLibrary/Create", """{"errorCode":602,"errorMessage":"Video type not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateVideo("Retro", "https://youtu.be/x", videoTypeId: 99));

        Assert.That(error!.Message, Does.Contain("Video type not found"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Post }));
    }

    [Test]
    public async Task CreateVideoType_Sends_Only_The_Trimmed_Title_And_Returns_The_New_Id()
    {
        _fake.On("POST VideoType/Create", string.Empty)
            .On("GET VideoType/Types", """[{"id":3,"title":"Onboarding","videoCount":2},{"id":9,"title":"Tech talks","videoCount":0,"createdBy":"u1"}]""");

        var result = Parse(await Tools().CreateVideoType("  tech talks "));

        Assert.That(
            _fake.Requests.Select(r => (r.Method, r.PathAndQuery)),
            Is.EqualTo(new[] { (HttpMethod.Post, "VideoType/Create"), (HttpMethod.Get, "VideoType/Types") }));
        var body = JsonNode.Parse(_fake.Requests[0].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "title" }));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("tech talks"));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        var type = result["videoType"]!.AsObject();
        Assert.That(type.Select(p => p.Key), Is.EqualTo(new[] { "id", "title", "videoCount" }));
        Assert.That(type["id"]!.GetValue<int>(), Is.EqualTo(9));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("This video type name is far longer than fifty chars")]
    public async Task CreateVideoType_Refuses_A_Bad_Title_Before_Calling_Simoona(string title)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreateVideoType(title));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreateVideoType_Passes_On_A_Duplicate_Name_And_Does_Not_Look_Up()
    {
        _fake.On("POST VideoType/Create", """{"errorCode":600,"errorMessage":"Video type with that title already exists"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreateVideoType("Tech talks"));

        Assert.That(error!.Message, Does.Contain("already exists"));
        Assert.That(_fake.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CreateVideoType_Reports_Success_With_A_Note_When_The_Lookup_Fails()
    {
        _fake.On("POST VideoType/Create", string.Empty).On("GET VideoType/Types", string.Empty, HttpStatusCode.InternalServerError);

        var result = Parse(await Tools().CreateVideoType("Tech talks"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["videoType"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_video_types"));
    }

    [Test]
    public async Task CreateVideoType_Reports_Success_With_A_Note_When_The_Lookup_Times_Out()
    {
        var simoona = ScriptedSimoona.AnswersPostThenHangs("[]");

        var result = Parse(await new VideoTools(simoona.Client(TimeSpan.FromMilliseconds(200))).CreateVideoType("Tech talks"));

        Assert.That(simoona.Requests, Is.EqualTo(new[] { "POST VideoType/Create", "GET VideoType/Types" }));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["videoType"], Is.Null);
        Assert.That(result["note"]!.GetValue<string>(), Does.Contain("list_video_types"));
    }

    [Test]
    public async Task CreateVideoType_Reports_Success_When_The_Lookup_Gets_An_Html_Page()
    {
        _fake.On("POST VideoType/Create", string.Empty).On("GET VideoType/Types", "<html>Sign in</html>");

        var result = Parse(await Tools().CreateVideoType("Tech talks"));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["videoType"], Is.Null);
        Assert.That(result["note"], Is.Not.Null);
    }

    [Test]
    public void The_Server_Can_Create_The_Tools_Without_A_Clock()
    {
        // ToolCatalog.Create builds each tool instance this way; no TimeProvider is registered.
        using var services = new ServiceCollection().AddSingleton(_fake.Client).BuildServiceProvider();

        Assert.That(ActivatorUtilities.CreateInstance(services, typeof(VideoTools)), Is.InstanceOf<VideoTools>());
    }

    [Test]
    public void Annotations_Tell_Reads_From_Writes()
    {
        var tools = typeof(VideoTools).GetMethods()
            .Select(m => (Method: m, Tool: m.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(t => t.Tool != null)
            .ToDictionary(t => t.Tool!.Name!, t => (t.Tool!, Permission: t.Method.GetCustomAttribute<RequiresPermissionAttribute>()!));

        Assert.That(
            tools.Keys,
            Is.EquivalentTo(new[] { "list_videos", "get_video", "get_video_library_summary", "list_video_types", "create_video", "create_video_type" }));
        Assert.That(tools.Values.All(t => !t.Item1.OpenWorld), Is.True);
        foreach (var read in new[] { "list_videos", "get_video", "get_video_library_summary", "list_video_types" })
        {
            Assert.That(tools[read].Item1.ReadOnly && tools[read].Item1.Idempotent && !tools[read].Item1.Destructive, Is.True, read);
            Assert.That(tools[read].Permission.AnyOf, Is.EquivalentTo(new[] { Permissions.Basic.VideoLibrary, Permissions.Admin.VideoLibrary }), read);
        }

        Assert.That(tools["create_video"].Item1.ReadOnly || tools["create_video"].Item1.Destructive || tools["create_video"].Item1.Idempotent, Is.False);
        Assert.That(tools["create_video"].Permission.AnyOf, Is.EquivalentTo(new[] { Permissions.Basic.VideoLibrary, Permissions.Admin.VideoLibrary }));
        Assert.That(
            tools["create_video_type"].Item1.ReadOnly || tools["create_video_type"].Item1.Destructive || tools["create_video_type"].Item1.Idempotent,
            Is.False,
            "a second call with the same name is refused, as a second approve_kudos is: not a retry that gives the same result");
        Assert.That(tools["create_video_type"].Permission.AnyOf, Is.EqualTo(new[] { Permissions.Admin.VideoLibrary }));
        Assert.That(typeof(VideoTools).GetCustomAttribute<ToolAreaAttribute>()!.Name, Is.EqualTo("videos"));
    }

    [Test]
    public void The_Materials_Schema_Asks_For_Title_And_Url_And_Never_A_Picture()
    {
        var entries = ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly).Where(t => t.ToolType == typeof(VideoTools));
        var createVideo = ToolCatalog.Create(entries).Single(t => t.ProtocolTool.Name == "create_video");

        var schema = JsonNode.Parse(createVideo.ProtocolTool.InputSchema.GetRawText())!;
        var properties = schema["properties"]!.AsObject();
        Assert.That(properties.Select(p => p.Key), Is.EquivalentTo(new[] { "title", "url", "description", "recordedOn", "videoTypeId", "materials" }));
        Assert.That(schema["required"]!.AsArray().Select(r => r!.GetValue<string>()), Is.EquivalentTo(new[] { "title", "url" }));
        var item = properties["materials"]!["items"]!["properties"]!.AsObject();
        Assert.That(item.Select(p => p.Key), Is.EquivalentTo(new[] { "title", "url" }));
    }

    [Test]
    public void Materials_Arrive_From_Json_The_Way_A_Client_Sends_Them()
    {
        var rows = JsonSerializer.Deserialize<VideoMaterialInput[]>("""[{"title":"Slides","url":"https://example.com/s"}]""", McpJsonUtilities.DefaultOptions)!;

        Assert.That(rows.Single().Title, Is.EqualTo("Slides"));
        Assert.That(rows.Single().Url, Is.EqualTo("https://example.com/s"));
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private static DateTimeOffset Instant(string now)
    {
        return DateTimeOffset.Parse(now, CultureInfo.InvariantCulture);
    }

    /// <summary>A fixed-offset zone, so the tests need no time zone data for "this computer".</summary>
    private static TimeZoneInfo Zone(int offsetHours)
    {
        return offsetHours == 0 ? TimeZoneInfo.Utc : TimeZoneInfo.CreateCustomTimeZone($"Test{offsetHours:+0;-0}", TimeSpan.FromHours(offsetHours), "Test", "Test");
    }

    /// <summary>A clock stopped at <paramref name="now"/>, on a computer whose own zone is <paramref name="localOffsetHours"/> from UTC.</summary>
    private static TimeProvider At(string now, int localOffsetHours = 0)
    {
        return new FixedClock(Instant(now), Zone(localOffsetHours));
    }

    private VideoTools Tools(TimeProvider? clock = null)
    {
        return new VideoTools(_fake.Client, clock);
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;
        private readonly TimeZoneInfo _localZone;

        public FixedClock(DateTimeOffset now, TimeZoneInfo localZone)
        {
            _now = now;
            _localZone = localZone;
        }

        public override TimeZoneInfo LocalTimeZone => _localZone;

        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }
    }

    /// <summary>
    /// Answers by a function of each request, for what FakeSimoona's one answer per route cannot express: a different page per
    /// page number, or a lookup that hangs until HttpClient.Timeout or the caller cancels.
    /// </summary>
    private sealed class ScriptedSimoona : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _answer;

        public ScriptedSimoona(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer)
        {
            _answer = answer;
        }

        /// <summary>"METHOD path?query", the path after /api/.</summary>
        public List<string> Requests { get; } = [];

        /// <summary>A create that succeeds, then a GET that never answers on its own (it ends when its token is cancelled).</summary>
        public static ScriptedSimoona AnswersPostThenHangs(string getBody, Action? onHang = null)
        {
            return new ScriptedSimoona(async (request, cancellationToken) =>
            {
                if (request.Method == HttpMethod.Post)
                {
                    return Ok(string.Empty);
                }

                onHang?.Invoke();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return Ok(getBody);
            });
        }

        public static HttpResponseMessage Ok(string body)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }

        public SimoonaApiClient Client(TimeSpan? timeout = null)
        {
            return new SimoonaApiClient(new HttpClient(this) { BaseAddress = new Uri("https://simoona.test/api/"), Timeout = timeout ?? TimeSpan.FromSeconds(30) });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery["/api/".Length..]}");
            return _answer(request, cancellationToken);
        }
    }
}
