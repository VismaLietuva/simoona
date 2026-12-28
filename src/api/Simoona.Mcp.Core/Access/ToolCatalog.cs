using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Simoona.Mcp.Access;

/// <summary>One tool method found in the assembly, with what it needs to be offered.</summary>
public sealed record ToolEntry(Type ToolType, MethodInfo Method, McpServerToolAttribute Tool, IReadOnlyList<string> RequiredAnyOf, string Area)
{
    public string Name => Tool.Name ?? Method.Name;

    public bool Writes => !Tool.ReadOnly;
}

/// <summary>
/// Finds every [McpServerTool] method in the server and decides which ones a given user is offered:
/// write tools only with a read-write token, and permission-bound tools only to users who hold one of
/// the permissions. Simoona enforces the same rules on every call; this keeps the tool list honest.
/// </summary>
public static class ToolCatalog
{
    public static IReadOnlyList<ToolEntry> Discover(Assembly assembly)
    {
        return assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .SelectMany(type => type
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(method => (method, tool: method.GetCustomAttribute<McpServerToolAttribute>()))
                .Where(candidate => candidate.tool != null)
                .Select(candidate => new ToolEntry(
                    type,
                    candidate.method,
                    candidate.tool!,
                    candidate.method.GetCustomAttribute<RequiresPermissionAttribute>()?.AnyOf ?? [],
                    type.GetCustomAttribute<ToolAreaAttribute>()?.Name ?? throw new InvalidOperationException($"{type.Name} has no [ToolArea]."))))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <param name="areas">Only these areas (plus "account"); null for every area.</param>
    public static IEnumerable<ToolEntry> AvailableTo(IEnumerable<ToolEntry> tools, SimoonaIdentity identity, IReadOnlyCollection<string>? areas = null)
    {
        return tools.Where(tool =>
            (areas == null || tool.Area == ToolAreaAttribute.Account || areas.Contains(tool.Area, StringComparer.OrdinalIgnoreCase)) &&
            (!tool.Writes || identity.CanWrite) &&
            (tool.RequiredAnyOf.Count == 0 || tool.RequiredAnyOf.Any(identity.Has)));
    }

    public static IReadOnlyList<string> Areas(IEnumerable<ToolEntry> tools)
    {
        return tools.Select(tool => tool.Area).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// MCP tools for the entries; each call gets a fresh tool-class instance from the request's services,
    /// and a wrong argument comes back with the reason.
    /// </summary>
    public static IEnumerable<McpServerTool> Create(IEnumerable<ToolEntry> tools)
    {
        return tools.Select(entry => new ArgumentCheckingTool(
            entry.Method.IsStatic
                ? McpServerTool.Create(entry.Method, target: null)
                : McpServerTool.Create(
                    entry.Method,
                    request => ActivatorUtilities.CreateInstance(request.Services!, entry.ToolType)),
            entry.Method));
    }
}
