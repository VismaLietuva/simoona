using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shrooms.Domain.Services.UserPreferences
{
    /// <summary>
    /// UserSettings.Preferences holds every per-user UI preference
    /// as one JSON object with a section per feature:
    /// <c>{"widgets":[...],"sidebarFavorites":[...],"theme":"dark","kudosCelebration":false}</c>.
    /// It started out as the bare widget array (in the old
    /// AspNetUsers.WallWidgetPreferences column), which is still read as
    /// the widgets section. Each feature reads and writes only its own section,
    /// so saving one never overwrites another.
    /// </summary>
    public static class UserPreferencesDocument
    {
        public const string WidgetsSection = "widgets";
        public const string SidebarFavoritesSection = "sidebarFavorites";
        public const string ThemeSection = "theme";
        public const string KudosCelebrationSection = "kudosCelebration";
        public const string SeasonalThemesByDefaultSection = "seasonalThemesByDefault";
        public const string SeasonalThemeSeenSection = "seasonalThemeSeen";
        public const string SeasonalThemeKeptSection = "seasonalThemeKept";

        /// <summary>
        /// Returns the section as a JSON string, or null when it was never saved.
        /// </summary>
        public static string GetSection(string stored, string section)
        {
            return Parse(stored)[section]?.ToJsonString();
        }

        /// <summary>
        /// Returns a section that holds a single text value, or null when it was
        /// never saved or holds anything else.
        /// </summary>
        public static string GetText(string stored, string section)
        {
            return Parse(stored)[section] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }

        /// <summary>
        /// Replaces a section with a single text value and keeps every other one as stored.
        /// </summary>
        public static string SetText(string stored, string section, string text)
        {
            var document = Parse(stored);
            document[section] = JsonValue.Create(text);
            return document.ToJsonString();
        }

        /// <summary>
        /// Returns a section that holds a single on/off value, or null when it was
        /// never saved or holds anything else.
        /// </summary>
        public static bool? GetFlag(string stored, string section)
        {
            return Parse(stored)[section] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;
        }

        /// <summary>
        /// Replaces a section with a single on/off value and keeps every other one as stored.
        /// </summary>
        public static string SetFlag(string stored, string section, bool flag)
        {
            var document = Parse(stored);
            document[section] = JsonValue.Create(flag);
            return document.ToJsonString();
        }

        /// <summary>
        /// Replaces one section and keeps every other one as stored.
        /// <paramref name="value"/> must already be validated JSON.
        /// </summary>
        public static string SetSection(string stored, string section, string value)
        {
            var document = Parse(stored);
            document[section] = JsonNode.Parse(value);
            return document.ToJsonString();
        }

        // Anything unreadable is treated as empty, so a corrupt value heals on the
        // next save instead of failing every request.
        private static JsonObject Parse(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
            {
                return new JsonObject();
            }

            JsonNode node;

            try
            {
                node = JsonNode.Parse(stored);
            }
            catch (JsonException)
            {
                return new JsonObject();
            }

            return node switch
            {
                JsonObject document => document,
                JsonArray widgets => new JsonObject { [WidgetsSection] = widgets },
                _ => new JsonObject()
            };
        }
    }
}
