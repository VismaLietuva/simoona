namespace Simoona.Mcp.Access;

/// <summary>
/// The tool is offered only to users who hold at least one of these Simoona permissions (use the
/// <see cref="Permissions"/> constants). Simoona still checks every call; this only keeps tools the user
/// cannot use out of the model's tool list. A tool without the attribute is offered to every user.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequiresPermissionAttribute : Attribute
{
    public RequiresPermissionAttribute(params string[] anyOf)
    {
        if (anyOf.Length == 0)
        {
            throw new ArgumentException("Name at least one permission.", nameof(anyOf));
        }

        AnyOf = anyOf;
    }

    public IReadOnlyList<string> AnyOf { get; }
}
