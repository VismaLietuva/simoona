using System;
using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public interface IEventCalendarSyncService
    {
        /// <summary>
        /// Makes the event's Google Calendar entry match Simoona: created with the first attendee,
        /// attendee list kept equal to the people attending (in person or virtually), removed when
        /// nobody attends or the event is deleted.
        /// </summary>
        Task SyncAsync(Guid eventId, int organizationId);
    }
}
