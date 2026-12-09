using NUnit.Framework;

namespace Simoona.Mcp.Tests;

[TestFixture]
public class SimoonaSettingsTests
{
    private const string Token = "smn_pat_visma_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Test]
    public void Reads_The_Url_With_A_Trailing_Slash()
    {
        var settings = Read("https://simoona.example.com/api", Token);

        Assert.That(settings.ApiBaseUrl.ToString(), Is.EqualTo("https://simoona.example.com/api/"));
        Assert.That(settings.Token, Is.EqualTo(Token));
    }

    [TestCase("http://localhost:50321/api")]
    [TestCase("http://127.0.0.1:50321/api")]
    [TestCase("http://[::1]:50321/api")]
    public void Allows_Plain_Http_To_This_Machine(string url)
    {
        Assert.That(Read(url, Token).ApiBaseUrl.Scheme, Is.EqualTo("http"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("simoona.example.com/api")]
    [TestCase("ftp://simoona.example.com/api")]
    [TestCase("http://simoona.example.com/api")]
    public void Refuses_A_Missing_Or_Unsafe_Url(string? url)
    {
        Assert.Throws<InvalidOperationException>(() => Read(url, Token));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("eyJhbGciOiJIUzI1NiJ9.e30.sig")]
    [TestCase("smn_pat_visma_ abc")]
    public void Refuses_Anything_But_A_Personal_Access_Token(string? token)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Read("https://simoona.example.com/api", token));

        Assert.That(error!.Message, Does.Contain(SimoonaSettings.TokenVariable));
    }

    [Test]
    public void Reads_An_Optional_Area_List()
    {
        Assert.That(Read("https://simoona.example.com/api", Token).Areas, Is.Null);
        Assert.That(Read("https://simoona.example.com/api", Token, " Posts, events;posts ").Areas, Is.EqualTo(new[] { "posts", "events" }));
        Assert.That(Read("https://simoona.example.com/api", Token, " , ").Areas, Is.Null);
    }

    private static SimoonaSettings Read(string? url, string? token, string? areas = null)
    {
        var variables = new Dictionary<string, string?>
        {
            [SimoonaSettings.ApiUrlVariable] = url,
            [SimoonaSettings.TokenVariable] = token,
            [SimoonaSettings.AreasVariable] = areas,
        };

        return SimoonaSettings.FromEnvironment(name => variables.GetValueOrDefault(name));
    }
}
