using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;

namespace Shrooms.Presentation.Api.BackgroundWorkers
{
    public class EventCalendarSyncJob : IEventCalendarSyncJob
    {
        private readonly IServiceScopeFactory _scopeFactory;

        public EventCalendarSyncJob(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        // An exception is left to Hangfire, which retries the job with a growing delay.
        public async Task SyncAsync(Guid eventId, int organizationId, string tenantName)
        {
            using var scope = _scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantNameContainer>().TenantName = tenantName;

            await scope.ServiceProvider.GetRequiredService<IEventCalendarSyncService>().SyncAsync(eventId, organizationId);
        }
    }
}
