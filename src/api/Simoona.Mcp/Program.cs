using System.Net.Http.Headers;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Simoona.Mcp;
using Simoona.Mcp.Access;

SimoonaSettings settings;
try
{
    settings = SimoonaSettings.FromEnvironment(Environment.GetEnvironmentVariable);
}
catch (InvalidOperationException e)
{
    await Console.Error.WriteLineAsync($"simoona-mcp: {e.Message}");
    return 1;
}

var version = typeof(SimoonaApiClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

void ConfigureClient(HttpClient client)
{
    client.BaseAddress = settings.ApiBaseUrl;
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token);
    client.DefaultRequestHeaders.UserAgent.ParseAdd($"simoona-mcp/{version.Split('+')[0]}");
    client.Timeout = TimeSpan.FromSeconds(30);
}

// The tool list depends on who the token belongs to, so ask Simoona before the server starts.
SimoonaIdentity identity;
using (var bootstrap = new HttpClient())
{
    ConfigureClient(bootstrap);
    try
    {
        identity = await SimoonaIdentity.LoadAsync(new SimoonaApiClient(bootstrap), CancellationToken.None);
    }
    catch (Exception e) when (e is McpException or HttpRequestException or TaskCanceledException)
    {
        await Console.Error.WriteLineAsync($"simoona-mcp: could not sign in to {settings.ApiBaseUrl}: {e.Message}");
        return 1;
    }
}

var allTools = ToolCatalog.Discover(typeof(SimoonaApiClient).Assembly);
var knownAreas = ToolCatalog.Areas(allTools);
var unknownAreas = settings.Areas?.Where(area => !knownAreas.Contains(area)).ToList() ?? [];
if (unknownAreas.Count > 0)
{
    await Console.Error.WriteLineAsync(
        $"simoona-mcp: {SimoonaSettings.AreasVariable} names unknown areas ({string.Join(", ", unknownAreas)}). Known areas: {string.Join(", ", knownAreas)}.");
    return 1;
}

var offered = ToolCatalog.AvailableTo(allTools, identity, settings.Areas).ToList();
await Console.Error.WriteLineAsync(
    $"simoona-mcp: signed in as {identity.UserName} ({identity.OrganizationName}) with a {(identity.CanWrite ? "read-write" : "read-only")} token; " +
    $"offering {offered.Count} of {allTools.Count} tools.");

var builder = Host.CreateApplicationBuilder(args);

// stdout carries the MCP protocol: every log line goes to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(identity);
builder.Services.AddHttpClient<SimoonaApiClient>(ConfigureClient);

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation { Name = "simoona", Title = "Simoona", Version = version };
        options.ServerInstructions = ServerInstructions.Text;
    })
    .WithStdioServerTransport()
    .WithTools(ToolCatalog.Create(offered));

await builder.Build().RunAsync();
return 0;
