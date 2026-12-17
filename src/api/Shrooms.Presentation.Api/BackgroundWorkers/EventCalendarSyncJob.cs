using System;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;

namespace Shrooms.Presentation.Api.BackgroundWorkers
{
    public class EventCalendarSyncJob : IEventCalendarSyncJob
    {
        // Longer than a sync takes, which is a handful of Google calls.
        private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(2);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly JobStorage _jobStorage;

        public EventCalendarSyncJob(IServiceScopeFactory scopeFactory, JobStorage jobStorage)
        {
            _scopeFactory = scopeFactory;
            _jobStorage = jobStorage;
        }

        // An exception, a lock that was not free in time included, is left to Hangfire, which
        // retries the job with a growing delay.
        public async Task SyncAsync(Guid eventId, int organizationId, string tenantName)
        {
            // Runs for one event take turns, from reading Google to writing it: a run that finds
            // nothing to change leaves the ETag as it was, so an older run that read the
            // participants earlier could otherwise still write them back.
            using var connection = _jobStorage.GetConnection();
            using var eventLock = connection.AcquireDistributedLock($"event-calendar-sync:{tenantName}:{eventId:N}", LockTimeout);

            using var scope = _scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantNameContainer>().TenantName = tenantName;

            await scope.ServiceProvider.GetRequiredService<IEventCalendarSyncService>().SyncAsync(eventId, organizationId);
        }
    }
}
