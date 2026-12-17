using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.Apis.Calendar.v3.Data;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.Constants;
using Shrooms.Premium.Domain.Services.Events.Calendar.Sync;
using Shrooms.Tests.Extensions;
using GoogleEvent = Google.Apis.Calendar.v3.Data.Event;
using SimoonaEvent = Shrooms.DataLayer.EntityModels.Models.Events.Event;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    [TestFixture]
    public class EventCalendarSyncServiceTests
    {
        private const int OrganizationId = 1;
        private const string CalendarId = "primary";
        private const string EventUrl = "https://simoona/visma/Events/Event";
        private const string Description = "Pizza and games";

        private static readonly DateTime Start = new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime End = Start.AddHours(2);

        private readonly Guid _eventId = Guid.NewGuid();

        private IUnitOfWork2 _uow;
        private IGoogleCalendarSettingsProvider _settingsProvider;
        private IGoogleCalendarClientFactory _clientFactory;
        private IGoogleCalendarClient _client;
        private IPermissionService _permissionService;
        private List<SimoonaEvent> _events;

        private EventCalendarSyncService _sut;

        private string GoogleId => _eventId.ToString("N");

        [SetUp]
        public void SetUp()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _events = new List<SimoonaEvent>();
            _uow.MockDbSetForAsync(_events);

            _settingsProvider = Substitute.For<IGoogleCalendarSettingsProvider>();
            _settingsProvider.FindAsync(OrganizationId).Returns(new GoogleCalendarSettings
            {
                OrganizationShortName = "visma",
                ClientId = "client",
                ClientSecret = "secret",
                RefreshToken = "token",
                CalendarId = CalendarId
            });

            _client = Substitute.For<IGoogleCalendarClient>();
            _client.GetAsync(Arg.Any<string>(), Arg.Any<string>()).Returns((GoogleEvent)null);

            _clientFactory = Substitute.For<IGoogleCalendarClientFactory>();
            _clientFactory.Create(Arg.Any<GoogleCalendarSettings>()).Returns(_client);

            var appSettings = Substitute.For<IApplicationSettings>();
            appSettings.EventUrl("visma", _eventId.ToString()).Returns(EventUrl);

            _permissionService = Substitute.For<IPermissionService>();
            _permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), BasicPermissions.Event)
                .Returns(call => (IList<string>)call.Arg<IEnumerable<string>>().ToList());

            _sut = new EventCalendarSyncService(_uow, _settingsProvider, _clientFactory, appSettings, _permissionService, NullLogger<EventCalendarSyncService>.Instance);
        }

        [Test]
        public async Task SyncAsync_OrganizationHasNoCalendarAccount_DoesNotCallGoogle()
        {
            _settingsProvider.FindAsync(OrganizationId).Returns((GoogleCalendarSettings)null);
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));

            await _sut.SyncAsync(_eventId, OrganizationId);

            _clientFactory.DidNotReceive().Create(Arg.Any<GoogleCalendarSettings>());
        }

        [Test]
        public async Task SyncAsync_FirstPeopleJoined_CreatesEntryWithEveryoneGoingAndInvitesThem()
        {
            ArrangeEvent(
                Participant("a@visma.com", AttendingStatus.Attending),
                Participant("b@visma.com", AttendingStatus.AttendingVirtually),
                Participant("c@visma.com", AttendingStatus.MaybeAttending),
                Participant("d@visma.com", AttendingStatus.NotAttending));

            GoogleEvent inserted = null;
            _client.When(c => c.InsertAsync(CalendarId, Arg.Any<GoogleEvent>(), true)).Do(call => inserted = call.ArgAt<GoogleEvent>(1));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).InsertAsync(CalendarId, Arg.Any<GoogleEvent>(), true);
            Assert.That(inserted.Id, Is.EqualTo(GoogleId));
            Assert.That(inserted.Attendees.Select(a => a.Email), Is.EqualTo(new[] { "a@visma.com", "b@visma.com" }));
            Assert.That(inserted.Attendees.Select(a => a.ResponseStatus), Is.All.EqualTo("accepted"));
            Assert.That(inserted.Summary, Is.EqualTo("Game night"));
            Assert.That(inserted.Description, Does.StartWith(Description).And.Contain(EventUrl));
            Assert.That(inserted.Start.DateTimeDateTimeOffset, Is.EqualTo(new DateTimeOffset(Start)));
            Assert.That(inserted.GuestsCanModify, Is.False);
        }

        [Test]
        public async Task SyncAsync_SomeoneLeftAndSomeoneJoined_PatchesAttendeesKeepingAnswersAndRoomsAndInvitesNewcomer()
        {
            ArrangeEvent(
                Participant("a@visma.com", AttendingStatus.Attending),
                Participant("b@visma.com", AttendingStatus.Attending));

            var existing = ExistingEntry(
                Attendee("a@visma.com", "tentative"),
                Attendee("left@visma.com", "accepted"),
                new EventAttendee { Email = "svc_meetingroomsapp@visma.com", Organizer = true, ResponseStatus = "accepted" },
                new EventAttendee { Email = "room-6@resource.calendar.google.com", Resource = true, ResponseStatus = "accepted" });
            ArrangeExisting(existing);

            GoogleEvent patched = null;
            _client.When(c => c.PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true)).Do(call => patched = call.ArgAt<GoogleEvent>(2));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true);
            Assert.That(patched.ETag, Is.EqualTo(existing.ETag));
            Assert.That(
                patched.Attendees.Select(a => $"{a.Email}:{a.ResponseStatus}"),
                Is.EqualTo(new[] { "a@visma.com:tentative", "b@visma.com:accepted", "room-6@resource.calendar.google.com:accepted" }));
        }

        [Test]
        public async Task SyncAsync_SomeoneLeftOnly_PatchesWithoutEmail()
        {
            ArrangeEvent(
                Participant("a@visma.com", AttendingStatus.Attending),
                Participant("left@visma.com", AttendingStatus.NotAttending));
            ArrangeExisting(ExistingEntry(Attendee("a@visma.com", "accepted"), Attendee("left@visma.com", "accepted")));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).PatchAsync(CalendarId, GoogleId, Arg.Is<GoogleEvent>(e => e.Attendees.Count == 1), false);
        }

        [Test]
        public async Task SyncAsync_AttendeeLostEventPermission_LeavesThemOut()
        {
            ArrangeEvent(
                Participant("a@visma.com", AttendingStatus.Attending),
                Participant("external@visma.com", AttendingStatus.Attending));
            _permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), BasicPermissions.Event)
                .Returns(new List<string> { "a@visma.com" });

            GoogleEvent inserted = null;
            _client.When(c => c.InsertAsync(CalendarId, Arg.Any<GoogleEvent>(), true)).Do(call => inserted = call.ArgAt<GoogleEvent>(1));

            await _sut.SyncAsync(_eventId, OrganizationId);

            Assert.That(inserted.Attendees.Select(a => a.Email), Is.EqualTo(new[] { "a@visma.com" }));
        }

        [Test]
        public async Task SyncAsync_EntryAlreadyMatches_WritesNothing()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));

            var existing = ExistingEntry(Attendee("A@Visma.com", "accepted"));
            existing.Description = existing.Description.Replace("\n", "\r\n") + " ";
            existing.Start = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(Start).ToOffset(TimeSpan.FromHours(2)) };
            ArrangeExisting(existing);

            await _sut.SyncAsync(_eventId, OrganizationId);

            await AssertNothingWrittenAsync();
        }

        [Test]
        public async Task SyncAsync_TimeChanged_PatchesAndEmailsGuests()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));

            var existing = ExistingEntry(Attendee("a@visma.com", "accepted"));
            existing.Start = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(Start.AddDays(-1)) };
            ArrangeExisting(existing);

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true);
        }

        [Test]
        public async Task SyncAsync_LastPersonLeft_DeletesEntryWithoutEmail()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.NotAttending));
            ArrangeExisting(ExistingEntry(Attendee("a@visma.com", "accepted")));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).DeleteAsync(CalendarId, GoogleId, "\"etag-1\"", false);
        }

        [Test]
        public async Task SyncAsync_EventDeleted_DeletesEntryAndEmailsGuests()
        {
            ArrangeExisting(ExistingEntry(Attendee("a@visma.com", "accepted")));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).DeleteAsync(CalendarId, GoogleId, "\"etag-1\"", true);
        }

        [Test]
        public async Task SyncAsync_EventCancelled_DeletesEntryAndEmailsGuests()
        {
            // The participant stays on the cancelled event in Simoona, so only CancelledAt
            // separates this from an entry that should be kept.
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));
            _events.Single().CancelledAt = Start.AddDays(-1);
            ArrangeExisting(ExistingEntry(Attendee("a@visma.com", "accepted")));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).DeleteAsync(CalendarId, GoogleId, "\"etag-1\"", true);
            await AssertNoInsertOrPatchAsync();
        }

        [Test]
        public async Task SyncAsync_SomeoneJoinedWhileLastPersonLeftWasDeleting_ReadsAgainAndKeepsEntry()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.NotAttending));
            var existing = ExistingEntry(Attendee("a@visma.com", "accepted"));
            ArrangeExisting(existing);

            // Another run added b@ after this one read the participants: the delete is refused.
            _client.DeleteAsync(CalendarId, GoogleId, Arg.Any<string>(), Arg.Any<bool>())
                .Returns(_ =>
                {
                    _events.Single().EventParticipants.Add(Participant("b@visma.com", AttendingStatus.Attending));
                    existing = ExistingEntry(Attendee("b@visma.com", "accepted"));
                    existing.ETag = "\"etag-2\"";
                    ArrangeExisting(existing);
                    return Task.FromException(new GoogleCalendarConflictException("changed", null));
                });

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(1).DeleteAsync(CalendarId, GoogleId, Arg.Any<string>(), Arg.Any<bool>());
            await AssertNoInsertOrPatchAsync();
        }

        [Test]
        public async Task SyncAsync_EventDeletedAndEntryCancelledAlready_WritesNothing()
        {
            var existing = ExistingEntry(Attendee("a@visma.com", "accepted"));
            existing.Status = "cancelled";
            ArrangeExisting(existing);

            await _sut.SyncAsync(_eventId, OrganizationId);

            await AssertNothingWrittenAsync();
        }

        [Test]
        public async Task SyncAsync_SomeoneJoinsAfterEntryWasCancelled_RestoresEntryAndInvites()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));

            var existing = ExistingEntry();
            existing.Status = "cancelled";
            ArrangeExisting(existing);

            GoogleEvent patched = null;
            _client.When(c => c.PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true)).Do(call => patched = call.ArgAt<GoogleEvent>(2));

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.DidNotReceive().InsertAsync(Arg.Any<string>(), Arg.Any<GoogleEvent>(), Arg.Any<bool>());
            Assert.That(patched.Status, Is.EqualTo("confirmed"));
            Assert.That(patched.Attendees.Select(a => a.Email), Is.EqualTo(new[] { "a@visma.com" }));
        }

        [Test]
        public async Task SyncAsync_EntryChangedWhileSyncing_ReadsAgainAndWrites()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));
            ArrangeExisting(ExistingEntry());

            _client.PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), Arg.Any<bool>())
                .Returns(Task.FromException(new GoogleCalendarConflictException("changed", null)), Task.CompletedTask);

            await _sut.SyncAsync(_eventId, OrganizationId);

            await _client.Received(2).GetAsync(CalendarId, GoogleId);
            await _client.Received(2).PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true);
        }

        [Test]
        public async Task SyncAsync_EntryKeepsChanging_GivesUpSoHangfireRetriesLater()
        {
            ArrangeEvent(Participant("a@visma.com", AttendingStatus.Attending));
            ArrangeExisting(ExistingEntry());

            _client.PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), Arg.Any<bool>())
                .ThrowsAsync(new GoogleCalendarConflictException("changed", null));

            await Assert.ThrowsAsync<GoogleCalendarConflictException>(async () => await _sut.SyncAsync(_eventId, OrganizationId));
            await _client.Received(3).PatchAsync(CalendarId, GoogleId, Arg.Any<GoogleEvent>(), true);
        }

        private void ArrangeEvent(params EventParticipant[] participants)
        {
            _events.Add(new SimoonaEvent
            {
                Id = _eventId,
                OrganizationId = OrganizationId,
                Name = "Game night",
                Description = Description,
                Place = "6th floor",
                StartDate = Start,
                EndDate = End,
                EventParticipants = participants.ToList()
            });
        }

        private void ArrangeExisting(GoogleEvent existing)
        {
            _client.GetAsync(CalendarId, GoogleId).Returns(existing);
        }

        private async Task AssertNothingWrittenAsync()
        {
            await AssertNoInsertOrPatchAsync();
            await _client.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>());
        }

        private async Task AssertNoInsertOrPatchAsync()
        {
            await _client.DidNotReceive().InsertAsync(Arg.Any<string>(), Arg.Any<GoogleEvent>(), Arg.Any<bool>());
            await _client.DidNotReceive().PatchAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<GoogleEvent>(), Arg.Any<bool>());
        }

        private static EventParticipant Participant(string email, AttendingStatus status)
        {
            return new EventParticipant
            {
                AttendStatus = (int)status,
                ApplicationUser = new ApplicationUser { Email = email }
            };
        }

        private static EventAttendee Attendee(string email, string responseStatus)
        {
            return new EventAttendee { Email = email, ResponseStatus = responseStatus };
        }

        private GoogleEvent ExistingEntry(params EventAttendee[] attendees)
        {
            return new GoogleEvent
            {
                Id = GoogleId,
                ETag = "\"etag-1\"",
                Status = "confirmed",
                Summary = "Game night",
                Description = $"{Description}\n\nManage your attendance in Simoona: {EventUrl}",
                Location = "6th floor",
                Start = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(Start) },
                End = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(End) },
                Attendees = attendees.ToList()
            };
        }
    }
}
