using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Constants;
using Shrooms.Premium.DataTransferObjects.Models.Events;
using Shrooms.Premium.Domain.DomainExceptions.Event;
using Shrooms.Premium.Domain.DomainServiceValidators.Events;
using Shrooms.Premium.Domain.Services.Email.Event;
using Shrooms.Premium.Domain.Services.Events.Calendar;
using ISystemClock = Shrooms.Contracts.Infrastructure.ISystemClock;

namespace Shrooms.Premium.Domain.Services.Events.Participation
{
    public class EventParticipationService : IEventParticipationService
    {
        private static readonly SemaphoreSlim _semaphoreSlim = new SemaphoreSlim(1, 1);

        private const string WeekOfYear = "wk";

        private readonly IUnitOfWork2 _uow;

        private readonly DbSet<Event> _eventsDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<EventParticipant> _eventParticipantsDbSet;

        private readonly IRoleService _roleService;
        private readonly ISystemClock _systemClock;
        private readonly IPermissionService _permissionService;
        private readonly IEventValidationService _eventValidationService;
        private readonly IWallService _wallService;
        private readonly IAsyncRunner _asyncRunner;
        private readonly IEventAnswerValidator _eventAnswerValidator;
        private readonly IEventSeatLock _eventSeatLock;

        public EventParticipationService(IUnitOfWork2 uow,
            ISystemClock systemClock,
            IRoleService roleService,
            IPermissionService permissionService,
            IEventValidationService eventValidationService,
            IWallService wallService,
            IAsyncRunner asyncRunner,
            IEventAnswerValidator eventAnswerValidator,
            IEventSeatLock eventSeatLock)
        {
            _uow = uow;
            _eventsDbSet = _uow.GetDbSet<Event>();
            _usersDbSet = _uow.GetDbSet<ApplicationUser>();
            _eventParticipantsDbSet = _uow.GetDbSet<EventParticipant>();

            _systemClock = systemClock;
            _permissionService = permissionService;
            _eventValidationService = eventValidationService;
            _roleService = roleService;
            _wallService = wallService;
            _asyncRunner = asyncRunner;
            _eventAnswerValidator = eventAnswerValidator;
            _eventSeatLock = eventSeatLock;
        }

        public async Task ResetVirtualAttendeesAsync(Event @event, UserAndOrganizationDto userOrg) =>
            await ResetAttendeesAsync(@event, userOrg, AttendingStatus.AttendingVirtually);

        public async Task ResetAttendeesAsync(Event @event, UserAndOrganizationDto userOrg) =>
            await ResetAttendeesAsync(@event, userOrg, AttendingStatus.Attending);

        public async Task ResetAllAttendeesAsync(Guid eventId, UserAndOrganizationDto userOrg) =>
            await ResetAttendeesAsync(eventId, userOrg, null);

        public async Task AddColleagueAsync(EventJoinDto joinDto)
        {
            await JoinAsync(joinDto, true);
        }

        public async Task JoinAsync(EventJoinDto joinDto, bool addedByColleague = false)
        {
            EventJoinValidationDto joinedEvent = null;
            List<EventParticipantFirstTimeJoinDto> firstTimeParticipants = null;
            WaitlistPromotion promotion = null;

            await _semaphoreSlim.WaitAsync();
            try
            {
                await _eventSeatLock.RunAsync(joinDto.EventId, async () =>
                {
                    var eventDto = await GetJoinableEventAsync(joinDto);
                    await ValidateJoinAddPermissionsAsync(joinDto, eventDto, addedByColleague);

                    eventDto.SelectedOptions = GetSelectedOptions(eventDto, joinDto);

                    var waitlisting = ShouldJoinWaitlist(joinDto, eventDto, addedByColleague);
                    ValidateEventBeforeJoin(joinDto, eventDto, waitlisting);

                    if (waitlisting)
                    {
                        joinDto.AttendStatus = AttendingStatus.Waitlisted;
                    }

                    var freesSeat = joinDto.AttendStatus != AttendingStatus.Attending &&
                                    eventDto.Participants.Any(p => joinDto.ParticipantIds.Contains(p.Id) && p.AttendStatus == (int)AttendingStatus.Attending);

                    var users = await GetUsersFromParticipantIdsAsync(joinDto.ParticipantIds);
                    var joined = await AddAllFirstTimeParticipantsAsync(users, joinDto, eventDto);
                    await AddAllChangeStatusParticipantsAsync(joinDto, eventDto);
                    await _uow.SaveChangesAsync(false);

                    if (freesSeat)
                    {
                        promotion = await PromoteFromWaitlistInsideSeatLockAsync(joinDto.EventId, joinDto.OrganizationId);
                    }

                    if (!waitlisting)
                    {
                        joinedEvent = eventDto;
                        firstTimeParticipants = joined;
                    }
                });
            }
            finally
            {
                _semaphoreSlim.Release();
            }

            if (joinedEvent != null)
            {
                NotifyJoinedUsers(joinDto, joinedEvent, firstTimeParticipants);
            }

            NotifyPromotedUsers(promotion);
        }

        private static bool ShouldJoinWaitlist(EventJoinDto joinDto, EventJoinValidationDto eventDto, bool addedByColleague)
        {
            if (!eventDto.HasWaitlist || addedByColleague || joinDto.AttendStatus != AttendingStatus.Attending)
            {
                return false;
            }

            var alreadyAttending = eventDto.Participants.Any(p => p.Id == joinDto.UserId && p.AttendStatus == (int)AttendingStatus.Attending);
            var attendingCount = eventDto.Participants.Count(p => p.AttendStatus == (int)AttendingStatus.Attending);

            return !alreadyAttending && eventDto.MaxParticipants > 0 && attendingCount >= eventDto.MaxParticipants;
        }

        private void NotifyJoinedUsers(EventJoinDto joinDto, EventJoinValidationDto eventDto, List<EventParticipantFirstTimeJoinDto> firstTimeParticipants)
        {
            SendEventInvitations(joinDto, eventDto);

            if (eventDto.SendEmailToManager)
            {
                NotifyManagersAfterJoin(eventDto, firstTimeParticipants);
            }
        }

        private async Task<List<ApplicationUser>> GetUsersFromParticipantIdsAsync(ICollection<string> participantIds)
        {
            var users = await _usersDbSet.Include(user => user.Manager)
                .Where(user => participantIds.Contains(user.Id))
                .ToListAsync();
            _eventValidationService.CheckIfAllParticipantsExist(users, participantIds);
            return users;
        }

