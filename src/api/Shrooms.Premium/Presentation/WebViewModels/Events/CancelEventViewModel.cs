using System;
using System.ComponentModel.DataAnnotations;
using Shrooms.Premium.Constants;

namespace Shrooms.Premium.Presentation.WebViewModels.Events
{
    public class CancelEventViewModel
    {
        public Guid EventId { get; set; }

        /// <summary>Optional. Shown on the event page and in the email to attendees.</summary>
        [StringLength(EventsConstants.EventCancellationReasonMaxLength)]
        public string Reason { get; set; }
    }
}
