using System;
using System.Linq;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Premium.Domain.Services.Email.TimeRegistration;

namespace Shrooms.Presentation.Api.BackgroundWorkers
{
    public class TimeRegistrationReminderWorker
    {
        public const string JobId = "time-registration-month-end-reminders";

        // Weekdays at noon Lithuanian time; the service itself skips every day but the month's last working day.
        public const string Cron = "0 12 * * 1-5";

        public static readonly TimeZoneInfo TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vilnius");

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<TimeRegistrationReminderWorker> _logger;

        public TimeRegistrationReminderWorker(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<TimeRegistrationReminderWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _logger = logger;
        }

        // A retry would email the people already reminded a second time.
        [AutomaticRetry(Attempts = 0)]
        public async Task RunAsync()
        {
            var tenants = _configuration.GetSection("Organizations").GetChildren()
                .Select(section => section.Key)
                .Where(tenant =>
                {
                    var connectionString = _configuration.GetConnectionString(tenant);
                    return !string.IsNullOrWhiteSpace(connectionString) && !connectionString.StartsWith("$(");
                });

            foreach (var tenant in tenants)
            {
                using var scope = _scopeFactory.CreateScope();
                scope.ServiceProvider.GetRequiredService<ITenantNameContainer>().TenantName = tenant;
                try
                {
                    await scope.ServiceProvider.GetRequiredService<ITimeReminderNotificationService>().SendMonthEndRemindersAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Time registration reminders failed for tenant {Tenant}", tenant);
                }
            }
        }
    }
}