        public async Task UpdateAttendStatusAsync(UpdateAttendStatusDto updateAttendStatusDto)
        {
            WaitlistPromotion promotion = null;

            await _eventSeatLock.RunAsync(updateAttendStatusDto.EventId, async () =>
            {
                var @event = await _eventsDbSet
                    .Include(x => x.EventParticipants)
                    .Include(x => x.EventOptions)
                    .Include(x => x.EventQuestions).ThenInclude(q => q.Options)
                    .Include(x => x.EventType)
                    .Where(x => x.Id == updateAttendStatusDto.EventId
                                && x.OrganizationId == updateAttendStatusDto.OrganizationId)
                    .Select(MapEventToJoinValidationDto)
                    .FirstOrDefaultAsync();

                _eventValidationService.CheckIfEventExists(@event);
                _eventValidationService.CheckIfRegistrationDeadlineIsExpired(@event.RegistrationDeadline);
                _eventValidationService.CheckIfAttendStatusIsValid(updateAttendStatusDto.AttendStatus);
                _eventValidationService.CheckIfAttendOptionIsAllowed(updateAttendStatusDto.AttendStatus, @event);

                var participant = await _eventParticipantsDbSet
                    .Include(p => p.EventOptions)
                    .FirstOrDefaultAsync(p => p.EventId == @event.Id && p.ApplicationUserId == updateAttendStatusDto.UserId);

                var wasAttending = participant?.AttendStatus == (int)AttendingStatus.Attending;
                var wasWaitlisted = participant?.AttendStatus == (int)AttendingStatus.Waitlisted;
                var status = ResolveStatusAgainstCapacity(updateAttendStatusDto.AttendStatus, participant, @event);

                await ValidateSingleJoinOnQueueEntryOrExitAsync(@event, updateAttendStatusDto, wasWaitlisted, status);

                var chosenOptionsToSave = ValidateAnswersForStatusChange(updateAttendStatusDto, @event, participant?.EventOptions);

                await AddParticipantWithStatusAsync(updateAttendStatusDto.UserId, status, updateAttendStatusDto.AttendComment, @event, chosenOptionsToSave);

                if (!wasWaitlisted && status == AttendingStatus.Waitlisted)
                {
                    await SubscribeToEventWallAsync(@event.ResponsibleUserId, updateAttendStatusDto.UserId, @event.WallId);
                }

                await _uow.SaveChangesAsync(false);

                if (wasAttending && updateAttendStatusDto.AttendStatus != AttendingStatus.Attending)
                {
                    promotion = await PromoteFromWaitlistInsideSeatLockAsync(updateAttendStatusDto.EventId, updateAttendStatusDto.OrganizationId);
                }
            });

            NotifyPromotedUsers(promotion);
        }

        public async Task PromoteFromWaitlistAsync(Guid eventId, int organizationId)
        {
            WaitlistPromotion promotion = null;

            await _eventSeatLock.RunAsync(eventId, async () =>
            {
                promotion = await PromoteFromWaitlistInsideSeatLockAsync(eventId, organizationId);
            });

            NotifyPromotedUsers(promotion);
        }

        /// <summary>
        /// Must run inside the event's seat lock, together with whatever write freed the seats, so
        /// no concurrent join can take a freed seat ahead of the queue. Notifications are left to
        /// the caller, to be sent once the lock's transaction has committed.
        /// </summary>
        private async Task<WaitlistPromotion> PromoteFromWaitlistInsideSeatLockAsync(Guid eventId, int organizationId)
        {
            var eventDto = await _eventsDbSet
                .Include(x => x.EventParticipants)
                .Include(x => x.EventOptions)
                .Include(x => x.EventQuestions).ThenInclude(q => q.Options)
                .Include(x => x.EventType)
                .Where(x => x.Id == eventId && x.OrganizationId == organizationId)
                .Select(MapEventToJoinValidationDto)
                .FirstOrDefaultAsync();

            // After the deadline a promoted person could no longer leave or change their answer.
            if (eventDto == null ||
                !eventDto.HasWaitlist ||
                _systemClock.UtcNow > eventDto.RegistrationDeadline)
            {
                return null;
            }

            var freeSeats = eventDto.MaxParticipants - eventDto.Participants.Count(p => p.AttendStatus == (int)AttendingStatus.Attending);
            if (freeSeats <= 0)
            {
                return null;
            }

            var queue = await _eventParticipantsDbSet
                .Where(p => p.EventId == eventId && p.AttendStatus == (int)AttendingStatus.Waitlisted)
                .OrderBy(p => p.WaitlistedAt)
                .ThenBy(p => p.Id)
                .ToListAsync();

            eventDto.SelectedOptions = new List<EventOption>();
            var promotedUserIds = new List<string>();

            foreach (var candidate in queue)
            {
                if (freeSeats == 0)
                {
                    break;
                }

                if (!await CanPromoteAsync(eventDto, organizationId, candidate.ApplicationUserId))
                {
                    continue;
                }

                candidate.AttendStatus = (int)AttendingStatus.Attending;
                candidate.WaitlistedAt = null;
                candidate.Modified = _systemClock.UtcNow;
                candidate.ModifiedBy = candidate.ApplicationUserId;

                promotedUserIds.Add(candidate.ApplicationUserId);
                freeSeats--;
            }

            if (promotedUserIds.Count == 0)
            {
                return null;
            }

            await _uow.SaveChangesAsync(false);

            var promotedUsers = eventDto.SendEmailToManager
                ? await GetFirstTimeJoinDtosAsync(promotedUserIds)
                : new List<EventParticipantFirstTimeJoinDto>();

            return new WaitlistPromotion(eventDto, organizationId, promotedUserIds, promotedUsers);
        }

        private async Task<List<EventParticipantFirstTimeJoinDto>> GetFirstTimeJoinDtosAsync(ICollection<string> userIds)
        {
            var users = await _usersDbSet
                .Include(user => user.Manager)
                .Where(user => userIds.Contains(user.Id))
                .ToListAsync();

            return users.Select(ApplicationUserToEventParticipantFirstTimeJoinDto()).ToList();
        }

        /// <summary>A promoted person gets what a joiner gets: the invite and, where the event type asks, the manager email.</summary>
        private void NotifyPromotedUsers(WaitlistPromotion promotion)
        {
            if (promotion == null)
            {
                return;
            }

            // Deferred when the caller is itself inside the seat lock (an event edit), so nothing is
            // sent for a promotion that the edit's transaction then rolls back.
            _eventSeatLock.AfterCommit(() =>
            {
                _asyncRunner.Run<IEventCalendarService>(
                    async calendar => await calendar.SendInvitationAsync(promotion.Event, promotion.UserIds, promotion.OrganizationId),
                    _uow.ConnectionName);

                _asyncRunner.Run<IEventNotificationService>(
                    async notifier => await notifier.NotifyWaitlistPromotedAsync(promotion.Event.Id, promotion.Event.Name, promotion.Event.StartDate, promotion.OrganizationId, promotion.UserIds),
                    _uow.ConnectionName);

                if (promotion.Event.SendEmailToManager)
                {
                    NotifyManagersAfterJoin(promotion.Event, promotion.Users);
                }
            });
        }

        // Known race: promotions in two events hold two different seat locks, so a user queued in
        // two same-week single-join events whose seats free up at the same moment can pass this
        // check in both and get both seats. A shared lock taken here would come after the writes
        // that freed the seat, and so could deadlock with a join or edit of the other event.
        private async Task<bool> CanPromoteAsync(EventJoinValidationDto eventDto, int organizationId, string userId)
        {
            try
            {
                await ValidateSingleJoinForSameTypeEventsAsync(eventDto, organizationId, userId);
                return true;
            }
            catch (EventException exception) when (exception.Message == PremiumErrorCodes.EventCannotJoinMultipleSingleJoinEventsCode)
            {
                return false;
            }
        }

