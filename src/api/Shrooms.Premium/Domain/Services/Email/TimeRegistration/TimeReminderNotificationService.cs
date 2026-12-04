using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Premium.Domain.Services.TimeRegistration;

namespace Shrooms.Premium.Domain.Services.Email.TimeRegistration
{
    public interface ITimeReminderNotificationService
    {
        /// <summary>Emails the month-end reminders when today is the last working day of the month.</summary>
        Task SendMonthEndRemindersAsync();
    }

    public class TimeReminderNotificationService : NotificationServiceBase, ITimeReminderNotificationService
    {
        private readonly IApplicationSettings _appSettings;
        private readonly ITimeRegistrationSupport _support;
        private readonly IPermissionService _permissionService;
        private readonly ILogger<TimeReminderNotificationService> _logger;
        private readonly DbSet<ApplicationUser> _users;
        private readonly DbSet<Organization> _organizations;

        public TimeReminderNotificationService(
            IUnitOfWork2 uow,
            ITimeRegistrationSupport support,
            IPermissionService permissionService,
            IMailingService mailingService,
            IApplicationSettings appSettings,
            IMailTemplate mailTemplate,
            ILogger<TimeReminderNotificationService> logger)
            : base(appSettings, mailTemplate, mailingService)
        {
            _appSettings = appSettings;
            _support = support;
            _permissionService = permissionService;
            _logger = logger;
            _users = uow.GetDbSet<ApplicationUser>();
            _organizations = uow.GetDbSet<Organization>();
        }

        public async Task SendMonthEndRemindersAsync()
        {
            var organizations = await _organizations
                .AsNoTracking()
                .Select(organization => new { organization.Id, organization.ShortName })
                .ToListAsync();

            foreach (var organization in organizations)
            {
                await SendMonthEndRemindersAsync(organization.Id, organization.ShortName);
            }
        }

        private async Task SendMonthEndRemindersAsync(int organizationId, string organization)
        {
            var today = await _support.TodayAsync(organizationId);
            var month = TimeMonth.Of(today);
            if (today != await LastWorkingDayAsync(month) || await _support.LockAsync(month, organizationId) != null)
            {
                return;
            }

            var employeeIds = await _permissionService.FilterUserIdsByPermissionAsync(
                await _support.EmployeeIdsAsync(organizationId),
                BasicPermissions.TimeRegistration);
            var submitting = new HashSet<string>(employeeIds, StringComparer.OrdinalIgnoreCase);
            var ids = employeeIds
                .Concat(await _support.LoggedEmployeeIdsAsync(organizationId, month))
                .Concat(await _support.FormerEmployeeIdsAsync(organizationId, month))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var statuses = await _support.StatusesAsync(ids, month, organizationId);
            var people = await PeopleAsync(organizationId, ids);
            var period = month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            var settingsUrl = GetNotificationSettingsUrl(organization);

            var submitModel = new TimeSubmitReminderEmailTemplateViewModel(settingsUrl, period, _appSettings.TimeTableUrl(organization));
            foreach (var person in people.Where(person => submitting.Contains(person.Id) && statuses[person.Id] == TimePeriodStatus.Open))
            {
                await SendAsync(person.Email, $"Submit your time for {period}", submitModel, EmailPremiumTemplateCacheKeys.TimeSubmitReminder);
            }

            var waitingByManager = people
                .Where(person => !string.IsNullOrEmpty(person.ManagerId) && statuses[person.Id] != TimePeriodStatus.Approved)
                .GroupBy(person => person.ManagerId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            var managerIds = await _permissionService.FilterUserIdsByPermissionAsync(waitingByManager.Keys, BasicPermissions.TimeRegistration);
            var managers = await PeopleAsync(organizationId, managerIds);

            foreach (var manager in managers.Where(manager => !manager.IsFormer))
            {
                var waiting = waitingByManager[manager.Id];
                var model = new TimeApproveReminderEmailTemplateViewModel(
                    settingsUrl,
                    period,
                    Names(waiting.Where(person => statuses[person.Id] == TimePeriodStatus.Submitted)),
                    Names(waiting.Where(person => statuses[person.Id] == TimePeriodStatus.Open)),
                    _appSettings.TimeTeamUrl(organization));
                await SendAsync(manager.Email, $"Approve your team's time for {period}", model, EmailPremiumTemplateCacheKeys.TimeApproveReminder);
            }
        }

        private async Task<DateTime> LastWorkingDayAsync(DateTime month)
        {
            var holidays = await _support.HolidaysAsync(month);
            var day = TimeMonth.LastDay(month);
            while (TimeMonth.IsWeekend(day) || holidays.ContainsKey(day))
            {
                day = day.AddDays(-1);
            }

            return day;
        }

        private async Task<List<Person>> PeopleAsync(int organizationId, IEnumerable<string> userIds)
        {
            var ids = userIds.ToList();
            return (await _users
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(user => user.OrganizationId == organizationId && ids.Contains(user.Id))
                    .Select(user => new { user.Id, user.FirstName, user.LastName, user.Email, user.ManagerId, user.IsDeleted })
                    .ToListAsync())
                .Select(user => new Person(user.Id, TimeTableService.FullName(user.FirstName, user.LastName), user.Email, user.ManagerId, user.IsDeleted))
                .ToList();
        }

        private async Task SendAsync<TModel>(string email, string subject, TModel model, string templateKey)
            where TModel : BaseEmailTemplateViewModel
        {
            if (string.IsNullOrEmpty(email))
            {
                return;
            }

            try
            {
                await SendSingleEmailAsync(email, subject, model, templateKey);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Time registration reminder to {Email} failed", email);
            }
        }

        private static string Names(IEnumerable<Person> people)
        {
            return string.Join(", ", people.Select(person => person.FullName).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase));
        }

        private sealed record Person(string Id, string FullName, string Email, string ManagerId, bool IsFormer);
    }
}
