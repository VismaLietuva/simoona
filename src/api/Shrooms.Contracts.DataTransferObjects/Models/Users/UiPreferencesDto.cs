namespace Shrooms.Contracts.DataTransferObjects.Models.Users
{
    /// <summary>
    /// What the user picked in the web client: the theme, the interface language,
    /// whether the kudos celebration may open, and how seasonal themes are
    /// applied. A null value means "never saved" when read and "leave as it is"
    /// when saved.
    /// </summary>
    public class UiPreferencesDto
    {
        public string Theme { get; set; }

        /// <summary>
        /// The client's locale (<c>en</c>, <c>lt</c>). Stored as the user's
        /// culture code, so when read it is the language of that culture: set
        /// for every user who has a culture, picked in the client or not.
        /// </summary>
        public string Locale { get; set; }

        public bool? KudosCelebration { get; set; }

        /// <summary>
        /// False once the user asked never to have a seasonal theme turned on
        /// for them. Null (never saved) means they still get them.
        /// </summary>
        public bool? SeasonalThemesByDefault { get; set; }

        /// <summary>
        /// The season (<c>halloween-2026</c>) whose announcement the user last
        /// answered. The client names seasons; the server only checks the shape.
        /// </summary>
        public string SeasonalThemeSeen { get; set; }

        /// <summary>
        /// Whether the user kept the seasonal theme of <see cref="SeasonalThemeSeen"/> on.
        /// </summary>
        public bool? SeasonalThemeKept { get; set; }
    }
}