        /// <summary>
        /// A queued user may have joined another single-join event since queueing, and promotion
        /// skips them for it, so taking a free seat straight from the queue must face the rule too.
        /// Queueing faces it as it does in JoinAsync. Maybe or Not going to Going stays unchecked, as before the waitlist.
        /// </summary>
        private async Task ValidateSingleJoinOnQueueEntryOrExitAsync(EventJoinValidationDto eventDto, UpdateAttendStatusDto updateAttendStatusDto, bool wasWaitlisted, AttendingStatus status)
        {
            var takesSeatFromQueue = wasWaitlisted && (status == AttendingStatus.Attending || status == AttendingStatus.AttendingVirtually);
            var joinsQueue = !wasWaitlisted && status == AttendingStatus.Waitlisted;

            if (!takesSeatFromQueue && !joinsQueue)
            {
                return;
            }

            // A waitlist event has no sign-up options, so none can carry the IgnoreSingleJoin rule.
            eventDto.SelectedOptions = new List<EventOption>();
            await ValidateSingleJoinForSameTypeEventsAsync(eventDto, updateAttendStatusDto.OrganizationId, updateAttendStatusDto.UserId);
        }

        private AttendingStatus ResolveStatusAgainstCapacity(AttendingStatus requested, EventParticipant participant, EventJoinValidationDto @event)
        {
            var alreadyAttending = participant?.AttendStatus == (int)AttendingStatus.Attending;
            if (requested != AttendingStatus.Attending || alreadyAttending || @event.MaxParticipants == 0)
            {
                return requested;
            }

            var attendingCount = @event.Participants.Count(p => p.AttendStatus == (int)AttendingStatus.Attending);
            if (attendingCount < @event.MaxParticipants)
            {
                return requested;
            }

            if (!@event.HasWaitlist)
            {
                _eventValidationService.CheckIfEventIsFull(@event.MaxParticipants, attendingCount);
            }

            return AttendingStatus.Waitlisted;
        }

        public async Task DeleteByEventAsync(Guid eventId, string userId)
        {
            var participants = await _eventParticipantsDbSet
                .Where(p => p.EventId == eventId)
                .ToListAsync();

            var timestamp = DateTime.UtcNow;
            foreach (var participant in participants)
            {
                participant.Modified = timestamp;
                participant.ModifiedBy = userId;
            }

            await _uow.SaveChangesAsync(false);

            participants.ForEach(p => _eventParticipantsDbSet.Remove(p));
            await _uow.SaveChangesAsync(false);
        }

        public async Task<IEnumerable<string>> GetParticipantsEmailsIncludingHostAsync(Guid eventId)
        {
            var emailsObj = await _eventsDbSet
                .Include(e => e.EventParticipants)
                .Where(e => e.Id == eventId)
                .Select(e => new
                {
                    Participants = e.EventParticipants.Select(p => p.ApplicationUser.Email),
                    HostEmail = e.ResponsibleUser.Email
                })
                .SingleAsync();

            var result = emailsObj.Participants.ToList();
            if (!result.Contains(emailsObj.HostEmail))
            {
                result.Add(emailsObj.HostEmail);
            }

            return result;
        }

        public async Task<IEnumerable<EventUserSearchResultDto>> SearchForEventJoinAutocompleteAsync(Guid eventId, string searchString, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var searchStringLowerCase = searchString.ToLowerInvariant();
            var participants = await _eventsDbSet
                .Include(e => e.EventParticipants)
                .Where(e =>
                    e.Id == eventId &&
                    e.OrganizationId == userOrg.OrganizationId)
                .SelectMany(e => e.EventParticipants.Select(p => p.ApplicationUserId))
                .ToListAsync(cancellationToken);

            var newUserRole = await _roleService.GetRoleIdByNameAsync(Roles.NewUser, cancellationToken);

#pragma warning disable S1449
            var users = await _usersDbSet
                .Where(u =>
                    u.UserName.ToLower().StartsWith(searchStringLowerCase) ||
                    u.LastName.ToLower().StartsWith(searchStringLowerCase) ||
                    (u.FirstName + " " + u.LastName).ToLower().StartsWith(searchStringLowerCase))
                .Where(u =>
                    !participants.Contains(u.Id) &&
                    u.OrganizationId == userOrg.OrganizationId &&
                    u.Id != userOrg.UserId)
                .Where(_roleService.ExcludeUsersWithRole(newUserRole))
                .OrderBy(u => u.Id)
                .Select(u => new EventUserSearchResultDto
                {
                    Id = u.Id,
                    FullName = u.FirstName + " " + u.LastName
                })
                .ToListAsync(cancellationToken);
#pragma warning restore S1449

            return users;
        }

        public async Task ExpelAsync(Guid eventId, UserAndOrganizationDto userOrg, string userId)
        {
            Event @event = null;
            UserEventAttendStatusChangeEmailDto managerNotice = null;
            WaitlistPromotion promotion = null;

            await _eventSeatLock.RunAsync(eventId, async () =>
            {
                var participant = await GetParticipantAsync(eventId, userOrg.OrganizationId, userId);
                @event = participant.Event;

                var isAdmin = await _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Event);

                _eventValidationService.CheckIfUserHasPermission(userOrg.UserId, @event.ResponsibleUserId, isAdmin);
                _eventValidationService.CheckIfEventEndDateIsExpired(@event.EndDate);

                managerNotice = ManagerNoticeOnRemoval(participant, @event);
                promotion = await RemoveParticipantAndPromoteAsync(participant, @event, userOrg);
            });

            _asyncRunner.Run<IEventNotificationService>(async notifier => await notifier.NotifyRemovedEventParticipantsAsync(@event.Name, @event.Id, userOrg.OrganizationId, new[] { userId }),
                _uow.ConnectionName);

            if (managerNotice != null)
            {
                await NotifyManagerAsync(managerNotice);
            }

            NotifyPromotedUsers(promotion);
        }

        public async Task LeaveAsync(Guid eventId, UserAndOrganizationDto userOrg, string leaveComment)
        {
            UserEventAttendStatusChangeEmailDto managerNotice = null;
            WaitlistPromotion promotion = null;

            await _eventSeatLock.RunAsync(eventId, async () =>
            {
                var participant = await GetParticipantAsync(eventId, userOrg.OrganizationId, userOrg.UserId);
                var @event = participant.Event;

                _eventValidationService.CheckIfRegistrationDeadlineIsExpired(@event.RegistrationDeadline);

                managerNotice = ManagerNoticeOnRemoval(participant, @event);
                promotion = await RemoveParticipantAndPromoteAsync(participant, @event, userOrg);
            });

            if (managerNotice != null)
            {
                await NotifyManagerAsync(managerNotice);
            }

            NotifyPromotedUsers(promotion);
        }

        /// <summary>The manager never heard that a waitlisted person joined, so is not told they left either.</summary>
        private static UserEventAttendStatusChangeEmailDto ManagerNoticeOnRemoval(EventParticipant participant, Event @event) =>
            @event.EventType.SendEmailToManager && participant.AttendStatus != (int)AttendingStatus.Waitlisted
                ? MapToUserEventAttendStatusChangeEmailDto(participant, @event)
                : null;

