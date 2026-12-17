using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.Apis.Calendar.v3.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Premium.Constants;
using SimoonaEvent = Shrooms.DataLayer.EntityModels.Models.Events.Event;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    /// <summary>
    /// Copies an event's current state to its Google Calendar entry instead of replaying single
    /// changes, so runs that overlap, repeat or arrive out of order all end the same way.
    /// Simoona stays the source of truth: attendance changed in Google is overwritten.
    /// </summary>
    public class EventCalendarSyncService : IEventCalendarSyncService
    {
        private const int MaxAttempts = 3;

        private const string StatusConfirmed = "confirmed";
        private const string StatusCancelled = "cancelled";
        private const string ResponseAccepted = "accepted";

        private readonly DbSet<SimoonaEvent> _eventsDbSet;
        private readonly IGoogleCalendarSettingsProvider _settingsProvider;
        private readonly IGoogleCalendarClientFactory _clientFactory;
        private readonly IApplicationSettings _appSettings;
        private readonly ILogger<EventCalendarSyncService> _logger;

        public EventCalendarSyncService(
            IUnitOfWork2 uow,
            IGoogleCalendarSettingsProvider settingsProvider,
            IGoogleCalendarClientFactory clientFactory,
            IApplicationSettings appSettings,
            ILogger<EventCalendarSyncService> logger)
        {
            _eventsDbSet = uow.GetDbSet<SimoonaEvent>();
            _settingsProvider = settingsProvider;
            _clientFactory = clientFactory;
            _appSettings = appSettings;
            _logger = logger;
        }

        /// <summary>
        /// The entry's id in Google. Google accepts 5–1024 characters of base32hex (0-9, a-v), and
        /// a GUID in "N" format is 32 lowercase hex digits, so no mapping column is needed.
        /// </summary>
        public static string ToGoogleEventId(Guid eventId) => eventId.ToString("N");

        public async Task SyncAsync(Guid eventId, int organizationId)
        {
            var settings = await _settingsProvider.FindAsync(organizationId);

            if (settings == null)
            {
                // Disconnected after the job was queued.
                return;
            }

            var googleEventId = ToGoogleEventId(eventId);
            using var client = _clientFactory.Create(settings);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    // Google is read before the database: a run that wrote in between changes the
                    // ETag and this run's write is refused, and a run that wrote earlier read
                    // older participants than this one does. Either way the newest state wins.
                    var existing = await client.GetAsync(settings.CalendarId, googleEventId);
                    var desired = await ReadDesiredEntryAsync(eventId, organizationId, settings.OrganizationShortName);

                    await ApplyAsync(client, settings.CalendarId, googleEventId, existing, desired);
                    return;
                }
                catch (GoogleCalendarConflictException ex) when (attempt < MaxAttempts)
                {
                    _logger.LogInformation(ex, "Calendar entry for event {EventId} changed while syncing; reading it again.", eventId);
                }
            }
        }

        private async Task ApplyAsync(IGoogleCalendarClient client, string calendarId, string googleEventId, Event existing, Event desired)
        {
            var existingIsLive = existing != null && existing.Status != StatusCancelled;

            if (desired == null || desired.Attendees.Count == 0)
            {
                if (existingIsLive)
                {
                    // A deleted event tells its attendees; the last person leaving does not need to
                    // hear about it.
                    await client.DeleteAsync(calendarId, googleEventId, notifyAttendees: desired == null);
                }

                return;
            }

            if (existing == null)
            {
                desired.Id = googleEventId;
                await client.InsertAsync(calendarId, desired, notifyAttendees: false);
                return;
            }

            desired.Attendees = MergeAttendees(existing, desired.Attendees);

            if (!existingIsLive)
            {
                // Deleted when the last attendee left; the id cannot be inserted again, so the
                // entry is restored instead.
                desired.ETag = existing.ETag;
                await client.PatchAsync(calendarId, googleEventId, desired, notifyAttendees: false);
                return;
            }

            var detailsChanged = DetailsDiffer(existing, desired);
            var attendeesChanged = !SameAttendees(existing, desired);

            if (!detailsChanged && !attendeesChanged)
            {
                return;
            }

            // People joining or leaving is already visible in Simoona, and Google can only notify
            // every guest at once, so an attendee change alone sends no email: the entry just
            // appears in or disappears from the person's calendar. A new time or place does.
            desired.ETag = existing.ETag;
            await client.PatchAsync(calendarId, googleEventId, desired, notifyAttendees: detailsChanged);
        }

        private async Task<Event> ReadDesiredEntryAsync(Guid eventId, int organizationId, string organizationShortName)
        {
            var @event = await _eventsDbSet
                .Where(e => e.Id == eventId && e.OrganizationId == organizationId)
                .Select(e => new
                {
                    e.Name,
                    e.Description,
                    e.Place,
                    e.StartDate,
                    e.EndDate,
                    AttendeeEmails = e.EventParticipants
                        .Where(p => p.AttendStatus == (int)AttendingStatus.Attending || p.AttendStatus == (int)AttendingStatus.AttendingVirtually)
                        .Select(p => p.ApplicationUser.Email)
                        .ToList()
                })
                .FirstOrDefaultAsync();

            if (@event == null)
            {
                return null;
            }

            var eventUrl = _appSettings.EventUrl(organizationShortName, eventId.ToString());
            var link = $"Manage your attendance in Simoona: {eventUrl}";

            return new Event
            {
                Summary = @event.Name,
                Description = string.IsNullOrWhiteSpace(@event.Description) ? link : $"{@event.Description.Trim()}\n\n{link}",
                Location = @event.Place,
                Start = ToGoogleTime(@event.StartDate),
                End = ToGoogleTime(@event.EndDate),
                Attendees = @event.AttendeeEmails
                    .Where(email => !string.IsNullOrWhiteSpace(email))
                    .Select(email => email.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(email => email, StringComparer.OrdinalIgnoreCase)
                    .Select(email => new EventAttendee { Email = email, ResponseStatus = ResponseAccepted })
                    .ToList(),
                // Attendance is managed in Simoona; guests editing the entry would only be overwritten.
                GuestsCanInviteOthers = false,
                GuestsCanModify = false,
                Source = new Event.SourceData { Title = "Simoona", Url = eventUrl },
                Status = StatusConfirmed
            };
        }

        /// <summary>
        /// Keeps the answer of people who stay (someone may have marked "maybe" in Google) and any
        /// meeting room booked on the entry, which is not a participant.
        /// </summary>
        private static IList<EventAttendee> MergeAttendees(Event existing, IList<EventAttendee> desiredAttendees)
        {
            var existingAttendees = existing.Attendees ?? new List<EventAttendee>();

            var existingByEmail = existingAttendees
                .Where(attendee => attendee.Resource != true && !string.IsNullOrWhiteSpace(attendee.Email))
                .GroupBy(attendee => attendee.Email, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            var people = desiredAttendees.Select(attendee => existingByEmail.TryGetValue(attendee.Email, out var kept)
                ? new EventAttendee { Email = attendee.Email, ResponseStatus = kept.ResponseStatus ?? ResponseAccepted }
                : attendee);

            var rooms = existingAttendees.Where(attendee => attendee.Resource == true);

            return people.Concat(rooms).ToList();
        }

        private static bool SameAttendees(Event existing, Event desired)
        {
            return AttendeeEmails(existing).SetEquals(AttendeeEmails(desired));
        }

        private static HashSet<string> AttendeeEmails(Event entry)
        {
            // Google lists the organizer (the service account) among the attendees; it is not a participant.
            return (entry.Attendees ?? new List<EventAttendee>())
                .Where(attendee => attendee.Organizer != true && attendee.Resource != true && !string.IsNullOrWhiteSpace(attendee.Email))
                .Select(attendee => attendee.Email.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        // Compared loosely on purpose: a false "changed" would email every guest on each sync.
        private static bool DetailsDiffer(Event existing, Event desired)
        {
            return Normalize(existing.Summary) != Normalize(desired.Summary)
                   || Normalize(existing.Description) != Normalize(desired.Description)
                   || Normalize(existing.Location) != Normalize(desired.Location)
                   || ToUtc(existing.Start) != ToUtc(desired.Start)
                   || ToUtc(existing.End) != ToUtc(desired.End);
        }

        private static string Normalize(string value) => (value ?? string.Empty).Replace("\r\n", "\n").Trim();

        private static DateTime? ToUtc(EventDateTime time) => time?.DateTimeDateTimeOffset?.UtcDateTime;

        // Event dates are stored in UTC.
        private static EventDateTime ToGoogleTime(DateTime utc) => new EventDateTime
        {
            DateTimeDateTimeOffset = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc))
        };
    }
}
