using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Vacations;
using Shrooms.Premium.DataTransferObjects.Models.Vacations;
using X.PagedList;
using X.PagedList.EF;

namespace Shrooms.Premium.Domain.Services.Vacations
{
    public class VacationRequestListService : IVacationRequestListService
    {
        private const int AutocompleteLimit = 10;

        private readonly DbSet<VacationRequest> _requestDbSet;
        private readonly DbSet<VacationRequestEvent> _eventDbSet;
        private readonly DbSet<ParentalEntitlement> _parentalDbSet;
        private readonly DbSet<ApplicationUser> _userDbSet;
        private readonly DbSet<Organization> _organizationDbSet;
        private readonly IHolidayService _holidayService;

        public VacationRequestListService(IUnitOfWork2 uow, IHolidayService holidayService)
        {
            _holidayService = holidayService;
            _requestDbSet = uow.GetDbSet<VacationRequest>();
            _eventDbSet = uow.GetDbSet<VacationRequestEvent>();
            _parentalDbSet = uow.GetDbSet<ParentalEntitlement>();
            _userDbSet = uow.GetDbSet<ApplicationUser>();
            _organizationDbSet = uow.GetDbSet<Organization>();
        }

        public async Task<IPagedList<VacationRequestDto>> GetMyRequestsAsync(VacationRequestArgsDto args)
        {
            var query = BaseQuery(args).Where(request => request.EmployeeId == args.UserId);

            // Entitlement, so an edit is measured against a balance that excludes
            // the request being edited.
            return await PageAsync(query, args, Enrichment.Entitlement);
        }

        public async Task<IPagedList<VacationRequestDto>> GetTeamRequestsAsync(VacationRequestArgsDto args)
        {
            var query = BaseQuery(args).Where(request => request.Employee.ManagerId == args.UserId);

            return await PageAsync(query, args, Enrichment.Full);
        }

        public async Task<IPagedList<VacationRequestDto>> GetAllRequestsAsync(VacationRequestArgsDto args)
        {
            // No overlap or edit hints: the register is a record, not a queue.
            var query = BaseQuery(args).Include(request => request.Employee.Manager);

            return await PageAsync(query, args, Enrichment.Entitlement);
        }

        public async Task<int> GetPendingTeamCountAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            return await _requestDbSet
                .AsNoTracking()
                .CountAsync(
                    request => request.OrganizationId == userOrg.OrganizationId
                               && request.Employee.ManagerId == userOrg.UserId
                               && request.Status == VacationRequestStatus.Pending,
                    cancellationToken);
        }