        private async Task<WaitlistPromotion> RemoveParticipantAndPromoteAsync(EventParticipant participant, Event @event, UserAndOrganizationDto userOrg)
        {
            var freesSeat = participant.AttendStatus == (int)AttendingStatus.Attending;

            await RemoveParticipantAsync(participant, @event, userOrg);

            return freesSeat
                ? await PromoteFromWaitlistInsideSeatLockAsync(@event.Id, userOrg.OrganizationId)
                : null;
        }

        public async Task<IEnumerable<EventParticipantDto>> GetEventParticipantsAsync(Guid eventId, UserAndOrganizationDto userAndOrg)
        {
            var eventParticipants = (await _eventsDbSet
                .Include(e => e.EventParticipants).ThenInclude(x => x.ApplicationUser)
                .Where(e => e.Id == eventId &&
                            e.OrganizationId == userAndOrg.OrganizationId &&
                            e.EventParticipants.Any(p => p.AttendStatus == (int)AttendingStatus.Attending || p.AttendStatus == (int)AttendingStatus.AttendingVirtually))
                .Select(MapEventToParticipantDto())
                .SingleOrDefaultAsync())?.ToList();

            _eventValidationService.CheckIfEventHasParticipants(eventParticipants);
            _eventValidationService.CheckIfEventExists(eventParticipants);

            return eventParticipants;
        }

        public async Task<int> GetMaxParticipantsCountAsync(UserAndOrganizationDto userAndOrganizationDto)
        {
            var newUserRole = await _roleService.GetRoleIdByNameAsync(Roles.NewUser);

            var maxParticipantsCount = await _usersDbSet
                .Where(_roleService.ExcludeUsersWithRole(newUserRole))
                .CountAsync(x => x.OrganizationId == userAndOrganizationDto.OrganizationId);

            return maxParticipantsCount;
        }

        public async Task UpdateSelectedOptionsAsync(EventChangeOptionsDto changeOptionsDto)
        {
            var eventEntity = await _eventsDbSet
                .Include(x => x.EventOptions)
                .Include(x => x.EventQuestions).ThenInclude(q => q.Options)
                .Include(x => x.EventParticipants)
                .Where(x => x.Id == changeOptionsDto.EventId && x.OrganizationId == changeOptionsDto.OrganizationId)
                .Select(MapEventToJoinValidationDto)
                .FirstOrDefaultAsync();

            _eventValidationService.CheckIfEventExists(eventEntity);

            // ReSharper disable once PossibleNullReferenceException
            var submitted = SubmittedOptionIds(changeOptionsDto.ChosenOptions, changeOptionsDto.Answers);

            // Whether the request touches answers is decided by the event's own data, not by which
            // field the ids arrived in: a caller that puts answers in ChosenOptions is still
            // answering, and must face the answer rules.
            var questionOwnedIds = eventEntity.Options
                .Where(option => option.QuestionId != null)
                .Select(option => option.Id)
                .ToHashSet();

            var answersSupplied = changeOptionsDto.Answers != null || submitted.Any(questionOwnedIds.Contains);

            // A flat-options-only payload leaves the stored answers alone. The legacy web client
            // posts exactly that, so replacing the whole selection with it would delete answers it
            // never knew about, and enforcing the stored ones would block a food-choice change the
            // moment a host adds a required question.
            var chosenOptions = answersSupplied
                ? submitted
                : submitted
                    .Concat(await StoredAnswerIdsAsync(changeOptionsDto.EventId, changeOptionsDto.UserId))
                    .Distinct()
                    .ToList();

            eventEntity.SelectedOptions = eventEntity.Options
                .Where(option => chosenOptions.Contains(option.Id))
                .ToList();

            var legacyOptionIds = LegacyOptionIds(eventEntity.Options);
            var legacyChosenCount = chosenOptions.Count(legacyOptionIds.Contains);

            _eventValidationService.CheckIfRegistrationDeadlineIsExpired(eventEntity.RegistrationDeadline);

            _eventValidationService.CheckIfProvidedOptionsAreValid(chosenOptions, eventEntity.SelectedOptions);
            _eventValidationService.CheckIfJoiningNotEnoughChoicesProvided(eventEntity.MaxChoices, legacyChosenCount);
            _eventValidationService.CheckIfJoiningTooManyChoicesProvided(eventEntity.MaxChoices, legacyChosenCount);

            _eventValidationService.CheckIfSingleChoiceSelectedWithRule(
                eventEntity.SelectedOptions.ToList(),
                OptionRules.IgnoreSingleJoin);

            _eventValidationService.CheckIfUserParticipatesInEvent(changeOptionsDto.UserId, eventEntity.Participants);

            // After the capacity and membership rules, so those keep reporting their own codes.
            // Only when the caller actually submitted answers: re-validating stored ones would turn
            // a later tree change into a permanent block on changing options.
            if (answersSupplied)
            {
                _eventAnswerValidator.Validate(eventEntity.Questions, chosenOptions);
            }

            await ValidateSingleJoinForSameTypeEventsAsync(eventEntity, changeOptionsDto.OrganizationId, changeOptionsDto.UserId);

            var participant = await _eventParticipantsDbSet
                .Include(x => x.EventOptions)
                .FirstAsync(p => p.EventId == changeOptionsDto.EventId && p.ApplicationUserId == changeOptionsDto.UserId);

            participant.EventOptions.Clear();
            participant.EventOptions = eventEntity.SelectedOptions;

            await _uow.SaveChangesAsync(changeOptionsDto.UserId);
        }

