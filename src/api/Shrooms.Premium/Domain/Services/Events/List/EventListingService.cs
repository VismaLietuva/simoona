using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Domain.Extensions;
using X.PagedList;
using X.PagedList.EF;
using Shrooms.Contracts.Infrastructure;

namespace Shrooms.Premium.Domain.Services.Events.List
{
    public class EventListingService : IEventListingService
    {
        private const string OutsideOffice = "[]";

        // The food team widget is about the coming food day, so a team joined further out is skipped.
        // Eight rather than seven days so next week's team is reachable the moment this week's ends,
        // even when it is scheduled later in the day.
        private const int FoodTeamHorizonInDays = 8;

        private static readonly Dictionary<MyEventsOptions, Func<string, Expression<Func<Event, bool>>>>
            _eventFilters = new ()
            {
                { MyEventsOptions.Host, MyEventsAsMasterFilter },
                { MyEventsOptions.Participant, MyEventsAsParticipantFilter }
            };

        private readonly IEventValidationService _eventValidationService;

        private readonly DbSet<Event> _eventsDbSet;
        private readonly DbSet<EventType> _eventTypesDbSet;
        private readonly DbSet<KudosLog> _kudosLogDbSet;
        private readonly DbSet<KudosType> _kudosTypesDbSet;
        private readonly DbSet<EventParticipant> _eventParticipantsDbSet;
        private readonly DbSet<Office> _officeDbSet;

        public EventListingService(IUnitOfWork2 uow, IEventValidationService eventValidationService)
        {
            _eventValidationService = eventValidationService;
            _eventsDbSet = uow.GetDbSet<Event>();
            _eventTypesDbSet = uow.GetDbSet<EventType>();
            _kudosLogDbSet = uow.GetDbSet<KudosLog>();
            _kudosTypesDbSet = uow.GetDbSet<KudosType>();
            _eventParticipantsDbSet = uow.GetDbSet<EventParticipant>();
            _officeDbSet = uow.GetDbSet<Office>();
        }

        public async Task<EventOptionsDto> GetEventOptionsAsync(Guid eventId, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var eventOptionsDto = await _eventsDbSet
                .Include(e => e.EventOptions)
                .Include(e => e.EventQuestions).ThenInclude(q => q.Options)
                .Where(e => e.Id == eventId && e.OrganizationId == userOrg.OrganizationId)
                .Select(MapOptionsToDto())
                .SingleOrDefaultAsync(cancellationToken);

            _eventValidationService.CheckIfEventExists(eventOptionsDto);

            // A second small query rather than reshaping MapOptionsToDto: that expression is
            // static over Event and has no way to see who is asking.
            eventOptionsDto.MyChosenOptions = await _eventParticipantsDbSet
                .Where(p => p.EventId == eventId && p.ApplicationUserId == userOrg.UserId)
                .SelectMany(p => p.EventOptions.Select(o => o.Id))
                .ToListAsync(cancellationToken);

            return eventOptionsDto;
        }

        public async Task<IEnumerable<EventListItemDto>> GetEventsFilteredAsync(EventFilteredArgsDto filteredArgsDto, UserAndOrganizationDto userOrganization)
        {
            var officeSearchString = OfficeIdToString(filteredArgsDto.OfficeIdParsed);

            var query = _eventsDbSet
                .Include(x => x.EventParticipants)
                .Include(x => x.EventType)
                .Where(e => e.OrganizationId == userOrganization.OrganizationId)
                .Where(EventTypeFilter(filteredArgsDto))
                .Where(EventOfficeFilter(officeSearchString));

            if (filteredArgsDto.StartDate is null || filteredArgsDto.EndDate is null)
            {
                query = query.Where(e => e.EndDate > DateTime.UtcNow);
            }
            else
            {
                _eventValidationService.CheckIfDateRangeExceededLimitOrNull(filteredArgsDto.StartDate, filteredArgsDto.EndDate);
                query = query.Where(FilterByDateInterval(filteredArgsDto));
            }

            var events = query
                .OrderByDescending(e => e.IsPinned)
                .ThenBy(e => e.StartDate)
                .Skip((filteredArgsDto.Page - 1) * filteredArgsDto.PageSize)
                .Take(filteredArgsDto.PageSize)
                .Select(MapEventToListItemDto(userOrganization.UserId));

            return await events.ToListAsync();
        }

