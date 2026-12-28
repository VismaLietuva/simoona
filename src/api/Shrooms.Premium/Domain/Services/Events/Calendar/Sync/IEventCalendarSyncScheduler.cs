using System;
using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public interface IEventCalendarSyncScheduler
    {
        /// <summary>
        /// Queues a job that makes the event's Google Calendar entry match Simoona. Call it after
        /// saving any change to the event or its participants.
        /// </summary>
        /// <returns>False when the organization has no calendar account, so the caller keeps the .ics email.</returns>
        Task<bool> RequestSyncAsync(Guid eventId, int organizationId);
    }
}
