using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Administration;
using Shrooms.Domain.Services.BlacklistUsers;
using Shrooms.Domain.Services.Impersonate;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Picture;
using Shrooms.Domain.Services.Projects;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.UserService;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.WebViewModels.Models.User;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.Controllers.WebApi
{
    /// <summary>
    /// ApplicationUser/PutJobInfo against an in-memory database: who may change a user's roles.
    /// </summary>
    [TestFixture]
    public class UserJobInfoRolesTests
    {
        private const int OrganizationId = 1;

        // The user SetUpControllerForTesting signs in.
        private const string CallerId = "1";
        private const string ColleagueId = "colleague";

        private const string UserRoleId = "role-user";
        private const string AdminRoleId = "role-admin";

        private static readonly DateTime NewEmploymentDate = new DateTime(2020, 5, 4);

        private ShroomsDbContext _dbContext;
        private ShroomsUserManager _userManager;
        private IPermissionService _permissionService;
        private IKudosService _kudosService;
        private UserDeprecatedController _controller;

        [SetUp]
        public async Task SetUp()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);
            _dbContext.Set<ApplicationRole>().AddRange(
                new ApplicationRole { Id = UserRoleId, Name = Roles.User, OrganizationId = OrganizationId },
                new ApplicationRole { Id = AdminRoleId, Name = Roles.Admin, OrganizationId = OrganizationId });
            _dbContext.Set<ApplicationUser>().AddRange(Employee(CallerId), Employee(ColleagueId));
            await _dbContext.SaveChangesAsync(false);
            _dbContext.ChangeTracker.Clear();

            _userManager = Substitute.For<ShroomsUserManager>(
                Substitute.For<IUserStore<ApplicationUser>>(),
                null, null, null, null, null, null, null,
                Substitute.For<ILogger<UserManager<ApplicationUser>>>(),
                Substitute.For<ICustomCache<string, IEnumerable<string>>>());
            _userManager.GetRolesAsync(Arg.Any<ApplicationUser>()).Returns(new List<string> { Roles.User });

            _permissionService = Substitute.For<IPermissionService>();
            Grant(AdministrationPermissions.ApplicationUser);
            _kudosService = Substitute.For<IKudosService>();

            var appSettings = Substitute.For<IApplicationSettings>();
            appSettings.DefaultOrganizationId.Returns(OrganizationId);

            _controller = new UserDeprecatedController(
                ModelMapper.Create(),
                new EfUnitOfWork(_dbContext, appSettings),
                _userManager,
                Substitute.For<IImpersonateService>(),
                Substitute.For<IAdministrationUsersService>(),
                _permissionService,
                Substitute.For<IOrganizationService>(),
                Substitute.For<IUserService>(),
                Substitute.For<ICustomCache<string, IEnumerable<string>>>(),
                Substitute.For<IRoleService>(),
                Substitute.For<IProjectsService>(),
                _kudosService,
                Substitute.For<IPictureService>(),
                Substitute.For<IBlacklistService>());
            _controller.SetUpControllerForTesting();
        }

        [TearDown]
        public void TearDown()
        {
            _userManager.Dispose();
            _dbContext.Dispose();
        }

        [TestCase(CallerId, UserRoleId, AdminRoleId)]
        [TestCase(ColleagueId, UserRoleId, AdminRoleId)]
        [TestCase(ColleagueId, AdminRoleId)]
        [TestCase(ColleagueId)]
        [TestCase(ColleagueId, UserRoleId, "unknown-role")]
        public async Task PutJobInfo_ChangedRolesWithoutTheRolePermission_IsForbiddenAndSavesNothing(string userId, params string[] roleIds)
        {
            var response = await _controller.PutJobInfo(JobInfo(userId, roleIds));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.Forbidden));
            await AssertRolesUntouchedAsync();
            Assert.That(await EmploymentDateAsync(userId), Is.Not.EqualTo(NewEmploymentDate));
        }

        [Test]
        public async Task PutJobInfo_SameRolesWithoutTheRolePermission_SavesTheRest()
        {
            var response = await _controller.PutJobInfo(JobInfo(ColleagueId, UserRoleId));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.OK));
            await AssertRolesUntouchedAsync();
            Assert.That(await EmploymentDateAsync(ColleagueId), Is.EqualTo(NewEmploymentDate));
        }

        [Test]
        public async Task PutJobInfo_NoRolesSentWithoutTheRolePermission_SavesTheRest()
        {
            var request = JobInfo(ColleagueId);
            request.RoleIds = null;

            var response = await _controller.PutJobInfo(request);

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.OK));
            await AssertRolesUntouchedAsync();
            Assert.That(await EmploymentDateAsync(ColleagueId), Is.EqualTo(NewEmploymentDate));
        }

        [Test]
        public async Task PutJobInfo_ChangedRolesWithTheRolePermission_ReplacesThem()
        {
            Grant(AdministrationPermissions.Role);

            var response = await _controller.PutJobInfo(JobInfo(ColleagueId, AdminRoleId));

            Assert.That(response.GetStatusCode(), Is.EqualTo(HttpStatusCode.OK));
            await _userManager.Received(1).RemoveFromRolesAsync(Arg.Is<ApplicationUser>(user => user.Id == ColleagueId), Arg.Is<IEnumerable<string>>(names => names.Single() == Roles.User));
            await _userManager.Received(1).AddToRoleAsync(Arg.Is<ApplicationUser>(user => user.Id == ColleagueId), Roles.Admin);
            await _kudosService.Received(1).RemoveWelcomeKudosWithoutPermissionAsync(Arg.Is<IReadOnlyCollection<string>>(ids => ids.Single() == ColleagueId), OrganizationId);
        }

        private void Grant(string permission)
        {
            _permissionService
                .UserHasPermissionAsync(Arg.Is<UserAndOrganizationDto>(user => user.UserId == CallerId), permission, Arg.Any<CancellationToken>())
                .Returns(true);
        }

        private async Task AssertRolesUntouchedAsync()
        {
            await _userManager.DidNotReceiveWithAnyArgs().RemoveFromRolesAsync(default, default);
            await _userManager.DidNotReceiveWithAnyArgs().AddToRoleAsync(default, default);
            await _kudosService.DidNotReceiveWithAnyArgs().RemoveWelcomeKudosWithoutPermissionAsync(default, default);
        }

        private async Task<DateTime?> EmploymentDateAsync(string userId)
        {
            _dbContext.ChangeTracker.Clear();
            return (await _dbContext.Set<ApplicationUser>().SingleAsync(user => user.Id == userId)).EmploymentDate;
        }

        private static ApplicationUser Employee(string id)
        {
            return new ApplicationUser
            {
                Id = id,
                UserName = id,
                FirstName = "First",
                LastName = "Last",
                OrganizationId = OrganizationId,
                EmploymentDate = new DateTime(2019, 1, 1)
            };
        }

        private static ApplicationUserPutJobInfoViewModel JobInfo(string userId, params string[] roleIds)
        {
            return new ApplicationUserPutJobInfoViewModel
            {
                Id = userId,
                EmploymentDate = NewEmploymentDate,
                ProjectIds = Array.Empty<int>(),
                SkillIds = Array.Empty<int>(),
                RoleIds = roleIds
            };
        }
    }
}
