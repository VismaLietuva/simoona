namespace Shrooms.Contracts.DataTransferObjects.Models.Users
{
    /// <summary>
    /// What the user picked in the web client: the theme, the interface language,
    /// and whether the kudos celebration may open. A null value means "never
    /// saved" when read and "leave as it is" when saved.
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
    }
}
