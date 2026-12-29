using System;
using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Events
{
    /// <summary>
    /// The email about one cancellation, as it was when the host cancelled. Stored with the queued
    /// job, so the people on it are still told if the event is deleted before the job runs.
    /// </summary>
    public class EventCancelledEmailDto
    {
        public Guid EventId { get; set; }

        public int OrganizationId { get; set; }

        public string EventName { get; set; }

        public DateTime CancelledAt { get; set; }

        public string Reason { get; set; }

        public List<string> UserIds { get; set; }
    }
}
