using System.Threading.Tasks;
using System.Net;
using ModelContextProtocol;
using NUnit.Framework;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class SimoonaApiClientTests
{
    [Test]
    public void BuildRelativeUri_Escapes_Values_And_Skips_Empty_Ones()
    {
        var uri = SimoonaApiClient.BuildRelativeUri("/Kudos/GetKudosLogs", [new("status", "Pending"), new("searchUserId", null), new("s", "a&b c")]);

        Assert.That(uri, Is.EqualTo("Kudos/GetKudosLogs?status=Pending&s=a%26b%20c"));
    }

    [Test]
    public void Explains_A_Rejected_Token()
    {
        Assert.That(SimoonaApiClient.DescribeFailure(HttpStatusCode.Unauthorized, string.Empty), Does.Contain("expired").And.Contain("MCP access"));
    }

    [TestCase("\"Missing permission\"")]
    [TestCase("Missing permission")]
    public void Explains_A_Missing_Permission(string body)
    {
        Assert.That(SimoonaApiClient.DescribeFailure(HttpStatusCode.Forbidden, body), Does.Contain("lacks the Simoona permission"));
    }

    [Test]
    public void Passes_On_The_Guard_Message_For_A_Read_Only_Token()
    {
        var message = SimoonaApiClient.DescribeFailure(HttpStatusCode.Forbidden, "{\"errorCode\":2204,\"errorMessage\":\"This personal access token is read-only\"}");

        Assert.That(message, Does.Contain("read-only"));
    }

    [TestCase("{\"errorCode\":306,\"errorMessage\":\"Kudos already approved\"}", "Kudos already approved")]
    [TestCase("{\"ErrorCode\":306,\"ErrorMessage\":\"Kudos already approved\"}", "Kudos already approved")]
    [TestCase("{\"title\":\"One or more validation errors occurred.\",\"errors\":{\"KudosRejectionMessage\":[\"The field is required.\"]}}", "KudosRejectionMessage: The field is required.")]
    [TestCase("\"User has not filled info yet\"", "User has not filled info yet")]
    public void Passes_On_What_Simoona_Said_About_A_Bad_Request(string body, string expected)
    {
        Assert.That(SimoonaApiClient.DescribeFailure(HttpStatusCode.BadRequest, body), Does.Contain(expected));
    }

    [Test]
    public void Never_Passes_On_A_Server_Error_Page()
    {
        var message = SimoonaApiClient.DescribeFailure(HttpStatusCode.InternalServerError, "<html>System.InvalidOperationException: Sequence contains no elements at Shrooms...</html>");

        Assert.That(message, Does.Not.Contain("Sequence").And.Not.Contain("<html>"));
        Assert.That(message, Does.Contain("500"));
    }

    [Test]
    public async Task Throws_An_McpException_The_Model_Can_Read()
    {
        var fake = new FakeSimoona().On("GET Role/Get", "\"roleId can't be empty\"", HttpStatusCode.BadRequest);

        var error = await Assert.ThrowsAsync<McpException>(() => fake.Client.GetAsync("Role/Get", null, CancellationToken.None));

        Assert.That(error!.Message, Does.Contain("roleId can't be empty"));
    }
}
