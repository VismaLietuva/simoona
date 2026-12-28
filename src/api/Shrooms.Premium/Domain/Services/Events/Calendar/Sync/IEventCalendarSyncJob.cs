using System;
using System.Threading.Tasks;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    /// <summary>The Hangfire entry point: sets the tenant, then runs <see cref="IEventCalendarSyncService"/>.</summary>
    public interface IEventCalendarSyncJob
    {
        Task SyncAsync(Guid eventId, int organizationId, string tenantName);
    }
}