        // Feeds the wall's food team ("Pizza Friday") widget: the single-join weekly-reminder
        // event type for the organization, plus the joined event of that type coming up next.
        public async Task<FoodTeamWidgetDto> GetMyFoodTeamAsync(UserAndOrganizationDto userOrg)
        {
            var foodTypeIds = await _eventTypesDbSet
                .Where(type => type.OrganizationId == userOrg.OrganizationId && type.IsSingleJoin && type.SendWeeklyReminders)
                .OrderBy(type => type.Id)
                .Select(type => type.Id)
                .ToListAsync();

            if (foodTypeIds.Count == 0)
            {
                return new FoodTeamWidgetDto();
            }

            var joined = await GetJoinedFoodTeamEventAsync(foodTypeIds, userOrg);

            return new FoodTeamWidgetDto
            {
                // The joined team's own type wins, so the two fields never point at different
                // types when an organization has more than one food event type configured.
                EventTypeId = joined?.EventTypeId ?? foodTypeIds[0],
                JoinedEvent = joined?.Event
            };
        }

        private async Task<(int EventTypeId, FoodTeamEventDto Event)?> GetJoinedFoodTeamEventAsync(List<int> foodTypeIds, UserAndOrganizationDto userOrg)
        {
            var now = DateTime.UtcNow;
            var horizon = now.AddDays(FoodTeamHorizonInDays);

            // EndDate > now keeps an ongoing team and skips one that already finished today,
            // so a second team starting later the same day is the one that surfaces. Only a
            // plain Attending counts: there is no maybe or virtual seat at a food team, and the
            // picks read the same status so a stale row cannot add options to the order.
            var joined = await _eventsDbSet
                .Where(e => e.OrganizationId == userOrg.OrganizationId &&
                            foodTypeIds.Contains(e.EventTypeId) &&
                            e.EndDate > now &&
                            e.CancelledAt == null &&
                            e.StartDate < horizon &&
                            e.EventParticipants.Any(p => p.ApplicationUserId == userOrg.UserId &&
                                                         p.AttendStatus == (int)AttendingStatus.Attending))
                .OrderBy(e => e.StartDate)
                .Select(e => new
                {
                    e.EventTypeId,
                    Event = new FoodTeamEventDto
                    {
                        Id = e.Id,
                        Name = e.Name,
                        Place = e.Place,
                        ImageName = e.ImageName,
                        StartDate = e.StartDate,
                        EndDate = e.EndDate,
                        // Every answer the user gave, question-owned included: the sign-up wizard
                        // is the only way to offer choices now, so filtering those out left the
                        // widget empty for any event created since. Legacy flat options sort
                        // first, then each question's answers in the order the wizard asked them,
                        // which is EventQuestion.Order and not the question's id.
                        SelectedOptions = e.EventParticipants
                            .Where(p => p.ApplicationUserId == userOrg.UserId &&
                                        p.AttendStatus == (int)AttendingStatus.Attending)
                            .SelectMany(p => p.EventOptions)
                            .OrderBy(o => o.QuestionId == null ? 0 : 1)
                            .ThenBy(o => o.Question == null ? 0 : o.Question.Order)
                            .ThenBy(o => o.QuestionId)
                            .ThenBy(o => o.Order)
                            .ThenBy(o => o.Id)
                            .Select(o => o.Option)
                            .ToList()
                    }
                })
                .FirstOrDefaultAsync();

            if (joined is null)
            {
                return null;
            }

            return (joined.EventTypeId, joined.Event);
        }

        public async Task<IPagedList<EventDetailsListItemDto>> GetNotStartedEventsFilteredByTitleAsync(EventReportListingArgsDto reportArgsDto, UserAndOrganizationDto userAndOrganization)
        {
            var allOffices = await _officeDbSet
                .ToDictionaryAsync(office => office.Id, office => office.Name);
            var officesCount = allOffices.Count;
            var typeIdsLength = reportArgsDto.EventTypeIds.Count();
            var officeIdsLength = reportArgsDto.OfficeTypeIds.Count();

            var query = _eventsDbSet
                .Include(e => e.EventParticipants)
                .Include(e => e.EventType)
                .Include(e => e.ResponsibleUser)
                .Where(FilterBySearchArguments(reportArgsDto, userAndOrganization, typeIdsLength, officeIdsLength));

            if (reportArgsDto.StartDate is null || reportArgsDto.EndDate is null)
            {
                query = query.Where(e => e.StartDate > DateTime.UtcNow);
            }
            else
            {
                _eventValidationService.CheckIfDateRangeExceededLimitOrNull(reportArgsDto.StartDate, reportArgsDto.EndDate);
                query = query.Where(FilterByDateInterval(reportArgsDto));
            }

            var events = await query
                .Select(MapEventToReportListEvent())
                .OrderByPropertyNames(reportArgsDto)
                .ToPagedListAsync(reportArgsDto.Page, reportArgsDto.PageSize);

            SetOfficeValuesForEventReportItems(allOffices, officesCount, events);

            return events;
        }

