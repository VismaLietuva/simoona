using System;

namespace Shrooms.Premium.Domain.Services.Events.Calendar.Sync
{
    /// <summary>Google refused a write because the entry exists already or changed since it was read.</summary>
    public class GoogleCalendarConflictException : Exception
    {
        public GoogleCalendarConflictException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
