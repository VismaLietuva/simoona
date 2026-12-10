using System.Globalization;
using System.Text;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using Shrooms.Premium.DataTransferObjects.Models.Vacations;
using Shrooms.Premium.Domain.Services.Vacations;

namespace Shrooms.Premium.Domain.Services.Email.Vacations
{
    /// <summary>
    /// The calendar file attached to an approval, so the employee can put their
    /// leave in Google Calendar or Outlook with one click, and to the mail about
    /// approved leave an administrator moved, which moves that entry. One all-day
    /// entry from the first day to the last, shown as out of office. Nothing is
    /// sent to take it out again: an employee whose leave stops being approved
    /// removes the entry themselves.
    /// </summary>
    public static class VacationCalendar
    {
        public const string MediaType = "text/calendar";

        /// <returns>The file's content, or null when the request's days cannot be read.</returns>
        public static byte[] Build(VacationRequestDto request, string organizationName, string title, string url)
        {
            var from = VacationWireFormat.ParseDay(request.DateFrom);
            var to = VacationWireFormat.ParseDay(request.DateTo) ?? from;
            if (from == null || to < from)
            {
                return null;
            }

            // All-day entries end on the day after the last one: DTEND is exclusive.
            var end = to.Value.AddDays(1);

            var entry = new CalendarEvent
            {
                // Stable per request, so a calendar given the file twice updates its
                // entry instead of adding a second one.
                Uid = $"vacation-{organizationName}-{request.Id}@simoona",
                Summary = title,
                Description = Description(request, url),
                Start = Day(from.Value),
                End = Day(end),
                Status = EventStatus.Confirmed,
                Transparency = TransparencyType.Opaque,
                Sequence = Revision(System.DateTime.UtcNow)
            };

            // Outlook shows the days as "Away" rather than merely busy.
            entry.AddProperty("X-MICROSOFT-CDO-BUSYSTATUS", "OOF");
            entry.AddProperty("X-MICROSOFT-CDO-ALLDAYEVENT", "TRUE");

            var calendar = new Ical.Net.Calendar();
            calendar.Events.Add(entry);

            return Encoding.UTF8.GetBytes(new CalendarSerializer().SerializeToString(calendar));
        }

        public static string FileName(VacationRequestDto request)
        {
            return $"vacation-{request.DateFrom}.ics";
        }

        /// <summary>
        /// Calendars replace an entry only with a file whose SEQUENCE is higher
        /// than the one they hold. The request keeps no revision count, so minutes
        /// since a fixed start stand in for one: a later file always wins, and the
        /// number stays well inside an int for millennia.
        /// </summary>
        public static int Revision(System.DateTime utcNow)
        {
            return (int)(utcNow - new System.DateTime(2026, 1, 1, 0, 0, 0, System.DateTimeKind.Utc)).TotalMinutes;
        }

        /// <summary>
        /// A date with no time, written as VALUE=DATE. With a time, even midnight,
        /// calendars show a timed block in the reader's zone instead of a whole day.
        /// </summary>
        private static CalDateTime Day(System.DateTime date)
        {
            return new CalDateTime(date.Year, date.Month, date.Day) { HasTime = false };
        }

        private static string Description(VacationRequestDto request, string url)
        {
            var days = request.WorkingDays.ToString("0.##", CultureInfo.InvariantCulture);
            var unit = request.WorkingDays == 1 ? "working day" : "working days";
            var text = $"{days} {unit}.";

            return string.IsNullOrEmpty(url) ? text : $"{text}\n\n{url}";
        }
    }
}