        public async Task<IPagedList<EventVisitedReportDto>> GetEventParticipantVisitedReportEventsAsync(EventParticipantVisitedEventsListingArgsDto visitedArgsDto, UserAndOrganizationDto userOrg)
        {
            var eventTypesLength = visitedArgsDto.EventTypeIds.Count();
            var visitedEvents = await _eventsDbSet
                .Include(e => e.EventParticipants)
                .Where(EventParticipantVisitedReportEventsFilter(visitedArgsDto, userOrg, eventTypesLength))
                .Where(FilterByDateInterval(visitedArgsDto))
                .Select(e => new EventVisitedReportDto
                {
                    Id = e.Id,
                    Name = e.Name,
                    TypeName = e.EventType.Name,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate
                })
                .OrderByPropertyNames(visitedArgsDto)
                .ToPagedListAsync(visitedArgsDto.Page, visitedArgsDto.PageSize);

            return visitedEvents;
        }

        public async Task<IPagedList<EventParticipantReportDto>> GetReportParticipantsAsync(EventParticipantsReportListingArgsDto reportArgsDto, UserAndOrganizationDto userOrg)
        {
            var kudosTypesLength = reportArgsDto.KudosTypeIds.Count();
            var eventTypesLength = reportArgsDto.EventTypeIds.Count();

            var kudosTypeNames = await _kudosTypesDbSet
                .Where(type => reportArgsDto.KudosTypeIds.Contains(type.Id))
                .Select(type => type.Name)
                .ToListAsync();

            return await _eventParticipantsDbSet
                .Include(p => p.ApplicationUser)
                .Where(FilterByVisitedEvent(reportArgsDto, userOrg))
                .Select(EventParticipantToReportParticipant(reportArgsDto, userOrg, kudosTypesLength, eventTypesLength, kudosTypeNames))
                .OrderByPropertyNames(reportArgsDto)
                .ToPagedListAsync(reportArgsDto.Page, reportArgsDto.PageSize);
        }

        public async Task<IPagedList<EventListItemDto>> SearchEventsAsync(EventSearchOptionsDto options, UserAndOrganizationDto userOrg)
        {
            return await _eventsDbSet
                .Include(x => x.EventParticipants)
                .Where(e => e.OrganizationId == userOrg.OrganizationId)
                .Where(SearchTextFilter(options.SearchString))
                .Where(EventTimeFrameFilter(options.View))
                .OrderByDescending(e => e.StartDate)
                .Select(MapEventToListItemDto(userOrg.UserId))
                .ToPagedListAsync(options.Page, options.PageSize);
        }

        public async Task<IEnumerable<EventListItemDto>> GetMyEventsAsync(MyEventsOptionsDto options, UserAndOrganizationDto userOrg, int? officeIdNullable = null)
        {
            var officeSearchString = OfficeIdToString(officeIdNullable);
            var myEventFilter = _eventFilters[options.Filter](userOrg.UserId);
            var events = await _eventsDbSet
                .Include(x => x.EventParticipants)
                .Where(t => t.OrganizationId == userOrg.OrganizationId)
                .Where(SearchFilter(options.SearchString))
                .Where(myEventFilter)
                .Where(EventOfficeFilter(officeSearchString))
                .OrderByDescending(e => e.StartDate)
                .Skip((options.Page - 1) * options.PageSize)
                .Take(options.PageSize)
                .Select(MapEventToListItemDto(userOrg.UserId))
                .ToListAsync();

            var orderedEvents = OrderEvents(events);
            return orderedEvents;
        }

