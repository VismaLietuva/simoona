namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    /// <summary>
    /// The Google account an organization lets Simoona manage its event calendar entries with.
    /// Read from <c>GoogleCalendarSync:Organizations:{organization short name}</c>.
    /// </summary>
    public class GoogleCalendarSettings
    {
        public const string DefaultCalendarId = "primary";

        public string OrganizationShortName { get; set; }

        public string ClientId { get; set; }

        public string ClientSecret { get; set; }

        /// <summary>
        /// The refresh token issued when the account (for Visma, svc_meetingroomsapp) signed in
        /// once and allowed the calendar.events scope. The account's password is never stored.
        /// </summary>
        public string RefreshToken { get; set; }

        /// <summary>The calendar the entries are created in; "primary" is the account's own.</summary>
        public string CalendarId { get; set; } = DefaultCalendarId;
    }
}
