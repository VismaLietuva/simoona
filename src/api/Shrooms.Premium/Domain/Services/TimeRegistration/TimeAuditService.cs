using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.ExcelGenerator;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Infrastructure.ExcelGenerator;
using Shrooms.Premium.Domain.Services.Vacations;

namespace Shrooms.Premium.Domain.Services.TimeRegistration
{
    public class TimeAuditService : ITimeAuditService
    {
        private const string SystemName = "Simoona";
        private const string NotRecorded = "Not recorded";
        private const string Anonymized = "(anonymized)";
        private const int LeaverMonths = 12;

        private readonly DbSet<ApplicationUser> _users;
        private readonly DbSet<ApplicationRole> _roles;
        private readonly DbSet<IdentityUserRole<string>> _userRoles;
        private readonly DbSet<Organization> _organizations;
        private readonly IPermissionService _permissionService;
        private readonly IExcelBuilderFactory _excelBuilderFactory;
        private readonly ISystemClock _clock;

        public TimeAuditService(IUnitOfWork2 uow, IPermissionService permissionService, IExcelBuilderFactory excelBuilderFactory, ISystemClock clock)
        {
            _users = uow.GetDbSet<ApplicationUser>();
            _roles = uow.GetDbSet<ApplicationRole>();
            _userRoles = uow.GetDbSet<IdentityUserRole<string>>();
            _organizations = uow.GetDbSet<Organization>();
            _permissionService = permissionService;
            _excelBuilderFactory = excelBuilderFactory;
            _clock = clock;
        }

        public async Task<FileExportDto> ExportUsersAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var accounts = await AccountsAsync(userOrg.OrganizationId, cancellationToken);
            var employees = await HoldersAsync(BasicPermissions.EmployeeList, userOrg.OrganizationId, cancellationToken);

            return await FileAsync(
                "users",
                userOrg.OrganizationId,
                ["System", "User ID", "Name", "Email", "Account type", "Roles", "Status", "Last sign-in", "Created"],
                accounts.Select(account => Row(
                    SystemName,
                    account.Id,
                    account.Name,
                    account.Email,
                    AccountType(account, employees),
                    account.Roles,
                    account.Status,
                    SignIn(account),
                    Day(account.Created))),
                cancellationToken);
        }

        public async Task<FileExportDto> ExportApproversAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var accounts = await AccountsAsync(userOrg.OrganizationId, cancellationToken);
            var timeAdministrators = await HoldersAsync(AdministrationPermissions.TimeRegistration, userOrg.OrganizationId, cancellationToken);
            var vacationAdministrators = await HoldersAsync(AdministrationPermissions.Vacation, userOrg.OrganizationId, cancellationToken);
            var directReports = accounts
                .Where(account => !account.IsDeleted && account.ManagerId != null)
                .CountBy(account => account.ManagerId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(StringComparer.OrdinalIgnoreCase);

            return await FileAsync(
                "approvers",
                userOrg.OrganizationId,
                ["System", "User ID", "Name", "Email", "Status", "Direct reports to approve for", "Approves anyone's time and overtime", "Approves anyone's vacations", "Roles", "Last sign-in"],
                accounts
                    .Where(account => directReports.ContainsKey(account.Id) || timeAdministrators.Contains(account.Id) || vacationAdministrators.Contains(account.Id))
                    .Select(account => Row(
                        SystemName,
                        account.Id,
                        account.Name,
                        account.Email,
                        account.Status,
                        new ExcelColumn { Value = directReports.GetValueOrDefault(account.Id) },
                        YesNo(timeAdministrators.Contains(account.Id)),
                        YesNo(vacationAdministrators.Contains(account.Id)),
                        account.Roles,
                        SignIn(account))),
                cancellationToken);
        }

        public async Task<FileExportDto> ExportLeaversAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var accounts = await AccountsAsync(userOrg.OrganizationId, cancellationToken);
            var names = accounts.ToDictionary(account => account.Id, account => account.Name, StringComparer.OrdinalIgnoreCase);
            var timeZone = await _organizations.TimeZoneAsync(userOrg.OrganizationId, cancellationToken);
            var since = VacationCalculator.NowIn(timeZone, _clock.UtcNow).Date.AddMonths(-LeaverMonths);

