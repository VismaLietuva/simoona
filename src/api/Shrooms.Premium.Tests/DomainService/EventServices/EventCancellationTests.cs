using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.DomainExceptions.Event;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;
using Shrooms.Premium.Domain.Services.Events.Participation;
using Shrooms.Premium.Domain.Services.Events.Utilities;
using Shrooms.Premium.Domain.Services.OfficeMap;
using Shrooms.Tests.Extensions;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    // Cancelling an event, and what a cancelled event then refuses. Both services run against
    // the real validator, so the error codes are the ones the API answers with.
    [TestFixture]
    public class EventCancellationTests
    {
        private const int OrganizationId = 2;
        private const string HostId = "host";
        private const string AdminId = "admin";
        private const string OtherUserId = "someone";

        private static readonly DateTime _now = new DateTime(2026, 5, 4, 9, 0, 0, DateTimeKind.Utc);

        private DbSet<Event> _eventsDbSet;
        private DbSet<EventParticipant> _eventParticipantsDbSet;

        private IUnitOfWork2 _uow;
        private IPermissionService _permissionService;
        private IEventCalendarSyncScheduler _calendarSync;
        private IJobScheduler _jobScheduler;
        private IEventCancelledEmailJob _emailJob;
        private IEventCancellationWriter _cancellationWriter;
        private UnlockedEventCancellation _cancellationLock;
        private List<Event> _arrangedEvents;

        private IEventService _eventService;
        private IEventParticipationService _participationService;

        [SetUp]
        public void SetUp()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _eventsDbSet = _uow.MockDbSetForAsync<Event>();
            _eventParticipantsDbSet = _uow.MockDbSetForAsync<EventParticipant>();
            _uow.MockDbSetForAsync<ApplicationUser>();
            _uow.MockDbSetForAsync<EventOption>();

            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_now);

            _permissionService = Substitute.For<IPermissionService>();
            _permissionService
                .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(u => u.UserId == AdminId), AdministrationPermissions.Event)
                .Returns(true);

            _calendarSync = Substitute.For<IEventCalendarSyncScheduler>();

            // Runs the queued job at once, so a test can assert on what would be emailed.
            _uow.ConnectionName.Returns("visma");
            _emailJob = Substitute.For<IEventCancelledEmailJob>();
            _jobScheduler = Substitute.For<IJobScheduler>();
            _jobScheduler
                .When(scheduler => scheduler.Enqueue(Arg.Any<Expression<Func<IEventCancelledEmailJob, Task>>>()))
                .Do(call => call.Arg<Expression<Func<IEventCancelledEmailJob, Task>>>().Compile()(_emailJob).GetAwaiter().GetResult());

            // Stands in for the conditional UPDATE: it changes the arranged event only while that
            // event is still not cancelled, and reports whether it did. A throwing beforeCommit
            // leaves the event as it was, as the rolled back transaction does.
            _arrangedEvents = new List<Event>();
            _cancellationWriter = Substitute.For<IEventCancellationWriter>();
            _cancellationWriter
                .TryCancelAsync(default, default, default, default, default, default)
                .ReturnsForAnyArgs(call =>
                {
                    var target = _arrangedEvents.SingleOrDefault(e =>
                        e.Id == call.ArgAt<Guid>(0) && e.OrganizationId == call.ArgAt<int>(1) && e.CancelledAt == null);

                    if (target == null)
                    {
                        return false;
                    }

                    call.ArgAt<Action>(5)();

                    target.CancelledAt = call.ArgAt<DateTime>(2);
                    target.CancellationReason = call.ArgAt<string>(3);
                    target.Modified = call.ArgAt<DateTime>(2);
                    target.ModifiedBy = call.ArgAt<string>(4);
                    return true;
                });

            _cancellationLock = new UnlockedEventCancellation();

            var validator = new EventValidationService(clock);

            _eventService = new EventService(
                _uow,
                _permissionService,
                Substitute.For<IEventUtilitiesService>(),
                validator,
                Substitute.For<IEventParticipationService>(),
                Substitute.For<IWallService>(),
                Substitute.For<IMarkdownConverter>(),
                Substitute.For<IOfficeMapService>(),
                clock,
                Substitute.For<IEventQuestionWriter>(),
                _calendarSync,
                _jobScheduler,
                _cancellationWriter,
                _cancellationLock);

            _participationService = new EventParticipationService(
                _uow,
                clock,
                Substitute.For<IRoleService>(),
                _permissionService,
                validator,
                Substitute.For<IWallService>(),
                Substitute.For<IAsyncRunner>(),
                new EventAnswerValidator(),
                _calendarSync,
                _cancellationLock);
        }

        [Test]
        public async Task CancelAsync_Host_MarksTheEventCancelledAndKeepsItsParticipants()
        {
            var @event = ArrangeEvent(Participant("a", AttendingStatus.Attending));

            await _eventService.CancelAsync(@event.Id, "  Venue closed  ", User(HostId));

            Assert.That(@event.CancelledAt, Is.EqualTo(_now));
            Assert.That(@event.CancellationReason, Is.EqualTo("Venue closed"));
            Assert.That(@event.Modified, Is.EqualTo(_now));
            Assert.That(@event.ModifiedBy, Is.EqualTo(HostId));
            Assert.That(@event.EventParticipants, Has.Count.EqualTo(1));
            _eventsDbSet.DidNotReceive().Remove(Arg.Any<Event>());
            await _cancellationWriter.Received(1).TryCancelAsync(@event.Id, OrganizationId, _now, "Venue closed", HostId, Arg.Any<Action>());
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public async Task CancelAsync_NoReason_StoresNull(string reason)
        {
            var @event = ArrangeEvent();

            await _eventService.CancelAsync(@event.Id, reason, User(HostId));

            Assert.That(@event.CancelledAt, Is.EqualTo(_now));
            Assert.That(@event.CancellationReason, Is.Null);
        }

        [Test]
        public async Task CancelAsync_EventAdminWhoIsNotTheHost_Cancels()
        {
            var @event = ArrangeEvent();

            await _eventService.CancelAsync(@event.Id, null, User(AdminId));

            Assert.That(@event.CancelledAt, Is.EqualTo(_now));
        }

        [Test]
        public async Task CancelAsync_QueuesCalendarSync()
        {
            var @event = ArrangeEvent();

            await _eventService.CancelAsync(@event.Id, null, User(HostId));

            await _calendarSync.Received(1).RequestSyncAsync(@event.Id, OrganizationId);
        }

        [Test]
        public async Task CancelAsync_EmailsEveryoneWhoMightStillComeButNotTheCanceller()
        {
            var @event = ArrangeEvent(
                Participant("going", AttendingStatus.Attending),
                Participant("virtual", AttendingStatus.AttendingVirtually),
                Participant("maybe", AttendingStatus.MaybeAttending),
                Participant("declined", AttendingStatus.NotAttending),
                Participant("idle", AttendingStatus.Idle),
                Participant(HostId, AttendingStatus.Attending));

            await _eventService.CancelAsync(@event.Id, "Venue closed", User(HostId));

            await _emailJob.Received(1).SendAsync(
                Arg.Is<EventCancelledEmailDto>(email =>
                    email.EventId == @event.Id
                    && email.OrganizationId == OrganizationId
                    && email.EventName == "Game night"
                    && email.CancelledAt == _now
                    && email.Reason == "Venue closed"
                    && email.UserIds.OrderBy(id => id).SequenceEqual(new[] { "going", "maybe", "virtual" })),
                "visma");
        }

        [Test]
        public async Task CancelAsync_CalendarSyncFails_HasQueuedTheEmailAlready()
        {
            var @event = ArrangeEvent(Participant("going", AttendingStatus.Attending));
            _calendarSync.RequestSyncAsync(@event.Id, OrganizationId).Returns(Task.FromException<bool>(new InvalidOperationException("No settings")));

            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _eventService.CancelAsync(@event.Id, null, User(HostId)));

            await _emailJob.ReceivedWithAnyArgs(1).SendAsync(default, default);
        }

        [Test]
        public async Task CancelAsync_EmailCannotBeQueued_LeavesTheEventToBeCancelledAgain()
        {
            var @event = ArrangeEvent(Participant("going", AttendingStatus.Attending));
            var queueIsDown = true;
            _jobScheduler
                .When(scheduler => scheduler.Enqueue(Arg.Any<Expression<Func<IEventCancelledEmailJob, Task>>>()))
                .Do(_ =>
                {
                    if (queueIsDown)
                    {
                        throw new InvalidOperationException("Hangfire storage is down");
                    }
                });

            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _eventService.CancelAsync(@event.Id, null, User(HostId)));

            Assert.That(@event.CancelledAt, Is.Null);
            await _calendarSync.DidNotReceive().RequestSyncAsync(Arg.Any<Guid>(), Arg.Any<int>());

            queueIsDown = false;
            await _eventService.CancelAsync(@event.Id, null, User(HostId));

            Assert.That(@event.CancelledAt, Is.EqualTo(_now));
        }

        [Test]
        public async Task CancelAsync_NobodyToTell_SendsNoEmail()
        {
            var @event = ArrangeEvent(
                Participant("declined", AttendingStatus.NotAttending),
                Participant("idle", AttendingStatus.Idle));

            await _eventService.CancelAsync(@event.Id, null, User(HostId));

            AssertNoEmailQueued();
        }

        [Test]
        public async Task CancelAsync_NeitherHostNorAdmin_IsRefused()
        {
            var @event = ArrangeEvent();

            var ex = await Assert.ThrowsAsync<EventException>(
                async () => await _eventService.CancelAsync(@event.Id, null, User(OtherUserId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventDontHavePermissionCode));
            Assert.That(@event.CancelledAt, Is.Null);
            await AssertNothingHappenedAsync();
        }

        [Test]
        public async Task CancelAsync_AlreadyCancelled_IsRefusedAndKeepsTheFirstCancellation()
        {
            var cancelledAt = _now.AddDays(-1);
            var @event = ArrangeEvent();
            @event.CancelledAt = cancelledAt;
            @event.CancellationReason = "First reason";

            var ex = await Assert.ThrowsAsync<EventException>(
                async () => await _eventService.CancelAsync(@event.Id, "Second reason", User(HostId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            Assert.That(@event.CancelledAt, Is.EqualTo(cancelledAt));
            Assert.That(@event.CancellationReason, Is.EqualTo("First reason"));
            await AssertNothingHappenedAsync();
        }

        [Test]
        public async Task CancelAsync_AnotherRequestCancelledFirst_IsRefusedAndTellsNobody()
        {
            // Both requests read the event before either wrote, so the check on the loaded
            // event passes here; the conditional UPDATE is what finds the event already taken.
            var @event = ArrangeEvent(Participant("going", AttendingStatus.Attending));
            _cancellationWriter
                .TryCancelAsync(default, default, default, default, default, default)
                .ReturnsForAnyArgs(false);

            var ex = await Assert.ThrowsAsync<EventException>(
                async () => await _eventService.CancelAsync(@event.Id, "Second reason", User(HostId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            await _calendarSync.DidNotReceive().RequestSyncAsync(Arg.Any<Guid>(), Arg.Any<int>());
            AssertNoEmailQueued();
        }

        [Test]
        public async Task CancelAsync_EventAlreadyEnded_IsRefused()
        {
            var @event = ArrangeEvent();
            @event.StartDate = _now.AddDays(-2);
            @event.EndDate = _now.AddDays(-1);

            var ex = await Assert.ThrowsAsync<EventException>(
                async () => await _eventService.CancelAsync(@event.Id, null, User(HostId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventHasAlreadyExpiredCode));
            Assert.That(@event.CancelledAt, Is.Null);
            await AssertNothingHappenedAsync();
        }

        [Test]
        public async Task CancelAsync_EventOfAnotherOrganization_IsNotFound()
        {
            var @event = ArrangeEvent();

            var ex = await Assert.ThrowsAsync<EventException>(
                async () => await _eventService.CancelAsync(@event.Id, null, new UserAndOrganizationDto { UserId = HostId, OrganizationId = OrganizationId + 1 }));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventDoesNotExistCode));
            Assert.That(@event.CancelledAt, Is.Null);
        }

        [Test]
        public async Task UpdateEventAsync_CancelledEvent_IsRefused()
        {
            var @event = ArrangeEvent();
            @event.CancelledAt = _now.AddHours(-1);

            var editDto = new EditEventDto
            {
                Id = @event.Id.ToString(),
                UserId = HostId,
                OrganizationId = OrganizationId,
                Name = "Renamed",
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>()
            };

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _eventService.UpdateEventAsync(editDto));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            Assert.That(@event.Name, Is.EqualTo("Game night"));
        }

        [Test]
        public async Task JoinAsync_CancelledEvent_IsRefused()
        {
            var @event = ArrangeEvent();
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.JoinAsync(JoinDto(@event.Id, OtherUserId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            _eventParticipantsDbSet.DidNotReceive().Add(Arg.Any<EventParticipant>());
        }

        [Test]
        public async Task AddColleagueAsync_CancelledEvent_IsRefusedEvenForTheHost()
        {
            var @event = ArrangeEvent();
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.AddColleagueAsync(JoinDto(@event.Id, HostId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            _eventParticipantsDbSet.DidNotReceive().Add(Arg.Any<EventParticipant>());
        }

        [Test]
        public async Task UpdateAttendStatusAsync_CancelledEvent_IsRefused()
        {
            var @event = ArrangeEvent(Participant(OtherUserId, AttendingStatus.Attending));
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.UpdateAttendStatusAsync(new UpdateAttendStatusDto
            {
                EventId = @event.Id,
                UserId = OtherUserId,
                OrganizationId = OrganizationId,
                AttendStatus = AttendingStatus.MaybeAttending
            }));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            Assert.That(@event.EventParticipants.Single().AttendStatus, Is.EqualTo((int)AttendingStatus.Attending));
        }

        [Test]
        public async Task LeaveAsync_CancelledEvent_IsRefusedAndKeepsTheParticipant()
        {
            var @event = ArrangeEvent(Participant(OtherUserId, AttendingStatus.Attending));
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.LeaveAsync(@event.Id, User(OtherUserId), "bye"));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            _eventParticipantsDbSet.DidNotReceive().Remove(Arg.Any<EventParticipant>());
        }

        [Test]
        public async Task ExpelAsync_CancelledEvent_IsRefusedAndKeepsTheParticipant()
        {
            var @event = ArrangeEvent(Participant(OtherUserId, AttendingStatus.Attending));
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.ExpelAsync(@event.Id, User(HostId), OtherUserId));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            _eventParticipantsDbSet.DidNotReceive().Remove(Arg.Any<EventParticipant>());
            AssertNoEmailQueued();
        }

        [Test]
        public async Task ResetAllAttendeesAsync_CancelledEvent_IsRefusedAndKeepsEveryParticipant()
        {
            var @event = ArrangeEvent(
                Participant(OtherUserId, AttendingStatus.Attending),
                Participant("virtual", AttendingStatus.AttendingVirtually));
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.ResetAllAttendeesAsync(@event.Id, User(HostId)));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            Assert.That(@event.EventParticipants, Has.Count.EqualTo(2));
            _eventParticipantsDbSet.DidNotReceive().Remove(Arg.Any<EventParticipant>());
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<bool>());
            AssertNoEmailQueued();
        }

        [Test]
        public async Task UpdateSelectedOptionsAsync_CancelledEvent_IsRefused()
        {
            var @event = ArrangeEvent(Participant(OtherUserId, AttendingStatus.Attending));
            @event.CancelledAt = _now.AddHours(-1);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await _participationService.UpdateSelectedOptionsAsync(new EventChangeOptionsDto
            {
                EventId = @event.Id,
                UserId = OtherUserId,
                OrganizationId = OrganizationId,
                ChosenOptions = new List<int>()
            }));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
        }

        [TestCase("join")]
        [TestCase("add colleague")]
        [TestCase("status")]
        [TestCase("options")]
        [TestCase("leave")]
        [TestCase("expel")]
        [TestCase("reset")]
        [TestCase("update")]
        public async Task AnyChange_EventCancelledWhileWaitingForTheLock_IsRefused(string change)
        {
            // Refused only if the event is read, and checked, after the lock is taken.
            var @event = ArrangeEvent(Participant(OtherUserId, AttendingStatus.Attending));
            _cancellationLock.OnAcquired = () => @event.CancelledAt = _now;
            _permissionService
                .UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.Event)
                .Returns(true);

            var ex = await Assert.ThrowsAsync<EventException>(async () => await ChangeAsync(change, @event.Id));

            Assert.That(ex.Message, Is.EqualTo(PremiumErrorCodes.EventIsCancelledCode));
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<bool>());
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<string>());
        }

        [Test]
        public async Task JoinAsync_EventThatIsNotCancelled_StillJoins()
        {
            var @event = ArrangeEvent();
            _uow.GetDbSet<ApplicationUser>().SetDbSetDataForAsync(new List<ApplicationUser>
            {
                new ApplicationUser { Id = OtherUserId, OrganizationId = OrganizationId }
            });

            await _participationService.JoinAsync(JoinDto(@event.Id, OtherUserId));

            _eventParticipantsDbSet.Received(1).Add(Arg.Is<EventParticipant>(p => p.ApplicationUserId == OtherUserId));
        }

        private Task ChangeAsync(string change, Guid eventId) => change switch
        {
            "join" => _participationService.JoinAsync(JoinDto(eventId, "newcomer")),
            "add colleague" => _participationService.AddColleagueAsync(JoinDto(eventId, "newcomer")),
            "status" => _participationService.UpdateAttendStatusAsync(new UpdateAttendStatusDto
            {
                EventId = eventId,
                UserId = OtherUserId,
                OrganizationId = OrganizationId,
                AttendStatus = AttendingStatus.Attending
            }),
            "options" => _participationService.UpdateSelectedOptionsAsync(new EventChangeOptionsDto
            {
                EventId = eventId,
                UserId = OtherUserId,
                OrganizationId = OrganizationId,
                ChosenOptions = new List<int>()
            }),
            "leave" => _participationService.LeaveAsync(eventId, User(OtherUserId), null),
            "expel" => _participationService.ExpelAsync(eventId, User(HostId), OtherUserId),
            "reset" => _participationService.ResetAllAttendeesAsync(eventId, User(HostId)),
            "update" => _eventService.UpdateEventAsync(new EditEventDto
            {
                Id = eventId.ToString(),
                UserId = HostId,
                OrganizationId = OrganizationId,
                NewOptions = new List<NewEventOptionDto>(),
                EditedOptions = new List<EventOptionDto>()
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

        private void AssertNoEmailQueued() =>
            _jobScheduler.DidNotReceive().Enqueue(Arg.Any<Expression<Func<IEventCancelledEmailJob, Task>>>());

        private async Task AssertNothingHappenedAsync()
        {
            await _cancellationWriter.DidNotReceiveWithAnyArgs().TryCancelAsync(default, default, default, default, default, default);
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<bool>());
            await _calendarSync.DidNotReceive().RequestSyncAsync(Arg.Any<Guid>(), Arg.Any<int>());
            AssertNoEmailQueued();
        }

        private Event ArrangeEvent(params EventParticipant[] participants)
        {
            var @event = new Event
            {
                Id = Guid.NewGuid(),
                OrganizationId = OrganizationId,
                Name = "Game night",
                Place = "6th floor",
                ResponsibleUserId = HostId,
                StartDate = _now.AddDays(2),
                EndDate = _now.AddDays(2).AddHours(3),
                RegistrationDeadline = _now.AddDays(1),
                MaxParticipants = 20,
                EventTypeId = 1,
                EventType = new EventType { Id = 1, Name = "Fun", OrganizationId = OrganizationId },
                EventOptions = new List<EventOption>(),
                EventQuestions = new List<EventQuestion>(),
                Reminders = new List<EventReminder>(),
                EventParticipants = participants.ToList()
            };

            foreach (var participant in participants)
            {
                participant.Event = @event;
                participant.EventId = @event.Id;
            }

            _arrangedEvents = new List<Event> { @event };
            _eventsDbSet.SetDbSetDataForAsync(_arrangedEvents);
            _eventParticipantsDbSet.SetDbSetDataForAsync(participants.ToList());

            return @event;
        }

        private static EventParticipant Participant(string userId, AttendingStatus status) => new EventParticipant
        {
            ApplicationUserId = userId,
            ApplicationUser = new ApplicationUser { Id = userId, OrganizationId = OrganizationId },
            AttendStatus = (int)status,
            EventOptions = new List<EventOption>()
        };

        private static UserAndOrganizationDto User(string userId) => new UserAndOrganizationDto
        {
            UserId = userId,
            OrganizationId = OrganizationId
        };

        private static EventJoinDto JoinDto(Guid eventId, string userId) => new EventJoinDto
        {
            EventId = eventId,
            UserId = userId,
            OrganizationId = OrganizationId,
            ParticipantIds = new List<string> { userId },
            ChosenOptions = new List<int>(),
            AttendStatus = AttendingStatus.Attending
        };
    }
}
