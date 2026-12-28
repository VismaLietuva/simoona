using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public interface IGoogleCalendarSettingsProvider
    {
        /// <summary>
        /// The organization's Google calendar account, or null when it has none: its events then
        /// keep the .ics invitation emails.
        /// </summary>
        Task<GoogleCalendarSettings> FindAsync(int organizationId);
    }
}
