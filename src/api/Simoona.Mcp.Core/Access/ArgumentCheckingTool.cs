using System.Reflection;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Simoona.Mcp.Access;

/// <summary>
/// Says what is wrong with the arguments before the SDK reads them. The SDK answers a missing or
/// unreadable argument with "An error occurred invoking ..." and no reason, which leaves the model
/// nothing to correct. Only refuses what the SDK would refuse as well: values are read the same way.
/// </summary>
internal sealed class ArgumentCheckingTool : DelegatingMcpServerTool
{
    private readonly IReadOnlyList<Argument> _arguments;

    public ArgumentCheckingTool(McpServerTool tool, MethodInfo method)
        : base(tool)
    {
        // The schema leaves out what the server fills in itself, such as the cancellation token.
        var schema = tool.ProtocolTool.InputSchema;
        var offered = schema.TryGetProperty("properties", out var properties)
            ? properties.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal)
            : [];
        var nullability = new NullabilityInfoContext();
        _arguments = method.GetParameters()
            .Where(parameter => offered.Contains(parameter.Name!))
            .Select(parameter => new Argument(
                parameter.Name!,
                parameter.ParameterType,
                Required: !parameter.HasDefaultValue,
                Nullable: nullability.Create(parameter).WriteState == NullabilityState.Nullable))
            .ToList();
    }

    public override ValueTask<CallToolResult> InvokeAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
    {
        var problem = Describe(request.Params?.Arguments);
        return problem == null
            ? base.InvokeAsync(request, cancellationToken)
            : throw new McpException(problem);
    }

    /// <summary>Everything wrong with the arguments, so one retry can fix it all; null when they are fine.</summary>
    private string? Describe(IDictionary<string, JsonElement>? given)
    {
        given ??= new Dictionary<string, JsonElement>();
        var problems = _arguments.Select(argument => Check(argument, given)).Where(problem => problem != null).ToList();
        if (problems.Count == 0)
        {
            return null;
        }

        // Extra arguments are harmless, but next to a missing one they are usually its misspelled name.
        var unknown = given.Keys.Where(name => _arguments.All(argument => argument.Name != name)).ToList();
        if (unknown.Count > 0)
        {
            problems.Add($"There is no argument {string.Join(", ", unknown)}; the arguments are {string.Join(", ", _arguments.Select(argument => argument.Name))}.");
        }

        return string.Join(" ", problems);
    }

    private static string? Check(Argument argument, IDictionary<string, JsonElement> given)
    {
        if (!given.TryGetValue(argument.Name, out var value) || (value.ValueKind == JsonValueKind.Null && argument is { Required: true, Nullable: false }))
        {
            return argument.Required ? $"{argument.Name} is required." : null;
        }

        try
        {
            value.Deserialize(argument.Type, McpJsonUtilities.DefaultOptions);
            return null;
        }
        catch (JsonException e)
        {
            // Not the exception's own text, which names .NET types. Its path points into lists and objects.
            var path = e.Path is { Length: > 1 } inner ? inner[1..] : string.Empty;
            return $"{argument.Name}{path} must be {Expected(argument.Type, path)}.";
        }
    }

    private static string Expected(Type type, string path)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (path.StartsWith('[') && type.IsArray && path.IndexOf(']') == path.Length - 1)
        {
            type = type.GetElementType()!;
        }
        else if (path.Length > 0)
        {
            return "what the tool's input schema describes";
        }

        return type switch
        {
            _ when type == typeof(int) => "a whole number",
            _ when type == typeof(bool) => "true or false",
            _ when type == typeof(string) => "text",
            { IsArray: true } => "a list",
            _ => "an object as the tool's input schema describes",
        };
    }

    private sealed record Argument(string Name, Type Type, bool Required, bool Nullable);
}
