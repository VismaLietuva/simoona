using System.Text.Json.Nodes;

namespace Simoona.Mcp;

/// <summary>
/// Tools copy only the fields the model needs from API responses. That keeps answers small and keeps
/// data out of the conversation that nobody asked for (some endpoints return whole user entities).
/// </summary>
public static class JsonProjection
{
    public static JsonObject Pick(JsonNode? source, params string[] fields)
    {
        var result = new JsonObject();
        if (source is not JsonObject obj)
        {
            return result;
        }

        foreach (var field in fields)
        {
            if (obj.TryGetPropertyValue(field, out var value) && value != null)
            {
                result[field] = value.DeepClone();
            }
        }

        return result;
    }

    public static IEnumerable<JsonNode?> Items(JsonNode? paged)
    {
        return paged?["pagedList"] as JsonArray ?? [];
    }

    public static IEnumerable<JsonNode?> Array(JsonNode? node)
    {
        return node as JsonArray ?? [];
    }

    /// <summary>{ id, fullName } from a person object that has fullName, or firstName and lastName.</summary>
    public static JsonObject? Person(JsonNode? person)
    {
        if (person is not JsonObject obj)
        {
            return null;
        }

        var fullName = Text(obj["fullName"]) ?? $"{Text(obj["firstName"])} {Text(obj["lastName"])}".Trim();
        return new JsonObject
        {
            ["id"] = Text(obj["id"]),
            ["fullName"] = fullName,
        };
    }

    public static string? Text(JsonNode? node)
    {
        return node is JsonValue value ? value.ToString() : null;
    }

    public static string Page(JsonNode? paged, int page, IEnumerable<JsonNode> items, int? pageSizeWhenUnreported = null)
    {
        var itemCount = paged?["itemCount"]?.GetValue<int>() ?? 0;
        var pageCount = paged?["pageCount"]?.GetValue<int>() ?? 0;
        if (pageCount == 0 && pageSizeWhenUnreported is > 0 && itemCount > 0)
        {
            pageCount = (int)Math.Ceiling(itemCount / (double)pageSizeWhenUnreported.Value);
        }

        var result = new JsonObject
        {
            ["page"] = page,
            ["pageCount"] = pageCount,
            ["itemCount"] = itemCount,
            ["items"] = new JsonArray(items.ToArray()),
        };

        return result.ToJsonString();
    }
}
