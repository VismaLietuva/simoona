using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Events;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.DataTransferObjects.Models.Events.Reminders;
using Shrooms.Contracts.Constants;
using Shrooms.Domain.Services.Permissions;

namespace Shrooms.Premium.Domain.Services.Email.Event
{
    public class EventNotificationService : NotificationServiceBase, IEventNotificationService
    {
        private const int DescriptionTeaserLength = 150;

        private readonly IApplicationSettings _appSettings;
        private readonly IOrganizationService _organizationService;
        private readonly IEmailMarkdownRenderer _emailMarkdownRenderer;
        private readonly IUnitOfWork2 _uow;

        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<Notification> _notificationsDbSet;

        public EventNotificationService(
            IUnitOfWork2 uow,
            IMailTemplate mailTemplate,
            IMailingService mailingService,
            IApplicationSettings appSettings,
            IOrganizationService organizationService,
            IEmailMarkdownRenderer emailMarkdownRenderer,
            IPermissionService permissionService)
            :
            base(appSettings, mailTemplate, mailingService, permissionService, BasicPermissions.Event)
        {
            _appSettings = appSettings;
            _organizationService = organizationService;
            _emailMarkdownRenderer = emailMarkdownRenderer;
            _uow = uow;

            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _notificationsDbSet = uow.GetDbSet<Notification>();
        }

        public async Task NotifyRemovedEventParticipantsAsync(string eventName, Guid eventId, int orgId, IEnumerable<string> users)
        {
            var organization = await _organizationService.GetOrganizationByIdAsync(orgId);
            var emails = await _usersDbSet
                .Where(u => users.Contains(u.Id))
                .Select(u => u.Email)
                .ToListAsync();
            var eventUrl = _appSettings.EventUrl(organization.ShortName, eventId.ToString());
            var emailTemplateViewModel = new EventParticipantExpelledEmailTemplateViewModel(GetNotificationSettingsUrl(organization), eventName, eventUrl);

            await SendMultipleEmailsAsync(emails,
                Resources.Models.Events.Events.ResetParticipantListEmailSubject,
                emailTemplateViewModel,
                EmailPremiumTemplateCacheKeys.EventParticipantExpelled);
        }

        public async Task RemindUsersAboutDeadlineDateOfJoinedEventsAsync(IEnumerable<EventReminderDeadlineEmailDto> deadlineEmailDtos, Organization organization)
        {
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            foreach (var deadlineEmailDto in deadlineEmailDtos)
            {
                await RemindUsersAboutDeadlineDateOfJoinedEventAsync(deadlineEmailDto, organization, userNotificationSettingsUrl);
            }
        }

        public async Task RemindUsersAboutStartDateOfJoinedEventsAsync(IEnumerable<EventReminderStartEmailDto> startEmailDtos, Organization organization)
        {
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            foreach (var startEmailDto in startEmailDtos)
            {
                await RemindUsersAboutStartDateOfJoinedEventAsync(startEmailDto, organization, userNotificationSettingsUrl);
            }
        }

        public async Task RemindUsersToJoinEventAsync(IEnumerable<EventTypeDto> eventTypes, IEnumerable<string> emails, int orgId)
        {
            var organization = await _organizationService.GetOrganizationByIdAsync(orgId);
            var emailTemplateViewModel = new EventJoinRemindEmailTemplateViewModel(GetNotificationSettingsUrl(organization));
            foreach (var eventType in eventTypes)
            {
                emailTemplateViewModel.EventTypes.Add(eventType.Name, _appSettings.EventListByTypeUrl(organization.ShortName, eventType.Id.ToString()));
            }

            await SendMultipleEmailsAsync(emails, "Join weekly event now", emailTemplateViewModel, EmailPremiumTemplateCacheKeys.EventJoinRemind);
        }

        public async Task NotifyManagerAboutEventAsync(UserEventAttendStatusChangeEmailDto userAttendStatusDto, bool isJoiningEvent)
        {
            var organization = await _organizationService.GetOrganizationByIdAsync(userAttendStatusDto.OrganizationId);
            var userNotificationSettingsUrl = GetNotificationSettingsUrl(organization);
            var eventUrl = _appSettings.EventUrl(organization.ShortName, userAttendStatusDto.EventId.ToString());
            await SendManagerNotifyEmailAsync(userAttendStatusDto, userNotificationSettingsUrl, eventUrl, isJoiningEvent);
        }