        private Expression<Func<EventParticipant, EventParticipantReportDto>> EventParticipantToReportParticipant(EventParticipantsReportListingArgsDto reportArgsDto, UserAndOrganizationDto userOrg, int kudosTypesLength, int eventTypesLength, List<string> kudosTypeNames)
        {
            return p => new EventParticipantReportDto
            {
                Id = p.ApplicationUser.Id,
                FirstName = p.ApplicationUser.FirstName,
                LastName = p.ApplicationUser.LastName,
                EmploymentDate = p.ApplicationUser.EmploymentDate,
                QualificationLevel = p.ApplicationUser.QualificationLevel.Name,
                JobTitle = p.ApplicationUser.JobPosition.Title,
                ManagerFirstName = p.ApplicationUser.Manager.FirstName,
                ManagerLastName = p.ApplicationUser.Manager.LastName,
                ManagerId = p.ApplicationUser.Manager.Id,
                Projects = p.ApplicationUser.Projects
                                    .Select(pr => new EventProjectReportDto
                                    {
                                        Id = pr.Id,
                                        Name = pr.Name
                                    })
                                    .ToList(),
                Kudos = _kudosLogDbSet
                                    .Where(kudos =>
                                        (kudosTypesLength == 0 || kudosTypeNames.Contains(kudos.KudosTypeName)) &&
                                        (kudos.EmployeeId == p.ApplicationUser.Id) &&
                                        (kudos.Status == KudosStatus.Approved) &&
                                        (kudos.OrganizationId == userOrg.OrganizationId))
                                    .Sum(kudos => kudos.Points),
                VisitedEvents = _eventsDbSet
                                    .Where(FilterByDateInterval(reportArgsDto))
                                    // Due to the EF 6 bug, this expression cannot be exported to a method
                                    .Where(e => e.EventParticipants.Any(participant => participant.ApplicationUserId == p.ApplicationUser.Id &&
                                                                        (participant.AttendStatus == (int)AttendingStatus.Attending ||
                                                                         participant.AttendStatus == (int)AttendingStatus.AttendingVirtually)) &&
                                                e.EndDate < DateTime.UtcNow &&
                                                e.CancelledAt == null &&
                                                e.OrganizationId == userOrg.OrganizationId &&
                                                (eventTypesLength == 0 || reportArgsDto.EventTypeIds.Contains(e.EventType.Id)))
                                    .OrderByDescending(e => e.EndDate)
                                    .Take(EventsConstants.EventReportVisitedEventPreviewCount)
                                    .Select(visited => new EventVisitedReportDto
                                    {
                                        Id = visited.Id,
                                        Name = visited.Name,
                                        TypeName = visited.EventType.Name,
                                        StartDate = visited.StartDate,
                                        EndDate = visited.EndDate
                                    })
                                    .ToList(),
                TotalVisitedEventCount = _eventsDbSet
                                    .Where(FilterByDateInterval(reportArgsDto))
                                    // Due to the EF 6 bug, this expression cannot be exported to a method
                                    .Count(e => e.EventParticipants.Any(participant => participant.ApplicationUserId == p.ApplicationUser.Id &&
                                                                        (participant.AttendStatus == (int)AttendingStatus.Attending ||
                                                                         participant.AttendStatus == (int)AttendingStatus.AttendingVirtually)) &&
                                                e.EndDate < DateTime.UtcNow &&
                                                e.CancelledAt == null &&
                                                e.OrganizationId == userOrg.OrganizationId &&
                                                (eventTypesLength == 0 || reportArgsDto.EventTypeIds.Contains(e.EventType.Id)))
            };
        }

        private static Expression<Func<EventParticipant, bool>> FilterByVisitedEvent(EventParticipantsReportListingArgsDto reportArgsDto, UserAndOrganizationDto userOrg)
        {
            return p => p.EventId == reportArgsDto.EventId &&
                        p.ApplicationUser.OrganizationId == userOrg.OrganizationId &&
                        (p.AttendStatus == (int)AttendingStatus.Attending || p.AttendStatus == (int)AttendingStatus.AttendingVirtually);
        }

