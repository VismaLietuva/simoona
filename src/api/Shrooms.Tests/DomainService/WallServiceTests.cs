using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.VideoLibrary;
using Shrooms.Domain.Services.Wall;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class WallServiceTests
    {
        private const string FeedUserId = "feedUser";
        private const int FollowedWallId = 1;
        private const int EventWallId = 2;
        private const string PostBody = "wall post body";
        private const string OtherUserId = "otherUser";
        private const int MainWallId = 10;
        private const int FollowedHiddenWallId = 11;
        private const int NotFollowedWallId = 12;
        private const int NotFollowedHiddenWallId = 13;
        private const int OtherOrganizationMainWallId = 14;

        private DbSet<Wall> _wallsDbSet;
        private DbSet<WallModerator> _wallModeratorDbSet;
        private DbSet<WallMember> _wallUsersDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<Post> _postsDbSet;
        private DbSet<Comment> _commentsDbSet;
        private DbSet<PostWatcher> _postWatchersDbSet;
        private DbSet<Event> _eventsDbSet;
        private WallService _wallService;
        private IPermissionService _permissionService;
        private ISharedEventSummaryService _sharedEventSummaryService;
        private ISharedVideoSummaryService _sharedVideoSummaryService;
        private IUnitOfWork2 _uow;

        [SetUp]
        public void TestInitializer()
        {
            _uow = Substitute.For<IUnitOfWork2>();

            _wallsDbSet = _uow.MockDbSetForAsync<Wall>();
            _wallModeratorDbSet = _uow.MockDbSetForAsync<WallModerator>();
            _wallUsersDbSet = _uow.MockDbSetForAsync<WallMember>();
            _usersDbSet = _uow.MockDbSetForAsync<ApplicationUser>();
            _postsDbSet = _uow.MockDbSetForAsync<Post>();
            _commentsDbSet = _uow.MockDbSetForAsync<Comment>();
            _postWatchersDbSet = _uow.MockDbSetForAsync<PostWatcher>();
            _eventsDbSet = _uow.MockDbSetForAsync<Event>();

            _permissionService = Substitute.For<IPermissionService>();
            var roleService = Substitute.For<IRoleService>();

            MockRoleService(roleService);

            _uow.GetDbSet<WallModerator>().Returns(_wallModeratorDbSet);

            _sharedEventSummaryService = Substitute.For<ISharedEventSummaryService>();
            _sharedEventSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<Guid, SharedEventSummaryDto>());

            _sharedVideoSummaryService = Substitute.For<ISharedVideoSummaryService>();
            _sharedVideoSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<int, SharedVideoSummaryDto>());

            _wallService = new WallService(ModelMapper.Create(), _uow, _permissionService, _sharedEventSummaryService, _sharedVideoSummaryService);
        }

        [Test]
        public async Task Moderator_Can_Update_Wall()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "user" }
            };
            var members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Name = "testname", Description = "testdesc", Logo = "testlogo", Moderators = moderators, Members = members }
            };

            var updateWallDto = new UpdateWallDto
            {
                Description = "desc",
                Logo = "logo",
                Name = "name",
                Id = 1,
                UserId = "user",
                OrganizationId = 2,
                ModeratorsIds = new[] { "1" }
            };

            const bool isWallAdministrator = false;
            _permissionService.UserHasPermissionAsync(updateWallDto, AdministrationPermissions.Wall).Returns(isWallAdministrator);
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // Act
            await _wallService.UpdateWallAsync(updateWallDto);

            // Assert
            var result = await _wallsDbSet.FirstAsync();
            Assert.That(result.Name, Is.EqualTo(updateWallDto.Name));
            Assert.That(result.Logo, Is.EqualTo(updateWallDto.Logo));
            Assert.That(result.Description, Is.EqualTo(updateWallDto.Description));
            Assert.That(result.Id, Is.EqualTo(updateWallDto.Id));
        }

        [Test]
        public async Task Administrator_Can_Update_Wall()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Name = "testname", Description = "testdesc", Logo = "testlogo", Moderators = moderators, Members = members }
            };

            var updateWallDto = new UpdateWallDto
            {
                Description = "desc",
                Logo = "logo",
                Name = "name",
                Id = 1,
                UserId = "user",
                OrganizationId = 2,
                ModeratorsIds = new[] { "1" }
            };

            const bool isWallAdministrator = true;
            _permissionService.UserHasPermissionAsync(updateWallDto, AdministrationPermissions.Wall).Returns(isWallAdministrator);
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // Act
            await _wallService.UpdateWallAsync(updateWallDto);

            // Assert
            var result = await _wallsDbSet.FirstAsync();
            Assert.That(result.Name, Is.EqualTo(updateWallDto.Name));
            Assert.That(result.Logo, Is.EqualTo(updateWallDto.Logo));
            Assert.That(result.Description, Is.EqualTo(updateWallDto.Description));
            Assert.That(result.Id, Is.EqualTo(updateWallDto.Id));
        }

        [Test]
        public async Task Wall_Administrator_And_Moderator_Can_Update_Wall()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "user" }
            };
            var members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Name = "testname", Description = "testdesc", Logo = "testlogo", Moderators = moderators, Members = members }
            };

            var updateWallDto = new UpdateWallDto
            {
                Description = "desc",
                Logo = "logo",
                Name = "name",
                Id = 1,
                UserId = "user",
                OrganizationId = 2,
                ModeratorsIds = new[] { "1" }
            };

            const bool isWallAdministrator = true;
            _permissionService.UserHasPermissionAsync(updateWallDto, AdministrationPermissions.Wall).Returns(isWallAdministrator);
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // Act
            await _wallService.UpdateWallAsync(updateWallDto);

            // Assert
            var result = await _wallsDbSet.FirstAsync();
            Assert.That(result.Name, Is.EqualTo(updateWallDto.Name));
            Assert.That(result.Logo, Is.EqualTo(updateWallDto.Logo));
            Assert.That(result.Description, Is.EqualTo(updateWallDto.Description));
            Assert.That(result.Id, Is.EqualTo(updateWallDto.Id));
        }

        [Test]
        public async Task User_Can_Not_Update_Wall()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Name = "testname", Description = "testdesc", Logo = "testlogo", Moderators = moderators }
            };

            var updateWallDto = new UpdateWallDto
            {
                Description = "desc",
                Logo = "logo",
                Name = "name",
                Id = 1,
                UserId = "user",
                OrganizationId = 2
            };

            const bool isWallAdministrator = false;
            _permissionService.UserHasPermissionAsync(updateWallDto, AdministrationPermissions.Wall).Returns(isWallAdministrator);
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // Act
            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _wallService.UpdateWallAsync(updateWallDto));
        }

        [Test]
        public async Task Throw_If_Wall_Does_Not_Exist_During_Update()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "user1" }
            };
            var walls = new List<Wall>
            {
                new()
                    { Id = 2, OrganizationId = 2, Type = WallType.UserCreated, Name = "testname", Description = "testdesc", Logo = "testlogo", Moderators = moderators }
            };

            var updateWallDto = new UpdateWallDto
            {
                Description = "desc",
                Logo = "logo",
                Name = "name",
                Id = 1,
                UserId = "user",
                OrganizationId = 2
            };

            const bool isWallAdministrator = false;
            _permissionService.UserHasPermissionAsync(updateWallDto, AdministrationPermissions.Wall).Returns(isWallAdministrator);
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.UpdateWallAsync(updateWallDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_Validation_Exception_If_Wall_Name_Already_Exists_In_UserCreated_Walls()
        {
            // Arrange
            _wallsDbSet.SetDbSetDataForAsync(new List<Wall>
            {
                new()
                    { Id = 1, Name = "wall1", OrganizationId = 2, Type = WallType.UserCreated }
            }.AsQueryable());
            var newWallDto = new CreateWallDto
            {
                Name = "wall1",
                OrganizationId = 2,
                UserId = "wallCreator",
                Description = "wall1 desc"
            };

            // Act, Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.CreateNewWallAsync(newWallDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.WallNameAlreadyExists));
        }

        [Test]
        public async Task User_Can_Follow_Wall()
        {
            // Arrange
            var member = new WallMember { Id = 2, UserId = "user1", WallId = 2 };
            var jobPosition = new JobPosition { Title = "jobpos" };

            var walls = new List<Wall>
            {
                new()
                    { Id = 2, Members = new List<WallMember> { member }, OrganizationId = 1, Type = WallType.UserCreated, Moderators = new List<WallModerator>() }
            };

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user2", FirstName = "fname", LastName = "lname", PictureId = "pic", OrganizationId = 1, JobPosition = jobPosition }
            };

            _usersDbSet.SetDbSetDataForAsync(users);
            _wallsDbSet.SetDbSetDataForAsync(walls);

            const int tenantId = 1;
            const string userId = "user2";

            // Act
            await _wallService.JoinOrLeaveWallAsync(2, userId, userId, tenantId, false);

            // Assert
            Assert.That((await _wallsDbSet.FirstAsync(x => x.Id == 2)).Members.Any(m => m.UserId == userId), Is.True);
        }

        [Test]
        public async Task User_Can_Not_Follow_Different_Tenant_Wall()
        {
            MockWallsForJoinLeave();

            const int tenantId = 2;
            const string userId = "user2";

            await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.JoinOrLeaveWallAsync(2, userId, userId, tenantId, false));
        }

        [Test]
        public async Task User_Can_Not_Leave_Main_Wall()
        {
            MockWallsForJoinLeave();

            const int tenantId = 2;
            const string userId = "user1";

            await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.JoinOrLeaveWallAsync(1, userId, userId, tenantId, false));
        }

        [Test]
        public async Task User_Can_Leave_Event_Wall()
        {
            // Arrange
            var member4 = new WallMember { Id = 3, UserId = "user2", WallId = 4 };
            var jobPosition = new JobPosition { Title = "jobpos" };

            var walls = new List<Wall>
            {
                new()
                    { Id = 4, Members = new List<WallMember> { member4 }, OrganizationId = 2, Type = WallType.Events, Moderators = new List<WallModerator>() }
            };

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user2", FirstName = "fname", LastName = "lname", PictureId = "pic", OrganizationId = 2, JobPosition = jobPosition }
            };

            _usersDbSet.SetDbSetDataForAsync(users);
            _wallsDbSet.SetDbSetDataForAsync(walls);

            const int tenantId = 2;
            const string userId = "user2";

            // Act
            await _wallService.JoinOrLeaveWallAsync(4, userId, userId, tenantId, true);

            // Assert
            _wallUsersDbSet.Received(1).Remove(Arg.Is<WallMember>(u => u.WallId == 4));
        }

        [Test]
        public async Task Wall_Moderator_Can_Not_Leave_Wall()
        {
            MockWallsForJoinLeave();

            const int tenantId = 2;
            const string userId = "user1";

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.JoinOrLeaveWallAsync(3, userId, userId, tenantId, false));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.WallModeratorCanNotLeave));
        }

        [Test]
        public async Task User_Can_Join_Event_Wall()
        {
            // Arrange
            var jobPosition = new JobPosition { Title = "jobpos" };
            var walls = new List<Wall>
            {
                new()
                    { Id = 4, Members = new List<WallMember>(), OrganizationId = 2, Type = WallType.Events, Moderators = new List<WallModerator>() }
            };

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user3", FirstName = "fname", LastName = "lname", PictureId = "pic", OrganizationId = 2, JobPosition = jobPosition }
            };

            _usersDbSet.SetDbSetDataForAsync(users);
            _wallsDbSet.SetDbSetDataForAsync(walls);

            const int tenantId = 2;
            const string userId = "user3";

            // Act
            await _wallService.JoinOrLeaveWallAsync(4, userId, userId, tenantId, true);

            // Assert
            Assert.That((await _wallsDbSet.FirstAsync(w => w.Id == 4)).Members.Any(m => m.UserId == userId), Is.True);
        }

        [Test]
        public async Task Wall_Moderator_Can_Add_User_To_Wall()
        {
            // Arrange
            const string moderatingUserId = "moderator1";
            const string attendingUserId = "user1";
            const int tenantId = 2;

            var jobPosition = new JobPosition { Title = "jobpos" };
            var users = new List<ApplicationUser>
            {
                new()
                    { Id = attendingUserId, OrganizationId = tenantId, JobPosition = jobPosition }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "moderator1", WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Moderators = moderators, Members = new List<WallMember>() }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls);

            // Act
            await _wallService.JoinOrLeaveWallAsync(1, attendingUserId, moderatingUserId, tenantId, false);

            // Assert
            Assert.That(walls.First().Members.First().UserId, Is.EqualTo(attendingUserId));
        }

        [Test]
        public async Task Wall_Moderator_Can_Remove_User_From_Wall()
        {
            // Arrange
            const string moderatingUserId = "moderator1";
            const string userToRemoveId = "user1";
            const int tenantId = 2;

            var jobPosition = new JobPosition { Title = "jobpos" };
            var users = new List<ApplicationUser>
            {
                new()
                    { Id = userToRemoveId, OrganizationId = tenantId, FirstName = "fname", LastName = "lname", PictureId = "pic", JobPosition = jobPosition }
            };
            _usersDbSet.SetDbSetDataForAsync(users);

            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "moderator1", WallId = 1 }
            };

            var members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = userToRemoveId, WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Moderators = moderators, Members = members }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls);

            // Act
            await _wallService.JoinOrLeaveWallAsync(1, userToRemoveId, moderatingUserId, tenantId, false);

            // Assert
            _wallUsersDbSet.Received(1).Remove(Arg.Is<WallMember>(u => u.WallId == 1));
        }

        [Test]
        public async Task Wall_Moderator_Can_Not_Add_Non_Existent_User_To_Wall()
        {
            // Arrange
            const string moderatingUserId = "moderator1";
            const string attendingUserId = "user1";
            const int tenantId = 2;

            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser>());

            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "moderator1", WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Moderators = moderators, Members = new List<WallMember>() }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls);

            // Act, Assert
            await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.JoinOrLeaveWallAsync(1, attendingUserId, moderatingUserId, tenantId, false));
        }

        [Test]
        public async Task User_Can_Not_Add_Other_User_To_Wall()
        {
            // Arrange
            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "moderator1", WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Moderators = moderators, Members = new List<WallMember>() }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls);

            const int tenantId = 2;
            const string attendingUserId = "user1";
            const string actingUserId = "user2";

            // Act, Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _wallService.JoinOrLeaveWallAsync(1, attendingUserId, actingUserId, tenantId, false));
        }

        [Test]
        public async Task Wall_User_Can_Not_Remove_User_From_Wall()
        {
            // Arrange
            const int tenantId = 2;
            const string userToRemoveId = "user1";
            const string actingUserId = "user2";

            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 1, UserId = "moderator1", WallId = 1 }
            };

            var members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = userToRemoveId, WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2, Type = WallType.UserCreated, Moderators = moderators, Members = members }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls);

            // Act, Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _wallService.JoinOrLeaveWallAsync(1, userToRemoveId, actingUserId, tenantId, false));
        }

        [Test]
        public async Task Should_Add_Wall_Moderator_Successfully()
        {
            MockWallsForAddRemoveModerators();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "user2"
            };

            await _wallService.AddModeratorAsync(1, "user2", userOrg);
            _wallModeratorDbSet.Received(1).Add(Arg.Is<WallModerator>(x => x.UserId == "user2" && x.WallId == 1));
        }

        [Test]
        public async Task Should_Remove_Wall_Moderator_Successfully()
        {
            MockWallsForAddRemoveModerators();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "user2"
            };

            await _wallService.RemoveModeratorAsync(1, "user1", userOrg);
            _wallModeratorDbSet.Received(1).Remove(Arg.Is<WallModerator>(x => x.UserId == "user1" && x.WallId == 1));
        }

        [Test]
        public async Task Should_Return_Wall_Details_By_Id()
        {
            MockWallsForDetails();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            var wall = await _wallService.GetWallDetailsAsync(1, userOrg);

            Assert.That(wall.Id, Is.EqualTo(1));
            Assert.That(wall.Name, Is.EqualTo("Wall"));
            Assert.That(wall.IsFollowing, Is.EqualTo(true));
            Assert.That(wall.Moderators.Count(), Is.EqualTo(1));
            Assert.That(wall.Moderators.First().Id, Is.EqualTo("user1"));
            Assert.That(wall.Description, Is.EqualTo("Description"));
            Assert.That(wall.Logo, Is.EqualTo("Logo.jpg"));
            Assert.That(wall.Type, Is.EqualTo(WallType.UserCreated));
            Assert.That(wall.IsHiddenFromAllWalls, Is.True);
            Assert.That(wall.CreatedBy, Is.EqualTo("creator1"));
        }

        [Test]
        public async Task Should_Return_Wall_Details_By_Id_2()
        {
            MockWallsForDetails();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            var wall = await _wallService.GetWallDetailsAsync(2, userOrg);

            Assert.That(wall.Id, Is.EqualTo(2));
            Assert.That(wall.Name, Is.EqualTo("Wall2"));
            Assert.That(wall.IsFollowing, Is.EqualTo(false));
            Assert.That(wall.Moderators.Count(), Is.EqualTo(1));
            Assert.That(wall.Moderators.First().Id, Is.EqualTo("user1"));
            Assert.That(wall.Description, Is.EqualTo("Description2"));
            Assert.That(wall.Logo, Is.EqualTo("Logo2.jpg"));
            Assert.That(wall.Type, Is.EqualTo(WallType.UserCreated));
            Assert.That(wall.IsHiddenFromAllWalls, Is.False);
            Assert.That(wall.CreatedBy, Is.EqualTo("creator2"));
        }

        [TestCase(WallsListFilter.All)]
        [TestCase(WallsListFilter.NotFollowed)]
        public async Task Should_Populate_IsHiddenFromAllWalls_And_CreatedBy_For_Not_Followed_Walls_List(WallsListFilter filter)
        {
            // Arrange
            MockWallsForList();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "otherUser"
            };

            // Act
            var walls = (await _wallService.GetWallsListAsync(userOrg, filter)).ToList();

            // Assert
            var hiddenWall = walls.First(w => w.Id == 1);
            Assert.That(hiddenWall.IsHiddenFromAllWalls, Is.True);
            Assert.That(hiddenWall.CreatedBy, Is.EqualTo("creator1"));

            var visibleWall = walls.First(w => w.Id == 2);
            Assert.That(visibleWall.IsHiddenFromAllWalls, Is.False);
            Assert.That(visibleWall.CreatedBy, Is.EqualTo("creator2"));
        }

        [Test]
        public async Task Should_Populate_IsHiddenFromAllWalls_And_CreatedBy_For_Followed_Walls_List()
        {
            // Arrange
            MockWallsForList();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "member1"
            };

            // Act
            var walls = (await _wallService.GetWallsListAsync(userOrg, WallsListFilter.Followed)).ToList();

            // Assert
            var hiddenWall = walls.First(w => w.Id == 1);
            Assert.That(hiddenWall.IsHiddenFromAllWalls, Is.True);
            Assert.That(hiddenWall.CreatedBy, Is.EqualTo("creator1"));
        }

        [Test]
        public async Task Should_Delete_Only_User_Created_Wall()
        {
            MockWallsForDelete();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            var wallToDelete = await _wallsDbSet.FirstAsync(x => x.Id == 2);
            await _wallService.DeleteWallAsync(2, userOrg, WallType.UserCreated);

            _wallsDbSet.Received(1).Remove(wallToDelete);
            await _uow.Received(1).SaveChangesAsync(userOrg.UserId);
        }

        [Test]
        public async Task Should_Delete_Only_Event_Wall()
        {
            MockWallsForDelete();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            var wallToDelete = await _wallsDbSet.FirstAsync(x => x.Id == 3);
            await _wallService.DeleteWallAsync(3, userOrg, WallType.Events);

            _wallsDbSet.Received(1).Remove(wallToDelete);
            await _uow.Received(1).SaveChangesAsync(userOrg.UserId);
        }

        [Test]
        public async Task Should_Throw_When_Deleting_Wall_With_Type_Other_Than_User_Created()
        {
            MockWallsForDelete();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.DeleteWallAsync(1, userOrg, WallType.Events));
        }

        [Test]
        public async Task Should_Throw_When_Deleting_Wall_With_Type_Other_Than_Event()
        {
            MockWallsForDelete();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId"
            };

            await Assert.ThrowsAsync<ValidationException>(async () => await _wallService.DeleteWallAsync(1, userOrg, WallType.UserCreated));
        }

        [Test]
        public async Task Should_Throw_When_User_Is_Not_Admin_Nor_Moderator()
        {
            MockWallsForDelete();

            var userOrg = new UserAndOrganizationDto
            {
                OrganizationId = 2,
                UserId = "userId2"
            };

            _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Wall).Returns(false);

            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _wallService.DeleteWallAsync(2, userOrg, WallType.UserCreated));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Should_Throw_When_Not_Moderator_Tries_To_Modify_Wall_Content(bool checkForAdministrationEventPermission)
        {
            // Arrange
            const string createdBy = "other id";
            const string permission = "test";

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "id",
                OrganizationId = 1
            };

            var wall = new Wall();

            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());

            _permissionService.UserHasPermissionAsync(userOrg, Arg.Any<string>())
                .Returns(false);

            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () =>
                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    wall,
                    createdBy,
                    permission,
                    userOrg,
                    checkForAdministrationEventPermission));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Should_Not_Throw_When_Not_Moderator_Tries_To_Modify_Wall_Content(bool checkForAdministrationEventPermission)
        {
            // Arrange
            const string createdBy = "other id";
            const string permission = "test";
            const string userId = "id";
            const int wallId = 1;

            var userOrg = new UserAndOrganizationDto
            {
                UserId = userId,
                OrganizationId = 1
            };

            var wallModerator = new WallModerator
            {
                UserId = userId,
                WallId = wallId
            };

            var wall = new Wall
            {
                Id = wallId,
                Type = WallType.Events
            };

            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator> { wallModerator });

            _permissionService.UserHasPermissionAsync(userOrg, Arg.Any<string>())
                .Returns(false);

            // Assert
            await Assert.DoesNotThrowAsync(async () =>
                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    wall,
                    createdBy,
                    permission,
                    userOrg,
                    checkForAdministrationEventPermission));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Should_Not_Throw_When_Owner_Tries_To_Modify_Wall_Content(bool checkForAdministrationEventPermission)
        {
            // Arrange
            const string permission = "test";
            const string userId = "id";
            const string createdBy = userId;
            const int wallId = 1;

            var userOrg = new UserAndOrganizationDto
            {
                UserId = userId,
                OrganizationId = 1
            };

            var wall = new Wall
            {
                Id = wallId,
                Type = WallType.Events
            };

            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());

            _permissionService.UserHasPermissionAsync(userOrg, Arg.Any<string>())
                .Returns(false);

            // Assert
            await Assert.DoesNotThrowAsync(async () =>
                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    wall,
                    createdBy,
                    permission,
                    userOrg,
                    checkForAdministrationEventPermission));
        }

        [TestCase(BasicPermissions.Post, true)]
        [TestCase(AdministrationPermissions.Post, false)]
        [TestCase(BasicPermissions.Post, false)]
        [TestCase(AdministrationPermissions.Post, true)]
        public async Task Should_Throw_When_Permission_Is_Not_Found(string permission, bool checkForAdministrationEventPermission)
        {
            // Arrange
            const string userId = "id";
            const string createdBy = "other id";
            const int wallId = 1;

            var userOrg = new UserAndOrganizationDto
            {
                UserId = userId,
                OrganizationId = 1
            };

            var wall = new Wall
            {
                Id = wallId,
                Type = WallType.Events
            };

            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());

            _permissionService.UserHasPermissionAsync(userOrg, Arg.Any<string>())
                .Returns(false);

            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () =>
                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    wall,
                    createdBy,
                    permission,
                    userOrg,
                    checkForAdministrationEventPermission));
        }

        [TestCase(BasicPermissions.Post, true)]
        [TestCase(AdministrationPermissions.Post, false)]
        [TestCase(BasicPermissions.Post, false)]
        [TestCase(AdministrationPermissions.Post, true)]
        public async Task Should_Not_Throw_When_Permission_Is_Found(string permission, bool checkForAdministrationEventPermission)
        {
            // Arrange
            const string userId = "id";
            const string createdBy = "other id";
            const int wallId = 1;

            var userOrg = new UserAndOrganizationDto
            {
                UserId = userId,
                OrganizationId = 1
            };

            var wall = new Wall
            {
                Id = wallId,
                Type = WallType.Events
            };

            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());

            _permissionService.UserHasPermissionAsync(userOrg, Arg.Any<string>())
                .Returns(true);

            // Assert
            await Assert.DoesNotThrowAsync(async () =>
                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    wall,
                    createdBy,
                    permission,
                    userOrg,
                    checkForAdministrationEventPermission));
        }

        [Test]
        public async Task Should_Return_Emoji_Name_Of_Post_And_Comment_Reactions()
        {
            MockPostsForFollowedFeed();
            MockEventPermission(true);
            _usersDbSet.SetDbSetDataForAsync(new List<ApplicationUser> { new() { Id = FeedUserId, FirstName = "Feed", LastName = "User" } });
            var post = _postsDbSet.First(p => p.Id == FollowedWallId);
            post.Likes.Add(new Like(FeedUserId, LikeTypeEnum.Emoji, "party-parrot"));
            _commentsDbSet.SetDbSetDataForAsync(new List<Comment>
            {
                new()
                {
                    Id = 1,
                    PostId = post.Id,
                    Post = post,
                    AuthorId = FeedUserId,
                    Likes = new LikesCollection { new Like(FeedUserId, LikeTypeEnum.Emoji, "tada") }
                }
            });

            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            var returned = posts.First(p => p.WallId == FollowedWallId);
            Assert.That(returned.Likes.Single().Type, Is.EqualTo(LikeTypeEnum.Emoji));
            Assert.That(returned.Likes.Single().EmojiName, Is.EqualTo("party-parrot"));
            Assert.That(returned.Comments.Single().Likes.Single().EmojiName, Is.EqualTo("tada"));
        }

        [Test]
        public async Task Should_Return_Event_Wall_Posts_With_Event_Id_In_Followed_Feed()
        {
            // Arrange
            var eventId = MockPostsForFollowedFeed();
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.WallId), Is.EquivalentTo(new[] { FollowedWallId, EventWallId }));
            Assert.That(posts.First(p => p.WallId == EventWallId).EventId, Is.EqualTo(eventId));
            Assert.That(posts.First(p => p.WallId == FollowedWallId).EventId, Is.Null);
        }

        [TestCase(WallsListFilter.All)]
        [TestCase(WallsListFilter.NotHiddenFromAllWalls)]
        [TestCase(WallsListFilter.NotFollowed)]
        public async Task Should_Not_Return_Event_Wall_Posts_For_Filters_Other_Than_Followed(WallsListFilter filter)
        {
            // Arrange
            MockPostsForFollowedFeed();
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), filter)).ToList();

            // Assert
            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Not_Return_Event_Wall_Posts_When_User_Has_No_Event_Permission()
        {
            // Arrange
            MockPostsForFollowedFeed();
            MockEventPermission(false);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Return_Event_Wall_Posts_Long_After_The_Event_Ended()
        {
            // Arrange
            MockPostsForFollowedFeed(eventEndDate: DateTime.UtcNow.AddYears(-2), eventPostLastActivity: DateTime.UtcNow.AddYears(-2));
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.True);
        }

        [Test]
        public async Task Should_Not_Return_Event_Wall_Posts_When_User_Did_Not_Join_The_Event()
        {
            // Arrange
            MockPostsForFollowedFeed(isEventWallMember: false);
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Not_Return_Event_Wall_Posts_From_Another_Organization()
        {
            // Arrange
            MockPostsForFollowedFeed(eventOrganizationId: 3);
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Return_Event_Id_For_A_Single_Event_Wall_Post()
        {
            // Arrange
            var eventId = MockPostsForFollowedFeed();

            // Act
            var eventPost = await _wallService.GetWallPostAsync(FeedUser(), EventWallId);
            var followedWallPost = await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId);

            // Assert
            Assert.That(eventPost.EventId, Is.EqualTo(eventId));
            Assert.That(followedWallPost.EventId, Is.Null);
        }

        [Test]
        public async Task Should_Return_Event_Wall_Posts_In_Search_Results()
        {
            var eventId = MockPostsForFollowedFeed();
            MockEventPermission(true);

            var posts = (await _wallService.SearchWallAsync(PostBody, FeedUser(), 1, 10)).ToList();

            Assert.That(posts.Select(p => p.WallId), Is.EquivalentTo(new[] { FollowedWallId, EventWallId }));
            Assert.That(posts.First(p => p.WallId == EventWallId).EventId, Is.EqualTo(eventId));
        }

        [TestCase("Jonas")]
        [TestCase("Jonaitis")]
        [TestCase("Jonas Jon")]
        public async Task Should_Find_Posts_By_Author_Name_In_Search_Results(string search)
        {
            MockPostsForFollowedFeed(author: new ApplicationUser { Id = FeedUserId, FirstName = "Jonas", LastName = "Jonaitis" });
            MockEventPermission(false);

            var posts = (await _wallService.SearchWallAsync(search, FeedUser(), 1, 10)).ToList();

            Assert.That(posts.Select(p => p.WallId), Is.EquivalentTo(new[] { FollowedWallId }));
        }

        [Test]
        public async Task Should_Not_Find_Hidden_Posts_By_Author_Name_In_Search_Results()
        {
            MockPostsForFollowedFeed(author: new ApplicationUser { Id = FeedUserId, FirstName = "Jonas", LastName = "Jonaitis" }, isPostHidden: true);
            MockEventPermission(false);

            var posts = (await _wallService.SearchWallAsync("Jonas", FeedUser(), 1, 10)).ToList();

            Assert.That(posts, Is.Empty);
        }

        [Test]
        public async Task Should_Not_Return_Event_Wall_Posts_In_Search_Results_When_User_Has_No_Event_Permission()
        {
            MockPostsForFollowedFeed();
            MockEventPermission(false);

            var posts = (await _wallService.SearchWallAsync(PostBody, FeedUser(), 1, 10)).ToList();

            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Not_Return_Event_Wall_Posts_In_Search_Results_When_User_Did_Not_Join_The_Event()
        {
            MockPostsForFollowedFeed(isEventWallMember: false);
            MockEventPermission(true);

            var posts = (await _wallService.SearchWallAsync(PostBody, FeedUser(), 1, 10)).ToList();

            Assert.That(posts.Any(p => p.WallId == EventWallId), Is.False);
        }

        [Test]
        public async Task Should_Attach_Shared_Event_Summaries_With_One_Lookup_Per_Page()
        {
            // Arrange
            var sharedEventId = Guid.NewGuid();
            var summary = new SharedEventSummaryDto { Id = sharedEventId, Name = "Pizza Friday" };
            MockPostsForFollowedFeed(sharedEventId: sharedEventId.ToString());
            MockEventPermission(true);
            _sharedEventSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<Guid, SharedEventSummaryDto> { [sharedEventId] = summary });

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts, Has.Count.EqualTo(2));
            Assert.That(posts.Select(p => p.SharedEvent), Is.All.SameAs(summary));
            await _sharedEventSummaryService.Received(1).GetSummariesAsync(
                Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { sharedEventId })),
                Arg.Is<UserAndOrganizationDto>(u => u.UserId == FeedUserId),
                Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Should_Leave_The_Summary_Empty_When_The_Shared_Event_Is_Not_Returned()
        {
            // Arrange
            MockPostsForFollowedFeed(sharedEventId: Guid.NewGuid().ToString());
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.SharedEvent), Is.All.Null);
        }

        [TestCase(null)]
        [TestCase("not-a-guid")]
        public async Task Should_Not_Look_Up_Shared_Events_When_No_Post_Shares_One(string sharedEventId)
        {
            // Arrange
            MockPostsForFollowedFeed(sharedEventId: sharedEventId);
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.SharedEvent), Is.All.Null);
            await _sharedEventSummaryService.DidNotReceiveWithAnyArgs().GetSummariesAsync(default, default, default);
        }

        [Test]
        public async Task Should_Attach_The_Shared_Event_Summary_To_A_Single_Post()
        {
            // Arrange
            var sharedEventId = Guid.NewGuid();
            var summary = new SharedEventSummaryDto { Id = sharedEventId };
            MockPostsForFollowedFeed(sharedEventId: sharedEventId.ToString());
            _sharedEventSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<Guid, SharedEventSummaryDto> { [sharedEventId] = summary });

            // Act
            var post = await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId);

            // Assert
            Assert.That(post.SharedEvent, Is.SameAs(summary));
        }

        [Test]
        public async Task Should_Attach_Shared_Video_Summaries_With_One_Lookup_Per_Page()
        {
            // Arrange
            var summary = new SharedVideoSummaryDto { Id = 7, Title = "All-Hands April" };
            MockPostsForFollowedFeed(sharedVideoId: 7);
            MockEventPermission(true);
            _sharedVideoSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<int, SharedVideoSummaryDto> { [7] = summary });

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts, Has.Count.EqualTo(2));
            Assert.That(posts.Select(p => p.SharedVideoId), Is.All.EqualTo(7));
            Assert.That(posts.Select(p => p.SharedVideo), Is.All.SameAs(summary));
            await _sharedVideoSummaryService.Received(1).GetSummariesAsync(
                Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 7 })),
                Arg.Is<UserAndOrganizationDto>(u => u.UserId == FeedUserId),
                Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task Should_Keep_The_Shared_Video_Id_But_No_Summary_When_The_Video_Is_Not_Returned()
        {
            // Arrange
            MockPostsForFollowedFeed(sharedVideoId: 7);
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.SharedVideoId), Is.All.EqualTo(7));
            Assert.That(posts.Select(p => p.SharedVideo), Is.All.Null);
        }

        [Test]
        public async Task Should_Not_Look_Up_Shared_Videos_When_No_Post_Shares_One()
        {
            // Arrange
            MockPostsForFollowedFeed();
            MockEventPermission(true);

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.SharedVideo), Is.All.Null);
            await _sharedVideoSummaryService.DidNotReceiveWithAnyArgs().GetSummariesAsync(default, default, default);
        }

        [Test]
        public async Task Should_Attach_The_Shared_Video_Summary_To_A_Single_Post()
        {
            // Arrange
            var summary = new SharedVideoSummaryDto { Id = 7 };
            MockPostsForFollowedFeed(sharedVideoId: 7);
            _sharedVideoSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<int, SharedVideoSummaryDto> { [7] = summary });

            // Act
            var post = await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId);

            // Assert
            Assert.That(post.SharedVideo, Is.SameAs(summary));
        }

        [Test]
        public async Task Should_Leave_The_Shared_Event_And_Video_Out_Of_Hidden_Posts()
        {
            // Arrange
            var sharedEventId = Guid.NewGuid();
            MockPostsForFollowedFeed(isPostHidden: true, sharedEventId: sharedEventId.ToString(), sharedVideoId: 7);
            MockEventPermission(true);
            _sharedEventSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<Guid, SharedEventSummaryDto> { [sharedEventId] = new() { Id = sharedEventId } });
            _sharedVideoSummaryService
                .GetSummariesAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<UserAndOrganizationDto>(), Arg.Any<CancellationToken>())
                .Returns(new Dictionary<int, SharedVideoSummaryDto> { [7] = new() { Id = 7 } });

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.Followed)).ToList();
            posts.Add(await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId));

            // Assert
            Assert.That(posts, Has.Count.EqualTo(3));
            Assert.That(posts.Select(p => p.SharedEventId), Is.All.Null);
            Assert.That(posts.Select(p => p.SharedEvent), Is.All.Null);
            Assert.That(posts.Select(p => p.SharedVideoId), Is.All.Null);
            Assert.That(posts.Select(p => p.SharedVideo), Is.All.Null);
            await _sharedEventSummaryService.DidNotReceiveWithAnyArgs().GetSummariesAsync(default, default, default);
            await _sharedVideoSummaryService.DidNotReceiveWithAnyArgs().GetSummariesAsync(default, default, default);
        }

        [Test]
        public async Task Should_Return_The_Comments_Of_A_Single_Post_In_The_Same_Order_As_The_Feed()
        {
            // Arrange: a mocked DbSet ignores Include, so this needs EF. The in-memory provider returns rows in the
            // order they were saved, while SQL Server would mostly return them by id even without the ordering.
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using (var arrangeContext = new ShroomsDbContext(options))
            {
                arrangeContext.Add(new Wall { Id = FollowedWallId, OrganizationId = FeedUser().OrganizationId, Type = WallType.UserCreated, Name = "Wall" });
                arrangeContext.Add(new Post { Id = 5, WallId = FollowedWallId, MessageBody = PostBody, Likes = new LikesCollection() });
                await arrangeContext.SaveChangesAsync(false);

                foreach (var commentId in new[] { 30, 10, 20 })
                {
                    arrangeContext.Add(new Comment { Id = commentId, PostId = 5, MessageBody = "comment", Likes = new LikesCollection() });
                    await arrangeContext.SaveChangesAsync(false);
                }
            }

            await using var dbContext = new ShroomsDbContext(options);
            var wallService = new WallService(ModelMapper.Create(), new UnitOfWork2(dbContext), _permissionService, _sharedEventSummaryService, _sharedVideoSummaryService);

            // Act
            var feedPost = (await wallService.GetWallPostsAsync(1, 10, FeedUser(), FollowedWallId)).Single();
            var singlePost = await wallService.GetWallPostAsync(FeedUser(), 5);

            // Assert
            Assert.That(feedPost.Comments.Select(comment => comment.Id), Is.EqualTo(new[] { 10, 20, 30 }));
            Assert.That(singlePost.Comments.Select(comment => comment.Id), Is.EqualTo(new[] { 10, 20, 30 }));
        }

        [Test]
        public void Should_Stop_The_Single_Post_Query_When_The_Token_Is_Cancelled()
        {
            // Arrange
            MockPostsForFollowedFeed();

            // Act & Assert
            Assert.That(
                async () => await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public async Task Should_Pass_The_Token_To_The_Shared_Summaries_Of_A_Single_Post()
        {
            // Arrange
            using var source = new CancellationTokenSource();
            MockPostsForFollowedFeed(sharedEventId: Guid.NewGuid().ToString(), sharedVideoId: 7);

            // Act
            await _wallService.GetWallPostAsync(FeedUser(), FollowedWallId, source.Token);

            // Assert
            await _sharedEventSummaryService.Received(1).GetSummariesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<UserAndOrganizationDto>(), source.Token);
            await _sharedVideoSummaryService.Received(1).GetSummariesAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<UserAndOrganizationDto>(), source.Token);
        }

        [Test]
        public async Task Should_Not_Return_Main_Wall_Of_Another_Organization_In_Followed_Walls_List()
        {
            // Arrange
            MockWallsForScopes();

            // Act
            var walls = (await _wallService.GetWallsListAsync(FeedUser(), WallsListFilter.Followed)).ToList();

            // Assert
            Assert.That(walls.Select(w => w.Id), Is.EquivalentTo(new[] { MainWallId, FollowedHiddenWallId }));
            Assert.That(walls.All(w => w.IsFollowing), Is.True);
        }

        [TestCase(WallsListFilter.Followed, new[] { MainWallId, FollowedHiddenWallId })]
        [TestCase(WallsListFilter.NotHiddenFromAllWalls, new[] { MainWallId, FollowedHiddenWallId, NotFollowedWallId })]
        [TestCase(WallsListFilter.All, new[] { MainWallId, FollowedHiddenWallId, NotFollowedWallId, NotFollowedHiddenWallId })]
        [TestCase(WallsListFilter.NotFollowed, new[] { NotFollowedWallId, NotFollowedHiddenWallId })]
        public async Task Should_Return_Feed_Posts_Only_From_Walls_Matching_The_Filter(WallsListFilter filter, int[] expectedWallIds)
        {
            // Arrange
            MockWallsForScopes();

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), filter)).ToList();
            var walls = (await _wallService.GetWallsListAsync(FeedUser(), filter)).ToList();

            // Assert
            Assert.That(posts.Select(p => p.WallId), Is.EquivalentTo(expectedWallIds));
            Assert.That(walls.Select(w => w.Id), Is.EquivalentTo(expectedWallIds));
        }

        [Test]
        public async Task Should_Order_Feed_Posts_By_Last_Activity_And_Page_Them()
        {
            // Arrange
            MockWallsForScopes();

            // Act
            var firstPage = (await _wallService.GetAllPostsAsync(1, 2, FeedUser(), WallsListFilter.All)).ToList();
            var secondPage = (await _wallService.GetAllPostsAsync(2, 2, FeedUser(), WallsListFilter.All)).ToList();

            // Assert
            Assert.That(firstPage.Select(p => p.Id), Is.EqualTo(new[] { MainWallId, FollowedHiddenWallId }));
            Assert.That(secondPage.Select(p => p.Id), Is.EqualTo(new[] { NotFollowedWallId, NotFollowedHiddenWallId }));
        }

        [Test]
        public async Task Should_Map_Feed_Post_Authors_Likes_And_Moderation()
        {
            // Arrange
            MockWallsForScopes();

            // Act
            var posts = (await _wallService.GetAllPostsAsync(1, 10, FeedUser(), WallsListFilter.All)).ToList();

            // Assert
            var moderatedWallPost = posts.Single(p => p.WallId == FollowedHiddenWallId);
            Assert.That(moderatedWallPost.CanModerate, Is.True);
            Assert.That(moderatedWallPost.Comments.Single().CanModerate, Is.True);
            Assert.That(moderatedWallPost.Comments.Single().Author.FullName, Is.EqualTo("Jane Doe"));

            var otherWallPost = posts.Single(p => p.WallId == NotFollowedWallId);
            Assert.That(otherWallPost.CanModerate, Is.False);
            Assert.That(otherWallPost.Author.UserId, Is.EqualTo(OtherUserId));
            Assert.That(otherWallPost.Author.FullName, Is.EqualTo("Jane Doe"));
            Assert.That(otherWallPost.Author.PictureId, Is.EqualTo("jane.jpg"));
            Assert.That(otherWallPost.Likes.Select(l => l.UserId), Is.EqualTo(new[] { OtherUserId }));
            Assert.That(otherWallPost.Likes.Single().FullName, Is.EqualTo("Jane Doe"));
            Assert.That(otherWallPost.IsLiked, Is.False);

            var deletedAuthorPost = posts.Single(p => p.WallId == NotFollowedHiddenWallId);
            Assert.That(deletedAuthorPost.Author.FullName, Is.EqualTo(BusinessLayerConstants.DeletedUserName));
        }

        private static UserAndOrganizationDto FeedUser()
        {
            return new UserAndOrganizationDto { UserId = FeedUserId, OrganizationId = 2 };
        }

        private void MockEventPermission(bool hasPermission)
        {
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), BasicPermissions.Event, Arg.Any<CancellationToken>()).Returns(hasPermission);
        }

        // Wall 1 is a user created wall the user follows, wall 2 is the wall of an event the user joined; each holds one post with the same id as its wall.
        private Guid MockPostsForFollowedFeed(
            bool isEventWallMember = true,
            int eventOrganizationId = 2,
            DateTime? eventPostLastActivity = null,
            DateTime? eventEndDate = null,
            string sharedEventId = null,
            ApplicationUser author = null,
            bool isPostHidden = false,
            int? sharedVideoId = null)
        {
            var followedWallMember = new WallMember { Id = 1, UserId = FeedUserId, WallId = FollowedWallId };
            var eventWallMembers = isEventWallMember
                ? new List<WallMember> { new() { Id = 2, UserId = FeedUserId, WallId = EventWallId } }
                : new List<WallMember>();

            var followedWall = new Wall
            {
                Id = FollowedWallId,
                Name = "Followed wall",
                Type = WallType.UserCreated,
                OrganizationId = 2,
                Members = new List<WallMember> { followedWallMember },
                Moderators = new List<WallModerator>(),
                Posts = new List<Post>()
            };

            var eventWall = new Wall
            {
                Id = EventWallId,
                Name = "Event wall",
                Type = WallType.Events,
                OrganizationId = eventOrganizationId,
                Members = eventWallMembers,
                Moderators = new List<WallModerator>(),
                Posts = new List<Post>()
            };

            var followedWallPost = new Post
            {
                Id = FollowedWallId,
                WallId = FollowedWallId,
                Wall = followedWall,
                AuthorId = FeedUserId,
                Author = author,
                IsHidden = isPostHidden,
                MessageBody = PostBody,
                SharedEventId = sharedEventId,
                SharedVideoId = sharedVideoId,
                LastActivity = DateTime.UtcNow,
                Comments = new List<Comment>(),
                Likes = new LikesCollection()
            };

            var eventWallPost = new Post
            {
                Id = EventWallId,
                WallId = EventWallId,
                Wall = eventWall,
                AuthorId = FeedUserId,
                Author = author,
                IsHidden = isPostHidden,
                MessageBody = PostBody,
                SharedEventId = sharedEventId,
                SharedVideoId = sharedVideoId,
                LastActivity = eventPostLastActivity ?? DateTime.UtcNow.AddMinutes(-1),
                Comments = new List<Comment>(),
                Likes = new LikesCollection()
            };

            var posts = new List<Post> { followedWallPost, eventWallPost };

            followedWall.Posts = new List<Post> { followedWallPost };
            eventWall.Posts = new List<Post> { eventWallPost };

            var eventId = Guid.NewGuid();
            var events = new List<Event>
            {
                new()
                {
                    Id = eventId,
                    Name = "Event",
                    OrganizationId = eventOrganizationId,
                    WallId = EventWallId,
                    Wall = eventWall,
                    EndDate = eventEndDate ?? DateTime.UtcNow.AddDays(-1)
                }
            };

            _wallsDbSet.SetDbSetDataForAsync(new List<Wall> { followedWall, eventWall });
            _wallUsersDbSet.SetDbSetDataForAsync(new List<WallMember> { followedWallMember }.Concat(eventWallMembers).ToList());
            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());
            _postsDbSet.SetDbSetDataForAsync(posts);
            _postWatchersDbSet.SetDbSetDataForAsync(new List<PostWatcher>());
            _eventsDbSet.SetDbSetDataForAsync(events);

            return eventId;
        }

        // Organization 2 has a Main wall the feed user is a member of, a hidden wall the feed user follows and moderates, and two walls they don't follow
        // (one hidden); organization 3 has a Main wall with a member. Each wall holds one post with the wall's id, newest first.
        private void MockWallsForScopes()
        {
            var followedHiddenWallMember = new WallMember { Id = 1, UserId = FeedUserId, WallId = FollowedHiddenWallId };
            var otherOrganizationMember = new WallMember { Id = 2, UserId = OtherUserId, WallId = OtherOrganizationMainWallId };
            var mainWallMember = new WallMember { Id = 3, UserId = FeedUserId, WallId = MainWallId };

            Wall CreateWall(int id, WallType type, int organizationId, bool isHidden, params WallMember[] members) => new()
            {
                Id = id,
                Name = $"Wall {id}",
                Type = type,
                OrganizationId = organizationId,
                IsHiddenFromAllWalls = isHidden,
                Members = members.ToList(),
                Moderators = new List<WallModerator>(),
                Posts = new List<Post>()
            };

            var walls = new List<Wall>
            {
                CreateWall(MainWallId, WallType.Main, 2, false, mainWallMember),
                CreateWall(FollowedHiddenWallId, WallType.UserCreated, 2, true, followedHiddenWallMember),
                CreateWall(NotFollowedWallId, WallType.UserCreated, 2, false),
                CreateWall(NotFollowedHiddenWallId, WallType.UserCreated, 2, true),
                CreateWall(OtherOrganizationMainWallId, WallType.Main, 3, false, otherOrganizationMember)
            };

            var now = DateTime.UtcNow;
            var posts = walls
                .Select((wall, index) =>
                {
                    var post = new Post
                    {
                        Id = wall.Id,
                        WallId = wall.Id,
                        Wall = wall,
                        AuthorId = FeedUserId,
                        MessageBody = PostBody,
                        LastActivity = now.AddMinutes(-index),
                        Comments = new List<Comment>(),
                        Likes = new LikesCollection()
                    };

                    wall.Posts.Add(post);
                    return post;
                })
                .ToList();

            var notFollowedWallPost = posts.Single(p => p.Id == NotFollowedWallId);
            notFollowedWallPost.AuthorId = OtherUserId;
            notFollowedWallPost.Likes.Add(new Like(OtherUserId, LikeTypeEnum.Like));
            notFollowedWallPost.Likes.Add(new Like("deletedUser", LikeTypeEnum.Like));

            posts.Single(p => p.Id == NotFollowedHiddenWallId).AuthorId = "deletedUser";

            var moderatedWallPost = posts.Single(p => p.Id == FollowedHiddenWallId);
            moderatedWallPost.Comments.Add(new Comment
            {
                Id = 1,
                PostId = moderatedWallPost.Id,
                Post = moderatedWallPost,
                AuthorId = OtherUserId,
                MessageBody = "comment",
                Likes = new LikesCollection()
            });

            var users = new List<ApplicationUser>
            {
                new() { Id = FeedUserId, FirstName = "Feed", LastName = "User", OrganizationId = 2 },
                new() { Id = OtherUserId, FirstName = "Jane", LastName = "Doe", PictureId = "jane.jpg", OrganizationId = 2 }
            };

            _wallsDbSet.SetDbSetDataForAsync(walls);
            _wallUsersDbSet.SetDbSetDataForAsync(new List<WallMember> { followedHiddenWallMember, otherOrganizationMember, mainWallMember });
            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>
            {
                new() { Id = 1, UserId = FeedUserId, User = users[0], WallId = FollowedHiddenWallId },
                new() { Id = 2, UserId = OtherUserId, User = users[1], WallId = NotFollowedWallId }
            });
            _postsDbSet.SetDbSetDataForAsync(posts);
            _commentsDbSet.SetDbSetDataForAsync(posts.SelectMany(p => p.Comments).ToList());
            _postWatchersDbSet.SetDbSetDataForAsync(new List<PostWatcher>());
            _eventsDbSet.SetDbSetDataForAsync(new List<Event>());
            _usersDbSet.SetDbSetDataForAsync(users);
        }

        private static void MockRoleService(IRoleService roleService)
        {
            var newRoleId = Guid.NewGuid().ToString();
            roleService.GetRoleIdByNameAsync(Roles.NewUser).Returns(newRoleId);
            roleService.ExcludeUsersWithRole(newRoleId).ReturnsForAnyArgs(x => true);
        }

        private void MockWallsForDelete()
        {
            var walls = new List<Wall>
            {
                new()
                {
                    Id = 1,
                    Type = WallType.Main,
                    OrganizationId = 2,
                    Moderators = new List<WallModerator>
                    {
                        new()
                        {
                            Id = 2,
                            UserId = "userId",
                            WallId = 2
                        }
                    }
                },
                new()
                {
                    Id = 2,
                    Type = WallType.UserCreated,
                    OrganizationId = 2,
                    Moderators = new List<WallModerator>
                    {
                        new()
                        {
                            Id = 2,
                            UserId = "userId",
                            WallId = 2
                        }
                    }
                },
                new()
                {
                    Id = 3,
                    Type = WallType.Events,
                    OrganizationId = 2,
                    Moderators = new List<WallModerator>
                    {
                        new()
                        {
                            Id = 3,
                            UserId = "userId",
                            WallId = 3
                        }
                    }
                }
            };

            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());
        }

        private void MockWallsForDetails()
        {
            var members = new List<WallMember>
            {
                new()
                    { UserId = "userId" }
            };
            var members1 = new List<WallMember>
            {
                new()
                    { Id = 2, UserId = "user1", WallId = 2 }
            };

            var moderators = new List<WallModerator>
            {
                new()
                    { Id = 2, UserId = "userId", WallId = 2 }
            };

            var walls = new List<Wall>
            {
                new()
                {
                    Id = 1,
                    Name = "Wall",
                    Type = WallType.UserCreated,
                    Description = "Description",
                    Logo = "Logo.jpg",
                    Members = members,
                    OrganizationId = 2,
                    IsHiddenFromAllWalls = true,
                    CreatedBy = "creator1"
                },
                new()
                {
                    Id = 2,
                    Name = "Wall2",
                    Type = WallType.UserCreated,
                    Description = "Description2",
                    Logo = "Logo2.jpg",
                    Moderators = moderators,
                    Members = members1,
                    OrganizationId = 2,
                    IsHiddenFromAllWalls = false,
                    CreatedBy = "creator2"
                }
            };

            var user = new ApplicationUser { Id = "user1", FirstName = "name", LastName = "surname" };

            var wallModerators = new List<WallModerator>
            {
                new()
                {
                    Id = 1,
                    UserId = "user1",
                    WallId = 1,
                    User = user
                },
                new()
                {
                    Id = 2,
                    UserId = "user1",
                    WallId = 2,
                    User = user
                }
            };

            _wallModeratorDbSet.SetDbSetDataForAsync(wallModerators);
            _wallsDbSet.SetDbSetDataForAsync(walls);
        }

        // Wall 1 is hidden and followed by member1; wall 2 is visible and followed by nobody.
        private void MockWallsForList()
        {
            var wall1Members = new List<WallMember>
            {
                new()
                    { Id = 1, UserId = "member1", WallId = 1 }
            };

            var walls = new List<Wall>
            {
                new()
                {
                    Id = 1,
                    Name = "Hidden wall",
                    Type = WallType.UserCreated,
                    OrganizationId = 2,
                    IsHiddenFromAllWalls = true,
                    CreatedBy = "creator1",
                    Members = wall1Members,
                    Moderators = new List<WallModerator>(),
                    Posts = new List<Post>()
                },
                new()
                {
                    Id = 2,
                    Name = "Visible wall",
                    Type = WallType.UserCreated,
                    OrganizationId = 2,
                    IsHiddenFromAllWalls = false,
                    CreatedBy = "creator2",
                    Members = new List<WallMember>(),
                    Moderators = new List<WallModerator>(),
                    Posts = new List<Post>()
                }
            };

            _wallsDbSet.SetDbSetDataForAsync(walls);
            _wallUsersDbSet.SetDbSetDataForAsync(wall1Members);
            _wallModeratorDbSet.SetDbSetDataForAsync(new List<WallModerator>());
        }

        private void MockWallsForAddRemoveModerators()
        {
            var walls = new List<Wall>
            {
                new()
                {
                    Name = "Wall",
                    Id = 1,
                    Moderators = new List<WallModerator>
                    {
                        new()
                        {
                            Id = 1,
                            UserId = "user1",
                            WallId = 1
                        }
                    },
                    OrganizationId = 2
                }
            };

            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());
            _wallUsersDbSet.SetDbSetDataForAsync(new List<WallMember>().AsQueryable());
        }

        private void MockWallsForJoinLeave()
        {
            var member1 = new WallMember { Id = 1, UserId = "user1", WallId = 1 };
            var member2 = new WallMember { Id = 2, UserId = "user1", WallId = 2 };
            var member3 = new WallMember { Id = 3, UserId = "user1", WallId = 3 };
            var member4 = new WallMember { Id = 3, UserId = "user2", WallId = 4 };

            var walls = new List<Wall>
            {
                new()
                {
                    Name = "defaultWall",
                    Id = 1,
                    Members = new List<WallMember> { member1 },
                    OrganizationId = 2,
                    Type = WallType.Main,
                    Moderators = new List<WallModerator>()
                },
                new()
                {
                    Name = "wall1",
                    Id = 2,
                    Members = new List<WallMember> { member2 },
                    OrganizationId = 1,
                    Type = WallType.UserCreated,
                    Moderators = new List<WallModerator>()
                },
                new()
                {
                    Name = "wall2",
                    Id = 3,
                    Members = new List<WallMember> { member3 },
                    OrganizationId = 2,
                    Type = WallType.UserCreated,
                    Moderators = new List<WallModerator>
                    {
                        new()
                        {
                            UserId = "user1",
                            WallId = 3
                        }
                    }
                },
                new()
                {
                    Name = "EventWall",
                    Id = 4,
                    Members = new List<WallMember> { member4 },
                    OrganizationId = 2,
                    Type = WallType.Events,
                    Moderators = new List<WallModerator>()
                }
            };

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user2", FirstName = "fname", LastName = "lname", PictureId = "pic", OrganizationId = 1 }
            };

            _usersDbSet.SetDbSetDataForAsync(users);
            _wallsDbSet.SetDbSetDataForAsync(walls);
        }
    }
}
