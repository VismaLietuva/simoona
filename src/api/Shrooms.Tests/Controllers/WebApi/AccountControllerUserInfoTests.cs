using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Administration;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Domain.Services.RefreshTokens;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Api.Helpers;
using Shrooms.Presentation.WebViewModels.Models.AccountModels;

namespace Shrooms.Tests.Controllers.WebApi
{
    /// <summary>The MCP server reads permissions and the token scope from Account/UserInfo to pick its tools.</summary>
    [TestFixture]
    public class AccountControllerUserInfoTests
    {
        private const string UserId = "u1";

        private ShroomsDbContext _dbContext;
        private AccountController _controller;

        [SetUp]
        public void SetUp()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);
            _dbContext.Set<Organization>().Add(new Organization { Id = 1, ShortName = "test", Name = "Test", WelcomeEmail = "Welcome" });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = UserId, UserName = "ona@example.com", OrganizationId = 1 });
            _dbContext.SaveChanges(false);

            var userManager = Substitute.For<ShroomsUserManager>(
                Substitute.For<IUserStore<ApplicationUser>>(),
                null, null, null, null, null, null, null,
                Substitute.For<ILogger<UserManager<ApplicationUser>>>(),
                Substitute.For<ICustomCache<string, IEnumerable<string>>>());
            userManager.Users.Returns(_dbContext.Set<ApplicationUser>());
            userManager.GetRolesAsync(Arg.Any<ApplicationUser>()).Returns(Task.FromResult<IList<string>>(new List<string> { "User" }));

            var permissions = Substitute.For<IPermissionService>();
            permissions.GetUserPermissionsAsync(UserId, 1, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IEnumerable<string>>(new[] { "WALL_BASIC", "KUDOS_BASIC" }));

            _controller = new AccountController(
                Substitute.For<MapsterMapper.IMapper>(),
                userManager,
                permissions,
                Substitute.For<IOrganizationService>(),
                Substitute.For<IRefreshTokenService>(),
                Substitute.For<IAdministrationUsersService>(),
                Substitute.For<IApplicationSettings>(),
                Substitute.For<IJwtTokenService>(),
                Substitute.For<IReturnUrlValidator>(),
                new ExternalEmailTrust(Array.Empty<string>()),
                Substitute.For<IAuthenticationSchemeProvider>(),
                Substitute.For<IPersonalAccessTokenService>(),
                Substitute.For<ILogger<AccountController>>());
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task A_Browser_Session_Has_No_Token_Scope()
        {
            SignIn();

            var info = await UserInfoAsync();

            Assert.That(info.PersonalAccessTokenScope, Is.Null);
            Assert.That(info.Permissions, Is.EquivalentTo(new[] { "WALL_BASIC", "KUDOS_BASIC" }));
        }

        [TestCase("ReadOnly")]
        [TestCase("ReadWrite")]
        public async Task A_Personal_Access_Token_Reports_Its_Scope(string scope)
        {
            SignIn(new Claim(PersonalAccessTokenConstants.ClaimTokenId, "7"), new Claim(PersonalAccessTokenConstants.ClaimScope, scope));

            var info = await UserInfoAsync();

            Assert.That(info.PersonalAccessTokenScope, Is.EqualTo(scope));
            Assert.That(info.UserId, Is.EqualTo(UserId));
        }

        private void SignIn(params Claim[] extra)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, UserId),
                new Claim(ClaimTypes.Name, "ona@example.com"),
                new Claim(ClaimTypes.GivenName, "Ona Onaite"),
                new Claim(WebApiConstants.ClaimOrganizationId, "1"),
                new Claim(WebApiConstants.ClaimOrganizationName, "test"),
            };
            claims.AddRange(extra);

            _controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
            };
        }

        private async Task<LoggedInUserInfoViewModel> UserInfoAsync()
        {
            var result = await _controller.GetUserInfo();
            return (LoggedInUserInfoViewModel)((OkObjectResult)result).Value;
        }
    }
}