        public async Task NotifySharedEventAsync(SharedEventEmailDto shareEventEmailDto, UserAndOrganizationHubDto userOrgHubDto)
        {
            var postUrl = _appSettings.WallPostUrl(userOrgHubDto.OrganizationName, shareEventEmailDto.CreatedPost.Id);
            var eventUrl = _appSettings.EventUrl(userOrgHubDto.OrganizationName, shareEventEmailDto.CreatedPost.SharedEventId);
            var subject = CreateSubject(Resources.Models.Events.Events.ShareEventEmailSubject, shareEventEmailDto.Details.Name, shareEventEmailDto.CreatedPost.WallName);
            var body = await RenderAsync(shareEventEmailDto.CreatedPost.MessageBody, userOrgHubDto);
            var description = await RenderAsync(shareEventEmailDto.Details.Description, userOrgHubDto, DescriptionTeaserLength);
            var emailTemplate = new SharedEventEmailTemplateViewModel(
                postUrl,
                eventUrl,
                shareEventEmailDto.CreatedPost.User.FullName,
                body,
                shareEventEmailDto.CreatedPost.WallName,
                shareEventEmailDto.Details.Name,
                shareEventEmailDto.Details.StartDate,
                description,
                shareEventEmailDto.Details.Location,
                GetNotificationSettingsUrl(userOrgHubDto));

            await SendMultipleEmailsAsync(shareEventEmailDto.Receivers, subject, emailTemplate, EmailPremiumTemplateCacheKeys.EventShared);
        }

        public async Task NotifyNewEventAsync(CreateEventDto eventArgsDto, IEnumerable<IEmailReceiver> receivers, UserAndOrganizationHubDto userOrgHubDto)
        {
            var eventUrl = _appSettings.EventUrl(userOrgHubDto.OrganizationName, eventArgsDto.Id);
            var subject = CreateSubject(Resources.Models.Events.Events.NewEventEmailSubject, eventArgsDto.Name);
            var template = new NewEventEmailTemplateViewModel(
                eventUrl,
                eventArgsDto.Name,
                await RenderAsync(eventArgsDto.Description, userOrgHubDto, DescriptionTeaserLength),
                eventArgsDto.Location,
                eventArgsDto.StartDate,
                GetNotificationSettingsUrl(userOrgHubDto));

            await SendMultipleEmailsAsync(
                receivers,
                subject,
                template,
                EmailPremiumTemplateCacheKeys.EventNew);
        }

        public async Task NotifyWaitlistPromotedAsync(Guid eventId, string eventName, DateTime startDate, int orgId, IEnumerable<string> userIds)
        {
            var ids = userIds.ToList();
            var organization = await _organizationService.GetOrganizationByIdAsync(orgId);
            var people = await _usersDbSet
                .Where(u => ids.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.Email,
                    TimeZone = u.Settings == null ? null : u.Settings.TimeZone,
                    WantsEmail = u.NotificationsSettings == null || u.NotificationsSettings.EventsEmailNotifications,
                    WantsApp = u.NotificationsSettings == null || u.NotificationsSettings.EventsAppNotifications
                })
                .ToListAsync();

            var emailReceivers = people
                .Where(p => p.WantsEmail && !string.IsNullOrEmpty(p.Email))
                .Select(p => new UserEmailReceiverDto { Email = p.Email, TimeZoneKey = p.TimeZone })
                .ToList();
            if (emailReceivers.Count > 0)
            {
                var eventUrl = _appSettings.EventUrl(organization.ShortName, eventId.ToString());
                var template = new EventWaitlistPromotedEmailTemplateViewModel(GetNotificationSettingsUrl(organization), eventName, eventUrl, startDate);
                await SendMultipleEmailsAsync(
                    emailReceivers,
                    CreateSubject("You're in: {0}", eventName),
                    template,
                    EmailPremiumTemplateCacheKeys.EventWaitlistPromoted);
            }

            var appRecipients = people.Where(p => p.WantsApp).Select(p => p.Id).ToList();
            if (appRecipients.Count > 0)
            {
                var notification = Notification.Create(
                    "Waitlist",
                    eventName,
                    null,
                    new Sources { EventId = eventId.ToString() },
                    NotificationType.EventWaitlistPromoted,
                    orgId,
                    appRecipients);
                notification.Created = DateTime.UtcNow;
                notification.Modified = notification.Created;

                _notificationsDbSet.Add(notification);
                await _uow.SaveChangesAsync(false);
            }
        }

