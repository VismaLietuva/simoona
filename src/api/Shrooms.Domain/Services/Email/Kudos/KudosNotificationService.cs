using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Permissions;

namespace Shrooms.Domain.Services.Email.Kudos
{
    public class KudosNotificationService : NotificationServiceBase, IKudosNotificationService
    {
        private readonly IApplicationSettings _appSettings;
        private readonly IEmailMarkdownRenderer _emailMarkdownRenderer;

        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<Organization> _organizationsDbSet;

        public KudosNotificationService(
            IUnitOfWork2 uow,
            IMailingService mailingService,
            IApplicationSettings appSettings,
            IMailTemplate mailTemplate,
            IEmailMarkdownRenderer emailMarkdownRenderer,
            IPermissionService permissionService)
            :
            base(appSettings, mailTemplate, mailingService, permissionService, BasicPermissions.Kudos)
        {
            _appSettings = appSettings;
            _emailMarkdownRenderer = emailMarkdownRenderer;

            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _organizationsDbSet = uow.GetDbSet<Organization>();
        }

        public async Task NotifyRejectedKudosLogSenderAsync(KudosLog kudosLog)
        {
            var emailRecipient = await _usersDbSet.SingleOrDefaultAsync(user => user.Id == kudosLog.CreatedBy);
            if (emailRecipient == null)
            {
                return;
            }

            var organization = await GetOrganizationAsync(kudosLog.OrganizationId);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var kudosProfileUrl = _appSettings.KudosProfileUrl(organization.ShortName, kudosLog.CreatedBy);
            var emailTemplateViewModel = new KudosRejectedEmailTemplateViewModel(userNotificationSettingsUrl,
                kudosLog.Employee.FullName,
                kudosLog.Points,
                kudosLog.KudosTypeName,
                await RenderCommentAsync(kudosLog.Comments, organization),
                kudosLog.RejectionMessage,
                kudosProfileUrl);

            await SendSingleEmailAsync(
                emailRecipient.Email,
                Resources.Models.Kudos.Kudos.RejectedKudosEmailSubject,
                emailTemplateViewModel,
                EmailTemplateCacheKeys.KudosRejected);
        }

        public async Task NotifyAboutKudosSentAsync(KudosSentNotificationDto notification)
        {
            var receivers = await _usersDbSet
                .Where(user => notification.ReceiverIds.Contains(user.Id) && user.Email != null)
                .Select(user => new { user.Id, user.Email })
                .ToListAsync();

            if (!receivers.Any())
            {
                return;
            }

            var organization = await GetOrganizationAsync(notification.OrganizationId);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var comment = await RenderCommentAsync(notification.Comment, organization);

            // An email of their own for everyone: it links to the receiver's kudos profile.
            var emails = receivers.Select(receiver => (receiver.Email, new KudosSentEmailTemplateViewModel(
                userNotificationSettingsUrl,
                notification.SenderFullName,
                notification.PointsPerReceiver,
                comment,
                _appSettings.KudosProfileUrl(organization.ShortName, receiver.Id))));

            await SendPersonalEmailsAsync(emails, Resources.Models.Kudos.Kudos.EmailSubject, EmailTemplateCacheKeys.KudosSent);
        }

        public async Task NotifyApprovedKudosRecipientAsync(KudosLog kudosLog)
        {
            var organization = await GetOrganizationAsync(kudosLog.OrganizationId);
            var sendingUserFullName = await GetUserFullNameAsync(kudosLog.CreatedBy);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var kudosProfileUrl = _appSettings.KudosProfileUrl(organization.ShortName, kudosLog.EmployeeId);

            var emailTemplateViewModel = new KudosReceivedDecreasedEmailTemplateViewModel(userNotificationSettingsUrl,
                kudosLog.Points,
                kudosLog.KudosTypeName,
                sendingUserFullName,
                await RenderCommentAsync(kudosLog.Comments, organization),
                kudosProfileUrl);

            await SendSingleEmailAsync(
                kudosLog.Employee.Email,
                Resources.Models.Kudos.Kudos.EmailSubject,
                emailTemplateViewModel,
                EmailTemplateCacheKeys.KudosReceived);
        }

        public async Task NotifyApprovedKudosDecreaseRecipientAsync(KudosLog kudosLog)
        {
            var organization = await GetOrganizationAsync(kudosLog.OrganizationId);
            var sendingUserFullName = await GetUserFullNameAsync(kudosLog.CreatedBy);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var kudosProfileUrl = _appSettings.KudosProfileUrl(organization.ShortName, kudosLog.EmployeeId);

            var emailTemplateViewModel = new KudosReceivedDecreasedEmailTemplateViewModel(userNotificationSettingsUrl,
                kudosLog.Points,
                kudosLog.KudosTypeName,
                sendingUserFullName,
                await RenderCommentAsync(kudosLog.Comments, organization),
                kudosProfileUrl);

            await SendSingleEmailAsync(
                kudosLog.Employee.Email,
                Resources.Models.Kudos.Kudos.MinusKudosEmailSubject,
                emailTemplateViewModel,
                EmailTemplateCacheKeys.KudosDecreased);
        }

        private async Task<string> RenderCommentAsync(string comment, Organization organization)
        {
            return await _emailMarkdownRenderer.RenderAsync(comment, organization.Id, organization.ShortName);
        }

        private async Task<Organization> GetOrganizationAsync(int orgId)
        {
            return await _organizationsDbSet.SingleAsync(x => x.Id == orgId);
        }

        private async Task<string> GetUserFullNameAsync(string userId)
        {
            return await _usersDbSet
                .Where(x => x.Id == userId)
                .Select(x => x.FirstName + " " + x.LastName)
                .SingleOrDefaultAsync();
        }
    }
}