        /// <summary>
        /// Returns the options to persist, or null to leave the participant's selection untouched.
        /// The flat picks and the answers are replaced independently: each is kept as stored unless
        /// the request carries that half. A status change is not the place to judge answers the
        /// caller did not send, so the answer rules only run against a submitted set.
        /// </summary>
        private ICollection<EventOption> ValidateAnswersForStatusChange(
            UpdateAttendStatusDto updateAttendStatusDto,
            EventJoinValidationDto eventDto,
            ICollection<EventOption> storedOptions)
        {
            var isGoing = updateAttendStatusDto.AttendStatus == AttendingStatus.Attending ||
                          updateAttendStatusDto.AttendStatus == AttendingStatus.AttendingVirtually;

            if (!isGoing)
            {
                return null;
            }

            var submitted = SubmittedOptionIds(updateAttendStatusDto.ChosenOptions, updateAttendStatusDto.Answers);
            var stored = (storedOptions ?? new List<EventOption>()).ToList();

            var questionOwnedIds = eventDto.Options
                .Where(option => option.QuestionId != null)
                .Select(option => option.Id)
                .ToHashSet();

            // Each half of the selection is replaced only if the request carries that half, so a
            // caller sending just answers keeps the participant's flat picks and vice versa.
            // Which half an id belongs to comes from the event, not from the field it arrived in.
            var legacySupplied = updateAttendStatusDto.ChosenOptions?.Any() == true;
            var answersSupplied = updateAttendStatusDto.Answers != null || submitted.Any(questionOwnedIds.Contains);

            if (!legacySupplied && !answersSupplied)
            {
                return null;
            }

            var legacy = legacySupplied
                ? submitted.Where(id => !questionOwnedIds.Contains(id)).ToList()
                : stored.Where(option => option.QuestionId == null).Select(option => option.Id).ToList();

            var answers = answersSupplied
                ? submitted.Where(questionOwnedIds.Contains).ToList()
                : stored.Where(option => option.QuestionId != null).Select(option => option.Id).ToList();

            var chosenOptions = legacy.Concat(answers).Distinct().ToList();

            var selectedOptions = eventDto.Options.Where(option => chosenOptions.Contains(option.Id)).ToList();
            var legacyOptionIds = LegacyOptionIds(eventDto.Options);

            _eventValidationService.CheckIfProvidedOptionsAreValid(chosenOptions, selectedOptions);

            // Upper bound only: CheckIfJoiningNotEnoughChoicesProvided is deliberately not applied,
            // since a Going switch on a legacy food event has never had to carry a food pick.
            _eventValidationService.CheckIfJoiningTooManyChoicesProvided(eventDto.MaxChoices, chosenOptions.Count(legacyOptionIds.Contains));

            _eventValidationService.CheckIfSingleChoiceSelectedWithRule(
                selectedOptions.ToList(),
                OptionRules.IgnoreSingleJoin);

            // Only what the caller actually submitted is judged. Validating stored answers would
            // make a required question added to a live event a permanent block on going: the
            // shipped client sends no answers here and offers no way to supply the missing one.
            if (answersSupplied)
            {
                _eventAnswerValidator.Validate(eventDto.Questions, chosenOptions);
            }

            return selectedOptions;
        }

        private void ValidateEventBeforeJoin(EventJoinDto joinDto, EventJoinValidationDto eventDto, bool waitlisting)
        {
            var chosenOptions = SubmittedOptionIds(joinDto.ChosenOptions, joinDto.Answers);
            var legacyOptionIds = LegacyOptionIds(eventDto.Options);
            var legacyChosenCount = chosenOptions.Count(legacyOptionIds.Contains);

            _eventValidationService.CheckIfRegistrationDeadlineIsExpired(eventDto.RegistrationDeadline);

            _eventValidationService.CheckIfProvidedOptionsAreValid(chosenOptions, eventDto.SelectedOptions);
            _eventValidationService.CheckIfJoiningNotEnoughChoicesProvided(eventDto.MaxChoices, legacyChosenCount);
            _eventValidationService.CheckIfJoiningTooManyChoicesProvided(eventDto.MaxChoices, legacyChosenCount);

            _eventValidationService.CheckIfSingleChoiceSelectedWithRule(
                eventDto.SelectedOptions.ToList(),
                OptionRules.IgnoreSingleJoin);

            _eventValidationService.CheckIfJoinAttendStatusIsValid(joinDto.AttendStatus, eventDto);
            if (!waitlisting)
            {
                _eventValidationService.CheckIfCanJoinEvent(joinDto, eventDto);
            }

            // Last, so "event is full" and the option-count codes are not masked by an answer
            // error. CheckIfProvidedOptionsAreValid above already rejects an unknown option with
            // code 215, which the web client has a message for, so UnknownOption here is a
            // backstop for callers that skip that check.
            _eventAnswerValidator.Validate(eventDto.Questions, chosenOptions);
        }

        private void NotifyManagers(IEnumerable<UserEventAttendStatusChangeEmailDto> userEventAttendStatusChangeEmailDtos)
        {
            foreach (var user in userEventAttendStatusChangeEmailDtos)
            {
                if (user.ManagerEmail == null)
                {
                    continue;
                }

                var notice = user;
                _eventSeatLock.AfterCommit(() => _asyncRunner.Run<IEventNotificationService>(
                    async notifier => await notifier.NotifyManagerAboutEventAsync(notice, false),
                    _uow.ConnectionName));
            }
        }

        private async Task ResetAttendeesAsync(Guid eventId, UserAndOrganizationDto userOrg, AttendingStatus? status)
        {
            var @event = await _eventsDbSet
              .Include(e => e.EventParticipants).ThenInclude(participant => participant.ApplicationUser).ThenInclude(u => u.Manager)
              .Include(e => e.EventOptions)
              .Include(e => e.EventType)
              .SingleOrDefaultAsync(e => e.Id == eventId && e.OrganizationId == userOrg.OrganizationId);

            await ResetAttendeesAsync(@event, userOrg, status);
        }

        private async Task ResetAttendeesAsync(Event @event, UserAndOrganizationDto userOrg, AttendingStatus? status)
        {
            if (!@event.EventParticipants.Any())
            {
                return;
            }

            _eventValidationService.CheckIfEventExists(@event);
            var hasPermission = await _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Event);

            // ReSharper disable once PossibleNullReferenceException
            _eventValidationService.CheckIfUserHasPermission(userOrg.UserId, @event.ResponsibleUserId, hasPermission);
            _eventValidationService.CheckIfEventEndDateIsExpired(@event.EndDate);

            var timestamp = DateTime.UtcNow;
            foreach (var participant in @event.EventParticipants)
            {
                participant.UpdateMetadata(userOrg.UserId, timestamp);
            }

            await _uow.SaveChangesAsync(false);

            if (!@event.EventType.SendEmailToManager)
            {
                await RemoveParticipantsAsync(@event, userOrg, status);
                return;
            }

