using System.Threading.Tasks;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using NUnit.Framework;
using Simoona.Mcp.Access;
using Simoona.Mcp.Tools;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class BookToolTests
{
    private const string MyUserId = "me-1";

    private const string DetailsJson = """
        {"bookDetails":{"id":5,"bookOfficeId":12,"isbn":"978-0-13-468599-1","title":"Clean Code","author":"Robert C. Martin",
          "url":"https://books.google.com/x","canBeTaken":true,"availableCount":1,"ownerId":"o1","ownerFullName":"Olga Owner",
          "note":"Ask Tom first","coverUrl":"https://img/x.jpg",
          "bookLogs":[
            {"userId":"ME-1","logId":40,"takenFrom":"2026-12-01T08:30:00.1234567","takenTill":"0001-01-01T00:00:00","returned":null,"fullName":"Ona Me","pictureId":"p1"},
            {"userId":"u2","logId":39,"takenFrom":"2026-11-20T10:00:00","takenTill":"0001-01-01T00:00:00","returned":null,"fullName":"Petras Other","pictureId":"p2"},
            {"userId":"u3","logId":30,"takenFrom":"2026-10-01T09:00:00","takenTill":"0001-01-01T00:00:00","returned":"2026-10-15T16:45:00","fullName":"Rita Reader","pictureId":"p3"},
            {"userId":"u4","logId":20,"takenFrom":"2026-01-01T09:00:00","takenTill":"0001-01-01T00:00:00","returned":"2026-02-01T09:00:00","fullName":"Sam Older","pictureId":null}]},
         "quantityByOffice":[{"officeId":1,"officeName":"Vilnius","bookQuantity":3,"availableCount":1},{"officeId":2,"officeName":"Kaunas","bookQuantity":0,"availableCount":0}]}
        """;

    private FakeSimoona _fake = null!;

    [SetUp]
    public void SetUp()
    {
        _fake = new FakeSimoona();
    }

    // list_offices

    [Test]
    public async Task ListOffices_Gets_The_Office_Dropdown_And_Keeps_Id_And_Name()
    {
        _fake.On("GET Office/GetAllOfficesForDropdown", """[{"id":1,"name":"Vilnius","organizationId":2},{"id":2,"name":"Kaunas"}]""");

        var offices = Parse(await Books().ListOffices()).AsArray();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Get, "Office/GetAllOfficesForDropdown", (string?)null) }));
        Assert.That(offices.Count, Is.EqualTo(2));
        Assert.That(offices[0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "id", "name" }));
        Assert.That(offices[0]!["name"]!.GetValue<string>(), Is.EqualTo("Vilnius"));
    }

    // search_books

    [Test]
    public async Task SearchBooks_Sends_Office_Paging_Trimmed_Search_And_Availability()
    {
        _fake.On("GET Book/ListByOffice", """
            {"entries":[{"id":12,"title":"Clean Code","author":"Robert C. Martin","url":"https://books.google.com/x","coverUrl":"https://img/x.jpg",
              "quantityLeft":1,"readers":[{"id":"u2","fullName":"Petras Other","pictureId":"p2"}],"takenByCurrentUser":false}],
             "page":2,"pageSize":10,"itemCount":11,"pageCount":2}
            """);

        var result = Parse(await Books().SearchBooks(3, search: "  clean code ", onlyAvailable: true, page: 2, pageSize: 10));

        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo("Book/ListByOffice?officeId=3&page=2&pageSize=10&searchString=clean%20code&onlyAvailable=true"));
        Assert.That(_fake.Requests.Single().Body, Is.Null);
        Assert.That(result["page"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["pageCount"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(result["itemCount"]!.GetValue<int>(), Is.EqualTo(11));

        var book = result["items"]![0]!.AsObject();
        Assert.That(book.Select(p => p.Key), Is.EquivalentTo(new[] { "bookOfficeId", "title", "author", "url", "availableCount", "takenByMe", "borrowers" }));
        Assert.That(book["bookOfficeId"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(book["availableCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(book["takenByMe"]!.GetValue<bool>(), Is.False);
        Assert.That(book["borrowers"]![0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "id", "fullName" }));
        Assert.That(book["borrowers"]![0]!["fullName"]!.GetValue<string>(), Is.EqualTo("Petras Other"));
    }

    [Test]
    public async Task SearchBooks_Leaves_Out_An_Empty_Search_And_A_False_Availability_Filter()
    {
        _fake.On("GET Book/ListByOffice", """{"entries":[],"page":1,"pageSize":25,"itemCount":0,"pageCount":0}""");

        var result = Parse(await Books().SearchBooks(3, search: "   "));

        Assert.That(_fake.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo($"Book/ListByOffice?officeId=3&page=1&pageSize={BookTools.DefaultPageSize}"));
        Assert.That(result["items"]!.AsArray(), Is.Empty);
    }

    [TestCase(0, null, 1, 25)]
    [TestCase(-1, null, 1, 25)]
    [TestCase(3, " a ", 1, 25)]
    [TestCase(3, null, 0, 25)]
    [TestCase(3, null, 1, 0)]
    [TestCase(3, null, 1, 101)]
    public async Task SearchBooks_Refuses_Bad_Arguments_Before_Calling_Simoona(int officeId, string? search, int page, int pageSize)
    {
        await Assert.ThrowsAsync<McpException>(() => Books().SearchBooks(officeId, search, page: page, pageSize: pageSize));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task SearchBooks_Refuses_A_Search_Longer_Than_The_Limit()
    {
        await Assert.ThrowsAsync<McpException>(() => Books().SearchBooks(3, new string('x', BookTools.MaxSearchLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // get_book

    [Test]
    public async Task GetBook_Asks_For_The_Copy_And_Keeps_What_A_Reader_Needs()
    {
        _fake.On("GET Book/Details", DetailsJson);

        var book = Parse(await Books().GetBook(12, historyLimit: 1)).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Get, "Book/Details?bookOfficeId=12", (string?)null) }));
        Assert.That(book.Select(p => p.Key), Is.EquivalentTo(new[]
        {
            "bookId", "bookOfficeId", "isbn", "title", "author", "url", "note", "donatedBy", "availableCount", "takenByMe", "canTake",
            "currentBorrowers", "returnedLoanCount", "returnedLoans", "offices",
        }));
        Assert.That(book["bookId"]!.GetValue<int>(), Is.EqualTo(5));
        Assert.That(book["bookOfficeId"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(book["note"]!.GetValue<string>(), Is.EqualTo("Ask Tom first"));
        Assert.That(book["donatedBy"]!["id"]!.GetValue<string>(), Is.EqualTo("o1"));
        Assert.That(book["donatedBy"]!["fullName"]!.GetValue<string>(), Is.EqualTo("Olga Owner"));

        // The caller holds a copy (user ids compared ignoring case), so Take would refuse despite a free copy.
        Assert.That(book["availableCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(book["takenByMe"]!.GetValue<bool>(), Is.True);
        Assert.That(book["canTake"]!.GetValue<bool>(), Is.False);

        var borrowers = book["currentBorrowers"]!.AsArray();
        Assert.That(borrowers.Count, Is.EqualTo(2));
        Assert.That(borrowers[0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "id", "fullName", "takenFrom" }));
        Assert.That(borrowers[0]!["takenFrom"]!.GetValue<string>(), Is.EqualTo("2026-12-01T08:30:00Z"));
        Assert.That(borrowers[1]!["fullName"]!.GetValue<string>(), Is.EqualTo("Petras Other"));

        Assert.That(book["returnedLoanCount"]!.GetValue<int>(), Is.EqualTo(2));
        var history = book["returnedLoans"]!.AsArray();
        Assert.That(history.Count, Is.EqualTo(1));
        Assert.That(history[0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "fullName", "takenFrom", "returned" }));
        Assert.That(history[0]!["fullName"]!.GetValue<string>(), Is.EqualTo("Rita Reader"));
        Assert.That(history[0]!["returned"]!.GetValue<string>(), Is.EqualTo("2026-10-15T16:45:00Z"));

        var offices = book["offices"]!.AsArray();
        Assert.That(offices.Count, Is.EqualTo(2));
        Assert.That(offices[0]!.AsObject().Select(p => p.Key), Is.EqualTo(new[] { "officeId", "officeName", "copies", "availableCount" }));
        Assert.That(offices[0]!["copies"]!.GetValue<int>(), Is.EqualTo(3));

        var json = book.ToJsonString();
        Assert.That(json, Does.Not.Contain("pictureId").And.Not.Contain("takenTill").And.Not.Contain("logId").And.Not.Contain("coverUrl").And.Not.Contain("0001-01-01"));
    }

    [Test]
    public async Task GetBook_Offers_Taking_A_Free_Copy_The_Caller_Does_Not_Hold()
    {
        _fake.On("GET Book/Details", """
            {"bookDetails":{"id":5,"bookOfficeId":12,"title":"T","author":"A","availableCount":2,"ownerId":null,"ownerFullName":null,
              "bookLogs":[{"userId":"u3","takenFrom":"2026-10-01T09:00:00","returned":"2026-10-15T16:45:00","fullName":"Rita Reader"}]},
             "quantityByOffice":[]}
            """);

        var book = Parse(await Books().GetBook(12, historyLimit: 0));

        Assert.That(book["takenByMe"]!.GetValue<bool>(), Is.False);
        Assert.That(book["canTake"]!.GetValue<bool>(), Is.True);
        Assert.That(book["donatedBy"], Is.Null);
        Assert.That(book["returnedLoanCount"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(book["returnedLoans"]!.AsArray(), Is.Empty);
    }

    [Test]
    public async Task GetBook_Explains_The_500_Simoona_Gives_For_An_Unknown_Copy()
    {
        _fake.On("GET Book/Details", "<html>InvalidOperationException</html>", HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().GetBook(999));

        Assert.That(error!.Message, Does.Contain("HTTP 500").And.Contain("bookOfficeId 999 does not exist").And.Contain("search_books"));
        Assert.That(error.Message, Does.Not.Contain("html"));
    }

    [Test]
    public async Task GetBook_Gives_Times_That_Already_Carry_A_Zone_In_Utc_Without_A_Second_Z()
    {
        _fake.On("GET Book/Details", """
            {"bookDetails":{"id":5,"bookOfficeId":12,"title":"T","author":"A","availableCount":0,
              "bookLogs":[
                {"userId":"u2","takenFrom":"2026-11-20T10:00:00Z","returned":null,"fullName":"Petras Other"},
                {"userId":"u3","takenFrom":"2026-10-01T11:00:00+02:00","returned":"2026-10-15T18:45:00+02:00","fullName":"Rita Reader"}]},
             "quantityByOffice":[]}
            """);

        var book = Parse(await Books().GetBook(12));

        Assert.That(book["currentBorrowers"]![0]!["takenFrom"]!.GetValue<string>(), Is.EqualTo("2026-11-20T10:00:00Z"));
        Assert.That(book["returnedLoans"]![0]!["takenFrom"]!.GetValue<string>(), Is.EqualTo("2026-10-01T09:00:00Z"));
        Assert.That(book["returnedLoans"]![0]!["returned"]!.GetValue<string>(), Is.EqualTo("2026-10-15T16:45:00Z"));
    }

    [Test]
    public async Task GetBook_Passes_Other_Failures_On_Unchanged()
    {
        _fake.On("GET Book/Details", "\"Missing permission\"", HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().GetBook(12));

        Assert.That(error!.Message, Does.Contain("403"));
    }

    [TestCase(0, 10)]
    [TestCase(12, -1)]
    [TestCase(12, 51)]
    public async Task GetBook_Refuses_Bad_Arguments_Before_Calling_Simoona(int bookOfficeId, int historyLimit)
    {
        await Assert.ThrowsAsync<McpException>(() => Books().GetBook(bookOfficeId, historyLimit));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // take_book

    [Test]
    public async Task TakeBook_Puts_The_Copy_Id_In_The_Query_With_No_Body()
    {
        _fake.On("PUT Book/Take", string.Empty);

        var result = Parse(await Books().TakeBook(12));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Put, "Book/Take?bookOfficeId=12", (string?)null) }));
        Assert.That(result["taken"]!.GetValue<bool>(), Is.True);
        Assert.That(result["bookOfficeId"]!.GetValue<int>(), Is.EqualTo(12));
    }

    [Test]
    public async Task TakeBook_Passes_On_Why_Simoona_Refused()
    {
        _fake.On("PUT Book/Take", "\"Same book is already registered as taken by you.\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().TakeBook(12));

        Assert.That(error!.Message, Does.Contain("Same book is already registered as taken by you."));
    }

    [TestCase(0)]
    [TestCase(-5)]
    public async Task TakeBook_And_ReturnBook_Refuse_A_Bad_Id_Before_Calling_Simoona(int bookOfficeId)
    {
        await Assert.ThrowsAsync<McpException>(() => Books().TakeBook(bookOfficeId));
        await Assert.ThrowsAsync<McpException>(() => Books().ReturnBook(bookOfficeId));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // return_book

    [Test]
    public async Task ReturnBook_Puts_The_Copy_Id_In_The_Query_With_No_Body()
    {
        _fake.On("PUT Book/Return", string.Empty);

        var result = Parse(await Books().ReturnBook(12));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Put, "Book/Return?bookOfficeId=12", (string?)null) }));
        Assert.That(result["returned"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ReturnBook_Passes_On_Why_Simoona_Refused()
    {
        _fake.On("PUT Book/Return", "\"Book cannot be returned\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().ReturnBook(12));

        Assert.That(error!.Message, Does.Contain("Book cannot be returned"));
    }

    // report_book_problem

    [TestCase("not_found", "Did not find this book")]
    [TestCase("LOST", "Lost this book")]
    [TestCase(" other ", "Other")]
    public async Task ReportBookProblem_Checks_The_Copy_Then_Sends_The_Web_Clients_Reason_Label(string reason, string label)
    {
        _fake.On("GET Book/Details", DetailsJson).On("PUT Book/Report", string.Empty);

        var result = Parse(await Books().ReportBookProblem(12, reason, "  Not on the shelf since Monday  "));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Book/Details?bookOfficeId=12"),
            (HttpMethod.Put, "Book/Report"),
        }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EqualTo(new[] { "bookOfficeId", "report", "comment" }));
        Assert.That(body["bookOfficeId"]!.GetValue<int>(), Is.EqualTo(12));
        Assert.That(body["report"]!.GetValue<string>(), Is.EqualTo(label));
        Assert.That(body["comment"]!.GetValue<string>(), Is.EqualTo("Not on the shelf since Monday"));
        Assert.That(result["reported"]!.GetValue<bool>(), Is.True);
        Assert.That(result["title"]!.GetValue<string>(), Is.EqualTo("Clean Code"));
        Assert.That(result.AsObject().ContainsKey("bookLogs"), Is.False);
    }

    [Test]
    public async Task ReportBookProblem_Sends_An_Empty_Comment_When_There_Is_None()
    {
        _fake.On("GET Book/Details", DetailsJson).On("PUT Book/Report", string.Empty);

        await Books().ReportBookProblem(12, "lost");

        Assert.That(JsonNode.Parse(_fake.Requests[^1].Body!)!["comment"]!.GetValue<string>(), Is.Empty);
    }

    [Test]
    public async Task ReportBookProblem_Sends_No_Report_For_A_Copy_That_Does_Not_Exist()
    {
        _fake.On("GET Book/Details", string.Empty, HttpStatusCode.InternalServerError).On("PUT Book/Report", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().ReportBookProblem(999, "lost"));

        Assert.That(error!.Message, Does.Contain("bookOfficeId 999 does not exist"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [Test]
    public async Task ReportBookProblem_Passes_On_Why_Simoona_Refused_The_Report()
    {
        _fake.On("GET Book/Details", DetailsJson)
            .On("PUT Book/Report", """{"errorCode":1,"errorMessage":"This personal access token is read-only"}""", HttpStatusCode.Forbidden);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().ReportBookProblem(12, "lost"));

        Assert.That(error!.Message, Is.EqualTo("Not allowed (HTTP 403): This personal access token is read-only"));
        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Book/Details?bookOfficeId=12"),
            (HttpMethod.Put, "Book/Report"),
        }));
    }

    [TestCase(0, "lost", null)]
    [TestCase(12, "missing", null)]
    [TestCase(12, "", null)]
    [TestCase(12, "other", null)]
    [TestCase(12, "other", "   ")]
    public async Task ReportBookProblem_Refuses_Bad_Arguments_Before_Calling_Simoona(int bookOfficeId, string reason, string? comment)
    {
        await Assert.ThrowsAsync<McpException>(() => Books().ReportBookProblem(bookOfficeId, reason, comment));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public async Task ReportBookProblem_Refuses_A_Comment_Longer_Than_The_Limit()
    {
        await Assert.ThrowsAsync<McpException>(() => Books().ReportBookProblem(12, "lost", new string('x', BookTools.MaxCommentLength + 1)));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // lookup_book_by_isbn

    [Test]
    public async Task LookupBookByIsbn_Sends_The_Trimmed_Isbn_And_Keeps_Title_Author_And_Link()
    {
        _fake.On("GET Book/FindByIsbn", """{"title":"Effective Java","author":"Joshua Bloch","url":"https://books.google.com/e","coverImageUrl":"https://img/e.jpg","ownerId":null}""");

        var result = Parse(await Books().LookupBookByIsbn(" 978-0-13-468599-1 ")).AsObject();

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery, r.Body)), Is.EqualTo(new[] { (HttpMethod.Get, "Book/FindByIsbn?isbn=978-0-13-468599-1", (string?)null) }));
        Assert.That(result.Select(p => p.Key), Is.EqualTo(new[] { "found", "isbn", "title", "author", "url" }));
        Assert.That(result["found"]!.GetValue<bool>(), Is.True);
        Assert.That(result["title"]!.GetValue<string>(), Is.EqualTo("Effective Java"));
        Assert.That(result["author"]!.GetValue<string>(), Is.EqualTo("Joshua Bloch"));
    }

    [Test]
    public async Task LookupBookByIsbn_Drops_Simoonas_No_Author_Placeholder()
    {
        _fake.On("GET Book/FindByIsbn", """{"title":"Anonymous Tales","author":"Authors not set","url":null}""");

        var result = Parse(await Books().LookupBookByIsbn("9780000000001"));

        Assert.That(result["author"], Is.Null);
    }

    [TestCase("\"101\"", "already_in_library")]
    [TestCase("\"100\"", "not_found")]
    public async Task LookupBookByIsbn_Turns_Simoonas_Book_Codes_Into_A_Reason(string body, string reason)
    {
        _fake.On("GET Book/FindByIsbn", body, HttpStatusCode.BadRequest);

        var result = Parse(await Books().LookupBookByIsbn("9780134685991"));

        Assert.That(result["found"]!.GetValue<bool>(), Is.False);
        Assert.That(result["reason"]!.GetValue<string>(), Is.EqualTo(reason));
        Assert.That(result["isbn"]!.GetValue<string>(), Is.EqualTo("9780134685991"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.All.EqualTo(HttpMethod.Get));
    }

    [TestCase("0-8044-2957-X")]
    [TestCase("080442957x")]
    public async Task LookupBookByIsbn_Accepts_An_Isbn10_Ending_In_X_And_Sends_It_As_Given(string isbn)
    {
        _fake.On("GET Book/FindByIsbn", """{"title":"T","author":"A","url":null}""");

        var result = Parse(await Books().LookupBookByIsbn(isbn));

        Assert.That(_fake.Requests.Single().PathAndQuery, Is.EqualTo($"Book/FindByIsbn?isbn={isbn}"));
        Assert.That(result["isbn"]!.GetValue<string>(), Is.EqualTo(isbn));
    }

    [Test]
    public async Task LookupBookByIsbn_Explains_A_Google_Books_Failure()
    {
        _fake.On("GET Book/FindByIsbn", "<html>GoogleApiException</html>", HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().LookupBookByIsbn("9780134685991"));

        Assert.That(error!.Message, Does.Contain("Google Books"));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("isbn:978")]
    [TestCase("978 0134")]
    [TestCase("---")]
    [TestCase("978013468599100000000")]
    public async Task LookupBookByIsbn_Refuses_A_Bad_Isbn_Before_Calling_Simoona(string isbn)
    {
        await Assert.ThrowsAsync<McpException>(() => Books().LookupBookByIsbn(isbn));
        Assert.That(_fake.Requests, Is.Empty);
    }

    // create_book

    [Test]
    public async Task CreateBook_Checks_The_Offices_Then_Posts_Only_The_Fields_Simoona_Uses()
    {
        _fake.On("GET Office/GetAllOfficesForDropdown", """[{"id":1,"name":"Vilnius"},{"id":2,"name":"Kaunas"}]""").On("POST Book/Create", string.Empty);

        var result = Parse(await Books(Permissions.Admin.Book, Permissions.Basic.Office).CreateBook(
            "  Clean Code ",
            " Robert C. Martin ",
            [new OfficeCopies { OfficeId = 1, Quantity = 2 }, new OfficeCopies { OfficeId = 2, Quantity = 1 }],
            isbn: " 978-0-13-235088-4 ",
            url: " https://books.google.com/c ",
            note: " Donated after the meetup ",
            ownerUserId: " o1 "));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Office/GetAllOfficesForDropdown"),
            (HttpMethod.Post, "Book/Create"),
        }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body.Select(p => p.Key), Is.EquivalentTo(new[] { "isbn", "title", "author", "url", "quantityByOffice", "ownerId", "note" }));
        Assert.That(body["isbn"]!.GetValue<string>(), Is.EqualTo("978-0-13-235088-4"));
        Assert.That(body["title"]!.GetValue<string>(), Is.EqualTo("Clean Code"));
        Assert.That(body["author"]!.GetValue<string>(), Is.EqualTo("Robert C. Martin"));
        Assert.That(body["url"]!.GetValue<string>(), Is.EqualTo("https://books.google.com/c"));
        Assert.That(body["note"]!.GetValue<string>(), Is.EqualTo("Donated after the meetup"));
        Assert.That(body["ownerId"]!.GetValue<string>(), Is.EqualTo("o1"));
        Assert.That(body["quantityByOffice"]!.ToJsonString(), Is.EqualTo("""[{"officeId":1,"bookQuantity":2},{"officeId":2,"bookQuantity":1}]"""));

        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
        Assert.That(result["copies"]!.AsArray().Count, Is.EqualTo(2));
        Assert.That(result["next"]!.GetValue<string>(), Does.Contain("search_books"));
    }

    [Test]
    public async Task CreateBook_Without_The_Office_Permission_Skips_The_Office_Check_And_Sends_Nulls_For_Empty_Fields()
    {
        _fake.On("POST Book/Create", string.Empty);

        await Books(Permissions.Admin.Book).CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 7, Quantity = 1 }], isbn: "  ", url: "", note: " ", ownerUserId: null);

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[] { (HttpMethod.Post, "Book/Create") }));
        var body = JsonNode.Parse(_fake.Requests[^1].Body!)!.AsObject();
        Assert.That(body["isbn"], Is.Null);
        Assert.That(body["url"], Is.Null);
        Assert.That(body["note"], Is.Null);
        Assert.That(body["ownerId"], Is.Null);
        Assert.That(body.ContainsKey("ownerFullName"), Is.False);
    }

    [Test]
    public async Task CreateBook_Refuses_An_Office_That_Does_Not_Exist_Without_Posting()
    {
        _fake.On("GET Office/GetAllOfficesForDropdown", """[{"id":1,"name":"Vilnius"}]""").On("POST Book/Create", string.Empty);

        var error = await Assert.ThrowsAsync<McpException>(() => Books(Permissions.Admin.Book, Permissions.Basic.Office)
            .CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 1, Quantity = 1 }, new OfficeCopies { OfficeId = 9, Quantity = 1 }]));

        Assert.That(error!.Message, Does.Contain("9").And.Contain("list_offices"));
        Assert.That(_fake.Requests.Select(r => r.Method), Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [TestCase("978-0-13-235088-4", "ISBN 978-0-13-235088-4")]
    [TestCase(null, "titled 'Clean Code'")]
    public async Task CreateBook_Explains_That_The_Book_Already_Exists(string? isbn, string expected)
    {
        _fake.On("POST Book/Create", "\"101\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 1, Quantity = 1 }], isbn: isbn));

        Assert.That(error!.Message, Does.Contain(expected).And.Contain("Nothing was added"));
    }

    [Test]
    public async Task CreateBook_Skips_The_Office_Check_When_The_Office_Permission_Was_Taken_Away()
    {
        _fake.On("GET Office/GetAllOfficesForDropdown", "\"Missing permission\"", HttpStatusCode.Forbidden).On("POST Book/Create", string.Empty);

        var result = Parse(await Books(Permissions.Admin.Book, Permissions.Basic.Office)
            .CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 1, Quantity = 1 }]));

        Assert.That(_fake.Requests.Select(r => (r.Method, r.PathAndQuery)), Is.EqualTo(new[]
        {
            (HttpMethod.Get, "Office/GetAllOfficesForDropdown"),
            (HttpMethod.Post, "Book/Create"),
        }));
        Assert.That(result["created"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task CreateBook_Passes_On_Other_Refusals_Unchanged()
    {
        _fake.On("POST Book/Create", "\"102\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 1, Quantity = 1 }]));

        Assert.That(error!.Message, Is.EqualTo(SimoonaApiClient.DescribeFailure(HttpStatusCode.BadRequest, "\"102\"")));
    }

    [Test]
    public async Task CreateBook_Names_The_Likely_Causes_Of_A_500()
    {
        _fake.On("POST Book/Create", "<html>DbUpdateException</html>", HttpStatusCode.InternalServerError);

        var error = await Assert.ThrowsAsync<McpException>(() => Books().CreateBook("Clean Code", "Robert C. Martin", [new OfficeCopies { OfficeId = 1, Quantity = 1 }], ownerUserId: "nobody"));

        Assert.That(error!.Message, Does.Contain("officeId").And.Contain("ownerUserId"));
    }

    [TestCaseSource(nameof(BadCreateArguments))]
    public async Task CreateBook_Refuses_Bad_Arguments_Before_Calling_Simoona(string title, string author, OfficeCopies[] copies, string? isbn, string? url, string? note, string? ownerUserId)
    {
        await Assert.ThrowsAsync<McpException>(() => Books(Permissions.Admin.Book, Permissions.Basic.Office).CreateBook(title, author, copies, isbn, url, note, ownerUserId));
        Assert.That(_fake.Requests, Is.Empty);
    }

    [Test]
    public void OfficeCopies_Binds_From_The_Json_An_Mcp_Client_Sends()
    {
        var copies = JsonSerializer.Deserialize<OfficeCopies[]>("""[{"officeId":3,"quantity":2}]""", McpJsonUtilities.DefaultOptions)!;

        Assert.That(copies.Single().OfficeId, Is.EqualTo(3));
        Assert.That(copies.Single().Quantity, Is.EqualTo(2));
    }

    [Test]
    public void CreateBook_Schema_Describes_The_Copies_And_Requires_Title_Author_And_Copies()
    {
        var entry = BookEntries().Single(e => e.Name == "create_book");
        var schema = ToolCatalog.Create([entry]).Single().ProtocolTool.InputSchema;

        var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.That(required, Is.EquivalentTo(new[] { "title", "author", "copies" }));
        var item = schema.GetProperty("properties").GetProperty("copies").GetProperty("items").GetProperty("properties");
        Assert.That(item.GetProperty("officeId").GetProperty("description").GetString(), Does.Contain("list_offices"));
        Assert.That(item.TryGetProperty("quantity", out _), Is.True);
    }

    // Annotations

    [Test]
    public void Book_Tools_Are_Annotated_And_Bound_To_The_Book_Permissions()
    {
        var tools = BookEntries().ToDictionary(e => e.Name);

        // (ReadOnly, Destructive, Idempotent, OpenWorld). Only lookup_book_by_isbn reaches outside Simoona (Google Books).
        var expected = new Dictionary<string, (bool, bool, bool, bool)>
        {
            ["list_offices"] = (true, false, true, false),
            ["search_books"] = (true, false, true, false),
            ["get_book"] = (true, false, true, false),
            ["take_book"] = (false, false, true, false),
            ["return_book"] = (false, false, true, false),
            ["report_book_problem"] = (false, false, false, false),
            ["lookup_book_by_isbn"] = (true, false, true, true),
            ["create_book"] = (false, false, true, false),
        };

        Assert.That(tools.Keys, Is.EquivalentTo(expected.Keys));
        Assert.That(tools.Values.Select(t => t.Area), Is.All.EqualTo("books"));
        foreach (var (name, annotations) in expected)
        {
            var tool = tools[name].Tool;
            Assert.That((tool.ReadOnly, tool.Destructive, tool.Idempotent, tool.OpenWorld), Is.EqualTo(annotations), name);
        }

        Assert.That(tools["list_offices"].RequiredAnyOf, Is.EqualTo(new[] { Permissions.Basic.Office }));
        foreach (var name in new[] { "search_books", "get_book", "take_book", "return_book", "report_book_problem" })
        {
            Assert.That(tools[name].RequiredAnyOf, Is.EqualTo(new[] { Permissions.Basic.Book }), name);
        }

        Assert.That(tools["lookup_book_by_isbn"].RequiredAnyOf, Is.EqualTo(new[] { Permissions.Admin.Book }));
        Assert.That(tools["create_book"].RequiredAnyOf, Is.EqualTo(new[] { Permissions.Admin.Book }));
    }

    [Test]
    public void Every_Book_Tool_Parameter_Has_A_Description_And_Ends_With_A_Cancellation_Token()
    {
        foreach (var entry in BookEntries())
        {
            Assert.That(entry.Method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(), Is.Not.Null, entry.Name);
            var parameters = entry.Method.GetParameters();
            Assert.That(parameters[^1].ParameterType, Is.EqualTo(typeof(CancellationToken)), entry.Name);
            Assert.That(parameters[^1].HasDefaultValue, Is.True, entry.Name);
            Assert.That(
                parameters[..^1].Where(p => p.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>() == null).Select(p => p.Name),
                Is.Empty,
                entry.Name);
        }
    }

    private static IEnumerable<TestCaseData> BadCreateArguments()
    {
        OfficeCopies[] one = [new OfficeCopies { OfficeId = 1, Quantity = 1 }];

        yield return new TestCaseData(" ", "Author", one, null, null, null, null).SetName("CreateBook_Refuses_An_Empty_Title");
        yield return new TestCaseData(new string('t', BookTools.MaxTitleLength + 1), "Author", one, null, null, null, null).SetName("CreateBook_Refuses_A_Long_Title");
        yield return new TestCaseData("Title", "", one, null, null, null, null).SetName("CreateBook_Refuses_An_Empty_Author");
        yield return new TestCaseData("Title", "Author", null, null, null, null, null).SetName("CreateBook_Refuses_No_Copies");
        yield return new TestCaseData("Title", "Author", System.Array.Empty<OfficeCopies>(), null, null, null, null).SetName("CreateBook_Refuses_An_Empty_Copies_List");
        yield return new TestCaseData("Title", "Author", new[] { new OfficeCopies { OfficeId = 0, Quantity = 1 } }, null, null, null, null).SetName("CreateBook_Refuses_Office_Zero");
        yield return new TestCaseData("Title", "Author", new[] { new OfficeCopies { OfficeId = 1, Quantity = 0 } }, null, null, null, null).SetName("CreateBook_Refuses_Zero_Copies");
        yield return new TestCaseData("Title", "Author", new[] { new OfficeCopies { OfficeId = 1, Quantity = -2 } }, null, null, null, null).SetName("CreateBook_Refuses_Negative_Copies");
        yield return new TestCaseData("Title", "Author", new[] { new OfficeCopies { OfficeId = 1, Quantity = BookTools.MaxCopiesPerOffice + 1 } }, null, null, null, null).SetName("CreateBook_Refuses_Too_Many_Copies");
        yield return new TestCaseData("Title", "Author", new[] { new OfficeCopies { OfficeId = 1, Quantity = 1 }, new OfficeCopies { OfficeId = 1, Quantity = 2 } }, null, null, null, null).SetName("CreateBook_Refuses_An_Office_Named_Twice");
        yield return new TestCaseData("Title", "Author", one, "978-0-13-235088-4-0000000", null, null, null).SetName("CreateBook_Refuses_A_Long_Isbn");
        yield return new TestCaseData("Title", "Author", one, "abc", null, null, null).SetName("CreateBook_Refuses_A_Non_Isbn");
        yield return new TestCaseData("Title", "Author", one, null, "books.google.com/x", null, null).SetName("CreateBook_Refuses_A_Relative_Url");
        yield return new TestCaseData("Title", "Author", one, null, "javascript:alert(1)", null, null).SetName("CreateBook_Refuses_A_Non_Http_Url");
        yield return new TestCaseData("Title", "Author", one, null, "https://x.test/" + new string('a', BookTools.MaxUrlLength), null, null).SetName("CreateBook_Refuses_A_Long_Url");
        yield return new TestCaseData("Title", "Author", one, null, null, new string('n', BookTools.MaxNoteLength + 1), null).SetName("CreateBook_Refuses_A_Long_Note");
        yield return new TestCaseData("Title", "Author", one, null, null, null, new string('u', BookTools.MaxUserIdLength + 1)).SetName("CreateBook_Refuses_A_Long_Owner_Id");
    }

    private static IEnumerable<ToolEntry> BookEntries()
    {
        return ToolCatalog.Discover(typeof(BookTools).Assembly).Where(entry => entry.ToolType == typeof(BookTools));
    }

    private static JsonNode Parse(string json)
    {
        return JsonNode.Parse(json)!;
    }

    private BookTools Books(params string[] permissions)
    {
        return new BookTools(_fake.Client, new SimoonaIdentity(MyUserId, "ona", "Ona Me", "visma", permissions, canWrite: true));
    }
}
