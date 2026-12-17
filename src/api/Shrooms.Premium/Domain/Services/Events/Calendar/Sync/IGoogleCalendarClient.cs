using System;
using System.Threading.Tasks;
using Google.Apis.Calendar.v3.Data;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    /// <summary>The few Google Calendar calls the sync makes, kept behind an interface so the sync rules can be tested.</summary>
    public interface IGoogleCalendarClient : IDisposable
    {
        /// <summary>The entry, a cancelled one included, or null when Google has none with that id.</summary>
        Task<Event> GetAsync(string calendarId, string eventId);

        /// <exception cref="GoogleCalendarConflictException">An entry with the same id exists, deleted ones included.</exception>
        Task InsertAsync(string calendarId, Event body, bool notifyAttendees);

        /// <summary>Changes only the fields set on <paramref name="body"/>. When it carries an ETag, the patch applies only if the entry still has it.</summary>
        /// <exception cref="GoogleCalendarConflictException">The entry changed since its ETag was read.</exception>
        Task PatchAsync(string calendarId, string eventId, Event body, bool notifyAttendees);

        /// <summary>Applies only if the entry still has <paramref name="etag"/>, when one is given. Does nothing when the entry is already gone.</summary>
        /// <exception cref="GoogleCalendarConflictException">The entry changed since its ETag was read.</exception>
        Task DeleteAsync(string calendarId, string eventId, string etag, bool notifyAttendees);
    }
}
