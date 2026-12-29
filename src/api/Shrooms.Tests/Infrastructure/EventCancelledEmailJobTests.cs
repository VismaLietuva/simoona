using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Infrastructure.FireAndForget;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Presentation.Api.BackgroundWorkers;

namespace Shrooms.Tests.Infrastructure
{
    [TestFixture]
    public class EventCancelledEmailJobTests
    {
        [Test]
        public async Task SendAsync_AfterBeingStoredByHangfire_SendsTheSameEmailForTheTenant()
        {
            var email = new EventCancelledEmailDto
            {
                EventId = Guid.NewGuid(),
                OrganizationId = 3,
                EventName = "Game night",
                CancelledAt = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(1234567),
                Reason = "Venue closed",
                UserIds = new List<string> { "going", "maybe" }
            };

            // As Program.cs sets it up. The job arguments go through JSON on their way to the job.
            GlobalConfiguration.Configuration.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings();
            var queued = Job.FromExpression<IEventCancelledEmailJob>(job => job.SendAsync(email, "visma"));
            var stored = InvocationData.SerializeJob(queued).DeserializeJob();

            var tenant = Substitute.For<ITenantNameContainer>();
            var sender = Substitute.For<IEventCancelledEmailSender>();
            await using var services = new ServiceCollection().AddSingleton(tenant).AddSingleton(sender).BuildServiceProvider();
            var sut = new EventCancelledEmailJob(services.GetRequiredService<IServiceScopeFactory>());

            await (Task)stored.Method.Invoke(sut, [.. stored.Args]);

            tenant.Received(1).TenantName = "visma";
            await sender.Received(1).SendAsync(Arg.Is<EventCancelledEmailDto>(sent =>
                sent.EventId == email.EventId
                && sent.OrganizationId == 3
                && sent.EventName == "Game night"
                && sent.CancelledAt == email.CancelledAt
                && sent.Reason == "Venue closed"
                && string.Join(",", sent.UserIds) == "going,maybe"));
        }
    }
}
