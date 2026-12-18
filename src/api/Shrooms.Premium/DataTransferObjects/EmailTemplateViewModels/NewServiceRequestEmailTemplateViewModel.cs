namespace Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels
{
    public class NewServiceRequestEmailTemplateViewModel : ServiceRequestEmailTemplateViewModel
    {
        public string CoachFullName { get; set; }

        public bool IsForCoach { get; set; }

        public NewServiceRequestEmailTemplateViewModel(
            string userNotificationSettingsUrl,
            string serviceRequestTitle,
            string requesterFullName,
            string url,
            string coachFullName,
            bool isForCoach)
            : base(userNotificationSettingsUrl, serviceRequestTitle, requesterFullName, url)
        {
            CoachFullName = coachFullName;
            IsForCoach = isForCoach;
        }
    }
}
