using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Email;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;
using ServiceRequestModel = Shrooms.DataLayer.EntityModels.Models.ServiceRequest;

namespace Shrooms.Premium.Domain.Services.Email.ServiceRequest
{
    public class ServiceRequestNotificationService : NotificationServiceBase, IServiceRequestNotificationService
    {
        private readonly DbSet<Organization> _organizationsDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<ApplicationRole> _rolesDbSet;
        private readonly DbSet<IdentityUserRole<string>> _userRolesDbSet;
        private readonly DbSet<ServiceRequestStatus> _serviceRequestStatusDbSet;
        private readonly DbSet<ServiceRequestModel> _serviceRequestDbSet;

        private readonly IApplicationSettings _appSettings;
        private readonly IEmailMarkdownRenderer _emailMarkdownRenderer;

        public ServiceRequestNotificationService(IUnitOfWork2 uow,
            IMailingService mailingService,
            IMailTemplate mailTemplate,
            IApplicationSettings appSettings,
            IEmailMarkdownRenderer emailMarkdownRenderer)
            :
            base(appSettings, mailTemplate, mailingService)
        {
            _organizationsDbSet = uow.GetDbSet<Organization>();
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _rolesDbSet = uow.GetDbSet<ApplicationRole>();
            _userRolesDbSet = uow.GetDbSet<IdentityUserRole<string>>();
            _serviceRequestStatusDbSet = uow.GetDbSet<ServiceRequestStatus>();
            _serviceRequestDbSet = uow.GetDbSet<ServiceRequestModel>();
            _appSettings = appSettings;
            _emailMarkdownRenderer = emailMarkdownRenderer;
        }

        public async Task NotifyAboutNewServiceRequestAsync(CreatedServiceRequestDto createdServiceRequest)
        {
            var newServiceRequest = await _serviceRequestDbSet.SingleAsync(s => s.Id == createdServiceRequest.ServiceRequestId);
            var organizationName = await GetOrganizationNameAsync(newServiceRequest.OrganizationId);
            var coach = await GetApprovingCoachAsync(newServiceRequest);
            var coachId = coach?.Id;
            var assigneeEmails = await _usersDbSet
                .Where(x => x.ServiceRequestCategoriesAssigned.Any(y => y.Name == newServiceRequest.CategoryName))
                .Where(x => x.Id != newServiceRequest.EmployeeId && x.Id != coachId)
                .Select(x => x.Email)
                .ToListAsync();

            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organizationName);
            var serviceRequestUrl = _appSettings.ServiceRequestUrl(organizationName, newServiceRequest.Id);
            var requesterName = await GetUserFullNameAsync(newServiceRequest.EmployeeId);

            await SendMultipleEmailsAsync(
                assigneeEmails,
                Resources.Models.ServiceRequest.ServiceRequest.EmailMessageSubject,
                new NewServiceRequestEmailTemplateViewModel(userNotificationSettingsUrl, newServiceRequest.Title, requesterName, serviceRequestUrl, coach?.FullName, false),
                EmailPremiumTemplateCacheKeys.ServiceRequest);

            await AskCoachForApprovalAsync(newServiceRequest, coach);
        }

        public async Task NotifyCoachAboutReopenedServiceRequestAsync(int serviceRequestId, string reopenedById)
        {
            var serviceRequest = await _serviceRequestDbSet.SingleAsync(s => s.Id == serviceRequestId);
            var coach = await GetApprovingCoachAsync(serviceRequest);

            if (coach?.Id == reopenedById)
            {
                return;
            }

            await AskCoachForApprovalAsync(serviceRequest, coach);
        }

        public async Task NotifyAboutNewCommentAsync(ServiceRequestCreatedCommentDto createdComment)
        {
            var serviceRequest = await _serviceRequestDbSet.SingleAsync(s => s.Id == createdComment.ServiceRequestId);
            var organizationName = await GetOrganizationNameAsync(serviceRequest.OrganizationId);
            var serviceRequestNotificationRoleId = await GetUserNotificationRoleIdAsync();
            var usersWithRole = await _userRolesDbSet
                .Where(ur => ur.RoleId == serviceRequestNotificationRoleId)
                .Select(ur => ur.UserId)
                .ToListAsync();
            var emails = await _usersDbSet
                .Where(x => usersWithRole.Contains(x.Id) ||
                            x.Id == serviceRequest.EmployeeId)
                .Where(x => x.Id != createdComment.CommentedEmployeeId)
                .Select(x => x.Email)
                .ToListAsync();

            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organizationName);
            var serviceRequestUrl = _appSettings.ServiceRequestUrl(organizationName, serviceRequest.Id);
            var emailTemplateViewModel = new ServiceRequestCommentEmailTemplateViewModel(
                userNotificationSettingsUrl,
                serviceRequest.Title,
                await GetUserFullNameAsync(createdComment.CommentedEmployeeId),
                await _emailMarkdownRenderer.RenderAsync(createdComment.CommentContent, serviceRequest.OrganizationId, organizationName),
                serviceRequestUrl);

