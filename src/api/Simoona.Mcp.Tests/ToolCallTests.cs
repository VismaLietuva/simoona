using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NUnit.Framework;
using Simoona.Mcp.Access;

namespace Simoona.Mcp.Tests;

/// <summary>
/// Calls tools through the MCP protocol, as a client does. The other tests call the methods directly and
/// so never see how arguments are read or what the model is told when that fails.
/// </summary>
[TestFixture]
public class ToolCallTests
{
    private FakeSimoona _simoona = null!;
    private ServiceProvider _services = null!;
    private McpServer _server = null!;
    private McpClient _client = null!;

    [SetUp]
    public async Task SetUp()
    {
        _simoona = new FakeSimoona();
        _services = new ServiceCollection()
            .AddSingleton(_simoona.Client)
            .AddSingleton(new SimoonaIdentity("me", "me@simoona.test", "Me", "test", [], canWrite: true))
            .BuildServiceProvider();
        var tools = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var tool in ToolCatalog.Create(ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly)))
        {
            tools.Add(tool);
        }

        var toServer = new Pipe();
        var toClient = new Pipe();
        _server = McpServer.Create(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()),
            new McpServerOptions { ToolCollection = tools },
            serviceProvider: _services);
        _ = _server.RunAsync();
        _client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));
    }

    [TearDown]
    public async Task TearDown()
    {
        await _client.DisposeAsync();
        await _server.DisposeAsync();
        await _services.DisposeAsync();
    }

    [TestCase("get_post", "{}", "postId is required.")]
    [TestCase("get_post", "{\"postId\":null}", "postId is required.")]
    [TestCase("get_post", "{\"postId\":\"abc\"}", "postId must be a whole number.")]
    [TestCase("get_post", "{\"postId\":5.5}", "postId must be a whole number.")]
    [TestCase("create_post", "{\"wallId\":1}", "messageBody is required.")]
    [TestCase("create_post", "{\"wallId\":1,\"messageBody\":7}", "messageBody must be text.")]
    [TestCase("give_kudos", "{\"receiverUserIds\":\"ona\",\"amount\":1,\"comment\":\"x\"}", "receiverUserIds must be a list.")]
    [TestCase("give_kudos", "{\"receiverUserIds\":[1],\"amount\":1,\"comment\":\"x\"}", "receiverUserIds[0] must be text.")]
    public async Task A_Wrong_Argument_Comes_Back_With_The_Reason(string tool, string arguments, string reason)
    {
        var (isError, text) = await CallAsync(tool, arguments);

        Assert.That(isError, Is.True);
        Assert.That(text, Does.EndWith(reason));
        Assert.That(_simoona.Requests, Is.Empty);
    }

    [Test]
    public async Task Everything_Wrong_Is_Named_At_Once_With_The_Real_Argument_Names()
    {
        var (_, text) = await CallAsync("create_post", "{\"wall_id\":1,\"messageBody\":true}");

        Assert.That(text, Does.Contain("wallId is required.").And.Contain("messageBody must be text."));
        Assert.That(text, Does.Contain("There is no argument wall_id; the arguments are wallId, messageBody"));
    }

    [TestCase("{\"postId\":5}")]
    [TestCase("{\"postId\":\"5\"}", Description = "The SDK reads numbers sent as text.")]
    [TestCase("{\"postId\":5,\"note\":\"extra\"}", Description = "The SDK ignores extra arguments.")]
    public async Task Arguments_The_Sdk_Accepts_Still_Reach_Simoona(string arguments)
    {
        await CallAsync("get_post", arguments);

        Assert.That(_simoona.Requests, Has.Count.EqualTo(1));
    }

    /// <summary>For every tool: each required argument is asked for, and each argument sent as nonsense is named.</summary>
    [Test]
    public async Task No_Tool_Leaves_The_Model_Guessing()
    {
        foreach (var tool in await _client.ListToolsAsync())
        {
            var schema = tool.ProtocolTool.InputSchema;
            var required = schema.TryGetProperty("required", out var names) ? names.EnumerateArray().Select(name => name.GetString()!).ToList() : [];
            if (required.Count > 0)
            {
                var (_, missing) = await CallAsync(tool.Name, "{}");
                foreach (var name in required)
                {
                    Assert.That(missing, Does.Contain($"{name} is required."), tool.Name);
                }
            }

            foreach (var property in schema.GetProperty("properties").EnumerateObject())
            {
                // A bare number inside a list in a list fits no argument of any tool.
                var (isError, nonsense) = await CallAsync(tool.Name, $"{{\"{property.Name}\":[[1]]}}");
                Assert.That(isError, Is.True, $"{tool.Name}.{property.Name}");
                Assert.That(nonsense, Does.Match($@"\b{property.Name}\S* must be "), tool.Name);
            }
        }

        Assert.That(_simoona.Requests, Is.Empty);
    }

    private async Task<(bool IsError, string Text)> CallAsync(string tool, string arguments)
    {
        var result = await _client.CallToolAsync(tool, JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments));
        return (result.IsError == true, ((TextContentBlock)result.Content[0]).Text);
    }
}
