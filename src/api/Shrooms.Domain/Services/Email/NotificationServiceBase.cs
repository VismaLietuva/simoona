using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Infrastructure.Email.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Threading.Tasks;

namespace Shrooms.Domain.Services.Email
{
    public abstract class NotificationServiceBase
    {
        private readonly IApplicationSettings _settings;
        private readonly IMailTemplate _mailTemplate;
        private readonly IMailingService _mailingService;
        private readonly IPermissionService _permissionService;
        private readonly string _receiverPermission;

        protected NotificationServiceBase(
            IApplicationSettings settings,
            IMailTemplate mailTemplate,
            IMailingService mailingService)
        {
            _settings = settings;
            _mailTemplate = mailTemplate;
            _mailingService = mailingService;
        }

        /// <param name="receiverPermission">
        /// Only users holding this permission get this service's emails, so a role that leaves a module out
        /// also leaves out that module's emails.
        /// </param>
        protected NotificationServiceBase(
            IApplicationSettings settings,
            IMailTemplate mailTemplate,
            IMailingService mailingService,
            IPermissionService permissionService,
            string receiverPermission)
            : this(settings, mailTemplate, mailingService)
        {
            _permissionService = permissionService;
            _receiverPermission = receiverPermission;
        }

        protected virtual async Task SendSingleEmailAsync<TEmailTemplate>(
            string email,
            string subject,
            TEmailTemplate template,
            string templateCacheKey)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            await SendEmailToReceiversInternalAsync(new List<string> { email }, subject, template, templateCacheKey);
        }

        /// <param name="attachments">
        /// Added to the message as they are. The caller owns them and disposes them once this returns.
        /// </param>
        protected virtual async Task SendSingleEmailAsync<TEmailTemplate>(
            string email,
            string subject,
            TEmailTemplate template,
            string templateCacheKey,
            IEnumerable<Attachment> attachments)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            await SendEmailToReceiversInternalAsync(new List<string> { email }, subject, template, templateCacheKey, attachments);
        }

        /// <param name="throwOnSendFailure">See <see cref="EmailDto.ThrowOnSendFailure"/>.</param>
        protected virtual async Task SendMultipleEmailsAsync<TEmailTemplate>(
            IEnumerable<string> emails,
            string subject,
            TEmailTemplate template,
            string templateCacheKey,
            bool throwOnSendFailure = false)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            await SendEmailToReceiversInternalAsync(emails, subject, template, templateCacheKey, throwOnSendFailure: throwOnSendFailure);
        }

        protected virtual async Task SendMultipleEmailsAsync<TEmailTemplate>(
            IEnumerable<IEmailReceiver> receivers,
            string subject,
            TEmailTemplate template,
            string templateCacheKey)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            var receiverList = receivers.ToList();

            if (_receiverPermission != null && receiverList.Any())
            {
                var permittedEmails = (await _permissionService.FilterEmailsByPermissionAsync(receiverList.Select(r => r.Email), _receiverPermission))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                receiverList = receiverList.Where(r => r.Email != null && permittedEmails.Contains(r.Email)).ToList();
            }

            if (!receiverList.Any())
            {
                return;
            }

            var receiverTimeZoneGroup = receiverList.CreateTimeZoneGroup();
            var emailTimeZoneGroup = await _mailTemplate.GenerateAsync(template, templateCacheKey, receiverTimeZoneGroup.GetTimeZoneKeys());
            await _mailingService.SendEmailsAsync(emailTimeZoneGroup.CreateEmails(receiverTimeZoneGroup, subject));
        }

        /// <summary>
        /// Sends every receiver an email with a subject and content of their own, checking the receivers' permission once.
        /// A failed email does not stop the others; the failures are thrown together at the end.
        /// </summary>
        protected virtual async Task SendPersonalEmailsAsync<TEmailTemplate>(
            IEnumerable<(string Email, string Subject, TEmailTemplate Template)> emails,
            string templateCacheKey)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            var emailList = emails.ToList();

            if (_receiverPermission != null && emailList.Any())
            {
                var permittedEmails = (await _permissionService.FilterEmailsByPermissionAsync(emailList.Select(e => e.Email), _receiverPermission))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                emailList = emailList.Where(e => e.Email != null && permittedEmails.Contains(e.Email)).ToList();
            }

            var failures = new List<Exception>();

            foreach (var (email, subject, template) in emailList)
            {
                try
                {
                    var body = await _mailTemplate.GenerateAsync(template, templateCacheKey);
                    await _mailingService.SendEmailAsync(new EmailDto(new List<string> { email }, subject, body));
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }

            if (failures.Any())
            {
                throw new AggregateException(failures);
            }
        }

        protected virtual string CreateSubject(string format, params string[] values)
        {
            return string.Format(format, values);
        }

        protected virtual string GetNotificationSettingsUrl(string organizationShortName)
        {
            return GetNotificationSettingsUrlInternal(organizationShortName);
        }

        protected virtual string GetNotificationSettingsUrl(Organization organization)
        {
            return GetNotificationSettingsUrlInternal(organization.ShortName);
        }

        protected virtual string GetNotificationSettingsUrl(UserAndOrganizationHubDto hubDto)
        {
            return GetNotificationSettingsUrlInternal(hubDto.OrganizationName);
        }

        private async Task SendEmailToReceiversInternalAsync<TEmailTemplate>(
            IEnumerable<string> emails,
            string subject,
            TEmailTemplate template,
            string templateCacheKey,
            IEnumerable<Attachment> attachments = null,
            bool throwOnSendFailure = false)
            where TEmailTemplate : BaseEmailTemplateViewModel
        {
            var receivers = _receiverPermission == null
                ? emails.ToList()
                : await _permissionService.FilterEmailsByPermissionAsync(emails, _receiverPermission);

            if (!receivers.Any())
            {
                return;
            }

            var body = await _mailTemplate.GenerateAsync(template, templateCacheKey);
            var emailDto = new EmailDto(receivers, subject, body) { ThrowOnSendFailure = throwOnSendFailure };
            foreach (var attachment in attachments ?? Enumerable.Empty<Attachment>())
            {
                emailDto.Attachments.Add(attachment);
            }

            await _mailingService.SendEmailAsync(emailDto);
        }

        private string GetNotificationSettingsUrlInternal(string organizationShortName)
        {
            return _settings.UserNotificationSettingsUrl(organizationShortName);
        }
    }
}
