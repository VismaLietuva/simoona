using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels
{
    public class EventCancelledEmailTemplateViewModel : BaseEmailTemplateViewModel
    {
        public string EventTitle { get; set; }
        public string EventUrl { get; set; }

        /// <summary>The host's optional explanation; null when none was given.</summary>
        public string Reason { get; set; }

        public EventCancelledEmailTemplateViewModel(string userNotificationSettingsUrl, string eventTitle, string eventUrl, string reason)
            : base(userNotificationSettingsUrl)
        {
            EventTitle = eventTitle;
            EventUrl = eventUrl;
            Reason = reason;
        }
    }
}
