using Shrooms.Contracts.DataTransferObjects;

namespace Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels
{
    public class TimeSubmitReminderEmailTemplateViewModel : BaseEmailTemplateViewModel
    {
        public TimeSubmitReminderEmailTemplateViewModel(string userNotificationSettingsUrl, string period, string timeTableUrl)
            : base(userNotificationSettingsUrl)
        {
            Period = period;
            TimeTableUrl = timeTableUrl;
        }

        public string Period { get; set; }

        public string TimeTableUrl { get; set; }
    }

    public class TimeApproveReminderEmailTemplateViewModel : BaseEmailTemplateViewModel
    {
        public TimeApproveReminderEmailTemplateViewModel(
            string userNotificationSettingsUrl,
            string period,
            string awaitingApproval,
            string notSubmitted,
            string teamUrl)
            : base(userNotificationSettingsUrl)
        {
            Period = period;
            AwaitingApproval = awaitingApproval;
            NotSubmitted = notSubmitted;
            TeamUrl = teamUrl;
        }

        public string Period { get; set; }

        public string AwaitingApproval { get; set; }

        public string NotSubmitted { get; set; }

        public string TeamUrl { get; set; }
    }
}
