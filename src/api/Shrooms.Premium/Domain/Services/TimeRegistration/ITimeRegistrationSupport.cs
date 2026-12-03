using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models.TimeRegistration;

namespace Shrooms.Premium.Domain.Services.TimeRegistration
{
    public interface ITimeRegistrationSupport
    {
        Task<bool> IsAccountantAsync(UserAndOrganizationDto viewer);

        Task InUserMonthAsync(int organizationId, DateTime month, string userId, Func<Task> work);

        Task InMonthAsync(int organizationId, DateTime month, Func<Task> work);

        Task<TimeActor> ResolveAsync(UserAndOrganizationDto viewer, string employeeId);

        /// <summary>
        /// Only people on the employee list keep a time table of their own. A manager whose role leaves
        /// the employee list out still manages their reports.
        /// </summary>
        Task ThrowIfNotEmployeeAsync(UserAndOrganizationDto viewer);

        Task<DateTime> TodayAsync(int organizationId);

        Task<IReadOnlyDictionary<DateTime, string>> HolidaysAsync(DateTime month);

        Task<IDictionary<string, int>> DailyMinutesAsync(IReadOnlyCollection<string> userIds);

        Task<TimeCalendar> CalendarAsync(string userId, DateTime month, int organizationId);

        Task<IDictionary<string, TimeCalendar>> CalendarsAsync(IReadOnlyCollection<string> userIds, DateTime month, int organizationId);

        Task<TimeMonthLock> LockAsync(DateTime month, int organizationId);

        Task ThrowIfLockedAsync(DateTime month, int organizationId);

        Task<TimePeriod> PeriodAsync(string userId, DateTime month, int organizationId);

        Task<TimePeriodStatus> StatusAsync(string userId, DateTime month, int organizationId);

        Task<IDictionary<string, TimePeriodStatus>> StatusesAsync(IReadOnlyCollection<string> userIds, DateTime month, int organizationId);

        Task SetStatusAsync(string userId, DateTime month, int organizationId, TimePeriodStatus status, TimePeriodStatus? previous);

        Task<int?> AutoFillProjectIdAsync(string userId, int organizationId);

        Task<IDictionary<string, TimeAutoFill>> AutoFillsAsync(IReadOnlyCollection<string> userIds, int organizationId);

        Task MaterializeAutoFillAsync(string userId, DateTime month, int organizationId);

        Task<IReadOnlyList<string>> EmployeeIdsAsync(int organizationId);

        Task<IReadOnlyList<string>> FormerEmployeeIdsAsync(int organizationId, DateTime month, string managerId = null);

        /// <summary>
        /// Current users who logged time in the month, on the employee list or not, so a month
        /// stays reviewable after someone's role drops <c>EMPLOYEELIST_BASIC</c>.
        /// </summary>
        Task<IReadOnlyList<string>> LoggedEmployeeIdsAsync(int organizationId, DateTime month, string managerId = null);

        /// <summary>
        /// Current users with a time table in the month: <see cref="EmployeeIdsAsync"/> plus <see cref="LoggedEmployeeIdsAsync"/>.
        /// </summary>
        Task<IReadOnlyList<string>> ActiveEmployeeIdsAsync(int organizationId, DateTime month);

        Task<IReadOnlyList<string>> ProjectMemberIdsAsync(int organizationId);
    }
}