            await SendMultipleEmailsAsync(
                emails,
                Resources.Common.ServiceRequestAdminCommentedSubject,
                emailTemplateViewModel,
                EmailPremiumTemplateCacheKeys.ServiceRequestComment);
        }

        public async Task NotifyAboutServiceRequestStatusUpdateAsync(UpdatedServiceRequestDto updatedRequest, UserAndOrganizationDto userAndOrganizationDto)
        {
            var serviceRequest = _serviceRequestDbSet.Single(s => s.Id == updatedRequest.ServiceRequestId);
            var newStatusName = _serviceRequestStatusDbSet.Where(x => x.Id == serviceRequest.StatusId).Select(x => x.Title).First();
            var organizationName = await GetOrganizationNameAsync(serviceRequest.OrganizationId);
            var email = await _usersDbSet
                .Where(x => x.Id == serviceRequest.EmployeeId)
                .Where(x => x.Id != userAndOrganizationDto.UserId)
                .Select(x => x.Email)
                .FirstOrDefaultAsync();
            if (email == null)
            {
                return;
            }

            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organizationName);
            var serviceRequestUrl = _appSettings.ServiceRequestUrl(organizationName, serviceRequest.Id);

            var emailTemplateViewModel = new ServiceRequestUpdateEmailTemplateViewModel(userNotificationSettingsUrl,
                serviceRequest.Title,
                await GetUserFullNameAsync(userAndOrganizationDto.UserId),
                newStatusName,
                serviceRequestUrl);

            await SendSingleEmailAsync(
                email,
                Resources.Common.ServiceRequestAdminChangedStatusSubject,
                emailTemplateViewModel,
                EmailPremiumTemplateCacheKeys.ServiceRequestUpdate);
        }

        public async Task NotifyAboutCoachDecisionAsync(int serviceRequestId, ServiceRequestCoachDecision decision, string coachId)
        {
            var serviceRequest = await _serviceRequestDbSet.SingleAsync(s => s.Id == serviceRequestId);
            var organizationName = await GetOrganizationNameAsync(serviceRequest.OrganizationId);
            var emails = await _usersDbSet
                .Where(x => x.Id == serviceRequest.EmployeeId ||
                            x.ServiceRequestCategoriesAssigned.Any(y => y.Name == serviceRequest.CategoryName))
                .Where(x => x.Id != coachId)
                .Select(x => x.Email)
                .ToListAsync();

            var coachName = await GetUserFullNameAsync(coachId);
            var requesterName = await GetUserFullNameAsync(serviceRequest.EmployeeId);
            var decisionText = decision.ToString().ToLowerInvariant();
            var emailTemplateViewModel = new ServiceRequestCoachDecisionEmailTemplateViewModel(
                GetNotificationSettingsUrl(organizationName),
                serviceRequest.Title,
                coachName,
                requesterName,
                decisionText,
                decision == ServiceRequestCoachDecision.Rejected,
                _appSettings.ServiceRequestUrl(organizationName, serviceRequest.Id));

            await SendMultipleEmailsAsync(
                emails,
                $"{coachName} has {decisionText} {requesterName}'s request",
                emailTemplateViewModel,
                EmailPremiumTemplateCacheKeys.ServiceRequestCoachDecision);
        }

        private async Task<ApprovingCoach> GetApprovingCoachAsync(ServiceRequestModel serviceRequest)
        {
            if (serviceRequest.CategoryName != BusinessLayerConstants.AdditionalHardwareServiceCategory)
            {
                return null;
            }

            return await _usersDbSet
                .Where(x => _usersDbSet.Any(employee => employee.Id == serviceRequest.EmployeeId && employee.ManagerId == x.Id))
                .Select(x => new ApprovingCoach(x.Id, x.Email, x.FirstName + " " + x.LastName))
                .FirstOrDefaultAsync();
        }

        private async Task AskCoachForApprovalAsync(ServiceRequestModel serviceRequest, ApprovingCoach coach)
        {
            if (coach == null || coach.Id == serviceRequest.EmployeeId)
            {
                return;
            }

            var organizationName = await GetOrganizationNameAsync(serviceRequest.OrganizationId);
            var requesterName = await GetUserFullNameAsync(serviceRequest.EmployeeId);

            await SendSingleEmailAsync(
                coach.Email,
                Resources.Models.ServiceRequest.ServiceRequest.CoachApprovalEmailMessageSubjectFormatted(requesterName),
                new NewServiceRequestEmailTemplateViewModel(
                    GetNotificationSettingsUrl(organizationName),
                    serviceRequest.Title,
                    requesterName,
                    _appSettings.ServiceRequestUrl(organizationName, serviceRequest.Id),
                    coach.FullName,
                    true),
                EmailPremiumTemplateCacheKeys.ServiceRequest);
        }

        private async Task<string> GetUserFullNameAsync(string userId)
        {
            return await _usersDbSet
                .Where(u => u.Id == userId)
                .Select(u => u.FirstName + " " + u.LastName)
                .FirstAsync();
        }

        private async Task<string> GetOrganizationNameAsync(int? organizationId)
        {
            return await _organizationsDbSet
                .Where(organization => organization.Id == organizationId)
                .Select(organization => organization.ShortName)
                .FirstOrDefaultAsync();
        }

        private async Task<string> GetUserNotificationRoleIdAsync()
        {
            return await _rolesDbSet
                .Where(x => x.Name == Roles.ServiceRequestNotification)
                .Select(x => x.Id)
                .FirstOrDefaultAsync();
        }

        private sealed record ApprovingCoach(string Id, string Email, string FullName);
    }
}
