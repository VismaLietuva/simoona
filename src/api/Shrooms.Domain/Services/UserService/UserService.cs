using Microsoft.EntityFrameworkCore;
﻿using Microsoft.AspNetCore.Identity;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Users;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.DataLayer.EntityModels.Models.Seats;
using Shrooms.Domain.Extensions;
using Shrooms.Domain.Services.Roles;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using TimeZoneConverter;
using ConstantsRoles = Shrooms.Contracts.Constants.Roles;
using WallModel = Shrooms.DataLayer.EntityModels.Models.Multiwall.Wall;

namespace Shrooms.Domain.Services.UserService
{
    public class UserService : IUserService
    {
        private readonly DbSet<ApplicationRole> _rolesDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<WallMember> _wallMembersDbSet;
        private readonly DbSet<WallModerator> _wallModeratorsDbSet;
        private readonly DbSet<WallModel> _wallDbSet;
        private readonly DbSet<IdentityUserRole<string>> _userRolesDbSet;
        private readonly DbSet<Seat> _seatsDbSet;
        private readonly DbSet<SeatReservation> _seatReservationsDbSet;
        private readonly DbSet<SeatRelease> _seatReleasesDbSet;

        private readonly IUnitOfWork2 _uow;
        private readonly ShroomsUserManager _userManager;
        private readonly IRoleService _roleService;

        public UserService(IUnitOfWork2 uow, ShroomsUserManager userManager, IRoleService roleService)
        {
            _rolesDbSet = uow.GetDbSet<ApplicationRole>();
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _wallModeratorsDbSet = uow.GetDbSet<WallModerator>();
            _wallMembersDbSet = uow.GetDbSet<WallMember>();
            _wallDbSet = uow.GetDbSet<WallModel>();
            _userRolesDbSet = uow.GetDbSet<IdentityUserRole<string>>();
            _seatsDbSet = uow.GetDbSet<Seat>();
            _seatReservationsDbSet = uow.GetDbSet<SeatReservation>();
            _seatReleasesDbSet = uow.GetDbSet<SeatRelease>();

            _uow = uow;
            _userManager = userManager;
            _roleService = roleService;
        }

        public async Task ChangeUserLocalizationSettingsAsync(ChangeUserLocalizationSettingsDto settingsDto)
        {
            var user = await _usersDbSet
                .Include(u => u.Settings)
                .FirstAsync(u => u.Id == settingsDto.UserId && u.OrganizationId == settingsDto.OrganizationId);

            var culture = CultureInfo
                .GetCultures(CultureTypes.SpecificCultures)
                .FirstOrDefault(c => c.Name == settingsDto.LanguageCode);

            if (culture == null)
            {
                throw new ValidationException(ErrorCodes.CultureUnsupported, "Unsupported culture");
            }

            var isLanguageSupported = BusinessLayerConstants.SupportedLanguages.Any(x => x.LCID == culture.LCID);
            if (!isLanguageSupported)
            {
                throw new ValidationException(ErrorCodes.CultureUnsupported, "Unsupported culture");
            }

            var isTimezoneValid = TimeZoneInfo.GetSystemTimeZones().Any(tz => tz.Id == settingsDto.TimeZoneId);
            if (!isTimezoneValid)
            {
                throw new ValidationException(ErrorCodes.TimezoneUnsupported, "Unsupported timezone");
            }

            var settings = user.GetOrCreateSettings();
            settings.TimeZone = settingsDto.TimeZoneId;
            settings.CultureCode = culture.Name;

            await _uow.SaveUserSettingsAsync(settingsDto.UserId);
        }

