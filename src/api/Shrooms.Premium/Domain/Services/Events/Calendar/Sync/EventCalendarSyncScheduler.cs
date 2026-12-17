using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Infrastructure;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    public class EventCalendarSyncScheduler : IEventCalendarSyncScheduler
    {
        private readonly IGoogleCalendarSettingsProvider _settingsProvider;
        private readonly IJobScheduler _jobScheduler;
        private readonly IUnitOfWork2 _uow;
        private readonly ILogger<EventCalendarSyncScheduler> _logger;

        public EventCalendarSyncScheduler(
            IGoogleCalendarSettingsProvider settingsProvider,
            IJobScheduler jobScheduler,
            IUnitOfWork2 uow,
            ILogger<EventCalendarSyncScheduler> logger)
        {
            _settingsProvider = settingsProvider;
            _jobScheduler = jobScheduler;
            _uow = uow;
            _logger = logger;
        }

        public async Task<bool> RequestSyncAsync(Guid eventId, int organizationId)
        {
            if (await _settingsProvider.FindAsync(organizationId) == null)
            {
                return false;
            }

            try
            {
                // A Hangfire job rather than a fire-and-forget task: it survives a restart and is
                // retried when Google is unavailable. The job reads the event as it is when it
                // runs, so several queued for one event just end in the same state.
                var tenantName = _uow.ConnectionName;
                _jobScheduler.Enqueue<IEventCalendarSyncJob>(job => job.SyncAsync(eventId, organizationId, tenantName));

                return true;
            }
            catch (Exception ex)
            {
                // The participant change is saved already; failing the request now would only hide
                // that. Answering false sends the .ics email instead, where the caller has one.
                _logger.LogError(ex, "Could not queue the calendar sync of event {EventId}.", eventId);
                return false;
            }
        }
    }
}