            return await FileAsync(
                "leavers",
                userOrg.OrganizationId,
                ["System", "User ID", "Name", "Email", "Deactivated", "Deactivated by", "Last sign-in", "Leaving date (enter from HR list)", "Sign-in after leaving date"],
                accounts
                    .Where(account => account.IsDeleted && ((account.Deactivated ?? account.AnonymizedOn) is not { } left || left >= since))
                    .OrderBy(account => account.AnonymizedOn != null)
                    .Select((account, index) => Row(
                        SystemName,
                        account.Id,
                        account.Name,
                        account.Email,
                        Deactivated(account),
                        account.DeactivatedBy == null ? null : names.GetValueOrDefault(account.DeactivatedBy),
                        SignIn(account),
                        new ExcelColumn { Format = ExcelWorksheetBuilderConstants.DateWithoutTimeFormat },
                        new ExcelColumn { Formula = SignInCheck(index + 2) })),
                cancellationToken);
        }

        private static string SignInCheck(int row)
        {
            return $"IF(H{row}=\"\",\"\",IF(NOT(ISNUMBER(H{row})),\"Leaving date is not a date\"," +
                   $"IF(ISNUMBER(G{row}),IF(INT(G{row})>H{row},\"Yes - investigate\",\"No\")," +
                   $"IF(AND(ISNUMBER(E{row}),INT(N(E{row}))<=H{row}),\"No\",\"{NotRecorded}\"))))";
        }

        private async Task<List<Account>> AccountsAsync(int organizationId, CancellationToken cancellationToken)
        {
            var timeZone = await _organizations.TimeZoneAsync(organizationId, cancellationToken);
            DateTime? Local(DateTime? utc) => utc == null ? null : VacationCalculator.NowIn(timeZone, utc.Value);

            var roles = (await _userRoles
                    .Join(_roles.Where(role => role.OrganizationId == organizationId), userRole => userRole.RoleId, role => role.Id, (userRole, role) => new { userRole.UserId, role.Name })
                    .ToListAsync(cancellationToken))
                .ToLookup(role => role.UserId, role => role.Name, StringComparer.OrdinalIgnoreCase);

            var users = await _users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(user => user.OrganizationId == organizationId)
                .Select(user => new
                {
                    user.Id,
                    user.FirstName,
                    user.LastName,
                    user.Email,
                    user.ManagerId,
                    user.IsDeleted,
                    user.IsAnonymized,
                    user.Created,
                    user.Modified,
                    user.Deactivated,
                    user.DeactivatedBy,
                    user.LastSignIn
                })
                .ToListAsync(cancellationToken);

            return users
                .Select(user => new Account
                {
                    Id = user.Id,
                    Name = user.IsAnonymized ? Anonymized : $"{user.FirstName} {user.LastName}".Trim(),
                    Email = user.IsAnonymized ? null : user.Email,
                    Roles = string.Join(", ", roles[user.Id].Order(StringComparer.OrdinalIgnoreCase)),
                    ManagerId = user.ManagerId,
                    IsDeleted = user.IsDeleted,
                    Created = Local(user.Created),
                    Deactivated = Local(user.Deactivated),
                    DeactivatedBy = user.DeactivatedBy,
                    AnonymizedOn = user.IsAnonymized ? Local(user.Modified) : null,
                    LastSignIn = Local(user.LastSignIn)
                })
                .OrderBy(account => account.IsDeleted)
                .ThenBy(account => account.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private async Task<HashSet<string>> HoldersAsync(string permission, int organizationId, CancellationToken cancellationToken)
        {
            var ids = await _users
                .Where(user => user.OrganizationId == organizationId)
                .Where(_permissionService.OnlyUsersWithPermission(permission))
                .Select(user => user.Id)
                .ToListAsync(cancellationToken);
            return new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        }

        private async Task<FileExportDto> FileAsync(string name, int organizationId, string[] header, IEnumerable<IExcelRow> rows, CancellationToken cancellationToken)
        {
            var builder = _excelBuilderFactory.GetBuilder();
            builder.AddWorksheet(name).AddHeader(header).AddRows(new ExcelRowCollection(rows.ToList()));

            var today = VacationCalculator.NowIn(await _organizations.TimeZoneAsync(organizationId, cancellationToken), _clock.UtcNow);
            return new FileExportDto(builder.Build(), $"simoona-{name}-{today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.xlsx");
        }

        private static ExcelRow Row(params object[] cells)
        {
            var row = new ExcelRow();
            foreach (var cell in cells)
            {
                row.Add(cell as IExcelColumn ?? new ExcelColumn { Value = cell });
            }

            return row;
        }

        private static string AccountType(Account account, HashSet<string> employees)
        {
            if (account.IsDeleted)
            {
                return null;
            }

            return employees.Contains(account.Id) ? "Employee" : "Not on the employee list - confirm type";
        }

        private static object Deactivated(Account account)
        {
            if (account.Deactivated != null)
            {
                return Moment(account.Deactivated);
            }

            return account.AnonymizedOn == null
                ? NotRecorded
                : $"Before {account.AnonymizedOn.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        }

        private static object SignIn(Account account)
        {
            return account.LastSignIn == null ? NotRecorded : Moment(account.LastSignIn);
        }

        private static ExcelColumn Moment(DateTime? value)
        {
            return new ExcelColumn { Value = value, Format = ExcelWorksheetBuilderConstants.DateFormat };
        }

        private static ExcelColumn Day(DateTime? value)
        {
            return new ExcelColumn { Value = value?.Date, Format = ExcelWorksheetBuilderConstants.DateWithoutTimeFormat };
        }

        private static string YesNo(bool value)
        {
            return value ? "Yes" : "No";
        }

        private sealed class Account
        {
            public string Id { get; init; }

            public string Name { get; init; }

            public string Email { get; init; }

            public string Roles { get; init; }

            public string ManagerId { get; init; }

            public bool IsDeleted { get; init; }

            public string Status => IsDeleted ? "Deactivated" : "Active";

            public DateTime? Created { get; init; }

            public DateTime? Deactivated { get; init; }

            public string DeactivatedBy { get; init; }

            public DateTime? AnonymizedOn { get; init; }

            public DateTime? LastSignIn { get; init; }
        }
    }
}