        public async Task ChangeUserNotificationSettingsAsync(UserNotificationsSettingsDto settingsDto, UserAndOrganizationDto userOrg)
        {
            var settings = await _usersDbSet
                .Where(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId)
                .Select(u => u.NotificationsSettings)
                .FirstOrDefaultAsync();

            if (settings == null)
            {
                settings = new NotificationsSettings
                {
                    OrganizationId = userOrg.OrganizationId
                };
                var user = await _usersDbSet.FirstAsync(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId);
                user.NotificationsSettings = settings;
            }

            settings.ModifiedBy = userOrg.UserId;
            settings.EventsAppNotifications = settingsDto.EventsAppNotifications;
            settings.EventsEmailNotifications = settingsDto.EventsEmailNotifications;
            settings.EventWeeklyReminderAppNotifications = settingsDto.EventWeeklyReminderAppNotifications;
            settings.EventWeeklyReminderEmailNotifications = settingsDto.EventWeeklyReminderEmailNotifications;
            settings.ProjectsAppNotifications = settingsDto.ProjectsAppNotifications;
            settings.ProjectsEmailNotifications = settingsDto.ProjectsEmailNotifications;
            settings.MyPostsAppNotifications = settingsDto.MyPostsAppNotifications;
            settings.MyPostsEmailNotifications = settingsDto.MyPostsEmailNotifications;
            settings.FollowingPostsAppNotifications = settingsDto.FollowingPostsAppNotifications;
            settings.FollowingPostsEmailNotifications = settingsDto.FollowingPostsEmailNotifications;
            settings.MentionEmailNotifications = settingsDto.MentionEmailNotifications;
            settings.CreatedLotteryEmailNotifications = settingsDto.CreatedLotteryEmailNotifications;
            settings.VacationsAppNotifications = settingsDto.VacationsAppNotifications;
            settings.OvertimeAppNotifications = settingsDto.OvertimeAppNotifications;

            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<LocalizationSettingsDto> GetUserLocalizationSettingsAsync(UserAndOrganizationDto userOrg)
        {
            var userSettings = await _usersDbSet
                .Where(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId)
                .Select(u => new { u.Settings.CultureCode, u.Settings.TimeZone })
                .FirstAsync();

            var userCulture = CultureInfo.GetCultureInfo(userSettings.CultureCode ?? BusinessLayerConstants.DefaultCulture);

            // The list below holds the host's own ids, which are IANA ids on Linux, while the
            // default is a Windows id: resolve it to the id this host lists it under.
            var selectedTimeZoneId = userSettings.TimeZone ?? TZConvert.GetTimeZoneInfo(DataLayerConstants.DefaultTimeZone).Id;

            var settingsDto = new LocalizationSettingsDto
            {
                Languages = BusinessLayerConstants.SupportedLanguages
                    .Select(c => new LanguageDto { DisplayName = c.DisplayName, Name = c.Name, IsSelected = userCulture.LCID == c.LCID })
                    .OrderBy(l => l.DisplayName)
                    .ToList(),

                TimeZones = TimeZoneInfo.GetSystemTimeZones()
                    .Select(tz => new TimeZoneDto
                    {
                        Id = tz.Id,
                        DisplayName = tz.DisplayName,
                        IsSelected = string.Equals(tz.Id, selectedTimeZoneId, StringComparison.InvariantCultureIgnoreCase)
                    })
                    .ToList()
            };

            return settingsDto;
        }

        public async Task DeleteAsync(string userToDelete, UserAndOrganizationDto userOrg)
        {
            var user = await _usersDbSet
                .SingleAsync(u => u.Id == userToDelete && u.OrganizationId == userOrg.OrganizationId);

            // Saves the shared context itself, so it runs before the changes that must be saved with the deletion.
            await _userManager.RemoveLoginsAsync(userToDelete);

            ClearUserKudos(user);
            await UnassignUserFromWallsAsync(userToDelete, userOrg.OrganizationId);
            await FreeUserSeatsAsync(userToDelete, userOrg.OrganizationId);

            user.Deactivated = DateTime.UtcNow;
            user.DeactivatedBy = userOrg.UserId;
            _usersDbSet.Remove(user);

            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<IEnumerable<string>> GetWallUserAppNotificationEnabledIdsAsync(string posterId, int wallId)
        {
            var newUserAndExternalRoles = await _rolesDbSet
                .Where(r => r.Name == Contracts.Constants.Roles.NewUser ||
                            r.Name == Contracts.Constants.Roles.External)
                .ToListAsync();

            var newUserRoleId = newUserAndExternalRoles.First(r => r.Name == Contracts.Constants.Roles.NewUser).Id;
            var externalRoleId = newUserAndExternalRoles.First(r => r.Name == Contracts.Constants.Roles.External).Id;

            var wall = await _wallDbSet.SingleAsync(w => w.Id == wallId);

            // EF Core doesn't have ApplicationUser.Roles navigation property, need to join with IdentityUserRole
            var userAppNotificationEnabledIdsQuery = from u in _usersDbSet
                .Include(u => u.WallUsers)
                where u.WallUsers.Any(x => x.WallId == wall.Id && x.AppNotificationsEnabled) &&
                      u.Id != posterId &&
                      !_userRolesDbSet.Any(ur => ur.UserId == u.Id && ur.RoleId == newUserRoleId)
                select u;

            // Apply external role filter inline (ExternalRoleFilter can't use navigation properties in EF Core)
            if (wall.Type != WallType.Events)
            {
                userAppNotificationEnabledIdsQuery = userAppNotificationEnabledIdsQuery
                    .Where(u => !_userRolesDbSet.Any(ur => ur.UserId == u.Id && ur.RoleId == externalRoleId));
            }

            var userAppNotificationEnabledIds = await userAppNotificationEnabledIdsQuery
                .Select(u => u.Id)
                .Distinct()
                .ToListAsync();

            return userAppNotificationEnabledIds;
        }

        public async Task<IEnumerable<UserAutoCompleteDto>> GetUsersForAutocompleteAsync(string s, bool includeSelf, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var newUserRoleId = await _roleService.GetRoleIdByNameAsync(ConstantsRoles.NewUser, cancellationToken);

            var users = await _usersDbSet
                .Where(user => (user.UserName.StartsWith(s) ||
                               user.Email.StartsWith(s) ||
                               (user.FirstName + " " + user.LastName).StartsWith(s) ||
                               user.LastName.StartsWith(s)) &&
                               (includeSelf || userOrg.UserId != user.Id))
                .Where(_roleService.ExcludeUsersWithRole(newUserRoleId))
                .Take(10)
                .Select(MapUsersToAutocompleteDto())
                .ToListAsync(cancellationToken);

            return users;
        }

        public async Task<IList<string>> GetWallUsersEmailsAsync(string senderEmail, WallModel wall)
        {
            var newUserAndExternalRoles = await _rolesDbSet
                .Where(r => r.Name == Contracts.Constants.Roles.NewUser ||
                            r.Name == Contracts.Constants.Roles.External)
                .ToListAsync();

            var newUserRoleId = newUserAndExternalRoles.First(r => r.Name == Contracts.Constants.Roles.NewUser).Id;
            var externalRoleId = newUserAndExternalRoles.First(r => r.Name == Contracts.Constants.Roles.External).Id;

            // Materialize role memberships first to avoid cross-DbSet subqueries in LINQ expression trees
            var rolesToFilter = new[] { newUserRoleId, externalRoleId };
            var usersInFilteredRoles = await _userRolesDbSet
                .Where(ur => rolesToFilter.Contains(ur.RoleId))
                .Select(ur => new { ur.UserId, ur.RoleId })
                .ToListAsync();

            var newUserRoleUserIds = usersInFilteredRoles
                .Where(ur => ur.RoleId == newUserRoleId)
                .Select(ur => ur.UserId)
                .ToHashSet();
            var externalRoleUserIds = usersInFilteredRoles
                .Where(ur => ur.RoleId == externalRoleId)
                .Select(ur => ur.UserId)
                .ToHashSet();

            var emailsQuery = from u in _usersDbSet
                    .Include(u => u.WallUsers)
                where u.WallUsers.Any(x => x.WallId == wall.Id && x.EmailNotificationsEnabled) &&
                      u.Email != senderEmail &&
                      !newUserRoleUserIds.Contains(u.Id)
                select u;

            if (wall.Type != WallType.Events)
            {
                emailsQuery = emailsQuery
                    .Where(u => !externalRoleUserIds.Contains(u.Id));
            }

            var emails = await emailsQuery
                .Select(u => u.Email)
                .ToListAsync();

            return emails;
        }

        public async Task<IList<string>> GetUserEmailsWithPermissionAsync(string permissionName, int orgId)
        {
            var rolesWithPermission = await _rolesDbSet
                .Include(x => x.Permissions)
                .Where(r => r.OrganizationId == orgId)
                .Where(r => r.Permissions.Any(x => x.Name == permissionName))
                .Select(role => role.Id)
                .ToListAsync();

            // EF Core doesn't have ApplicationUser.Roles navigation property, need to join with IdentityUserRole
            var userEmails = await (from u in _usersDbSet
                join ur in _userRolesDbSet on u.Id equals ur.UserId
                where rolesWithPermission.Contains(ur.RoleId)
                select u.Email)
                .ToListAsync();

            return userEmails;
        }

        public async Task<UserNotificationsSettingsDto> GetWallNotificationSettingsAsync(UserAndOrganizationDto userOrg)
        {
            var settings = await _usersDbSet
                .Where(u => u.Id == userOrg.UserId && u.OrganizationId == userOrg.OrganizationId)
                .Select(u => u.NotificationsSettings)
                .FirstOrDefaultAsync();

            var settingsDto = new UserNotificationsSettingsDto
            {
                EventsAppNotifications = settings?.EventsAppNotifications ?? true,
                EventsEmailNotifications = settings?.EventsEmailNotifications ?? true,
                EventWeeklyReminderAppNotifications = settings?.EventWeeklyReminderAppNotifications ?? true,
                EventWeeklyReminderEmailNotifications = settings?.EventWeeklyReminderEmailNotifications ?? true,
                ProjectsAppNotifications = settings?.ProjectsAppNotifications ?? true,
                ProjectsEmailNotifications = settings?.ProjectsEmailNotifications ?? true,
                MyPostsAppNotifications = settings?.MyPostsAppNotifications ?? true,
                MyPostsEmailNotifications = settings?.MyPostsEmailNotifications ?? true,
                FollowingPostsAppNotifications = settings?.FollowingPostsAppNotifications ?? true,
                FollowingPostsEmailNotifications = settings?.FollowingPostsEmailNotifications ?? true,
                MentionEmailNotifications = settings?.MentionEmailNotifications ?? true,
                CreatedLotteryEmailNotifications = settings?.CreatedLotteryEmailNotifications ?? true,
                VacationsAppNotifications = settings?.VacationsAppNotifications ?? true,
                OvertimeAppNotifications = settings?.OvertimeAppNotifications ?? true,

                Walls = _wallMembersDbSet
                    .Include(x => x.Wall)
                    .Where(x => x.UserId == userOrg.UserId && x.Wall != null && x.Wall.OrganizationId == userOrg.OrganizationId)
                    .Where(x => x.Wall.Type == WallType.UserCreated || x.Wall.Type == WallType.Main)
                    .Select(x => new WallNotificationsDto
                    {
                        WallName = x.Wall.Name,
                        WallId = x.WallId,
                        IsMainWall = x.Wall.Type == WallType.Main,
                        IsAppNotificationEnabled = x.AppNotificationsEnabled,
                        IsEmailNotificationEnabled = x.EmailNotificationsEnabled
                    })
            };

            return settingsDto;
        }

        public async Task ChangeWallNotificationSettingsAsync(UserNotificationsSettingsDto userNotificationsSettingsDto, UserAndOrganizationDto userOrg)
        {
            var wallIdsToUpdate = userNotificationsSettingsDto
                .Walls
                .Select(x => x.WallId)
                .ToList();

            var wallMembers = await _wallMembersDbSet
                .Include(x => x.Wall)
                .Where(x => x.UserId == userOrg.UserId &&
                            x.Wall.OrganizationId == userOrg.OrganizationId &&
                            wallIdsToUpdate.Contains(x.WallId) &&
                            x.Wall.Type == WallType.UserCreated)
                .ToListAsync();

            foreach (var member in wallMembers)
            {
                member.EmailNotificationsEnabled = userNotificationsSettingsDto
                    .Walls
                    .First(x => x.WallId == member.WallId)
                    .IsEmailNotificationEnabled;

                member.AppNotificationsEnabled = userNotificationsSettingsDto
                    .Walls
                    .First(x => x.WallId == member.WallId)
                    .IsAppNotificationEnabled;
            }

            var eventOrProjectMembers = await _wallMembersDbSet
                .Include(x => x.Wall)
                .Where(x => x.UserId == userOrg.UserId &&
                            x.Wall.OrganizationId == userOrg.OrganizationId &&
                            (x.Wall.Type == WallType.Events ||
                             x.Wall.Type == WallType.Project))
                .ToListAsync();

            foreach (var member in eventOrProjectMembers)
            {
                switch (member.Wall.Type)
                {
                    case WallType.Events:
                        member.EmailNotificationsEnabled = userNotificationsSettingsDto.EventsEmailNotifications;
                        member.AppNotificationsEnabled = userNotificationsSettingsDto.EventsAppNotifications;
                        break;

                    case WallType.Project:
                        member.EmailNotificationsEnabled = userNotificationsSettingsDto.EventsEmailNotifications;
                        member.AppNotificationsEnabled = userNotificationsSettingsDto.EventsAppNotifications;
                        break;
                }
            }

            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task<IList<IdentityUserLogin<string>>> GetUserLoginsAsync(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            var logins = await _userManager.GetLoginsAsync(user);
            // Convert UserLoginInfo to IdentityUserLogin<string> for backward compatibility
            return logins.Select(l => new IdentityUserLogin<string>
            {
                UserId = id,
                LoginProvider = l.LoginProvider,
                ProviderKey = l.ProviderKey,
                ProviderDisplayName = l.ProviderDisplayName
            }).ToList();
        }

        public async Task RemoveLoginAsync(string id, UserLoginInfo loginInfo)
        {
            var user = await _usersDbSet.FirstAsync(u => u.Id == id);
            await _userManager.RemoveLoginAsync(user, loginInfo.LoginProvider, loginInfo.ProviderKey);

            if (loginInfo.LoginProvider == "Google")
            {
                user.GoogleEmail = null;
            }

            if (loginInfo.LoginProvider == "Facebook")
            {
                user.FacebookEmail = null;
            }

            if (loginInfo.LoginProvider == "Microsoft")
            {
                user.MicrosoftEmail = null;
            }

            await _uow.SaveChangesAsync(id);
        }

        public async Task<IEnumerable<IEmailReceiver>> GetReceiversWithEventEmailNotificationAsync(int organizationId)
        {
            return await _usersDbSet
                .Include(user => user.NotificationsSettings)
                .Where(user =>
                    user.OrganizationId == organizationId &&
                    (user.NotificationsSettings == null || user.NotificationsSettings.EventsEmailNotifications))
                .Select(user => new UserEmailReceiverDto
                {
                    Email = user.Email,
                    TimeZoneKey = user.Settings.TimeZone
                })
                .ToListAsync();
        }

        public async Task<ApplicationUser> GetApplicationUserAsync(string id)
        {
            return await _usersDbSet.Include(x => x.NotificationsSettings).FirstAsync(u => u.Id == id);
        }

        public async Task<IEnumerable<ApplicationUser>> GetUsersWithMentionNotificationsAsync(IEnumerable<string> mentionedUserIds)
        {
            if (!mentionedUserIds.Any())
            {
                return new List<ApplicationUser>();
            }

            return await _usersDbSet
                .Include(x => x.NotificationsSettings)
                .Where(u => (u.NotificationsSettings == null || u.NotificationsSettings.MentionEmailNotifications) && mentionedUserIds.Contains(u.Id))
                .ToListAsync();
        }

        public async Task<ApplicationUser> GetApplicationUserOrDefaultAsync(string id)
        {
            return await _usersDbSet.Include(x => x.NotificationsSettings).FirstOrDefaultAsync(u => u.Id == id);
        }

        private async Task FreeUserSeatsAsync(string userId, int organizationId)
        {
            var ownedSeats = await _seatsDbSet
                .Where(seat => seat.OrganizationId == organizationId && seat.OwnerId == userId)
                .ToListAsync();

            var ownedSeatIds = ownedSeats.Select(seat => seat.Id).ToList();
            foreach (var seat in ownedSeats)
            {
                seat.OwnerId = null;
            }

            var releases = await _seatReleasesDbSet
                .Where(release => ownedSeatIds.Contains(release.SeatId))
                .ToListAsync();
            _seatReleasesDbSet.RemoveRange(releases);

            var today = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.UtcNow,
                TZConvert.GetTimeZoneInfo(DataLayerConstants.DefaultTimeZone)).Date;
            var upcomingReservations = await _seatReservationsDbSet
                .Where(reservation => reservation.OrganizationId == organizationId
                                      && reservation.ApplicationUserId == userId
                                      && reservation.Day >= today)
                .ToListAsync();
            _seatReservationsDbSet.RemoveRange(upcomingReservations);
        }

        private async Task UnassignUserFromWallsAsync(string userId, int tenantId)
        {
            var memberships = await _wallMembersDbSet
                .Include(m => m.Wall)
                .Where(m => m.Wall.OrganizationId == tenantId && m.UserId == userId)
                .ToListAsync();

            foreach (var membership in memberships)
            {
                _wallMembersDbSet.Remove(membership);
            }

            var moderatorMemberships = await _wallModeratorsDbSet
                .Include(m => m.Wall)
                .Where(m => m.Wall.OrganizationId == tenantId && m.UserId == userId)
                .ToListAsync();

            foreach (var moderator in moderatorMemberships)
            {
                _wallModeratorsDbSet.Remove(moderator);
            }
        }

        private static Expression<Func<ApplicationUser, UserAutoCompleteDto>> MapUsersToAutocompleteDto()
        {
            return u => new UserAutoCompleteDto
            {
                Id = u.Id,
                FirstName = u.FirstName,
                LastName = u.LastName,
                FullName = u.FirstName + " " + u.LastName,
                UserName = u.UserName,
                PictureId = u.PictureId,
                Email = u.Email
            };
        }

        private static void ClearUserKudos(ApplicationUser user)
        {
            user.RemainingKudos = 0;
            user.SpentKudos = 0;
            user.TotalKudos = 0;
        }
    }
}
