using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Authentification.Membership;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Impersonate;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Presentation.Common.Helpers;

namespace Shrooms.Tests.DomainService
{
    /// <summary>With the real Identity user manager, as it is the one that changes the security stamp.</summary>
    [TestFixture]
    public class SessionStampTests
    {
        private const string Password = "0ld-Passw0rd";

        private ServiceProvider _provider;
        private IServiceScope _scope;
        private ShroomsUserManager _userManager;
        private IJwtTokenService _jwt;
        private ISessionStampService _stamps;
        private ImpersonateService _impersonation;

        [SetUp]
        public async Task SetUp()
        {
            var database = Guid.NewGuid().ToString();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { ["JwtSecret"] = "test-secret-key-minimum-32-characters-long!!" })
                .Build());
            services.AddSingleton(Substitute.For<ICustomCache<string, IEnumerable<string>>>());
            services.AddScoped(_ => new ShroomsDbContext(new DbContextOptionsBuilder<ShroomsDbContext>().UseInMemoryDatabase(database).Options));
            services.AddScoped<IDbContext>(sp => sp.GetRequiredService<ShroomsDbContext>());
            services.AddScoped<IUnitOfWork2>(sp => new UnitOfWork2(sp.GetRequiredService<ShroomsDbContext>()));
            services.AddIdentityCore<ApplicationUser>()
                .AddRoles<ApplicationRole>()
                .AddUserStore<ShroomsUserStore>()
                .AddUserManager<ShroomsUserManager>()
                .AddDefaultTokenProviders();
            services.AddScoped<IJwtTokenService, JwtTokenService>();
            services.AddScoped<ISessionStampService, SessionStampService>();
            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateScope();

            _userManager = _scope.ServiceProvider.GetRequiredService<ShroomsUserManager>();
            _jwt = _scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
            _stamps = _scope.ServiceProvider.GetRequiredService<ISessionStampService>();
            _impersonation = new ImpersonateService(_userManager, _jwt);

            var dbContext = _scope.ServiceProvider.GetRequiredService<ShroomsDbContext>();
            dbContext.Set<Organization>().Add(new Organization { Id = 1, ShortName = "Test", Name = "TestOrg", WelcomeEmail = "Welcome" });
            await dbContext.SaveChangesAsync(false);
            foreach (var name in new[] { "admin", "manager", "ona" })
            {
                var created = await _userManager.CreateAsync(
                    new ApplicationUser { Id = name, UserName = name, Email = $"{name}@example.com", OrganizationId = 1, EmailConfirmed = true }, Password);
                Assert.That(created.Succeeded, Is.True, string.Join("; ", created.Errors.Select(error => error.Description)));
            }
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Dispose();
            _provider.Dispose();
        }

        [Test]
        public async Task A_Password_Reset_Outdates_Earlier_Sessions_And_A_New_Sign_In_Is_Current()
        {
            var before = await SignInAsync("ona");
            var someoneElse = await SignInAsync("admin");
            Assert.That(await IsCurrentAsync(before), Is.True);

            await ResetPasswordAsync("ona");

            Assert.That(await IsCurrentAsync(before), Is.False);
            Assert.That(await IsCurrentAsync(await SignInAsync("ona")), Is.True);
            Assert.That(await IsCurrentAsync(someoneElse), Is.True);
        }

        [Test]
        public async Task Wrong_Passwords_Do_Not_Outdate_A_Session()
        {
            var session = await SignInAsync("ona");

            await _userManager.AccessFailedAsync(await _userManager.FindByIdAsync("ona"));

            Assert.That(await IsCurrentAsync(session), Is.True, "anyone who knows the username could do this");
        }

        [Test]
        public async Task The_Session_Holds_A_Hash_And_Not_The_Stamp_Itself()
        {
            var user = await _userManager.FindByIdAsync("ona");

            var session = await SignInAsync("ona");

            Assert.That(session.GetSessionStamp(), Is.Not.Empty);
            Assert.That(session.Claims.Select(claim => claim.Value), Has.None.Contains(user.SecurityStamp));
        }

        [Test]
        public async Task A_Session_Without_A_Stamp_Is_Not_Current()
        {
            var ona = new UserAndOrganizationDto { UserId = "ona", OrganizationId = 1 };

            Assert.That(await _stamps.IsCurrentAsync(null, ona), Is.False);
            Assert.That(await _stamps.IsCurrentAsync(string.Empty, ona), Is.False);
        }

        [Test]
        public async Task Impersonating_And_Reverting_Keeps_A_Current_Session_Current()
        {
            var admin = await SignInAsync("admin");

            var reverted = await RevertAsync(await ImpersonateAsync("ona", admin));

            Assert.That(reverted.Identity.GetUserId(), Is.EqualTo("admin"));
            Assert.That(await IsCurrentAsync(reverted), Is.True);
        }

        [Test]
        public async Task Impersonating_And_Reverting_Does_Not_Renew_An_Outdated_Session()
        {
            var stolen = await SignInAsync("admin");
            await ResetPasswordAsync("admin");

            var reverted = await RevertAsync(await ImpersonateAsync("ona", stolen));

            Assert.That(reverted.Identity.GetUserId(), Is.EqualTo("admin"));
            Assert.That(await IsCurrentAsync(reverted), Is.False);
        }

        [Test]
        public async Task Impersonating_Twice_Does_Not_Give_A_Current_Session_Of_The_First_Person()
        {
            var admin = await SignInAsync("admin");

            // The second call names the manager as the one to go back to, so the revert is a session as them.
            var reverted = await RevertAsync(await ImpersonateAsync("ona", await ImpersonateAsync("manager", admin)));

            Assert.That(reverted.Identity.GetUserId(), Is.EqualTo("manager"));
            Assert.That(await IsCurrentAsync(reverted), Is.False);
        }

        private async Task ResetPasswordAsync(string id)
        {
            var user = await _userManager.FindByIdAsync(id);
            var result = await _userManager.ResetPasswordAsync(user, await _userManager.GeneratePasswordResetTokenAsync(user), "N3w-Passw0rd");
            Assert.That(result.Succeeded, Is.True);
        }

        private async Task<ClaimsPrincipal> SignInAsync(string id)
        {
            return Read((await _jwt.GenerateTokenAsync(await _userManager.FindByIdAsync(id))).Token);
        }

        private async Task<ClaimsPrincipal> ImpersonateAsync(string userName, ClaimsPrincipal caller)
        {
            return Read(await _impersonation.ImpersonateUserAsync(userName, caller));
        }

        private async Task<ClaimsPrincipal> RevertAsync(ClaimsPrincipal caller)
        {
            return Read(await _impersonation.RevertImpersonationAsync(caller));
        }

        private Task<bool> IsCurrentAsync(ClaimsPrincipal session)
        {
            return _stamps.IsCurrentAsync(
                session.GetSessionStamp(),
                new UserAndOrganizationDto { UserId = session.Identity.GetUserId(), OrganizationId = session.Identity.GetOrganizationId() });
        }

        private static ClaimsPrincipal Read(string jwt)
        {
            return new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(jwt).Claims, "Bearer"));
        }
    }
}