        private async Task SendManagerNotifyEmailAsync(UserEventAttendStatusChangeEmailDto userAttendStatusDto, string userNotificationSettingsUrl, string eventUrl, bool isJoiningEvent)
        {
            if (!isJoiningEvent)
            {
                await SendCoacheeLeftManagerEmailAsync(userAttendStatusDto, userNotificationSettingsUrl, eventUrl);
            }
            else
            {
                await SendCoacheeJoinedManagerEmailAsync(userAttendStatusDto, userNotificationSettingsUrl, eventUrl);
            }
        }

        private async Task SendCoacheeJoinedManagerEmailAsync(UserEventAttendStatusChangeEmailDto userAttendStatusDto, string userNotificationSettingsUrl, string eventUrl)
        {
            var emailTemplateJoinViewModel = new CoacheeJoinedEventEmailTemplateViewModel(
                userNotificationSettingsUrl,
                userAttendStatusDto,
                eventUrl);
            var emailJoinSubject = CreateSubject(
                Resources.Models.Events.Events.CoacheeJoinedEventEmailSubject,
                userAttendStatusDto.FullName,
                userAttendStatusDto.EventName);

            await SendMultipleEmailsAsync(
                new List<string> { userAttendStatusDto.ManagerEmail },
                emailJoinSubject,
                emailTemplateJoinViewModel,
                EmailPremiumTemplateCacheKeys.CoacheeJoinedEvent);
        }

        private async Task SendCoacheeLeftManagerEmailAsync(UserEventAttendStatusChangeEmailDto userAttendStatusDto, string userNotificationSettingsUrl, string eventUrl)
        {
            var emailTemplateLeaveViewModel = new CoacheeLeftEventEmailTemplateViewModel(
                userNotificationSettingsUrl,
                userAttendStatusDto,
                eventUrl);
            var emailLeaveSubject = CreateSubject(
                Resources.Models.Events.Events.CoacheeLeftEventEmailSubject,
                userAttendStatusDto.FullName,
                userAttendStatusDto.EventName);

            await SendMultipleEmailsAsync(
                new List<string> { userAttendStatusDto.ManagerEmail },
                emailLeaveSubject,
                emailTemplateLeaveViewModel,
                EmailPremiumTemplateCacheKeys.CoacheeLeftEvent);
        }

        private async Task RemindUsersAboutDeadlineDateOfJoinedEventAsync(EventReminderDeadlineEmailDto deadlineEmailDto, Organization organization, string userNotificationSettingsUrl)
        {
            var subject = CreateSubject(Resources.Models.Events.Events.RemindEventDeadlineEmailSubject, deadlineEmailDto.EventName);
            var eventUrl = _appSettings.EventUrl(organization.ShortName, deadlineEmailDto.EventId.ToString());
            var emailTemplate = new EventReminderDeadlineEmailTemplateViewModel(
                userNotificationSettingsUrl,
                deadlineEmailDto.EventName,
                eventUrl,
                deadlineEmailDto.StartDate,
                deadlineEmailDto.DeadlineDate);

            await SendMultipleEmailsAsync(deadlineEmailDto.Receivers, subject, emailTemplate, EmailPremiumTemplateCacheKeys.EventDeadlineRemind);
        }

        private async Task RemindUsersAboutStartDateOfJoinedEventAsync(EventReminderStartEmailDto startEmailDto, Organization organization, string userNotificationSettingsUrl)
        {
            var subject = CreateSubject(Resources.Models.Events.Events.RemindEventStartEmailSubject, startEmailDto.EventName);
            var eventUrl = _appSettings.EventUrl(organization.ShortName, startEmailDto.EventId.ToString());
            var emailTemplate = new EventReminderStartEmailTemplateViewModel(
                userNotificationSettingsUrl,
                startEmailDto.EventName,
                eventUrl,
                startEmailDto.StartDate);

            await SendMultipleEmailsAsync(startEmailDto.Receivers, subject, emailTemplate, EmailPremiumTemplateCacheKeys.EventStartRemind);
        }

        private Task<string> RenderAsync(string markdown, UserAndOrganizationHubDto userOrgHubDto, int? maxTextLength = null)
        {
            return _emailMarkdownRenderer.RenderAsync(markdown, userOrgHubDto.OrganizationId, userOrgHubDto.OrganizationName, maxTextLength);
        }
    }
}
