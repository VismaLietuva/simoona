using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Users;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.DataLayer.EntityModels.Models.Seats;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.UserService;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.Mocks;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class UserServiceTests
    {
        private const string SendUserEmail = "noreply@shrooms.com";

        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<WallMember> _wallUsersDbSet;
        private DbSet<WallModerator> _wallModeratorsDbSet;
        private DbSet<ApplicationRole> _rolesDbSet;
        private DbSet<IdentityUserRole<string>> _userRolesDbSet;
        private ShroomsUserManager _userManager;
        private IUserService _userService;

        [SetUp]
        public void Init()
        {
            var uow = Substitute.For<IUnitOfWork2>();

            _usersDbSet = uow.MockDbSetForAsync(MockUsers());
            _rolesDbSet = uow.MockDbSetForAsync(MockRolesForMailing());
            _wallUsersDbSet = uow.MockDbSetForAsync<WallMember>();
            _wallModeratorsDbSet = uow.MockDbSetForAsync<WallModerator>();
            _userRolesDbSet = uow.MockDbSetForAsync<IdentityUserRole<string>>(new List<IdentityUserRole<string>>());
            uow.MockDbSetForAsync<Seat>();
            uow.MockDbSetForAsync<SeatReservation>();
            uow.MockDbSetForAsync<SeatRelease>();

            var dbContext = Substitute.For<IDbContext>();
            var userStore = Substitute.For<IUserStore<ApplicationUser>>();
            var roleService = Substitute.For<IRoleService>();
            _userManager = MockIdentity.MockUserManager(userStore, dbContext);

            _userService = new UserService(uow, _userManager, roleService);
        }

        [Test]
        public void GetUsersForAutocompleteAsync_CancelledToken_StopsTheQuery()
        {
            var uow = Substitute.For<IUnitOfWork2>();
            uow.MockDbSetForAsync(MockUsers());
            var roleService = Substitute.For<IRoleService>();
            roleService.ExcludeUsersWithRole(Arg.Any<string>()).Returns(user => true);
            var userService = new UserService(uow, _userManager, roleService);

            Assert.That(
                async () => await userService.GetUsersForAutocompleteAsync("a", true, new UserAndOrganizationDto(), new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void Should_Change_User_Settings()
        {
            // Arrange
            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "user1",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US", TimeZone = "FLE Standard Time" }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var changeCultureDto = new ChangeUserLocalizationSettingsDto { UserId = "user1", OrganizationId = 2, LanguageCode = "lt-LT", TimeZoneId = "Pacific Standard Time" };

            // Act
            _userService.ChangeUserLocalizationSettingsAsync(changeCultureDto);

            // Assert
            var result = _usersDbSet.First();
            Assert.That(result.Settings.CultureCode, Is.EqualTo("lt-LT"));
            Assert.That(result.Settings.TimeZone, Is.EqualTo("Pacific Standard Time"));
        }

        [Test]
        public async Task Should_Create_Settings_When_The_User_Has_None()
        {
            var user = new ApplicationUser { Id = "user1", OrganizationId = 2 };
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser> { user });

            await _userService.ChangeUserLocalizationSettingsAsync(new ChangeUserLocalizationSettingsDto { UserId = "user1", OrganizationId = 2, LanguageCode = "lt-LT", TimeZoneId = "Pacific Standard Time" });

            Assert.That(user.Settings.CultureCode, Is.EqualTo("lt-LT"));
            Assert.That(user.Settings.TimeZone, Is.EqualTo("Pacific Standard Time"));
        }

        [Test]
        public async Task Should_Throw_If_Language_Is_Not_Supported()
        {
            // Arrange
            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "user1",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US", TimeZone = "FLE Standard Time" }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var changeSettingsDto = new ChangeUserLocalizationSettingsDto { UserId = "user1", OrganizationId = 2, LanguageCode = "en-GB", TimeZoneId = "FLE Standard Time" };

            // Act, Assert
            var result = _usersDbSet.First();
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _userService.ChangeUserLocalizationSettingsAsync(changeSettingsDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.CultureUnsupported));
            Assert.That(result.Settings.CultureCode, Is.EqualTo("en-US"));
            Assert.That(result.Settings.TimeZone, Is.EqualTo("FLE Standard Time"));
        }

        [Test]
        public async Task Should_Throw_If_Timezone_Is_Not_Supported()
        {
            // Arrange
            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "user1",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US", TimeZone = "FLE Standard Time" }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var changeSettingsDto = new ChangeUserLocalizationSettingsDto { UserId = "user1", OrganizationId = 2, LanguageCode = "en-US", TimeZoneId = "unsupportedtz" };

            // Act, Assert
            var result = _usersDbSet.First();
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _userService.ChangeUserLocalizationSettingsAsync(changeSettingsDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.TimezoneUnsupported));
            Assert.That(result.Settings.CultureCode, Is.EqualTo("en-US"));
            Assert.That(result.Settings.TimeZone, Is.EqualTo("FLE Standard Time"));
        }

        [Test]
        public async Task Should_Return_Supported_Languages_And_Timezones_With_User_Selected_In_First_Position()
        {
            // Arrange
            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "user1",
                    OrganizationId = 2,
                    Settings = new UserSettings { CultureCode = "en-US", TimeZone = "Pacific Standard Time" }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var userOrg = new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 };

            // Act
            var result = await _userService.GetUserLocalizationSettingsAsync(userOrg);

            // Assert
            Assert.That(result, Is.InstanceOf<LocalizationSettingsDto>());
            Assert.That(result.Languages.First(x => x.IsSelected).DisplayName, Is.EqualTo(CultureInfo.GetCultureInfo("en-US").DisplayName));
            Assert.That(result.TimeZones.First(x => x.IsSelected).DisplayName, Is.EqualTo(TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time").DisplayName));
        }

        [Test]
        public async Task Should_Select_The_Default_Time_Zone_For_A_User_Without_One()
        {
            // The mocked query runs in memory, where a missing settings row would throw instead of reading as NULL.
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser> { new() { Id = "user1", OrganizationId = 2, Settings = new UserSettings() } });

            var result = await _userService.GetUserLocalizationSettingsAsync(new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            // The default is a Windows id; the list holds the host's own ids (IANA on Linux).
            var defaultTimeZone = TimeZoneConverter.TZConvert.GetTimeZoneInfo(DataLayerConstants.DefaultTimeZone);
            Assert.That(result.TimeZones.Single(x => x.IsSelected).Id, Is.EqualTo(defaultTimeZone.Id));
        }

        [Test]
        public void Should_Delete_User()
        {
            // Arrange
            var users = new List<ApplicationUser>
            {
                new() { OrganizationId = 2, Id = "userToDelete", RemainingKudos = 100, SpentKudos = 100, TotalKudos = 100 },
                new() { OrganizationId = 2, Id = "otherUser", RemainingKudos = 100, SpentKudos = 100, TotalKudos = 100 }
            };

            var userWalls = new List<WallMember>
            {
                new() { WallId = 1, UserId = "userToDelete", Wall = new Wall { OrganizationId = 2 } },
                new() { WallId = 2, UserId = "userToDelete", Wall = new Wall { OrganizationId = 2 } },
                new() { WallId = 3, UserId = "userToDelete2", Wall = new Wall { OrganizationId = 2 } }
            };

            var moderators = new List<WallModerator>
            {
                new() { Id = 1, WallId = 1, UserId = "userToDelete", Wall = new Wall { OrganizationId = 2 } }
            };

            var taskSource = new TaskCompletionSource<ApplicationUser>();
            taskSource.SetResult(users.First());
            _userManager.FindByIdAsync("userToDelete").Returns(taskSource.Task);
            _usersDbSet.SetDbSetDataForAsync(users);
            _wallUsersDbSet.SetDbSetDataForAsync(userWalls);
            _wallModeratorsDbSet.SetDbSetDataForAsync(moderators);

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "admin",
                OrganizationId = 2
            };

            // Act
            _userService.DeleteAsync("userToDelete", userOrg);

            var deletedUser = _usersDbSet.First(x => x.Id == "userToDelete");

            // Assert
            Assert.That(0, Is.EqualTo(deletedUser.RemainingKudos));
            Assert.That(0, Is.EqualTo(deletedUser.SpentKudos));
            Assert.That(0, Is.EqualTo(deletedUser.TotalKudos));
            _usersDbSet.Received(1).Remove(Arg.Any<ApplicationUser>());
            _wallModeratorsDbSet.Received(1).Remove(Arg.Is<WallModerator>(m => m.UserId == "userToDelete"));
            _wallUsersDbSet.Received(2).Remove(Arg.Is<WallMember>(m => m.UserId == "userToDelete"));
        }

        [Test]
        public async Task Should_Return_User_Emails_Filterd_By_Permission()
        {
            MockRolesAndUsersForPermissionValidation();

            var userEmails = await _userService.GetUserEmailsWithPermissionAsync("TEST1_BASIC", 2);

            Assert.That(userEmails.Count, Is.EqualTo(1));
            Assert.That(userEmails.First(), Is.EqualTo("user1"));
        }

        [Test]
        public void Should_Change_User_Wall_Notification_Settings()
        {
            // Arrange
            MockUserWallNotifications();

            var userAndOrg = new UserAndOrganizationDto
            {
                OrganizationId = 1,
                UserId = "UserId"
            };

            var notificationSettings = new List<WallNotificationsDto>
            {
                new()
                {
                    WallId = 1,
                    IsAppNotificationEnabled = false,
                    IsEmailNotificationEnabled = false
                },
                new()
                {
                    WallId = 3,
                    IsAppNotificationEnabled = true,
                    IsEmailNotificationEnabled = true
                },
                new()
                {
                    WallId = 4,
                    IsAppNotificationEnabled = false,
                    IsEmailNotificationEnabled = false
                }
            };

            var userSettings = new UserNotificationsSettingsDto
            {
                Walls = notificationSettings,
                EventsAppNotifications = true,
                EventsEmailNotifications = true,
                ProjectsAppNotifications = true,
                ProjectsEmailNotifications = true
            };

            // Act
            _userService.ChangeWallNotificationSettingsAsync(userSettings, userAndOrg);

            // Assert
            Assert.That(_wallUsersDbSet.First(x => x.WallId == 1).EmailNotificationsEnabled, Is.EqualTo(true));
            Assert.That(_wallUsersDbSet.First(x => x.WallId == 3).EmailNotificationsEnabled, Is.EqualTo(true));
            Assert.That(_wallUsersDbSet.First(x => x.WallId == 4).EmailNotificationsEnabled, Is.EqualTo(true));
        }

        [Test]
        public async Task Should_Return_Wall_Members_Emails()
        {
            MockWallMembersForNotifications();

            var wall = new Wall
            {
                Id = 2,
                Type = WallType.UserCreated
            };

            var emails = await _userService.GetWallUsersEmailsAsync(SendUserEmail, wall);

            Assert.That(emails.Count, Is.EqualTo(1));
            Assert.That(emails.First().Contains("test3@shrooms.com"), Is.True);
        }

        [Test]
        public async Task Should_Return_Receivers_With_EmailNotifications_Set()
        {
            // Arrange
            const int organizationId = 1;
            var users = new List<ApplicationUser>
            {
                new()
                {
                    OrganizationId = organizationId,
                    Settings = new UserSettings(),
                    NotificationsSettings = new NotificationsSettings
                    {
                        EventsEmailNotifications = true
                    }
                },
                new()
                {
                    OrganizationId = organizationId,
                    Settings = new UserSettings(),
                    NotificationsSettings = new NotificationsSettings
                    {
                        EventsEmailNotifications = false
                    }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            // Act
            var result = await _userService.GetReceiversWithEventEmailNotificationAsync(organizationId);

            // Assert
            Assert.That(result.Count(), Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Return_Receivers_Without_NotificationSettings_Set()
        {
            // Arrange
            const int organizationId = 1;
            var users = new List<ApplicationUser>
            {
                new()
                {
                    OrganizationId = organizationId,
                    Settings = new UserSettings(),
                    NotificationsSettings = null
                },
                new()
                {
                    OrganizationId = organizationId,
                    Settings = new UserSettings(),
                    NotificationsSettings = new NotificationsSettings
                    {
                        EventsEmailNotifications = false
                    }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            // Act
            var result = await _userService.GetReceiversWithEventEmailNotificationAsync(organizationId);

            // Assert
            Assert.That(result.Count(), Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Return_Receivers_From_Given_Organization_Only()
        {
            // Arrange
            const int organizationId = 1;
            var users = new List<ApplicationUser>
            {
                new()
                {
                    OrganizationId = organizationId,
                    Settings = new UserSettings(),
                    NotificationsSettings = new NotificationsSettings
                    {
                        EventsEmailNotifications = true
                    }
                },
                new()
                {
                    OrganizationId = 2,
                    Settings = new UserSettings(),
                    NotificationsSettings = new NotificationsSettings
                    {
                        EventsEmailNotifications = true
                    }
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            // Act
            var result = await _userService.GetReceiversWithEventEmailNotificationAsync(organizationId);

            // Assert
            Assert.That(result.Count(), Is.EqualTo(1));
        }

        #region Mocks

        private void MockRolesAndUsersForPermissionValidation()
        {
            var roles = new List<ApplicationRole>
            {
                new()
                {
                    Id = "roleId1",
                    OrganizationId = 2,
                    Permissions = new List<Permission>
                    {
                        new()
                        {
                            Name = "TEST1_BASIC"
                        }
                    }
                },
                new()
                {
                    Id = "roleId2",
                    OrganizationId = 2,
                    Permissions = new List<Permission>
                    {
                        new()
                        {
                            Name = "TEST1_ADMINISTRATION"
                        }
                    }
                },
                new()
                {
                    Id = "roleId3",
                    OrganizationId = 1,
                    Permissions = new List<Permission>
                    {
                        new()
                        {
                            Name = "TEST1_BASIC"
                        }
                    }
                }
            };

            _rolesDbSet.SetDbSetDataForAsync(roles.AsQueryable());

            var user1 = new ApplicationUser { Id = "uid1", Email = "user1" };
            var user2 = new ApplicationUser { Id = "uid2", Email = "user2" };
            var user3 = new ApplicationUser { Id = "uid3", Email = "user3" };

            var users = new List<ApplicationUser>
            {
                user1,
                user2,
                user3
            };

            _usersDbSet.SetDbSetDataForAsync(users);

            var userRoles = new List<IdentityUserRole<string>>
            {
                new() { UserId = "uid1", RoleId = "roleId1" }
            };

            _userRolesDbSet.SetDbSetDataForAsync(userRoles);
        }

        private static IEnumerable<ApplicationRole> MockRolesForMailing()
        {
            var roles = new List<ApplicationRole>
            {
                new()
                {
                    Name = Roles.NewUser,
                    Id = "role1",
                    OrganizationId = 2
                },
                new()
                {
                    Name = Roles.External,
                    Id = "role2",
                    OrganizationId = 2
                }
            };

            return roles;
        }

        private IEnumerable<ApplicationUser> MockUsers()
        {
            return new List<ApplicationUser>
            {
                new()
                {
                    Id = "1",
                    Email = "test1@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "1"
                        }
                    }
                },
                new()
                {
                    Id = "2",
                    Email = "test2@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "2"
                        }
                    }
                },
                new()
                {
                    Id = "3",
                    Email = "test3@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "3"
                        },
                        new()
                        {
                            WallId = 2,
                            UserId = "3"
                        }
                    }
                }
            };
        }

        private void MockUserWallNotifications()
        {
            var wallUsers = new List<WallMember>
            {
                new()
                {
                    UserId = "UserId",
                    EmailNotificationsEnabled = true,
                    WallId = 1,
                    Wall = new Wall
                    {
                        OrganizationId = 1,
                        Name = "MainWall",
                        Type = WallType.Main
                    }
                },
                new()
                {
                    UserId = "UserId",
                    EmailNotificationsEnabled = true,
                    WallId = 2,
                    Wall = new Wall
                    {
                        OrganizationId = 1,
                        Name = "Wall1",
                        Type = WallType.UserCreated
                    }
                },
                new()
                {
                    UserId = "UserId",
                    EmailNotificationsEnabled = false,
                    WallId = 3,
                    Wall = new Wall
                    {
                        OrganizationId = 1,
                        Name = "Wall2",
                        Type = WallType.UserCreated
                    }
                },
                new()
                {
                    UserId = "UserId",
                    EmailNotificationsEnabled = true,
                    WallId = 4,
                    Wall = new Wall
                    {
                        OrganizationId = 1,
                        Name = "EventWall",
                        Type = WallType.Events
                    }
                }
            }.AsQueryable();

            _wallUsersDbSet.SetDbSetDataForAsync(wallUsers);
        }

        private void MockWallMembersForNotifications()
        {
            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = "1",
                    Email = "test1@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "1",
                            EmailNotificationsEnabled = true
                        }
                    }
                },
                new()
                {
                    Id = "2",
                    Email = "test2@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "2",
                            EmailNotificationsEnabled = true
                        },
                        new()
                        {
                            WallId = 2,
                            UserId = "2",
                            EmailNotificationsEnabled = false
                        }
                    }
                },
                new()
                {
                    Id = "3",
                    Email = "test3@shrooms.com",
                    WallUsers = new List<WallMember>
                    {
                        new()
                        {
                            WallId = 1,
                            UserId = "3",
                            EmailNotificationsEnabled = true
                        },
                        new()
                        {
                            WallId = 2,
                            UserId = "3",
                            EmailNotificationsEnabled = true
                        }
                    }
                }
            }.AsQueryable();

            _usersDbSet.SetDbSetDataForAsync(users);
        }

        #endregion
    }
}
