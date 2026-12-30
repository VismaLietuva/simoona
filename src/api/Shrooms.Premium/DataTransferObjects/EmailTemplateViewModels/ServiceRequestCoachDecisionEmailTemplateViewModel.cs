namespace Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels
{
    public class ServiceRequestCoachDecisionEmailTemplateViewModel : ServiceRequestEmailTemplateViewModel
    {
        public string RequesterFullName { get; set; }

        public string Decision { get; set; }

        public bool IsRejected { get; set; }

        public ServiceRequestCoachDecisionEmailTemplateViewModel(
            string userNotificationSettingsUrl,
            string serviceRequestTitle,
            string coachFullName,
            string requesterFullName,
            string decision,
            bool isRejected,
            string url)
            : base(userNotificationSettingsUrl, serviceRequestTitle, coachFullName, url)
        {
            RequesterFullName = requesterFullName;
            Decision = decision;
            IsRejected = isRejected;
        }
    }
}
