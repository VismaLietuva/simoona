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
public class PostToolTests
{
    private const string UserA = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private const string UserB = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    private static readonly string[] ReadTools = ["list_walls", "list_wall_posts", "list_feed_posts", "search_posts", "get_post", "find_mention_targets"];
    private static readonly string[] WriteTools = ["create_post", "add_comment"];

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    // list_walls

    [Test]
    public async Task ListWalls_Asks_For_Followed_Walls_By_Default_And_Keeps_Only_Listing_Fields()
    {
        _fake.On("GET Wall/List", $$"""
            [{"id":9,"name":"Runners","isFollowing":true,"description":"{{new string('d', 400)}}","isHiddenFromAllWalls":false,"type":"UserCreated",
              "moderators":[{"id":"m1","fullName":"Mia Moderator"}],"logo":"logo.png","totalMembers":12,"postsCount":40,"isWallModerator":false,"createdBy":"u9"},
             {"id":1,"name":"Visma","isFollowing":true,"description":"","isHiddenFromAllWalls":false,"type":"Main","moderators":[],"logo":null,
              "totalMembers":300,"postsCount":900,"isWallModerator":false,"createdBy":null}]
            """);

        var result = Parse(await Tools().ListWalls());

        AssertOnlyGets();
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Wall/List?filter=Followed"));
        Assert.That(result["count"]!.GetValue<int>(), Is.EqualTo(2));
        var main = result["items"]![0]!.AsObject();
        var runners = result["items"]![1]!.AsObject();
        Assert.That(main["type"]!.GetValue<string>(), Is.EqualTo("Main"), "the main wall comes first");
        Assert.That(main.ContainsKey("description"), Is.False, "an empty description is left out");
        Assert.That(runners["wallId"]!.GetValue<int>(), Is.EqualTo(9));
        Assert.That(runners["totalMembers"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(runners["postsCount"]!.GetValue<int>(), Is.EqualTo(40));
        Assert.That(runners["isFollowing"]!.GetValue<bool>(), Is.True);
        Assert.That(runners["moderators"]!.AsArray().Select(m => m!.GetValue<string>()), Is.EqualTo(new[] { "Mia Moderator" }));
        Assert.That(runners["description"]!.GetValue<string>().Length, Is.LessThanOrEqualTo(PostTools.WallDescriptionLength + 1));
        Assert.That(runners.Select(p => p.Key), Has.None.AnyOf("logo", "createdBy", "isWallModerator", "id"));
    }

    [Test]
    public async Task ListWalls_Sends_The_Filter_Name_And_Filters_By_Name_Itself()
    {
        _fake.On("GET Wall/List", """[{"id":9,"name":"Runners","type":"UserCreated"},{"id":3,"name":"Board games","type":"UserCreated"}]""");

        var result = Parse(await Tools().ListWalls(filter: "all", nameContains: " RUN "));

        Assert.That(_fake.LastQuery("filter"), Is.EqualTo("All"));
        Assert.That(result["items"]!.AsArray().Select(w => w!["wallId"]!.GetValue<int>()), Is.EqualTo(new[] { 9 }));
    }

    [TestCase("None")]
    [TestCase("")]
    [TestCase("mine")]
    public async Task ListWalls_Refuses_A_Filter_Simoona_Fails_On(string filter)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListWalls(filter: filter));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListWalls(nameContains: new string('x', PostTools.MaxWallNameFilterLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // list_wall_posts

    [Test]
    public async Task ListWallPosts_Reads_One_Page_And_Projects_The_Posts()
    {
        _fake.On("GET Wall/Posts", FeedOf(10, i => Post(id: 100 + i)));

        var result = Parse(await Tools().ListWallPosts(wallId: 5, page: 2));

        AssertOnlyGets();
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Wall/Posts?wallId=5&page=2"));
        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["pageSize"]!.GetValue<int>(), Is.EqualTo(10));
        Assert.That(result["hasMore"]!.GetValue<bool>(), Is.True);
        Assert.That(result["nextPage"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(result["items"]!.AsArray().Count, Is.EqualTo(10));

        var post = result["items"]![0]!.AsObject();
        Assert.That(post["postId"]!.GetValue<int>(), Is.EqualTo(100));
        Assert.That(post["wallId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(post["wallName"]!.GetValue<string>(), Is.EqualTo("Runners"));
        Assert.That(post["author"]!["userId"]!.GetValue<string>(), Is.EqualTo(UserA));
        Assert.That(post["author"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Ona Author"));
        Assert.That(post["author"]!.AsObject().ContainsKey("pictureId"), Is.False);
        Assert.That(post["created"]!.GetValue<string>(), Is.EqualTo("2026-11-16T10:00:00Z"), "Simoona's UTC times get their Z");
        Assert.That(post["lastActivity"]!.GetValue<string>(), Is.EqualTo("2026-11-17T08:30:05Z"));
        Assert.That(post["text"]!.GetValue<string>(), Is.EqualTo("Run with @Rita Runner and @Runners club!"));
        Assert.That(post["mentions"]!.ToJsonString(), Is.EqualTo($$"""[{"label":"Rita Runner","userId":"{{UserB}}"},{"label":"Runners club","groupId":12}]"""));
        Assert.That(post["imageCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(post["likeCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(post["likedByMe"]!.GetValue<bool>(), Is.True);
        Assert.That(post["isWatched"]!.GetValue<bool>(), Is.True);
        Assert.That(post["isEdited"]!.GetValue<bool>(), Is.False);
        Assert.That(post["isHidden"]!.GetValue<bool>(), Is.False);
        Assert.That(post["sharedEvent"]!.ToJsonString(), Is.EqualTo("""{"eventId":"e1","name":"Marathon","startDate":"2026-12-01T07:00:00Z","isCancelled":true}"""));
        Assert.That(post.Select(p => p.Key), Has.None.AnyOf("messageBody", "likes", "images", "canModerate", "createdBy", "modified", "lastEdit", "isLiked", "sharedEventId", "isHiddenFromAllWalls", "id"));

        // Three newest visible comments, oldest first; the deleted one is neither listed nor counted.
        Assert.That(post["commentCount"]!.GetValue<int>(), Is.EqualTo(4));
        var comments = post["comments"]!.AsArray();
        Assert.That(comments.Select(c => c!["commentId"]!.GetValue<int>()), Is.EqualTo(new[] { 2, 3, 5 }));
        var comment = comments[2]!.AsObject();
        Assert.That(comment["text"]!.GetValue<string>(), Is.EqualTo("Count me in, @Ona Author"));
        Assert.That(comment["author"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Rita Runner"));
        Assert.That(comment["created"]!.GetValue<string>(), Is.EqualTo("2026-11-16T11:05:00Z"));
        Assert.That(comment["likeCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(comment.Select(p => p.Key), Has.None.AnyOf("messageBody", "likes", "canModerate", "postId", "pictureId", "isLiked", "lastEdit"));
    }

    [Test]
    public async Task ListWallPosts_Skips_Deleted_Posts_Unless_Asked_And_Reports_The_Last_Page()
    {
        _fake.On("GET Wall/Posts", FeedOf(3, i => i == 1 ? Post(id: 200 + i, hidden: true) : Post(id: 200 + i)));

        var shown = Parse(await Tools().ListWallPosts(wallId: 5));
        var all = Parse(await Tools().ListWallPosts(wallId: 5, includeHidden: true, commentsPerPost: 0));

        Assert.That(_fake.Requests[0].PathAndQuery, Is.EqualTo("Wall/Posts?wallId=5&page=1"));
        Assert.That(shown["hasMore"]!.GetValue<bool>(), Is.False);
        Assert.That(shown.AsObject().ContainsKey("nextPage"), Is.False);
        Assert.That(shown["hiddenPostsSkipped"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(shown["items"]!.AsArray().Select(p => p!["postId"]!.GetValue<int>()), Is.EqualTo(new[] { 200, 202 }));

        var hidden = all["items"]![1]!.AsObject();
        Assert.That(hidden["isHidden"]!.GetValue<bool>(), Is.True);
        Assert.That(hidden["text"]!.GetValue<string>(), Is.Empty);
        Assert.That(hidden.ContainsKey("comments"), Is.False, "commentsPerPost 0 lists no comments");
        Assert.That(hidden["commentCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(all.AsObject().ContainsKey("hiddenPostsSkipped"), Is.False);
    }

    [Test]
    public async Task ListWallPosts_Cuts_Long_Text_In_Feeds()
    {
        _fake.On("GET Wall/Posts", FeedOf(1, _ => Post(id: 1, body: new string('p', 3000), commentBody: new string('c', 900))));

        var post = Parse(await Tools().ListWallPosts(wallId: 5))["items"]![0]!;

        Assert.That(post["text"]!.GetValue<string>().Length, Is.EqualTo(PostTools.FeedPostTextLength + 1));
        Assert.That(post["textTruncated"]!.GetValue<bool>(), Is.True);
        Assert.That(post["comments"]![0]!["text"]!.GetValue<string>().Length, Is.EqualTo(PostTools.FeedCommentTextLength + 1));
        Assert.That(post["comments"]![0]!["textTruncated"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ListWallPosts_Shows_A_Stored_Token_With_Non_Ascii_Digits_As_Typed()
    {
        // The web editor leaves such text as typed (its JavaScript \d is ASCII-only); .NET's \d would match it and int.Parse would throw.
        var body = $"Hi @[Runners](group:\u0661\u0662) and @[Rita Runner](user:{UserB})";
        _fake.On("GET Wall/Posts", FeedOf(2, i => Post(id: 1 + i, body: body, commentBody: "see @[x](group:\uFF11)")));

        var result = Parse(await Tools().ListWallPosts(wallId: 5));

        var post = result["items"]![0]!.AsObject();
        Assert.That(post["text"]!.GetValue<string>(), Is.EqualTo("Hi @[Runners](group:\u0661\u0662) and @Rita Runner"));
        Assert.That(post["mentions"]!.ToJsonString(), Is.EqualTo($$"""[{"label":"Rita Runner","userId":"{{UserB}}"}]"""));
        Assert.That(post["comments"]![0]!["text"]!.GetValue<string>(), Is.EqualTo("see @[x](group:\uFF11)"));
        Assert.That(post["comments"]![0]!.AsObject().ContainsKey("mentions"), Is.False);
    }

    [Test]
    public async Task ListWallPosts_Writes_Lithuanian_Letters_And_Markdown_Characters_Unescaped()
    {
        _fake.On("GET Wall/Posts", FeedOf(1, _ => Post(id: 1, body: "Labas, ąžuolas & <b>Šiauliai</b> it's", commentBody: "Ačiū > 5")));

        var json = await Tools().ListWallPosts(wallId: 5);

        Assert.That(json, Does.Contain("Labas, ąžuolas & <b>Šiauliai</b> it's"));
        Assert.That(json, Does.Contain("Ačiū > 5"));
        Assert.That(json, Does.Not.Contain("\\u0105"));
    }

    [TestCase(0, 1, 3)]
    [TestCase(-4, 1, 3)]
    [TestCase(5, 0, 3)]
    [TestCase(5, PostTools.MaxPage + 1, 3)]
    [TestCase(5, 1, -1)]
    [TestCase(5, 1, PostTools.MaxCommentsPerPost + 1)]
    public async Task ListWallPosts_Refuses_Arguments_Simoona_Fails_On(int wallId, int page, int commentsPerPost)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListWallPosts(wallId, page, commentsPerPost));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ListWallPosts_Passes_On_Simoona_Errors()
    {
        _fake.On("GET Wall/Posts", """{"errorCode":602,"errorMessage":"Wall not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().ListWallPosts(wallId: 404));

        Assert.That(error!.Message, Does.Contain("Wall not found"));
    }

    // list_feed_posts

    [Test]
    public async Task ListFeedPosts_Always_Sends_A_Filter_And_Projects_Like_The_Wall_Feed()
    {
        _fake.On("GET Wall/AllPosts", FeedOf(2, i => Post(id: 300 + i)));

        var result = Parse(await Tools().ListFeedPosts());
        await Tools().ListFeedPosts(filter: "nothiddenfromallwalls", page: 4, commentsPerPost: 1);

        AssertOnlyGets();
        Assert.That(_fake.Requests[0].PathAndQuery, Is.EqualTo("Wall/AllPosts?filter=Followed&page=1"));
        Assert.That(_fake.Requests[1].PathAndQuery, Is.EqualTo("Wall/AllPosts?filter=NotHiddenFromAllWalls&page=4"));
        Assert.That(result["hasMore"]!.GetValue<bool>(), Is.False);
        var post = result["items"]![0]!.AsObject();
        Assert.That(post["wallName"]!.GetValue<string>(), Is.EqualTo("Runners"));
        Assert.That(post["comments"]!.AsArray().Count, Is.EqualTo(3));
        Assert.That(post.ContainsKey("likes"), Is.False);
    }

    [Test]
    public async Task ListFeedPosts_Shows_The_Event_Of_An_Event_Wall_Post()
    {
        var eventPost = Post(id: 1);
        eventPost["eventId"] = "a1b2c3d4-0000-0000-0000-000000000001";
        eventPost["sharedEvent"] = null;
        eventPost["sharedEventId"] = null;
        _fake.On("GET Wall/AllPosts", FeedOf(1, _ => eventPost));

        var post = Parse(await Tools().ListFeedPosts())["items"]![0]!.AsObject();

        Assert.That(post["eventId"]!.GetValue<string>(), Is.EqualTo("a1b2c3d4-0000-0000-0000-000000000001"));
        Assert.That(post.ContainsKey("sharedEvent"), Is.False);
    }

    [Test]
    public async Task ListFeedPosts_Skips_Deleted_Posts_Unless_Asked()
    {
        _fake.On("GET Wall/AllPosts", FeedOf(10, i => Post(id: 400 + i, hidden: i is 2 or 7)));

        var shown = Parse(await Tools().ListFeedPosts());
        var all = Parse(await Tools().ListFeedPosts(includeHidden: true));

        Assert.That(_fake.Requests.Select(r => r.PathAndQuery), Is.All.EqualTo("Wall/AllPosts?filter=Followed&page=1"));
        Assert.That(shown["hiddenPostsSkipped"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(shown["items"]!.AsArray().Count, Is.EqualTo(8));
        Assert.That(shown["items"]!.AsArray().Select(p => p!["postId"]!.GetValue<int>()), Has.None.AnyOf(402, 407));
        Assert.That(shown["hasMore"]!.GetValue<bool>(), Is.True, "a full page from Simoona means there may be more, whatever was skipped");
        Assert.That(shown["nextPage"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(all.AsObject().ContainsKey("hiddenPostsSkipped"), Is.False);
        Assert.That(all["items"]!.AsArray().Count, Is.EqualTo(10));
        Assert.That(all["items"]![2]!["isHidden"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ListFeedPosts_Keeps_The_Shared_Event_Id_When_The_Event_Is_Not_Returned()
    {
        var post = Post(id: 1);
        post["sharedEvent"] = null;
        _fake.On("GET Wall/AllPosts", FeedOf(1, _ => post));

        var item = Parse(await Tools().ListFeedPosts())["items"]![0]!.AsObject();

        Assert.That(item["sharedEvent"]!.ToJsonString(), Is.EqualTo("""{"eventId":"e1"}"""));
    }

    [TestCase("None")]
    [TestCase("Everything")]
    public async Task ListFeedPosts_Refuses_Unknown_Filters_And_Pages(string filter)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().ListFeedPosts(filter: filter));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListFeedPosts(page: 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListFeedPosts(page: PostTools.MaxPage + 1));
        await Assert.ThrowsAsync<McpException>(() => Tools().ListFeedPosts(commentsPerPost: 21));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // search_posts

    [Test]
    public async Task SearchPosts_Sends_The_Trimmed_Query_And_Shows_Where_It_Matched()
    {
        var inPost = Post(id: 1, body: "Marathon on Sunday");
        var inComment = Post(id: 2, body: "Who is in?");
        inComment["comments"]![1]!["messageBody"] = "The marathon starts at nine";
        var hiddenWithComment = Post(id: 3, hidden: true);
        hiddenWithComment["comments"]![0]!["messageBody"] = "marathon photos";
        _fake.On("GET Wall/Search", FeedOf(3, i => i switch { 0 => inPost, 1 => inComment, _ => hiddenWithComment }));

        var result = Parse(await Tools().SearchPosts("  marathon  "));

        AssertOnlyGets();
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Wall/Search?searchString=marathon&page=1"));
        var items = result["items"]!.AsArray();
        Assert.That(items.Count, Is.EqualTo(3), "a deleted post found through a comment stays in the results");
        Assert.That(items[0]!["matchedIn"]!.GetValue<string>(), Is.EqualTo("post"));
        Assert.That(items[0]!["comments"]!.AsArray(), Is.Empty);
        Assert.That(items[1]!["matchedIn"]!.GetValue<string>(), Is.EqualTo("comments"));
        Assert.That(items[1]!["comments"]!.AsArray().Select(c => c!["commentId"]!.GetValue<int>()), Is.EqualTo(new[] { 2 }));
        Assert.That(items[1]!["commentCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(items[2]!["matchedIn"]!.GetValue<string>(), Is.EqualTo("comments"));
        Assert.That(items[2]!["isHidden"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task SearchPosts_Lists_At_Most_The_Five_Newest_Matching_Comments()
    {
        var both = Post(id: 1, body: "Marathon on Sunday");
        var comments = Enumerable.Range(1, 7).Select(i => (JsonNode?)Comment(i, $"marathon question {i}")).ToList();
        comments.Insert(3, Comment(20, "Not about running"));
        comments.Add(Comment(30, string.Empty, hidden: true));
        both["comments"] = new JsonArray(comments.ToArray());

        // Simoona's collation matched "Maratónas", an ordinal comparison does not.
        var accented = Post(id: 2, body: "Maratónas sekmadienį");
        _fake.On("GET Wall/Search", FeedOf(2, i => i == 0 ? both : accented));

        var result = Parse(await Tools().SearchPosts("marathon"));
        var accentedResult = Parse(await Tools().SearchPosts("maratonas"));

        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
        var hit = result["items"]![0]!.AsObject();
        Assert.That(hit["matchedIn"]!.GetValue<string>(), Is.EqualTo("post and comments"));
        Assert.That(hit["commentCount"]!.GetValue<int>(), Is.EqualTo(8), "the deleted comment is not counted");
        Assert.That(hit["comments"]!.AsArray().Select(c => c!["commentId"]!.GetValue<int>()), Is.EqualTo(new[] { 3, 4, 5, 6, 7 }));
        Assert.That(hit["comments"]!.AsArray().Count, Is.EqualTo(PostTools.MaxMatchingComments));

        var unmatched = accentedResult["items"]![1]!.AsObject();
        Assert.That(unmatched.ContainsKey("matchedIn"), Is.False);
        Assert.That(unmatched["comments"]!.AsArray(), Is.Empty);
        Assert.That(unmatched["text"]!.GetValue<string>(), Is.EqualTo("Maratónas sekmadienį"));
    }

    [Test]
    public async Task SearchPosts_Escapes_The_Query_And_Asks_For_The_Page()
    {
        _fake.On("GET Wall/Search", FeedOf(0, _ => Post(id: 1)));

        await Tools().SearchPosts("team & co", page: 3);

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Wall/Search?searchString=team%20%26%20co&page=3"));
        Assert.That(_fake.LastQuery("searchString"), Is.EqualTo("team & co"));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public async Task SearchPosts_Needs_Words_Of_At_Most_50_Characters(string? query)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchPosts(query!));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchPosts(new string('x', PostTools.MaxSearchLength + 1)));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchPosts("ok", page: 0));
        await Assert.ThrowsAsync<McpException>(() => Tools().SearchPosts("ok", page: PostTools.MaxPage + 1));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // get_post

    [Test]
    public async Task GetPost_Returns_The_Whole_Text_And_The_Newest_Comments()
    {
        var post = Post(id: 7, body: new string('p', 3000), commentBody: new string('c', 900));
        _fake.On("GET Post/GetPost", post.ToJsonString());

        var result = Parse(await Tools().GetPost(7, maxComments: 2)).AsObject();

        AssertOnlyGets();
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Post/GetPost?postId=7"));
        Assert.That(result["postId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(result["text"]!.GetValue<string>().Length, Is.EqualTo(3000));
        Assert.That(result.ContainsKey("textTruncated"), Is.False);
        Assert.That(result["commentCount"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(result["comments"]!.AsArray().Select(c => c!["commentId"]!.GetValue<int>()), Is.EqualTo(new[] { 3, 5 }));
        Assert.That(result["comments"]![1]!["text"]!.GetValue<string>(), Is.EqualTo("Count me in, @Ona Author"));
        Assert.That(result["comments"]![0]!["text"]!.GetValue<string>().Length, Is.EqualTo(900));
        Assert.That(result.Select(p => p.Key), Has.None.AnyOf("messageBody", "likes", "images", "canModerate"));
    }

    [Test]
    public async Task GetPost_Orders_Comments_By_Id_And_Drops_Unset_Dates()
    {
        var post = Post(id: 7);
        post["lastActivity"] = "0001-01-01T00:00:00";
        post["comments"] = new JsonArray(Comment(9, "later"), Comment(4, "earlier"));
        _fake.On("GET Post/GetPost", post.ToJsonString());

        var result = Parse(await Tools().GetPost(7));

        Assert.That(result["comments"]!.AsArray().Select(c => c!["commentId"]!.GetValue<int>()), Is.EqualTo(new[] { 4, 9 }));
        Assert.That(result["lastActivity"], Is.Null);
    }

    [TestCase(0, 50)]
    [TestCase(-1, 50)]
    [TestCase(7, -1)]
    [TestCase(7, PostTools.MaxCommentsOnPost + 1)]
    public async Task GetPost_Refuses_Bad_Arguments(int postId, int maxComments)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().GetPost(postId, maxComments));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task GetPost_Says_When_The_Post_Does_Not_Exist()
    {
        _fake.On("GET Post/GetPost", """{"errorCode":602,"errorMessage":"Post not found"}""", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().GetPost(404));

        Assert.That(error!.Message, Does.Contain("Post not found"));
    }

    // find_mention_targets

    [Test]
    public async Task FindMentionTargets_Returns_Tokens_The_Way_The_Web_Picker_Writes_Them()
    {
        _fake.On("GET Mentions/Search", $$"""
            {"people":[{"id":"{{UserB}}","fullName":"Rita  [The]\nRunner","pictureId":"pic","jobTitle":"Coach"},
                       {"id":"{{UserA}}","fullName":"{{new string('n', 120)}}","pictureId":null,"jobTitle":null}],
             "groups":[{"id":12,"name":"Runners club","memberCount":31}]}
            """);

        var result = Parse(await Tools().FindMentionTargets("  rit "));

        AssertOnlyGets();
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Mentions/Search?s=rit"));
        var rita = result["people"]![0]!.AsObject();
        Assert.That(rita["userId"]!.GetValue<string>(), Is.EqualTo(UserB));
        Assert.That(rita["jobTitle"]!.GetValue<string>(), Is.EqualTo("Coach"));
        Assert.That(rita["token"]!.GetValue<string>(), Is.EqualTo($"@[Rita The Runner](user:{UserB})"));
        Assert.That(rita.ContainsKey("pictureId"), Is.False);
        var longName = result["people"]![1]!.AsObject();
        Assert.That(longName.ContainsKey("jobTitle"), Is.False);
        Assert.That(longName["token"]!.GetValue<string>(), Is.EqualTo($"@[{new string('n', 100)}](user:{UserA})"));
        var group = result["groups"]![0]!.AsObject();
        Assert.That(group["groupId"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(group["memberCount"]!.GetValue<int>(), Is.EqualTo(31));
        Assert.That(group["token"]!.GetValue<string>(), Is.EqualTo("@[Runners club](group:12)"));
    }

    [Test]
    public async Task FindMentionTargets_Gives_No_Token_For_An_Id_That_Cannot_Make_One()
    {
        _fake.On("GET Mentions/Search", $$"""
            {"people":[{"id":"rita@example.com","fullName":"Rita Runner"},{"id":"{{UserB}}","fullName":null}],
             "groups":[{"id":null,"name":"Runners club","memberCount":3}]}
            """);

        var result = Parse(await Tools().FindMentionTargets("ri"));

        Assert.That(result["people"]![0]!["token"], Is.Null);
        Assert.That(result["people"]![0]!["userId"]!.GetValue<string>(), Is.EqualTo("rita@example.com"));
        Assert.That(result["people"]![1]!["token"]!.GetValue<string>(), Is.EqualTo($"@[user](user:{UserB})"), "a nameless row still gets a token");
        Assert.That(result["groups"]![0]!["token"], Is.Null);
    }

    [Test]
    public async Task FindMentionTargets_Tokens_Are_Accepted_By_Create_Post()
    {
        _fake.On("GET Mentions/Search", $$"""{"people":[{"id":"{{UserB}}","fullName":"Rita Runner"}],"groups":[{"id":12,"name":"Runners club","memberCount":3}]}""")
            .On("POST Post/Create", """{"id":1,"wallId":5,"wallName":"Runners","created":"2026-12-09T10:00:00Z"}""");

        var targets = Parse(await Tools().FindMentionTargets("ri"));
        await Tools().CreatePost(5, $"Hi {targets["people"]![0]!["token"]} and {targets["groups"]![0]!["token"]}");

        Assert.That(_fake.Requests[^1].Method, Is.EqualTo(HttpMethod.Post));
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase(null)]
    public async Task FindMentionTargets_Needs_A_Name_Of_At_Most_40_Characters(string? query)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().FindMentionTargets(query!));
        await Assert.ThrowsAsync<McpException>(() => Tools().FindMentionTargets(new string('x', PostTools.MaxMentionQueryLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // create_post

    [Test]
    public async Task CreatePost_Sends_Only_The_Wall_And_The_Trimmed_Text()
    {
        _fake.On("POST Post/Create", $$"""
            {"id":77,"messageBody":"Hello","created":"2026-12-09T10:15:00.1234567Z","createdBy":"{{UserA}}","author":null,"likes":null,"comments":null,
             "images":[],"wallId":5,"wallName":"Runners","lastActivity":"0001-01-01T00:00:00","lastEdit":"0001-01-01T00:00:00","isEdited":false}
            """);

        var result = Parse(await Tools().CreatePost(5, "  Hello\nteam  ")).AsObject();

        var request = _fake.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.PathAndQuery, Is.EqualTo("Post/Create"));
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "wallId", "messageBody" }), "no images, pictureId or mentionedUserIds");
        Assert.That(body["wallId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(body["messageBody"]!.GetValue<string>(), Is.EqualTo("Hello\nteam"));

        Assert.That(result["postId"]!.GetValue<int>(), Is.EqualTo(77));
        Assert.That(result["wallId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(result["wallName"]!.GetValue<string>(), Is.EqualTo("Runners"));
        Assert.That(result["created"]!.GetValue<string>(), Is.EqualTo("2026-12-09T10:15:00Z"));
        Assert.That(result.Select(p => p.Key), Has.None.AnyOf("messageBody", "author", "lastActivity", "lastEdit", "createdBy", "images"));
    }

    [Test]
    public async Task CreatePost_Accepts_Exactly_The_Longest_Text_And_Twenty_Mentions()
    {
        _fake.On("POST Post/Create", """{"id":1,"wallId":5}""");
        var twenty = string.Join(" ", Enumerable.Repeat($"@[Rita](user:{UserB})", PostTools.MaxMentions));

        await Tools().CreatePost(5, new string('x', PostTools.MaxMessageLength));
        await Tools().CreatePost(5, twenty);

        Assert.That(_fake.Requests.Count, Is.EqualTo(2));
    }

    [TestCase(0, "Hello")]
    [TestCase(-3, "Hello")]
    [TestCase(5, "")]
    [TestCase(5, "   \n\t ")]
    [TestCase(5, null)]
    [TestCase(5, "Hi @[Rita](user:rita@example.com)")]
    [TestCase(5, "Hi @[Rita](user: 7c9e6679-7425-40de-944b-e07fc1f90ae7)")]
    [TestCase(5, "Hi @[](user:7c9e6679-7425-40de-944b-e07fc1f90ae7)")]
    [TestCase(5, "Hi @[Runners](group:runners)")]
    [TestCase(5, "Hi @[Rita](User:7c9e6679-7425-40de-944b-e07fc1f90ae7)")]
    [TestCase(5, "Hi @[x](group:\u0661)")]
    [TestCase(5, "Hi @[Runners](group:\u0661\u0662)")]
    [TestCase(5, "Hi @[Runners](group:\uFF11\uFF12)")]
    public async Task CreatePost_Refuses_Text_Simoona_Would_Mishandle(int wallId, string? messageBody)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().CreatePost(wallId, messageBody!));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreatePost_Refuses_Too_Long_Text_And_Too_Many_Mentions()
    {
        var tooMany = string.Join(" ", Enumerable.Repeat($"@[Rita](user:{UserB})", PostTools.MaxMentions + 1));
        var longLabel = $"@[{new string('l', 101)}](user:{UserB})";

        await Assert.ThrowsAsync<McpException>(() => Tools().CreatePost(5, new string('x', PostTools.MaxMessageLength + 1)));
        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreatePost(5, tooMany));
        Assert.That(error!.Message, Does.Contain("21 mentions"));
        await Assert.ThrowsAsync<McpException>(() => Tools().CreatePost(5, longLabel));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task CreatePost_Passes_On_A_Refusal()
    {
        _fake.On("POST Post/Create", string.Empty, HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().CreatePost(5, "Hello"));

        Assert.That(error!.Message, Does.Contain("403"));
    }

    // add_comment

    [Test]
    public async Task AddComment_Checks_The_Post_Then_Sends_Only_The_Post_And_The_Trimmed_Text()
    {
        _fake.On("GET Post/GetPost", Post(id: 7).ToJsonString())
            .On("POST Comment/Create", """{"commentId":901}""");

        var result = Parse(await Tools().AddComment(7, $"  Count me in @[Rita](user:{UserB})  ")).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Post/GetPost?postId=7"),
            (HttpMethod.Post, "Comment/Create"),
        }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "postId", "messageBody" }), "no images, pictureId or mentionedUserIds");
        Assert.That(body["postId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(body["messageBody"]!.GetValue<string>(), Is.EqualTo($"Count me in @[Rita](user:{UserB})"));

        Assert.That(result["commentId"]!.GetValue<int>(), Is.EqualTo(901));
        Assert.That(result["postId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(result["wallId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(result["wallName"]!.GetValue<string>(), Is.EqualTo("Runners"));
        Assert.That(result.Select(p => p.Key), Has.None.AnyOf("comments", "messageBody", "author"));
    }

    [Test]
    public async Task AddComment_Does_Not_Comment_When_The_Post_Does_Not_Exist()
    {
        // Comment/Create itself would answer 500 for an unknown post.
        _fake.On("GET Post/GetPost", """{"errorCode":602,"errorMessage":"Post not found"}""", HttpStatusCode.BadRequest)
            .On("POST Comment/Create", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddComment(404, "Hello"));

        Assert.That(error!.Message, Does.Contain("Post not found"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task AddComment_Refuses_A_Deleted_Post()
    {
        _fake.On("GET Post/GetPost", Post(id: 7, hidden: true).ToJsonString())
            .On("POST Comment/Create", """{"commentId":1}""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools().AddComment(7, "Hello"));

        Assert.That(error!.Message, Does.Contain("deleted"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task AddComment_Without_Post_Or_Event_Permission_Comments_Without_Reading_The_Post()
    {
        // Post/GetPost would refuse a user with only COMMENT_BASIC, who may still comment on any wall.
        _fake.On("GET Post/GetPost", string.Empty, HttpStatusCode.Forbidden)
            .On("POST Comment/Create", """{"commentId":902}""");

        var result = Parse(await Tools(Access.Permissions.Basic.Comment).AddComment(7, "Hello")).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Post, "Comment/Create") }));
        Assert.That(result["commentId"]!.GetValue<int>(), Is.EqualTo(902));
        Assert.That(result["postId"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(result.Select(p => p.Key), Has.None.AnyOf("wallId", "wallName"), "the wall is unknown when the post was not read");
    }

    [Test]
    public async Task AddComment_With_Comment_And_Event_Permission_Comments_When_The_Post_Cannot_Be_Read()
    {
        // Without POST_BASIC, Post/GetPost refuses posts on main and user-created walls; COMMENT_BASIC may comment on them.
        _fake.On("GET Post/GetPost", string.Empty, HttpStatusCode.Forbidden)
            .On("POST Comment/Create", """{"commentId":903}""");

        var result = Parse(await Tools(Access.Permissions.Basic.Comment, Access.Permissions.Basic.Event).AddComment(7, "Hello")).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Post/GetPost?postId=7"),
            (HttpMethod.Post, "Comment/Create"),
        }));
        Assert.That(result["commentId"]!.GetValue<int>(), Is.EqualTo(903));
        Assert.That(result.ContainsKey("wallId"), Is.False);
    }

    [Test]
    public async Task AddComment_With_Comment_And_Event_Permission_Still_Checks_A_Readable_Post()
    {
        _fake.On("GET Post/GetPost", Post(id: 7, hidden: true).ToJsonString())
            .On("POST Comment/Create", """{"commentId":1}""");

        var error = await Assert.ThrowsAsync<McpException>(() => Tools(Access.Permissions.Basic.Comment, Access.Permissions.Basic.Event).AddComment(7, "Hello"));

        Assert.That(error!.Message, Does.Contain("deleted"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AddComment_Passes_On_A_Refused_Read_When_Simoona_Would_Refuse_The_Comment_Too(bool canReadEveryPost)
    {
        // EVENT_BASIC alone may comment only where it may read; with POST_BASIC every post can be read, so a 403 is real.
        _fake.On("GET Post/GetPost", string.Empty, HttpStatusCode.Forbidden)
            .On("POST Comment/Create", """{"commentId":1}""");
        var tools = canReadEveryPost
            ? Tools(Access.Permissions.Basic.Post, Access.Permissions.Basic.Comment)
            : Tools(Access.Permissions.Basic.Event);

        var error = await Assert.ThrowsAsync<McpException>(() => tools.AddComment(7, "Hello"));

        Assert.That(error!.Message, Does.Contain("403"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task AddComment_Explains_A_Server_Failure_When_The_Post_Could_Not_Be_Read()
    {
        _fake.On("POST Comment/Create", string.Empty, HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Tools(Access.Permissions.Basic.Comment).AddComment(404, "Hello"));

        Assert.That(error!.Message, Does.Contain("HTTP 500").And.Contain("could not be read first").And.Contain("check postId"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Post }));
    }

    [TestCase(0, "Hello")]
    [TestCase(7, "")]
    [TestCase(7, "  ")]
    [TestCase(7, "Hi @[Rita](user:rita)")]
    [TestCase(7, "Hi @[Runners](group:\u0661\u0662)")]
    public async Task AddComment_Refuses_Bad_Arguments_Before_Calling_Simoona(int postId, string messageBody)
    {
        await Assert.ThrowsAsync<McpException>(() => Tools().AddComment(postId, messageBody));
        await Assert.ThrowsAsync<McpException>(() => Tools().AddComment(7, new string('x', PostTools.MaxMessageLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // Annotations

    [Test]
    public void Read_Tools_Are_Read_Only_And_Write_Tools_Are_Additive()
    {
        var tools = typeof(PostTools).GetMethods()
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .OfType<McpServerToolAttribute>()
            .ToDictionary(t => t.Name!);

        Assert.That(tools.Keys, Is.EquivalentTo(ReadTools.Concat(WriteTools)));
        Assert.That(ReadTools.All(name => tools[name].ReadOnly && tools[name].Idempotent), Is.True);
        Assert.That(WriteTools.All(name => !tools[name].ReadOnly && !tools[name].Idempotent), Is.True);
        Assert.That(tools.Values.All(t => !t.Destructive && !t.OpenWorld), Is.True);
        Assert.That(typeof(PostTools).GetCustomAttribute<ToolAreaAttribute>()!.Name, Is.EqualTo("posts"));
    }

    [Test]
    public void Every_Tool_Names_Its_Permissions_And_Describes_Every_Parameter()
    {
        foreach (var method in typeof(PostTools).GetMethods().Where(m => m.GetCustomAttribute<McpServerToolAttribute>() != null))
        {
            Assert.That(method.GetCustomAttribute<RequiresPermissionAttribute>()?.AnyOf, Is.Not.Empty, method.Name);
            Assert.That(method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, method.Name);
            var parameters = method.GetParameters();
            Assert.That(parameters[^1].ParameterType, Is.EqualTo(typeof(CancellationToken)), method.Name);
            Assert.That(
                parameters[..^1].Where(p => p.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>() == null).Select(p => p.Name),
                Is.Empty,
                method.Name);
        }

        Assert.That(PermissionsOf(nameof(PostTools.AddComment)), Is.EquivalentTo(new[] { Access.Permissions.Basic.Comment, Access.Permissions.Basic.Event }));
        Assert.That(PermissionsOf(nameof(PostTools.CreatePost)), Is.EquivalentTo(new[] { Access.Permissions.Basic.Post, Access.Permissions.Basic.Event }));
        Assert.That(PermissionsOf(nameof(PostTools.ListFeedPosts)), Is.EquivalentTo(new[] { Access.Permissions.Basic.Post }));
    }

    private static IReadOnlyList<string> PermissionsOf(string method)
    {
        return typeof(PostTools).GetMethod(method)!.GetCustomAttribute<RequiresPermissionAttribute>()!.AnyOf;
    }

    /// <summary>A post as Wall/Posts and Post/GetPost return it, with four visible comments (ids 1, 2, 3, 5) and a deleted one (4).</summary>
    private static JsonObject Post(int id, bool hidden = false, string? body = null, string? commentBody = null)
    {
        var message = hidden ? string.Empty : body ?? $"Run with @[Rita Runner](user:{UserB}) and @[Runners club](group:12)!";
        return new JsonObject
        {
            ["id"] = id,
            ["messageBody"] = message,
            ["created"] = "2026-11-16T10:00:00",
            ["createdBy"] = UserA,
            ["isLiked"] = true,
            ["likes"] = new JsonArray(Like(UserB), Like(UserA)),
            ["author"] = new JsonObject { ["userId"] = UserA, ["fullName"] = "Ona Author", ["pictureId"] = "pic-a" },
            ["comments"] = new JsonArray(
                Comment(1, commentBody ?? "First"),
                Comment(2, commentBody ?? "Second"),
                Comment(3, commentBody ?? "Third"),
                Comment(4, string.Empty, hidden: true),
                Comment(5, $"Count me in, @[Ona Author](user:{UserA})")),
            ["images"] = hidden ? null : new JsonArray("img-1"),
            ["sharedEventId"] = "e1",
            ["sharedEvent"] = new JsonObject
            {
                ["id"] = "e1",
                ["name"] = "Marathon",
                ["imageName"] = "m.jpg",
                ["location"] = "Vilnius",
                ["startDate"] = "2026-12-01T07:00:00",
                ["isCancelled"] = true,
                ["attendees"] = new JsonArray(new JsonObject { ["userId"] = UserB, ["fullName"] = "Rita Runner" }),
            },
            ["wallId"] = 5,
            ["wallName"] = "Runners",
            ["eventId"] = null,
            ["lastActivity"] = "2026-11-17T08:30:05.9930000",
            ["canModerate"] = true,
            ["isEdited"] = false,
            ["isHiddenFromAllWalls"] = false,
            ["modified"] = "2026-11-17T08:30:05",
            ["lastEdit"] = "2026-11-16T10:00:00",
            ["isWatched"] = true,
            ["isHidden"] = hidden,
        };
    }

    private static JsonObject Comment(int id, string body, bool hidden = false)
    {
        return new JsonObject
        {
            ["id"] = id,
            ["postId"] = 7,
            ["messageBody"] = body,
            ["created"] = "2026-11-16T11:05:00",
            ["lastEdit"] = "2026-11-16T11:05:00",
            ["isLiked"] = false,
            ["likes"] = new JsonArray(Like(UserA)),
            ["author"] = new JsonObject { ["userId"] = UserB, ["fullName"] = "Rita Runner", ["pictureId"] = "pic-b" },
            ["images"] = null,
            ["pictureId"] = null,
            ["canModerate"] = false,
            ["isEdited"] = false,
            ["isHidden"] = hidden,
        };
    }

    private static JsonObject Like(string userId)
    {
        return new JsonObject { ["userId"] = userId, ["fullName"] = "Someone", ["pictureId"] = null, ["type"] = 0, ["emojiName"] = null };
    }

    private static string FeedOf(int count, Func<int, JsonObject> post)
    {
        return new JsonObject
        {
            ["pagedList"] = new JsonArray(Enumerable.Range(0, count).Select(i => (JsonNode?)post(i)).ToArray()),
            ["pageSize"] = PostTools.FeedPageSize,
        }.ToJsonString();
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private void AssertOnlyGets()
    {
        Assert.That(_fake.Requests, Is.Not.Empty);
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    /// <summary>The tools as a user with the given permissions sees them; by default POST_BASIC, COMMENT_BASIC and EVENT_BASIC.</summary>
    private PostTools Tools(params string[] permissions)
    {
        string[] held = permissions.Length > 0 ? permissions : [Access.Permissions.Basic.Post, Access.Permissions.Basic.Comment, Access.Permissions.Basic.Event];
        return new PostTools(_fake.Client, new SimoonaIdentity(UserA, "ona", "Ona Author", "visma", held, canWrite: true));
    }
}
