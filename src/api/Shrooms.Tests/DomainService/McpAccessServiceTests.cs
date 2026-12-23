using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.McpAccess;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class McpAccessServiceTests
    {
        private static readonly UserAndOrganizationDto Admin = new UserAndOrganizationDto { UserId = "admin", OrganizationId = 1 };

        private ShroomsDbContext _dbContext;
        private DateTime _now;
        private McpAccessService _service;

        [SetUp]
        public void SetUp()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);

            _dbContext.Set<Organization>().Add(new Organization { Id = 1, ShortName = "Test", Name = "TestOrg", WelcomeEmail = "Welcome" });
            _dbContext.Set<Organization>().Add(new Organization { Id = 2, ShortName = "Other", Name = "OtherOrg", WelcomeEmail = "Welcome" });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = "ona", UserName = "ona", FirstName = "Ona", LastName = "Onaite", OrganizationId = 1 });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = "jonas", UserName = "jonas", FirstName = "Jonas", LastName = "Jonaitis", OrganizationId = 1 });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = "gone", UserName = "gone", FirstName = "Gone", LastName = "User", OrganizationId = 1, IsDeleted = true });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = "stranger", UserName = "stranger", OrganizationId = 2 });
            _dbContext.SaveChanges(false);

            _now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_ => _now);

            _service = new McpAccessService(new UnitOfWork2(_dbContext), clock);
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task Grant_Adds_The_User_Once()
        {
            await _service.GrantAsync("ona", Admin);
            await _service.GrantAsync("ona", Admin);

            Assert.That(await _dbContext.Set<McpAccessUser>().CountAsync(), Is.EqualTo(1));
            Assert.That(await _service.HasAccessAsync(new UserAndOrganizationDto { UserId = "ona", OrganizationId = 1 }), Is.True);
            Assert.That(await _service.HasAccessAsync(new UserAndOrganizationDto { UserId = "jonas", OrganizationId = 1 }), Is.False);
        }

        [TestCase("nobody")]
        [TestCase("gone")]
        [TestCase("stranger")]
        public async Task Grant_Refuses_Users_Who_Are_Missing_Deleted_Or_In_Another_Organization(string userId)
        {
            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.GrantAsync(userId, Admin));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UserNotFound));
        }

        [Test]
        public async Task Remove_Takes_Access_Away_And_Revokes_The_Users_Tokens_Only()
        {
            await _service.GrantAsync("ona", Admin);
            await _service.GrantAsync("jonas", Admin);
            AddToken("ona", revoked: false);
            AddToken("jonas", revoked: false);

            await _service.RemoveAsync("ona", Admin);

            Assert.That(await _service.HasAccessAsync(new UserAndOrganizationDto { UserId = "ona", OrganizationId = 1 }), Is.False);
            var tokens = await _dbContext.Set<PersonalAccessToken>().ToListAsync();
            Assert.That(tokens.Single(t => t.UserId == "ona").RevokedAt, Is.EqualTo(_now));
            Assert.That(tokens.Single(t => t.UserId == "jonas").RevokedAt, Is.Null);
        }

        [Test]
        public async Task Remove_Of_A_User_Without_Access_Does_Nothing()
        {
            await _service.RemoveAsync("ona", Admin);

            Assert.That(await _dbContext.Set<McpAccessUser>().CountAsync(), Is.Zero);
        }

        [Test]
        public async Task GetUsers_Lists_Allowed_Users_With_Their_Token_Use()
        {
            await _service.GrantAsync("ona", Admin);
            await _service.GrantAsync("jonas", Admin);
            AddToken("ona", revoked: false, lastUsed: _now.AddHours(-1));
            AddToken("ona", revoked: true, lastUsed: _now.AddMinutes(-5));
            AddToken("ona", revoked: false, expired: true);

            var users = (await _service.GetUsersAsync(Admin)).ToList();

            Assert.That(users.Select(u => u.FullName), Is.EqualTo(new[] { "Jonas Jonaitis", "Ona Onaite" }));
            var ona = users.Single(u => u.UserId == "ona");
            Assert.That(ona.ActiveTokens, Is.EqualTo(1));
            Assert.That(ona.LastUsedAt, Is.EqualTo(_now.AddMinutes(-5)));
            Assert.That(users.Single(u => u.UserId == "jonas").LastUsedAt, Is.Null);
        }

        [Test]
        public void GetUsers_Honours_A_Cancelled_Request()
        {
            Assert.That(
                async () => await _service.GetUsersAsync(Admin, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void HasAccess_Honours_A_Cancelled_Request()
        {
            Assert.That(
                async () => await _service.HasAccessAsync(Admin, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        private void AddToken(string userId, bool revoked, DateTime? lastUsed = null, bool expired = false)
        {
            _dbContext.Set<PersonalAccessToken>().Add(new PersonalAccessToken
            {
                OrganizationId = 1,
                UserId = userId,
                Name = "MCP",
                TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                Scope = PersonalAccessTokenScope.ReadOnly,
                ExpiresAt = expired ? _now.AddDays(-1) : _now.AddDays(30),
                LastUsedAt = lastUsed,
                RevokedAt = revoked ? _now.AddDays(-2) : null
            });
            _dbContext.SaveChanges(false);
        }
    }
}