        private static Expression<Func<Event, bool>> EventParticipantVisitedReportEventsFilter(EventParticipantVisitedEventsListingArgsDto visitedArgsDto, UserAndOrganizationDto userOrg, int eventTypesLength)
        {
            return e => e.EventParticipants.Any(participant => participant.ApplicationUserId == visitedArgsDto.UserId) &&
                            e.EndDate < DateTime.UtcNow &&
                            e.CancelledAt == null &&
                            e.OrganizationId == userOrg.OrganizationId &&
                            (eventTypesLength == 0 || visitedArgsDto.EventTypeIds.Contains(e.EventType.Id));
        }

        private static Expression<Func<Event, bool>> FilterByDateInterval(IFilterableByDate filterableByDate)
        {
            return FilterByDateInterval(filterableByDate.StartDate.Value, filterableByDate.EndDate.Value);
        }

        private static Expression<Func<Event, bool>> FilterByDateInterval(DateTime startDate, DateTime endDate)
        {
            return e => e.StartDate >= startDate && e.EndDate <= endDate;
        }

        private static Expression<Func<Event, bool>> MyEventsAsMasterFilter(string userId)
        {
            return x => x.ResponsibleUserId == userId;
        }

        private static Expression<Func<Event, bool>> MyEventsAsParticipantFilter(string userId)
        {
            return x => x.EventParticipants.Any(p => p.ApplicationUserId == userId);
        }

        private static IEnumerable<EventListItemDto> OrderEvents(List<EventListItemDto> events)
        {
            var orderedFutureEvents = events
                .Where(e => e.StartDate > DateTime.UtcNow)
                .OrderByDescending(e => e.IsPinned)
                .ThenBy(e => e.StartDate);

            var orderedPastEvents = events
                .Where(e => e.StartDate < DateTime.UtcNow)
                .OrderByDescending(e => e.StartDate);
            return orderedFutureEvents.Concat(orderedPastEvents);
        }

        private static Expression<Func<Event, EventListItemDto>> MapEventToListItemDto(string userId)
        {
            return e => new EventListItemDto
            {
                Id = e.Id,
                ImageName = e.ImageName,
                Offices = new EventOfficesDto { Value = e.Offices },
                MaxParticipants = e.MaxParticipants,
                MaxVirtualParticipants = e.MaxVirtualParticipants,
                IsPinned = e.IsPinned,
                Name = e.Name,
                Place = e.Place,
                StartDate = e.StartDate,
                EndDate = e.EndDate,
                RegistrationDeadlineDate = e.RegistrationDeadline,
                VirtualParticipantsCount = e.EventParticipants.Count(p => p.AttendStatus == (int)AttendingStatus.AttendingVirtually),
                ParticipantsCount = e.EventParticipants.Count(p => p.AttendStatus == (int)AttendingStatus.Attending),
                IsFull = e.EventParticipants.Count(p => p.AttendStatus == (int)AttendingStatus.Attending) >= e.MaxParticipants,
                IsCreator = e.ResponsibleUserId == userId,
                ParticipatingStatus = e.EventParticipants.FirstOrDefault(p => p.ApplicationUserId == userId) != null
                    ? (AttendingStatus)e.EventParticipants.FirstOrDefault(p => p.ApplicationUserId == userId).AttendStatus
                    : AttendingStatus.Idle,
                MaxChoices = e.MaxChoices,
                IsCancelled = e.CancelledAt != null
            };
        }

        private static Expression<Func<Event, EventOptionsDto>> MapOptionsToDto()
        {
            return e => new EventOptionsDto
            {
                MaxOptions = e.MaxChoices,

                // Legacy flat options only. Question options are returned under Questions below;
                // without this filter they appear in both places and the wizard's choices show up
                // as though they were top-level food options.
                Options = e.EventOptions
                    .Where(o => o.QuestionId == null)
                    .Select(o => new EventOptionDto
                    {
                        Id = o.Id,
                        Option = o.Option,
                        Rule = o.Rule
                    })
                    .OrderByDescending(o => o.Rule == OptionRules.Default)
                    .ToList(),

                Questions = e.EventQuestions
                    .OrderBy(q => q.Order)
                    .ThenBy(q => q.Id)
                    .Select(q => new EventQuestionStructureDto
                    {
                        Id = q.Id,
                        Title = q.Title,
                        Order = q.Order,
                        SelectType = q.SelectType,
                        IsRequired = q.IsRequired,
                        ShowIfOptionId = q.ShowIfOptionId,
                        Options = q.Options
                            .OrderBy(o => o.Order)
                            .ThenBy(o => o.Id)
                            .Select(o => new EventQuestionOptionStructureDto
                            {
                                Id = o.Id,
                                Name = o.Option,
                                Order = o.Order,
                                Rule = o.Rule
                            })
                            .ToList()
                    })
                    .ToList()
            };
        }

