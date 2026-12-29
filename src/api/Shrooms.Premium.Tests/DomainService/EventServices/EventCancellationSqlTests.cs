using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.DomainExceptions.Event;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Premium.Domain.Services.Email.Event;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;
using Shrooms.Premium.Domain.Services.Events.Participation;
using Shrooms.Premium.Domain.Services.Events.Utilities;
using Shrooms.Premium.Domain.Services.OfficeMap;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    /// <summary>
    /// Runs the cancellation UPDATE and the cancellation lock on a real SQL Server (LocalDB), in
    /// a throwaway database built from the application's model. The in-memory provider can run
    /// neither, and the point of both is what they do between two connections.
    /// Ignored where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class EventCancellationSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string HostId = "host";
        private const string JoinerId = "joiner";

        private static readonly DateTime _now = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private int _organizationId;
        private int _otherOrganizationId;
        private int _eventTypeId;
        private int _wallId;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "EventCancellationTests_" + Guid.NewGuid().ToString("N");

            try
            {
                using var master = new SqlConnection(Server + ";Database=master");
                master.Open();
                Execute(master, $"CREATE DATABASE [{database}]");
            }
            catch (Exception e) when (e is SqlException or PlatformNotSupportedException or InvalidOperationException)
            {
                Assert.Ignore("Needs SQL Server LocalDB: " + e.Message);
            }

            _database = database;
            _options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseSqlServer(Server + ";Database=" + database)
                .Options;

            try
            {
                CreateSchemaAndSeed();
            }
            catch
            {
                // NUnit skips OneTimeTearDown when OneTimeSetUp throws.
                DropDatabase();
                throw;
            }
        }

        [OneTimeTearDown]
        public void DropDatabase()
        {
            if (_database == null)
            {
                return;
            }

            using var master = new SqlConnection(Server + ";Database=master");
            master.Open();
            Execute(master, $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
            _database = null;
        }

        [Test]
        public async Task TryCancelAsync_EventNotCancelledYet_WritesTheCancellation()
        {
            var eventId = AddEvent();

            var cancelled = await TryCancelAsync(eventId, _organizationId, _now, "Venue closed", HostId);

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(cancelled, Is.True);
                Assert.That(stored.CancelledAt, Is.EqualTo(_now));
                Assert.That(stored.CancellationReason, Is.EqualTo("Venue closed"));
                Assert.That(stored.Modified, Is.EqualTo(_now));
                Assert.That(stored.ModifiedBy, Is.EqualTo(HostId));
            });
        }

        [Test]
        public async Task TryCancelAsync_SecondAttempt_ChangesNothingAndSaysSo()
        {
            var eventId = AddEvent();
            await TryCancelAsync(eventId, _organizationId, _now, "First reason", HostId);

            var cancelledAgain = await TryCancelAsync(eventId, _organizationId, _now.AddMinutes(5), "Second reason", "someone-else");

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(cancelledAgain, Is.False);
                Assert.That(stored.CancelledAt, Is.EqualTo(_now));
                Assert.That(stored.CancellationReason, Is.EqualTo("First reason"));
                Assert.That(stored.ModifiedBy, Is.EqualTo(HostId));
            });
        }

        [Test]
        public async Task TryCancelAsync_TwoRequestsAtOnce_ExactlyOneWins()
        {
            var eventId = AddEvent();

            // Each on its own connection, as two HTTP requests would be.
            var results = await Task.WhenAll(
                Task.Run(() => TryCancelAsync(eventId, _organizationId, _now, "First", HostId)),
                Task.Run(() => TryCancelAsync(eventId, _organizationId, _now.AddSeconds(1), "Second", HostId)));

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(results.Count(won => won), Is.EqualTo(1));
                Assert.That(stored.CancellationReason, Is.EqualTo(results[0] ? "First" : "Second"));
            });
        }

        [Test]
        public async Task TryCancelAsync_NoReason_StoresNull()
        {
            var eventId = AddEvent();

            var cancelled = await TryCancelAsync(eventId, _organizationId, _now, null, HostId);

            Assert.That(cancelled, Is.True);
            Assert.That(Read(eventId).CancellationReason, Is.Null);
        }

        [Test]
        public async Task TryCancelAsync_AnotherOrganizationOrADeletedEvent_IsLeftAlone()
        {
            var otherOrganizations = AddEvent();
            var deleted = AddEvent(isDeleted: true);

            var wrongOrganization = await TryCancelAsync(otherOrganizations, _otherOrganizationId, _now, null, HostId);
            var deletedEvent = await TryCancelAsync(deleted, _organizationId, _now, null, HostId);

            Assert.Multiple(() =>
            {
                Assert.That(wrongOrganization, Is.False);
                Assert.That(deletedEvent, Is.False);
                Assert.That(Read(otherOrganizations).CancelledAt, Is.Null);
                Assert.That(Read(deleted).CancelledAt, Is.Null);
            });
        }

        [Test]
        public async Task CancelAsync_WhileSomeoneIsJoining_WaitsAndEmailsThem()
        {
            var eventId = AddEvent();
            var emailed = new List<string>();
            Task cancel = null;

            // The join has passed its "not cancelled" check and has not saved yet.
            await JoinAsync(eventId, afterChecks: () =>
            {
                cancel = Task.Run(() => CancelAsync(eventId, emailed));
                WaitUntilBlockedOrDone(cancel);
            });
            await cancel;

            Assert.Multiple(() =>
            {
                Assert.That(Read(eventId).CancelledAt, Is.EqualTo(_now));
                Assert.That(ParticipantIds(eventId), Is.EqualTo(new[] { JoinerId }));
                Assert.That(emailed, Is.EqualTo(new[] { JoinerId }));
            });
        }

        [Test]
        public async Task JoinAsync_WhileTheEventIsBeingCancelled_WaitsAndIsRefused()
        {
            var eventId = AddEvent();
            var emailed = new List<string>();
            Task join = null;

            // The cancellation has read whom to email and has not written yet.
            await CancelAsync(eventId, emailed, beforeWrite: () =>
            {
                join = Task.Run(() => JoinAsync(eventId));
                WaitUntilBlockedOrDone(join);
            });
            var ex = await Assert.ThrowsAsync<EventException>(async () => await join);

            Assert.Multiple(() =>
            {
                Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
                Assert.That(ParticipantIds(eventId), Is.Empty);
                Assert.That(emailed, Is.Empty);
            });
        }

        [Test]
        public async Task TryCancelAsync_EmailCannotBeQueued_CancelsNothing()
        {
            var eventId = AddEvent();

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await TryCancelAsync(
                eventId, _organizationId, _now, "Venue closed", HostId, () => throw new InvalidOperationException("Hangfire storage is down")));

            Assert.That(Read(eventId).CancelledAt, Is.Null);
            Assert.That(await TryCancelAsync(eventId, _organizationId, _now, "Venue closed", HostId), Is.True);
        }

        [Test]
        public async Task CancelledEmail_JobStartsBeforeTheCancellationIsSaved_WaitsForItAndSends()
        {
            var eventId = AddEvent();
            await JoinAsync(eventId);
            var sent = new List<EventCancelledEmailDto>();
            Task job = null;

            await CancelAsync(eventId, new List<string>(), onQueued: email =>
            {
                job = Task.Run(() => SendEmailAsync(email, sent));
                WaitUntilBlockedOrDone(job);
            });
            await job;

            Assert.That(sent.Single().UserIds, Is.EqualTo(new[] { JoinerId }));
        }

        [Test]
        public async Task CancelledEmail_CancellationWasRolledBack_SendsNothingEvenAfterALaterOne()
        {
            var eventId = AddEvent();
            var sent = new List<EventCancelledEmailDto>();
            var rolledBack = Email(eventId, _now);

            await SendEmailAsync(rolledBack, sent);
            await TryCancelAsync(eventId, _organizationId, _now.AddMinutes(1), null, HostId);
            await SendEmailAsync(rolledBack, sent);

            Assert.That(sent, Is.Empty);
        }

        [Test]
        public async Task CancelledEmail_EventDeletedSinceThen_IsStillSent()
        {
            // Ticks too: the job compares the time it was given with the stored one.
            var cancelledAt = _now.AddTicks(1234567);
            var eventId = AddEvent();
            await TryCancelAsync(eventId, _organizationId, cancelledAt, null, HostId);
            Delete(eventId);
            var sent = new List<EventCancelledEmailDto>();

            await SendEmailAsync(Email(eventId, cancelledAt), sent);

            Assert.That(sent, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task CancellationLock_OtherChangesAndOtherEvents_DoNotWait()
        {
            var eventId = Guid.NewGuid();
            var ran = new List<string>();

            await WithLockAsync(locks => locks.WhileNotCancellingAsync(eventId, async () =>
            {
                await WithLockAsync(other => other.WhileNotCancellingAsync(eventId, () => Note("same event")));
                await WithLockAsync(other => other.WhileCancellingAsync(Guid.NewGuid(), () => Note("other event")));
            }));

            Assert.That(ran, Is.EqualTo(new[] { "same event", "other event" }));

            Task Note(string what)
            {
                ran.Add(what);
                return Task.CompletedTask;
            }
        }

        [Test]
        public async Task CancellationLock_WorkThatFails_LetsTheNextOneIn()
        {
            var eventId = Guid.NewGuid();
            await using var context = new ShroomsDbContext(_options);
            var locks = new EventCancellationLock(new UnitOfWork2(context));

            // The connection stays open, so only the explicit release can free the lock.
            await context.Database.OpenConnectionAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await locks.WhileCancellingAsync(eventId, () => throw new InvalidOperationException("work failed")));

            var ran = false;
            await WithLockAsync(other => other.WhileCancellingAsync(eventId, () =>
            {
                ran = true;
                return Task.CompletedTask;
            }));

            Assert.That(ran, Is.True);
        }

        private async Task WithLockAsync(Func<IEventCancellationLock, Task> use)
        {
            await using var context = new ShroomsDbContext(_options);
            await use(new EventCancellationLock(new UnitOfWork2(context)));
        }

        private async Task JoinAsync(Guid eventId, Action afterChecks = null)
        {
            await using var context = new ShroomsDbContext(_options);
            var uow = new UnitOfWork2(context);
            var clock = Clock();

            // The answers are the last thing a join validates before it saves.
            var answers = Substitute.For<IEventAnswerValidator>();
            answers.WhenForAnyArgs(validator => validator.Validate(default, default)).Do(_ => afterChecks?.Invoke());

            var service = new EventParticipationService(
                uow,
                clock,
                Substitute.For<IRoleService>(),
                Substitute.For<IPermissionService>(),
                new EventValidationService(clock),
                Substitute.For<IWallService>(),
                Substitute.For<IAsyncRunner>(),
                answers,
                Substitute.For<IEventCalendarSyncScheduler>(),
                new EventCancellationLock(uow));

            await service.JoinAsync(new EventJoinDto
            {
                EventId = eventId,
                UserId = JoinerId,
                OrganizationId = _organizationId,
                ParticipantIds = new List<string> { JoinerId },
                ChosenOptions = new List<int>(),
                AttendStatus = AttendingStatus.Attending
            });
        }

        private EventCancelledEmailDto Email(Guid eventId, DateTime cancelledAt) => new EventCancelledEmailDto
        {
            EventId = eventId,
            OrganizationId = _organizationId,
            EventName = "Game night",
            CancelledAt = cancelledAt,
            UserIds = new List<string> { JoinerId }
        };

        // What the Hangfire job does, on a connection of its own.
        private async Task SendEmailAsync(EventCancelledEmailDto email, List<EventCancelledEmailDto> sent)
        {
            await using var context = new ShroomsDbContext(_options);
            var uow = new UnitOfWork2(context);
            var notifier = Substitute.For<IEventNotificationService>();
            notifier
                .WhenForAnyArgs(n => n.NotifyEventCancelledAsync(default, default, default, default, default))
                .Do(_ => sent.Add(email));

            await new EventCancelledEmailSender(uow, new EventCancellationLock(uow), notifier, NullLogger<EventCancelledEmailSender>.Instance).SendAsync(email);
        }

        private void Delete(Guid eventId)
        {
            using var context = new ShroomsDbContext(_options);
            context.Set<Event>().Where(e => e.Id == eventId).ExecuteUpdate(setters => setters.SetProperty(e => e.IsDeleted, true));
        }

        private async Task CancelAsync(Guid eventId, List<string> emailed, Action beforeWrite = null, Action<EventCancelledEmailDto> onQueued = null)
        {
            await using var context = new ShroomsDbContext(_options);
            var uow = new UnitOfWork2(context);
            var clock = Clock();

            var writer = Substitute.For<IEventCancellationWriter>();
            writer.TryCancelAsync(default, default, default, default, default, default).ReturnsForAnyArgs(call =>
            {
                beforeWrite?.Invoke();
                return new EventCancellationWriter(uow).TryCancelAsync(
                    call.ArgAt<Guid>(0), call.ArgAt<int>(1), call.ArgAt<DateTime>(2), call.ArgAt<string>(3), call.ArgAt<string>(4), call.ArgAt<Action>(5));
            });

            var job = Substitute.For<IEventCancelledEmailJob>();
            job
                .WhenForAnyArgs(j => j.SendAsync(default, default))
                .Do(call =>
                {
                    emailed.AddRange(call.Arg<EventCancelledEmailDto>().UserIds);
                    onQueued?.Invoke(call.Arg<EventCancelledEmailDto>());
                });
            var jobScheduler = Substitute.For<IJobScheduler>();
            jobScheduler
                .When(scheduler => scheduler.Enqueue(Arg.Any<Expression<Func<IEventCancelledEmailJob, Task>>>()))
                .Do(call => call.Arg<Expression<Func<IEventCancelledEmailJob, Task>>>().Compile()(job).GetAwaiter().GetResult());

            var service = new EventService(
                uow,
                Substitute.For<IPermissionService>(),
                Substitute.For<IEventUtilitiesService>(),
                new EventValidationService(clock),
                Substitute.For<IEventParticipationService>(),
                Substitute.For<IWallService>(),
                Substitute.For<IMarkdownConverter>(),
                Substitute.For<IOfficeMapService>(),
                clock,
                Substitute.For<IEventQuestionWriter>(),
                Substitute.For<IEventCalendarSyncScheduler>(),
                jobScheduler,
                writer,
                new EventCancellationLock(uow));

            await service.CancelAsync(eventId, null, new UserAndOrganizationDto { UserId = HostId, OrganizationId = _organizationId });
        }

        // Returns once the other request is queued behind this one's lock, or has run to its end
        // because nothing held it back, which is what the assertions then catch.
        private void WaitUntilBlockedOrDone(Task other)
        {
            using var connection = new SqlConnection(Server + ";Database=" + _database);
            connection.Open();
            using var command = new SqlCommand(
                "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID()",
                connection);

            var waited = SpinWait.SpinUntil(
                () =>
                {
                    Thread.Sleep(20);
                    return other.IsCompleted || (int)command.ExecuteScalar() > 0;
                },
                TimeSpan.FromSeconds(10));

            Assert.That(waited, Is.True, "The other request neither finished nor waited for the lock.");
        }

        private static ISystemClock Clock()
        {
            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_now);
            return clock;
        }

        private List<string> ParticipantIds(Guid eventId)
        {
            using var context = new ShroomsDbContext(_options);
            return context.Set<EventParticipant>().Where(p => p.EventId == eventId).Select(p => p.ApplicationUserId).ToList();
        }

        private async Task<bool> TryCancelAsync(Guid eventId, int organizationId, DateTime cancelledAt, string reason, string userId, Action beforeCommit = null)
        {
            await using var context = new ShroomsDbContext(_options);
            var writer = new EventCancellationWriter(new UnitOfWork2(context));

            return await writer.TryCancelAsync(eventId, organizationId, cancelledAt, reason, userId, beforeCommit ?? (() => { }));
        }

        private Event Read(Guid eventId)
        {
            using var context = new ShroomsDbContext(_options);
            return context.Set<Event>().IgnoreQueryFilters().AsNoTracking().Single(e => e.Id == eventId);
        }

        private Guid AddEvent(bool isDeleted = false)
        {
            using var context = new ShroomsDbContext(_options);
            var created = _now.AddDays(-7);
            var @event = new Event
            {
                OrganizationId = _organizationId,
                Name = "Game night",
                Place = "6th floor",
                ImageName = "cover.jpg",
                Created = created,
                CreatedBy = HostId,
                Modified = created,
                ModifiedBy = "creator",
                StartDate = _now.AddDays(2),
                EndDate = _now.AddDays(2).AddHours(3),
                RegistrationDeadline = _now.AddDays(1),
                MaxParticipants = 20,
                EventTypeId = _eventTypeId,
                ResponsibleUserId = HostId,
                WallId = _wallId,
                Offices = "[]",
                IsDeleted = isDeleted
            };

            context.Set<Event>().Add(@event);
            context.SaveChanges(false);

            return @event.Id;
        }

        private void CreateSchemaAndSeed()
        {
            using var context = new ShroomsDbContext(_options);
            context.Database.EnsureCreated();

            var organization = new Organization { Name = "Main", ShortName = "main", WelcomeEmail = "Welcome" };
            var otherOrganization = new Organization { Name = "Other", ShortName = "other", WelcomeEmail = "Welcome" };
            context.Set<Organization>().AddRange(organization, otherOrganization);
            context.SaveChanges(false);

            _organizationId = organization.Id;
            _otherOrganizationId = otherOrganization.Id;

            context.Set<ApplicationUser>().AddRange(new[] { HostId, JoinerId }.Select(id => new ApplicationUser
            {
                Id = id,
                UserName = id,
                Email = id + "@example.com",
                FirstName = id,
                LastName = "Tester",
                OrganizationId = _organizationId
            }));

            var eventType = new EventType { Name = "Fun", OrganizationId = _organizationId };
            var wall = new Wall { Name = "Game night", OrganizationId = _organizationId, Type = WallType.Events, Access = WallAccess.Private };
            context.Set<EventType>().Add(eventType);
            context.Set<Wall>().Add(wall);
            context.SaveChanges(false);

            _eventTypeId = eventType.Id;
            _wallId = wall.Id;
        }

        private static void Execute(SqlConnection connection, string sql)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }
}
