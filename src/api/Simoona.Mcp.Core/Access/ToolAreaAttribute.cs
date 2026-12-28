namespace Simoona.Mcp.Access;

/// <summary>
/// The area a tool class belongs to (e.g. "posts", "events"). SIMOONA_AREAS can limit the server to some
/// areas, so a client is not handed every tool. The "account" area is always offered.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class ToolAreaAttribute : Attribute
{
    public const string Account = "account";

    public ToolAreaAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
}