        private static Expression<Func<Event, bool>> EventTypeFilter(EventFilteredArgsDto filteredArgsDto)
        {
            if (filteredArgsDto.TypeId == EventsConstants.EventMainType)
            {
                return x => x.EventType.IsShownWithMainEvents;
            }

            if (filteredArgsDto.TypeId == EventsConstants.EventAllType ||
                filteredArgsDto.TypeIdParsed == null ||
                filteredArgsDto.TypeIdParsed == 0)
            {
                return x => true;
            }

            return x => x.EventTypeId == filteredArgsDto.TypeIdParsed;
        }

        private static Expression<Func<Event, bool>> EventOfficeFilter(string office)
        {
            if (office == OutsideOffice || office == null)
            {
                return x => true;
            }

            return x => x.Offices.Contains(office) || x.Offices == OutsideOffice;
        }

        private static Expression<Func<Event, bool>> SearchFilter(string searchString)
        {
            if (string.IsNullOrEmpty(searchString))
            {
                return e => true;
            }

            return e => e.Name.Contains(searchString) || e.Place.Contains(searchString);
        }

        private static Expression<Func<Event, bool>> SearchTextFilter(string searchString)
        {
            if (string.IsNullOrEmpty(searchString))
            {
                return e => true;
            }

            return e => e.Name.Contains(searchString)
                || e.Place.Contains(searchString)
                || e.Description.Contains(searchString);
        }

        private static Expression<Func<Event, bool>> EventTimeFrameFilter(EventTimeFrame view)
        {
            var now = DateTime.UtcNow;
            return view switch
            {
                EventTimeFrame.Past => e => e.EndDate < now,
                EventTimeFrame.All => e => true,
                _ => e => e.EndDate >= now,
            };
        }

        private static string OfficeIdToString(int? officeId) => officeId != null ? $@"""{officeId.ToString()}""" : OutsideOffice;

        private static Expression<Func<Event, EventDetailsListItemDto>> MapEventToReportListEvent()
        {
            return e => new EventDetailsListItemDto
            {
                Id = e.Id,
                Name = e.Name,
                StartDate = e.StartDate,
                EndDate = e.EndDate,
                TypeName = e.EventType.Name,
                MaxParticipants = e.MaxParticipants,
                MaxVirtualParticipants = e.MaxVirtualParticipants,
                GoingCount = e.EventParticipants.Count(participant => participant.AttendStatus == (int)AttendingStatus.Attending),
                VirtuallyGoingCount = e.EventParticipants.Count(participant => participant.AttendStatus == (int)AttendingStatus.AttendingVirtually),
                Offices = e.Offices,
                ResponsiblePerson = e.ResponsibleUser.FirstName + " " + e.ResponsibleUser.LastName
            };
        }

        private static Expression<Func<Event, bool>> FilterBySearchArguments(EventReportListingArgsDto reportArgsDto, UserAndOrganizationDto userAndOrganization, int typeIdsLength, int officeIdsLength)
        {
            return e => (!reportArgsDto.ExcludeEmptyEvents || e.EventParticipants.Any()) &&
                (e.OrganizationId == userAndOrganization.OrganizationId) &&
                        (reportArgsDto.SearchString == null || e.Name.Contains(reportArgsDto.SearchString)) &&
                        (typeIdsLength == 0 || reportArgsDto.EventTypeIds.Contains(e.EventTypeId)) &&
                        (officeIdsLength == 0 || reportArgsDto.OfficeTypeIds.Any(c => e.Offices.Contains(c)));
        }

        private static void SetOfficeValuesForEventReportItems(Dictionary<int, string> allOffices, int officesCount, IPagedList<EventDetailsListItemDto> events)
        {
            foreach (var e in events)
            {
                e.OfficeNames = e.OfficeIds
                    .Select(officeId => allOffices.TryGetValue(int.Parse(officeId), out var value) ? value : string.Empty)
                    .Where(name => name != string.Empty);

                e.IsForAllOffices = e.OfficeIds.Count() == officesCount;
            }
        }
    }
}