        public async Task<bool> HasDirectReportsAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            return await _userDbSet
                .AsNoTracking()
                .AnyAsync(
                    user => user.OrganizationId == userOrg.OrganizationId
                            && user.ManagerId == userOrg.UserId,
                    cancellationToken);
        }

        public async Task<IEnumerable<UserAutoCompleteDto>> GetTeamMembersForAutocompleteAsync(string search, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var query = _userDbSet
                .AsNoTracking()
                .Where(user => user.OrganizationId == userOrg.OrganizationId
                               && user.ManagerId == userOrg.UserId);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(user =>
                    ((user.FirstName ?? "") + " " + (user.LastName ?? "")).Contains(term)
                    || ((user.LastName ?? "") + " " + (user.FirstName ?? "")).Contains(term)
                    || user.UserName.Contains(term)
                    || user.Email.Contains(term));
            }

            return await query
                .OrderBy(user => user.FirstName)
                .ThenBy(user => user.LastName)
                .Take(AutocompleteLimit)
                .Select(user => new UserAutoCompleteDto
                {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    FullName = user.FirstName + " " + user.LastName,
                    UserName = user.UserName,
                    PictureId = user.PictureId,
                    Email = user.Email
                })
                .ToListAsync(cancellationToken);
        }

        [Flags]
        private enum Enrichment
        {
            None = 0,

            Entitlement = 1,

            Overlaps = 2,

            LastEdit = 4,

            Full = Entitlement | Overlaps | LastEdit
        }

        private IQueryable<VacationRequest> BaseQuery(VacationRequestArgsDto args)
        {
            var query = _requestDbSet
                .AsNoTracking()
                // The employee navigation is required, so a soft-deleted user
                // takes their whole history out of the join with them.
                .IgnoreQueryFilters()
                .Include(request => request.Employee)
                .Include(request => request.ReviewedBy)
                .Where(request => request.OrganizationId == args.OrganizationId);

            var status = VacationWireFormat.ParseStatus(args.Status);
            if (status != null)
            {
                query = query.Where(request => request.Status == status.Value);
            }

            var type = VacationWireFormat.ParseType(args.Type);
            if (type != null)
            {
                query = query.Where(request => request.Type == type.Value);
            }

            // Overlap, not containment: filtering on DateFrom alone hid every
            // request that started before the window and ran into it.
            if (args.From.HasValue)
            {
                var from = args.From.Value.Date;
                query = query.Where(request => request.DateTo >= from);
            }

            if (args.To.HasValue)
            {
                var to = args.To.Value.Date;
                query = query.Where(request => request.DateFrom <= to);
            }

            if (!string.IsNullOrWhiteSpace(args.EmployeeId))
            {
                query = query.Where(request => request.EmployeeId == args.EmployeeId);
            }

            if (!string.IsNullOrWhiteSpace(args.Search))
            {
                var term = args.Search.Trim();
                query = query.Where(request =>
                    ((request.Employee.FirstName ?? "") + " " + (request.Employee.LastName ?? "")).Contains(term)
                    || ((request.Employee.LastName ?? "") + " " + (request.Employee.FirstName ?? "")).Contains(term)
                    || request.Note.Contains(term));
            }

            return query;
        }

        private static IQueryable<VacationRequest> ApplySort(IQueryable<VacationRequest> query, VacationRequestArgsDto args)
        {
            var descending = !string.Equals(args.Dir, "asc", StringComparison.OrdinalIgnoreCase);

            // Tie-break outside the direction, or a descending sort reverses an
            // employee's own requests among themselves.
            return (args.Sort ?? string.Empty).Trim() switch
            {
                "employee" => descending
                    ? query.OrderByDescending(r => r.Employee.FirstName).ThenByDescending(r => r.Employee.LastName).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.Employee.FirstName).ThenBy(r => r.Employee.LastName).ThenBy(r => r.Id),
                "manager" => descending
                    ? query.OrderByDescending(r => r.Employee.Manager.IsDeleted ? null : r.Employee.Manager.FirstName)
                        .ThenByDescending(r => r.Employee.Manager.IsDeleted ? null : r.Employee.Manager.LastName)
                        .ThenBy(r => r.Id)
                    : query.OrderBy(r => r.Employee.Manager.IsDeleted ? null : r.Employee.Manager.FirstName)
                        .ThenBy(r => r.Employee.Manager.IsDeleted ? null : r.Employee.Manager.LastName)
                        .ThenBy(r => r.Id),
                "dateFrom" => descending
                    ? query.OrderByDescending(r => r.DateFrom).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.DateFrom).ThenBy(r => r.Id),
                "type" => descending
                    ? query.OrderByDescending(r => r.Type).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.Type).ThenBy(r => r.Id),
                "workingDays" => descending
                    ? query.OrderByDescending(r => r.WorkingDays).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.WorkingDays).ThenBy(r => r.Id),
                "status" => descending
                    ? query.OrderByDescending(r => r.Status).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.Status).ThenBy(r => r.Id),
                _ => descending
                    ? query.OrderByDescending(r => r.Created).ThenBy(r => r.Id)
                    : query.OrderBy(r => r.Created).ThenBy(r => r.Id)
            };
        }

        private async Task<IPagedList<VacationRequestDto>> PageAsync(
            IQueryable<VacationRequest> query,
            VacationRequestArgsDto args,
            Enrichment enrichment)
        {
            var organization = await _organizationDbSet
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == args.OrganizationId);

            var today = VacationCalculator.TodayIn(organization?.TimeZone);

            var page = await ApplySort(query, args).ToPagedListAsync(args.Page, args.PageSize);
            var rows = page.Select(request => VacationMapper.ToRequest(request, today)).ToList();

            if (enrichment != Enrichment.None && rows.Count > 0)
            {
                await EnrichAsync(page.ToList(), rows, args, today, enrichment);
            }

            return new StaticPagedList<VacationRequestDto>(rows, page.PageNumber, page.PageSize, page.TotalItemCount);
        }

        /// <summary>
        /// Batch-loaded for the whole page: a per-row version issued three queries
        /// each, which on a fifty-row register is a hundred and fifty round trips.
        /// </summary>
        private async Task EnrichAsync(
            IReadOnlyList<VacationRequest> entities,
            IReadOnlyList<VacationRequestDto> rows,
            VacationRequestArgsDto args,
            DateTime today,
            Enrichment enrichment)
        {
            var organizationId = args.OrganizationId;
            var employeeIds = entities.Select(request => request.EmployeeId).Distinct().ToList();
            var holidays = await _holidayService.GetCalendarAsync();

            var entitlements = await _userDbSet
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(user => employeeIds.Contains(user.Id))
                .Select(user => new
                {
                    user.Id,
                    Unused = user.VacationUnusedTime,
                    AsOf = user.VacationLastTimeUpdated,
                    user.EmploymentDate
                })
                .ToListAsync();

            var entitlementById = entitlements.ToDictionary(e => e.Id);

            // The committed-days sum cannot be computed from the page alone.
            var activeAnnual = await _requestDbSet
                .AsNoTracking()
                .Where(request => request.OrganizationId == organizationId
                                  && employeeIds.Contains(request.EmployeeId)
                                  && request.Type == VacationRequestType.Annual
                                  && (request.Status == VacationRequestStatus.Pending
                                      || request.Status == VacationRequestStatus.Approved))
                .ToListAsync();

            var annualByEmployee = activeAnnual
                .GroupBy(request => request.EmployeeId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var overlapsByRequest = enrichment.HasFlag(Enrichment.Overlaps)
                ? await LoadOverlapsAsync(entities, organizationId, args.UserId)
                : new Dictionary<int, List<VacationOverlapDto>>();

            var lastEditByRequest = enrichment.HasFlag(Enrichment.LastEdit)
                ? await LoadLastEditsAsync(entities, organizationId)
                : new Dictionary<int, VacationLastEditDto>();

            var parentalByRequest = await LoadParentalBalancesAsync(entities, organizationId);

            for (var i = 0; i < entities.Count; i++)
            {
                var entity = entities[i];
                var row = rows[i];

                if (parentalByRequest.TryGetValue(entity.Id, out var parental))
                {
                    row.Parental = parental;
                }

                if (!entitlementById.TryGetValue(entity.EmployeeId, out var entitlement))
                {
                    continue;
                }

                var accrued = entitlement.Unused ?? 0;
                row.Entitlement = accrued;

                row.AccruedNow = VacationCalculator.ApproxAccruedNow(
                    accrued,
                    entitlement.AsOf?.Date,
                    today,
                    VacationCalculator.AnnualAccrual(
                        VacationCalculator.YearsEmployedOn(entitlement.EmploymentDate, today)));

                var own = annualByEmployee.TryGetValue(entity.EmployeeId, out var list)
                    ? list
                    : new List<VacationRequest>();

                var deducts = VacationCalculator.DeductsBalance(entity.Type);

                // A charging request is excluded from its own total, or it always
                // looks over budget. A parental or unpaid one is not in that total
                // to begin with, so nothing is excluded and nothing subtracted.
                var remaining = accrued - VacationCalculator.CommittedAnnualDays(
                    own,
                    entitlement.AsOf?.Date,
                    holidays,
                    deducts ? entity.Id : null);

                row.RemainingDays = remaining;

                if (deducts && entity.WorkingDays > remaining)
                {
                    row.BalanceShortfall = new VacationShortfallDto
                    {
                        Requested = entity.WorkingDays,
                        Remaining = remaining
                    };
                }

                if (overlapsByRequest.TryGetValue(entity.Id, out var overlaps))
                {
                    row.Overlaps = overlaps;
                }

                if (lastEditByRequest.TryGetValue(entity.Id, out var lastEdit))
                {
                    row.LastEdit = lastEdit;
                }
            }
        }

        private async Task<Dictionary<int, List<VacationOverlapDto>>> LoadOverlapsAsync(
            IReadOnlyList<VacationRequest> entities,
            int organizationId,
            string managerId)
        {
            var active = entities.Where(request => VacationCalculator.IsActive(request.Status)).ToList();
            if (active.Count == 0)
            {
                return new Dictionary<int, List<VacationOverlapDto>>();
            }

            var windowFrom = active.Min(request => request.DateFrom);
            var windowTo = active.Max(request => request.DateTo);

            var candidates = await _requestDbSet
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Include(request => request.Employee)
                .Where(request => request.OrganizationId == organizationId
                                  && request.Employee.ManagerId == managerId
                                  && !request.Employee.IsDeleted
                                  && (request.Status == VacationRequestStatus.Pending
                                      || request.Status == VacationRequestStatus.Approved)
                                  && request.DateTo >= windowFrom
                                  && request.DateFrom <= windowTo)
                .ToListAsync();

            var result = new Dictionary<int, List<VacationOverlapDto>>();

            foreach (var request in active)
            {
                var overlaps = candidates
                    .Where(other => other.Id != request.Id
                                    // Own other leave is not a staffing clash.
                                    && other.EmployeeId != request.EmployeeId
                                    && VacationCalculator.RangesOverlap(request.DateFrom, request.DateTo, other.DateFrom, other.DateTo))
                    .Select(other => new VacationOverlapDto
                    {
                        Employee = VacationMapper.ToPerson(other.Employee),
                        DateFrom = VacationWireFormat.ToDay(other.DateFrom),
                        DateTo = VacationWireFormat.ToDay(other.DateTo)
                    })
                    .ToList();

                if (overlaps.Count > 0)
                {
                    result[request.Id] = overlaps;
                }
            }

            return result;
        }

        private async Task<Dictionary<int, ParentalBalanceDto>> LoadParentalBalancesAsync(
            IReadOnlyList<VacationRequest> entities,
            int organizationId)
        {
            var parental = entities.Where(request => request.Type == VacationRequestType.Parental).ToList();
            if (parental.Count == 0)
            {
                return new Dictionary<int, ParentalBalanceDto>();
            }

            var employeeIds = parental.Select(request => request.EmployeeId).Distinct().ToList();

            var typeByEmployee = await _parentalDbSet
                .AsNoTracking()
                .Where(entitlement => entitlement.OrganizationId == organizationId
                                      && employeeIds.Contains(entitlement.EmployeeId))
                .ToDictionaryAsync(entitlement => entitlement.EmployeeId, entitlement => entitlement.Type);

            // Each row is measured in its own period, so the bookings come from the
            // span those periods cover. Hours are never booked; they need none.
            var periods = parental
                .Where(request => typeByEmployee.ContainsKey(request.EmployeeId))
                .Select(request => (Rule: ParentalEntitlementRules.RuleFor(typeByEmployee[request.EmployeeId]), request.DateFrom))
                .Where(item => item.Rule.Unit == ParentalUnit.Days)
                .Select(item => ParentalEntitlementRules.PeriodContaining(item.Rule.Period, item.DateFrom))
                .ToList();

            var booked = new List<VacationRequest>();
            if (periods.Count > 0)
            {
                var windowFrom = periods.Min(period => period.From);
                var windowEnd = periods.Max(period => period.To).AddDays(1);

                booked = await _requestDbSet
                    .AsNoTracking()
                    .Where(request => request.OrganizationId == organizationId
                                      && employeeIds.Contains(request.EmployeeId)
                                      && request.Type == VacationRequestType.Parental
                                      && (request.Status == VacationRequestStatus.Pending
                                          || request.Status == VacationRequestStatus.Approved)
                                      && request.DateFrom >= windowFrom
                                      && request.DateFrom < windowEnd)
                    .ToListAsync();
            }

            var bookedByEmployee = booked
                .GroupBy(request => request.EmployeeId)
                .ToDictionary(group => group.Key, group => group.ToList());

            return parental.ToDictionary(
                request => request.Id,
                request => ParentalEntitlementRules.BalanceBefore(
                    request,
                    typeByEmployee.TryGetValue(request.EmployeeId, out var type) ? (ParentalEntitlementType?)type : null,
                    bookedByEmployee.TryGetValue(request.EmployeeId, out var own) ? own : new List<VacationRequest>()));
        }

        private async Task<Dictionary<int, VacationLastEditDto>> LoadLastEditsAsync(
            IReadOnlyList<VacationRequest> entities,
            int organizationId)
        {
            var ids = entities.Select(request => request.Id).ToList();

            var edits = await _eventDbSet
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Include(entity => entity.Actor)
                .Where(entity => entity.OrganizationId == organizationId
                                 && entity.Kind == VacationEventKind.Edited
                                 && ids.Contains(entity.VacationRequestId))
                .ToListAsync();

            return edits
                .GroupBy(entity => entity.VacationRequestId)
                .ToDictionary(
                    group => group.Key,
                    group =>
                    {
                        var latest = group.OrderByDescending(entity => entity.OccurredAt).ThenByDescending(entity => entity.Id).First();
                        return new VacationLastEditDto
                        {
                            At = DateTime.SpecifyKind(latest.OccurredAt, DateTimeKind.Utc),
                            Actor = VacationMapper.ToPerson(latest.Actor),
                            Changes = VacationMapper.DeserializeChanges(latest.ChangesJson)
                        };
                    });
        }
    }
}