            var userEventAttendStatusDto = MapEventToUserEventAttendStatusChangeEmailDto(@event).ToList();
            await RemoveParticipantsAsync(@event, userOrg, status);
            NotifyManagers(userEventAttendStatusDto);
        }

        // Resetting the in-person list also clears its queue: leaving the queue behind would have the
        // edit promote it straight into the list the host just emptied.
        private static Func<EventParticipant, bool> FilterParticipantByAttendStatus(AttendingStatus? status) =>
            participant => status == null ||
                           participant.AttendStatus == (int)status.Value ||
                           (status == AttendingStatus.Attending && participant.AttendStatus == (int)AttendingStatus.Waitlisted);

        private void NotifyManagersAfterJoin(
            EventJoinValidationDto eventJoinValidationDto,
            List<EventParticipantFirstTimeJoinDto> firstTimeParticipants)
        {
            foreach (var participant in firstTimeParticipants)
            {
                if (participant.ManagerId == null)
                {
                    continue;
                }

                var userAttendStatusDto = MapToUserEventAttendStatusChangeEmailDto(participant, eventJoinValidationDto);
                _asyncRunner.Run<IEventNotificationService>(
                    async notifier => await notifier.NotifyManagerAboutEventAsync(userAttendStatusDto, true),
                    _uow.ConnectionName);
            }
        }

        private async Task NotifyManagerAsync(UserEventAttendStatusChangeEmailDto userAttendStatusDto)
        {
            var managerEmail = await _usersDbSet
                .Where(user => user.Id == userAttendStatusDto.ManagerId)
                .Select(user => user.Email)
                .FirstOrDefaultAsync();

            if (managerEmail == null)
            {
                return;
            }

            userAttendStatusDto.ManagerEmail = managerEmail;

            _asyncRunner.Run<IEventNotificationService>(
                async notifier => await notifier.NotifyManagerAboutEventAsync(userAttendStatusDto, false),
                _uow.ConnectionName);
        }

        private async Task JoinOrLeaveEventWallAsync(string responsibleUserId, string wallParticipantId, int wallId, UserAndOrganizationDto userOrg)
        {
            if (responsibleUserId == wallParticipantId)
            {
                return;
            }

            await _wallService.JoinOrLeaveWallAsync(wallId, wallParticipantId, wallParticipantId, userOrg.OrganizationId, true);
        }

        // The waitlist adds and removes members idempotently, so the wall stays right whichever way the user reached the queue.
        private async Task SubscribeToEventWallAsync(string responsibleUserId, string userId, int wallId)
        {
            if (responsibleUserId == userId)
            {
                return;
            }

            await _wallService.AddMemberToWallsAsync(userId, new List<int> { wallId });
        }

        private async Task LeaveEventWallAsync(EventParticipant participant, Event @event, UserAndOrganizationDto userOrg)
        {
            if (participant.AttendStatus != (int)AttendingStatus.Waitlisted)
            {
                await JoinOrLeaveEventWallAsync(@event.ResponsibleUserId, participant.ApplicationUserId, @event.WallId, userOrg);
                return;
            }

            if (@event.ResponsibleUserId != participant.ApplicationUserId)
            {
                await _wallService.RemoveMemberFromWallAsync(participant.ApplicationUserId, @event.WallId);
            }
        }

        private async Task RemoveParticipantAsync(EventParticipant participant, Event @event, UserAndOrganizationDto userOrg)
        {
            var timestamp = DateTime.UtcNow;

            participant.UpdateMetadata(userOrg.UserId, timestamp);

            await _uow.SaveChangesAsync(false);

            await LeaveEventWallAsync(participant, @event, userOrg);

            _eventParticipantsDbSet.Remove(participant);

            await _uow.SaveChangesAsync(false);
        }

        private async Task RemoveParticipantsAsync(Event @event, UserAndOrganizationDto userOrg, AttendingStatus? status)
        {
            // Materialized: the notice is sent after the commit, by which time the rows are gone.
            var filteredParticipants = @event.EventParticipants.Where(FilterParticipantByAttendStatus(status)).ToList();
            var filteredParticipantIds = filteredParticipants.Select(participant => participant.ApplicationUserId).ToList();

            await RemoveParticipantsFromEventWallAsync(@event, userOrg, filteredParticipants);
            _eventParticipantsDbSet.RemoveRange(filteredParticipants);
            await _uow.SaveChangesAsync(false);

            NotifyRemovedParticipants(@event, userOrg, filteredParticipantIds);
        }

        private async Task RemoveParticipantsFromEventWallAsync(Event @event, UserAndOrganizationDto userOrg, IEnumerable<EventParticipant> filteredParticipants)
        {
            foreach (var participant in filteredParticipants)
            {
                await LeaveEventWallAsync(participant, @event, userOrg);
            }
        }

        private void NotifyRemovedParticipants(Event @event, UserAndOrganizationDto userOrg, IEnumerable<string> filteredParticipantIds)
        {
            _eventSeatLock.AfterCommit(() => _asyncRunner.Run<IEventNotificationService>(async notifier =>
                            await notifier.NotifyRemovedEventParticipantsAsync(@event.Name, @event.Id, userOrg.OrganizationId, filteredParticipantIds),
                            _uow.ConnectionName));
        }

        private async Task<EventParticipant> GetParticipantAsync(Guid eventId, int userOrg, string userId)
        {
            var participant = await _eventParticipantsDbSet
                .Include(p => p.Event)
                .Include(p => p.Event.EventType)
                .Include(p => p.EventOptions)
                .Include(p => p.ApplicationUser)
                .SingleOrDefaultAsync(p => p.EventId == eventId &&
                                           p.Event.OrganizationId == userOrg &&
                                           p.ApplicationUserId == userId);

            _eventValidationService.CheckIfEventExists(participant);
            _eventValidationService.CheckIfParticipantExists(participant);

            return participant;
        }

        private static Expression<Func<Event, IEnumerable<EventParticipantDto>>> MapEventToParticipantDto()
        {
            // Declining does not clear a participant's picks (ValidateAnswersForStatusChange returns
            // null for any non-going status, which means "leave the selection alone"), so without
            // this the sheet caters for people who dropped out. Waitlisted people have no seat yet,
            // so they stay off the sheet too. Only these are excluded: someone still deciding
            // belongs on the roster, and over-ordering for them beats missing them.
            return e => e.EventParticipants
                .Where(p => p.AttendStatus != (int)AttendingStatus.NotAttending
                            && p.AttendStatus != (int)AttendingStatus.Waitlisted)
                .Select(p => new EventParticipantDto
                {
                    FirstName = string.IsNullOrEmpty(p.ApplicationUser.FirstName)
                        ? BusinessLayerConstants.DeletedUserFirstName
                        : p.ApplicationUser.FirstName,

                    LastName = string.IsNullOrEmpty(p.ApplicationUser.LastName)
                        ? BusinessLayerConstants.DeletedUserLastName
                        : p.ApplicationUser.LastName,

                    Choices = p.EventOptions.Select(o => new EventParticipantChoiceDto
                    {
                        OptionId = o.Id,
                        QuestionOrder = o.Question == null ? null : (int?)o.Question.Order,
                        Option = o.Option,
                        Order = o.Order
                    })
                });
        }

        private static UserEventAttendStatusChangeEmailDto MapToUserEventAttendStatusChangeEmailDto(
            EventParticipantFirstTimeJoinDto firstTimeParticipant,
            EventJoinValidationDto eventJoinValidationDto)
        {
            return new UserEventAttendStatusChangeEmailDto
            {
                FirstName = firstTimeParticipant.FirstName,
                LastName = firstTimeParticipant.LastName,
                ManagerEmail = firstTimeParticipant.ManagerEmail,
                ManagerId = firstTimeParticipant.ManagerId,
                EventName = eventJoinValidationDto.Name,
                EventId = eventJoinValidationDto.Id,
                OrganizationId = firstTimeParticipant.OrganizationId,
                EventStartDate = eventJoinValidationDto.StartDate,
                EventEndDate = eventJoinValidationDto.EndDate
            };
        }

        private static UserEventAttendStatusChangeEmailDto MapToUserEventAttendStatusChangeEmailDto(EventParticipant participant, Event @event)
        {
            return new UserEventAttendStatusChangeEmailDto
            {
                FirstName = participant.ApplicationUser.FirstName,
                LastName = participant.ApplicationUser.LastName,
                OrganizationId = participant.ApplicationUser.OrganizationId,
                EventName = @event.Name,
                EventId = @event.Id,
                EventStartDate = @event.StartDate,
                EventEndDate = @event.EndDate,
                ManagerId = participant.ApplicationUser.ManagerId
            };
        }

        private static IEnumerable<UserEventAttendStatusChangeEmailDto> MapEventToUserEventAttendStatusChangeEmailDto(Event @event)
        {
            // The manager never heard that a waitlisted person joined, so is not told they were removed either.
            return @event.EventParticipants
                .Where(participant => participant.AttendStatus != (int)AttendingStatus.Waitlisted)
                .Select(participant => new UserEventAttendStatusChangeEmailDto
            {
                FirstName = participant.ApplicationUser.FirstName,
                LastName = participant.ApplicationUser.LastName,
                OrganizationId = participant.ApplicationUser.OrganizationId,
                EventName = @event.Name,
                EventEndDate = @event.EndDate,
                EventStartDate = @event.StartDate,
                ManagerEmail = participant.ApplicationUser.Manager?.Email,
                ManagerId = participant.ApplicationUser.ManagerId
            });
        }

        private static Expression<Func<Event, EventJoinValidationDto>> MapEventToJoinValidationDto =>
            e => new EventJoinValidationDto
            {
                Participants = e.EventParticipants
                    .Where(x => x.AttendStatus == (int)AttendingStatus.Attending ||
                                x.AttendStatus == (int)AttendingStatus.AttendingVirtually)
                    .Select(x => new EventParticipantAttendDto
                    {
                        Id = x.ApplicationUserId,
                        AttendStatus = x.AttendStatus
                    })
                    .ToList(),
                MaxParticipants = e.MaxParticipants,
                MaxVirtualParticipants = e.MaxVirtualParticipants,
                StartDate = e.StartDate,
                MaxChoices = e.MaxChoices,
                Id = e.Id,
                Options = e.EventOptions,
                Questions = e.EventQuestions
                    .OrderBy(q => q.Order)
                    .ThenBy(q => q.Id)
                    .Select(q => new ResolvedEventQuestionDto
                    {
                        QuestionId = q.Id,
                        Order = q.Order,
                        SelectType = q.SelectType,
                        IsRequired = q.IsRequired,
                        ShowIfOptionId = q.ShowIfOptionId,
                        OptionIds = q.Options.Select(o => o.Id).ToList()
                    })
                    .ToList(),
                IsSingleJoin = e.EventType.IsSingleJoin,
                EventTypeId = e.EventTypeId,
                SingleJoinGroupName = e.EventType.SingleJoinGroupName,
                Name = e.Name,
                EndDate = e.EndDate,
                Description = e.Description,
                AllowMaybeGoing = e.AllowMaybeGoing,
                AllowNotGoing = e.AllowNotGoing,
                HasWaitlist = e.HasWaitlist,
                Location = e.Place,
                RegistrationDeadline = e.RegistrationDeadline,
                ResponsibleUserId = e.ResponsibleUserId,
                WallId = e.WallId,
                SendEmailToManager = e.EventType.SendEmailToManager
            };

        private async Task ValidateSingleJoinForSameTypeEventsAsync(EventJoinValidationDto validationDto, int orgId, string userId)
        {
            if (validationDto.SelectedOptions.Any(option => option.Rule == OptionRules.IgnoreSingleJoin) ||
                !validationDto.IsSingleJoin)
            {
                return;
            }

            var refDate = validationDto.StartDate;
            var startOfRefWeek = refDate.Date.AddDays(-(int)refDate.DayOfWeek);
            var endOfRefWeek = startOfRefWeek.AddDays(7);

            var query = _eventsDbSet
                .Include(e => e.EventParticipants).ThenInclude(x => x.EventOptions)
                .Include(e => e.EventType)
                .Where(e =>
                    e.OrganizationId == orgId &&
                    e.Id != validationDto.Id &&
                    e.StartDate >= startOfRefWeek && e.StartDate < endOfRefWeek &&
                    e.StartDate.Year == validationDto.StartDate.Year &&
                    e.EventParticipants.Any(p => p.ApplicationUserId == userId &&
                                                 (p.AttendStatus == (int)AttendingStatus.Attending ||
                                                  p.AttendStatus == (int)AttendingStatus.AttendingVirtually)));

            query = string.IsNullOrEmpty(validationDto.SingleJoinGroupName)
                ? query.Where(x => x.EventType.Id == validationDto.EventTypeId)
                : query.Where(x => x.EventType.SingleJoinGroupName == validationDto.SingleJoinGroupName);

            var anyEventsAlreadyJoined = await query.AnyAsync(x => !x.EventParticipants.Any(y =>
                y.ApplicationUserId == userId &&
                y.EventOptions.Any(z => z.Rule == OptionRules.IgnoreSingleJoin)));

            _eventValidationService.CheckIfUserExistsInOtherSingleJoinEvent(anyEventsAlreadyJoined);
        }

        private async Task<bool> CreateParticipantAsync(string userId, Guid eventId, ICollection<EventOption> eventOptions, AttendingStatus status)
        {
            var timeStamp = _systemClock.UtcNow;
            var participant = await _eventParticipantsDbSet
                .Include(x => x.EventOptions)
                .FirstOrDefaultAsync(p => p.EventId == eventId && p.ApplicationUserId == userId);

            if (participant == null)
            {
                var newParticipant = new EventParticipant
                {
                    ApplicationUserId = userId,
                    Created = timeStamp,
                    CreatedBy = userId,
                    EventId = eventId,
                    Modified = timeStamp,
                    ModifiedBy = userId,
                    EventOptions = eventOptions,
                    AttendComment = string.Empty,
                    AttendStatus = (int)status,
                    WaitlistedAt = status == AttendingStatus.Waitlisted ? timeStamp : (DateTime?)null
                };
                _eventParticipantsDbSet.Add(newParticipant);
                return false;
            }

            var wasWaitlisted = participant.AttendStatus == (int)AttendingStatus.Waitlisted;
            participant.Modified = timeStamp;
            participant.ModifiedBy = userId;
            participant.EventOptions = eventOptions;
            participant.AttendStatus = (int)status;
            participant.AttendComment = string.Empty;
            participant.WaitlistedAt = status == AttendingStatus.Waitlisted
                ? (wasWaitlisted ? participant.WaitlistedAt : timeStamp)
                : null;

            return wasWaitlisted;
        }

        /// <summary>Null <paramref name="chosenOptions"/> leaves the participant's selection untouched.</summary>
        private async Task AddParticipantWithStatusAsync(string userId, AttendingStatus status, string attendComment, EventJoinValidationDto eventDto, ICollection<EventOption> chosenOptions = null)
        {
            var timeStamp = _systemClock.UtcNow;
            var participant = await _eventParticipantsDbSet
                .Include(p => p.EventOptions)
                .FirstOrDefaultAsync(p => p.EventId == eventDto.Id && p.ApplicationUserId == userId);

            if (participant != null)
            {
                var wasWaitlisted = participant.AttendStatus == (int)AttendingStatus.Waitlisted;
                participant.AttendStatus = (int)status;
                participant.AttendComment = attendComment;
                participant.Modified = timeStamp;
                participant.ModifiedBy = userId;
                participant.WaitlistedAt = status == AttendingStatus.Waitlisted
                    ? (wasWaitlisted ? participant.WaitlistedAt : timeStamp)
                    : null;

                if (chosenOptions != null)
                {
                    participant.EventOptions?.Clear();
                    participant.EventOptions = chosenOptions;
                }
            }
            else
            {
                var newParticipant = new EventParticipant
                {
                    ApplicationUserId = userId,
                    Created = timeStamp,
                    CreatedBy = userId,
                    EventId = eventDto.Id,
                    Modified = timeStamp,
                    ModifiedBy = userId,
                    AttendComment = attendComment,
                    AttendStatus = (int)status,
                    WaitlistedAt = status == AttendingStatus.Waitlisted ? timeStamp : (DateTime?)null,
                    EventOptions = chosenOptions ?? new List<EventOption>()
                };

                _eventParticipantsDbSet.Add(newParticipant);
            }
        }

        private async Task<EventJoinValidationDto> GetJoinableEventAsync(EventJoinDto joinDto)
        {
            var eventDto = await _eventsDbSet
                .Include(x => x.EventParticipants)
                .Include(x => x.EventOptions)
                .Include(x => x.EventQuestions).ThenInclude(q => q.Options)
                .Include(x => x.EventType)
                .Where(x => x.Id == joinDto.EventId && x.OrganizationId == joinDto.OrganizationId)
                .Select(MapEventToJoinValidationDto)
                .FirstOrDefaultAsync();
            _eventValidationService.CheckIfEventExists(eventDto);

            return eventDto;
        }

        private async Task ValidateJoinAddPermissionsAsync(EventJoinDto joinDto, EventJoinValidationDto eventDto, bool addedByColleague)
        {
            if (!addedByColleague)
            {
                return;
            }

            var hasPermission = await _permissionService.UserHasPermissionAsync(joinDto, AdministrationPermissions.Event);
            _eventValidationService.CheckIfUserHasPermission(joinDto.UserId, eventDto.ResponsibleUserId, hasPermission);
        }

        private List<EventOption> GetSelectedOptions(EventJoinValidationDto validationDto, EventJoinDto joinDto)
        {
            var submitted = SubmittedOptionIds(joinDto.ChosenOptions, joinDto.Answers);

            return validationDto.Options.Where(option => submitted.Contains(option.Id)).ToList();
        }

        // The two id kinds travel in separate fields, but every rule downstream partitions them by
        // the event's own QuestionId, so a caller that lumps them together still behaves.
        private static List<int> SubmittedOptionIds(IEnumerable<int> chosenOptions, IEnumerable<int> answers)
        {
            return (chosenOptions ?? Enumerable.Empty<int>())
                .Concat(answers ?? Enumerable.Empty<int>())
                .Distinct()
                .ToList();
        }

        private async Task<List<int>> StoredAnswerIdsAsync(Guid eventId, string userId)
        {
            return await _eventParticipantsDbSet
                .Where(participant => participant.EventId == eventId && participant.ApplicationUserId == userId)
                .SelectMany(participant => participant.EventOptions
                    .Where(option => option.QuestionId != null)
                    .Select(option => option.Id))
                .ToListAsync();
        }

        // MaxChoices is derived from flat options only (see EventService.FindOutMaxChoices), so a
        // question-only event has MaxChoices == 0. Counting answers against it rejects every valid
        // submission. Question answers are bounded by EventAnswerValidator instead.
        private static List<int> LegacyOptionIds(ICollection<EventOption> allOptions)
        {
            return allOptions
                .Where(option => option.QuestionId == null)
                .Select(option => option.Id)
                .ToList();
        }

        private void SendEventInvitations(EventJoinDto joinDto, EventJoinValidationDto eventDto) =>
            _asyncRunner.Run<IEventCalendarService>(async notifier =>
                await notifier.SendInvitationAsync(eventDto, joinDto.ParticipantIds, joinDto.OrganizationId), _uow.ConnectionName);

        private async Task<List<EventParticipantFirstTimeJoinDto>> AddAllFirstTimeParticipantsAsync(List<ApplicationUser> users, EventJoinDto joinDto, EventJoinValidationDto eventDto)
        {
            var firstTimeJoinParticipantIds = joinDto.ParticipantIds.Where(id => !eventDto.Participants.Any(participant => participant.Id == id));
            await AddParticipantsAsync(firstTimeJoinParticipantIds, eventDto, joinDto);

            return users.Where(user => firstTimeJoinParticipantIds.Contains(user.Id))
                .Select(ApplicationUserToEventParticipantFirstTimeJoinDto())
                .ToList();
        }

        private async Task AddAllChangeStatusParticipantsAsync(EventJoinDto joinDto, EventJoinValidationDto eventDto)
        {
            var attendStatusChangeParticipantIds = joinDto.ParticipantIds.Where(id => eventDto.Participants.Any(participant => participant.Id == id));
            await AddChangedStatusParticipantsAsync(attendStatusChangeParticipantIds, eventDto, joinDto);
        }

        private static Func<ApplicationUser, EventParticipantFirstTimeJoinDto> ApplicationUserToEventParticipantFirstTimeJoinDto()
        {
            return user => new EventParticipantFirstTimeJoinDto
            {
                Id = user.Id,
                Email = user.Email,
                ManagerId = user.ManagerId,
                ManagerEmail = user.Manager?.Email,
                OrganizationId = user.OrganizationId,
                FirstName = user.FirstName,
                LastName = user.LastName
            };
        }

        private async Task AddChangedStatusParticipantsAsync(IEnumerable<string> attendStatusChangeParticipantIds, EventJoinValidationDto eventDto, EventJoinDto joinDto)
        {
            foreach (var userId in attendStatusChangeParticipantIds)
            {
                await AddParticipantAsync(eventDto, joinDto, userId);
            }
        }

        private async Task AddParticipantsAsync(IEnumerable<string> firstTimeJoinParticipantIds, EventJoinValidationDto eventDto, EventJoinDto joinDto)
        {
            foreach (var userId in firstTimeJoinParticipantIds)
            {
                await ValidateSingleJoinForSameTypeEventsAsync(eventDto, joinDto.OrganizationId, userId);
                await AddParticipantAsync(eventDto, joinDto, userId);
            }
        }

        private async Task AddParticipantAsync(EventJoinValidationDto eventDto, EventJoinDto joinDto, string userId)
        {
            var wasWaitlisted = await CreateParticipantAsync(userId, eventDto.Id, eventDto.SelectedOptions, joinDto.AttendStatus);

            if (wasWaitlisted || joinDto.AttendStatus == AttendingStatus.Waitlisted)
            {
                await SubscribeToEventWallAsync(eventDto.ResponsibleUserId, userId, eventDto.WallId);
                return;
            }

            await JoinOrLeaveEventWallAsync(eventDto.ResponsibleUserId, userId, eventDto.WallId, joinDto);
        }

        private sealed class WaitlistPromotion
        {
            public WaitlistPromotion(EventJoinValidationDto @event, int organizationId, List<string> userIds, List<EventParticipantFirstTimeJoinDto> users)
            {
                Event = @event;
                OrganizationId = organizationId;
                UserIds = userIds;
                Users = users;
            }

            public EventJoinValidationDto Event { get; }

            public int OrganizationId { get; }

            public List<string> UserIds { get; }

            public List<EventParticipantFirstTimeJoinDto> Users { get; }
        }
    }
}
