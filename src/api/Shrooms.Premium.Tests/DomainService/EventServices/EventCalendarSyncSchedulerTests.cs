using System;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    [TestFixture]
    public class EventCalendarSyncSchedulerTests
    {
        private const int OrganizationId = 1;

        private IGoogleCalendarSettingsProvider _settingsProvider;
        private IJobScheduler _jobScheduler;
        private EventCalendarSyncScheduler _sut;

        [SetUp]
        public void SetUp()
        {
            _settingsProvider = Substitute.For<IGoogleCalendarSettingsProvider>();
            _jobScheduler = Substitute.For<IJobScheduler>();

            var uow = Substitute.For<IUnitOfWork2>();
            uow.ConnectionName.Returns("visma");

            _sut = new EventCalendarSyncScheduler(_settingsProvider, _jobScheduler, uow, NullLogger<EventCalendarSyncScheduler>.Instance);
        }

        [Test]
        public async Task RequestSyncAsync_NoCalendarAccount_QueuesNothingAndAnswersFalse()
        {
            _settingsProvider.FindAsync(OrganizationId).Returns((GoogleCalendarSettings)null);

            var queued = await _sut.RequestSyncAsync(Guid.NewGuid(), OrganizationId);

            Assert.That(queued, Is.False);
            _jobScheduler.DidNotReceive().Enqueue(Arg.Any<Expression<Func<IEventCalendarSyncJob, Task>>>());
        }

        [Test]
        public async Task RequestSyncAsync_CalendarAccount_QueuesJobForTheTenant()
        {
            var eventId = Guid.NewGuid();
            _settingsProvider.FindAsync(OrganizationId).Returns(new GoogleCalendarSettings());

            Expression<Func<IEventCalendarSyncJob, Task>> queuedJob = null;
            _jobScheduler.Enqueue(Arg.Do<Expression<Func<IEventCalendarSyncJob, Task>>>(job => queuedJob = job));

            var queued = await _sut.RequestSyncAsync(eventId, OrganizationId);

            Assert.That(queued, Is.True);

            var job = Substitute.For<IEventCalendarSyncJob>();
            await queuedJob.Compile()(job);
            await job.Received(1).SyncAsync(eventId, OrganizationId, "visma");
        }

        [Test]
        public async Task RequestSyncAsync_QueueUnavailable_AnswersFalseSoTheIcsEmailIsSent()
        {
            _settingsProvider.FindAsync(OrganizationId).Returns(new GoogleCalendarSettings());
            _jobScheduler
                .When(scheduler => scheduler.Enqueue(Arg.Any<Expression<Func<IEventCalendarSyncJob, Task>>>()))
                .Throw(new InvalidOperationException("Hangfire storage is down"));

            var queued = await _sut.RequestSyncAsync(Guid.NewGuid(), OrganizationId);

            Assert.That(queued, Is.False);
        }
    }
}
