using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.Services.Events;

namespace Shrooms.Presentation.Api.BackgroundWorkers
{
    public class EventCancelledEmailJob : IEventCancelledEmailJob
    {
        private readonly IServiceScopeFactory _scopeFactory;

        public EventCancelledEmailJob(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        // An exception is left to Hangfire, which retries the job with a growing delay.
        public async Task SendAsync(EventCancelledEmailDto email, string tenantName)
        {
            using var scope = _scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantNameContainer>().TenantName = tenantName;

            await scope.ServiceProvider.GetRequiredService<IEventCancelledEmailSender>().SendAsync(email);
        }
    }
}
