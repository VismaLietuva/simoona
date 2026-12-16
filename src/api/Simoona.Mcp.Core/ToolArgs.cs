using System.Globalization;
using ModelContextProtocol;

namespace Simoona.Mcp;

/// <summary>
/// Checks tool arguments before anything is sent to Simoona. Failures throw McpException, whose message
/// the model sees, so it can correct the call.
/// </summary>
public static class ToolArgs
{
    public const int MaxPageSize = 100;

    public static void CheckPaging(int page, int pageSize, int maxPageSize = MaxPageSize)
    {
        if (page < 1)
        {
            throw new McpException("page must be 1 or more.");
        }

        if (pageSize < 1 || pageSize > maxPageSize)
        {
            throw new McpException($"pageSize must be between 1 and {maxPageSize}.");
        }
    }

    public static string Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new McpException($"{name} is required.");
        }

        return value.Trim();
    }

    /// <summary>Trimmed text of at most maxLength characters; null when empty and not required.</summary>
    public static string? Text(string? value, string name, int maxLength, bool required = false)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return required ? throw new McpException($"{name} is required.") : null;
        }

        if (trimmed.Length > maxLength)
        {
            throw new McpException($"{name} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    public static int Positive(int value, string name)
    {
        return value > 0 ? value : throw new McpException($"{name} must be a positive id.");
    }

    /// <summary>The allowed value, as spelled in <paramref name="allowed"/>, matched ignoring case.</summary>
    public static string OneOf(string? value, string[] allowed, string name)
    {
        var match = allowed.FirstOrDefault(candidate => string.Equals(candidate, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? throw new McpException($"{name} must be one of: {string.Join(", ", allowed)}.");
    }

    /// <summary>A calendar date written yyyy-MM-dd, returned in the same form; null when empty.</summary>
    public static string? Date(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new McpException($"{name} must be a date written yyyy-MM-dd.");
        }

        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A moment in time written ISO 8601 with an offset or Z (e.g. 2026-12-24T09:00:00+02:00), so the
    /// model never sends an ambiguous local time. Null when empty.
    /// </summary>
    public static DateTimeOffset? Moment(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        var hasOffset = text.EndsWith('Z') || text.EndsWith('z') ||
                        System.Text.RegularExpressions.Regex.IsMatch(text, @"[+-]\d{2}:?\d{2}$");
        if (!hasOffset || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment))
        {
            throw new McpException($"{name} must be an ISO 8601 date and time with an offset, e.g. 2026-12-24T09:00:00+02:00.");
        }

        return moment;
    }

    public static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
