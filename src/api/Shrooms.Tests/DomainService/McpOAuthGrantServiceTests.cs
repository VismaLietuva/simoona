using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.Jwt;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.McpOAuth;
using Shrooms.Domain.Services.PersonalAccessTokens;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class McpOAuthGrantServiceTests
    {
        private const string Owner = "owner";
        private const string Tenant = "test";
        private const string Client = "smn_client_claude";
        private const string Stamp = "before-the-reset";

        private static readonly UserAndOrganizationDto OwnerOrg = new UserAndOrganizationDto { UserId = Owner, OrganizationId = 1 };
        private static readonly UserAndOrganizationDto AdminOrg = new UserAndOrganizationDto { UserId = "admin", OrganizationId = 1 };

        private DbContextOptions<ShroomsDbContext> _options;
        private ShroomsDbContext _dbContext;
        private DateTime _now;
        private McpAccessService _access;
        private PersonalAccessTokenService _tokens;
        private TestGrantService _service;

        [SetUp]
        public async Task SetUp()
        {
            _options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(_options);

            _dbContext.Set<Organization>().Add(new Organization { Id = 1, ShortName = "Test", Name = "TestOrg", WelcomeEmail = "Welcome" });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = Owner, UserName = Owner, OrganizationId = 1, EmailConfirmed = true, SecurityStamp = Stamp });
            _dbContext.SaveChanges(false);

            _now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_ => _now);

            var uow = new UnitOfWork2(_dbContext);
            _access = new McpAccessService(uow, clock);
            _tokens = new PersonalAccessTokenService(uow, _access, clock);
            _service = new TestGrantService(uow, _access, clock);

            await _access.GrantAsync(Owner, AdminOrg);
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task Issue_Returns_An_Access_Token_That_Signs_In_And_Stores_Only_Hashes()
        {
            var result = await _service.IssueAsync(Authorization());

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.Tokens.AccessToken, Does.StartWith("smn_pat_test_"));
            Assert.That(result.Tokens.RefreshToken, Does.StartWith("smn_ort_test_"));
            Assert.That(result.Tokens.ExpiresInSeconds, Is.EqualTo(3600));
            Assert.That(result.Tokens.Scope, Is.EqualTo(PersonalAccessTokenScope.ReadWrite));

            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();
            Assert.That(row.Kind, Is.EqualTo(PersonalAccessTokenKind.OAuth));
            Assert.That(row.Name, Is.EqualTo("Claude"));
            Assert.That(row.TokenHash, Is.EqualTo(PersonalAccessTokenFormat.Hash(result.Tokens.AccessToken)));
            Assert.That(row.RefreshTokenHash, Is.EqualTo(PersonalAccessTokenFormat.Hash(result.Tokens.RefreshToken)));
            Assert.That(row.ExpiresAt, Is.EqualTo(_now.AddHours(1)));
            Assert.That(row.RefreshExpiresAt, Is.EqualTo(_now.AddDays(30)));

            var owner = await _tokens.AuthenticateAsync(result.Tokens.AccessToken);
            Assert.That(owner?.User.Id, Is.EqualTo(Owner));
            Assert.That(await _tokens.AuthenticateAsync(result.Tokens.RefreshToken), Is.Null, "a refresh token is not an access token");
        }

        [Test]
        public async Task A_Replayed_Code_Fails_And_Revokes_What_The_First_Redemption_Issued()
        {
            var first = await _service.IssueAsync(Authorization("code-1"));

            var replay = await _service.IssueAsync(Authorization("code-1"));

            Assert.That(replay.Succeeded, Is.False);
            Assert.That(replay.Error, Is.EqualTo("invalid_grant"));
            Assert.That(await _tokens.AuthenticateAsync(first.Tokens.AccessToken), Is.Null);
            Assert.That((await _service.RefreshAsync(first.Tokens.RefreshToken, Client)).Succeeded, Is.False);
        }

        [Test]
        public async Task Connecting_The_Same_App_Again_Replaces_The_Old_Connection()
        {
            var first = await _service.IssueAsync(Authorization("code-1"));
            var second = await _service.IssueAsync(Authorization("code-2"));
            var otherApp = await _service.IssueAsync(Authorization("code-3", clientId: "https://cursor.example/client.json"));

            Assert.That(await _tokens.AuthenticateAsync(first.Tokens.AccessToken), Is.Null);
            Assert.That(await _tokens.AuthenticateAsync(second.Tokens.AccessToken), Is.Not.Null);
            Assert.That(await _tokens.AuthenticateAsync(otherApp.Tokens.AccessToken), Is.Not.Null);
        }

        [Test]
        public async Task Issue_Is_Refused_Without_Mcp_Access()
        {
            await _access.RemoveAsync(Owner, AdminOrg);

            var result = await _service.IssueAsync(Authorization());

            Assert.That(result.Error, Is.EqualTo("invalid_grant"));
            Assert.That(await _dbContext.Set<PersonalAccessToken>().CountAsync(), Is.Zero);
        }

        [Test]
        public async Task A_Code_From_Before_A_Password_Reset_Is_Refused()
        {
            var authorization = Authorization();
            var user = await _dbContext.Set<ApplicationUser>().SingleAsync(row => row.Id == Owner);
            user.SecurityStamp = "after-the-reset";
            await _dbContext.SaveChangesAsync(false);

            var result = await _service.IssueAsync(authorization);

            Assert.That(result.Error, Is.EqualTo("invalid_grant"));
            Assert.That(await _dbContext.Set<PersonalAccessToken>().CountAsync(), Is.Zero);
        }

        [Test]
        public async Task A_Reset_While_A_Code_Is_Being_Redeemed_Leaves_No_Working_Connection()
        {
            // MCP access is read after the user is loaded and before the connection is saved.
            var access = Substitute.For<IMcpAccessService>();
            access.HasAccessAsync(default).ReturnsForAnyArgs(async _ =>
            {
                await using var otherRequest = new ShroomsDbContext(_options);
                (await otherRequest.Set<ApplicationUser>().SingleAsync(row => row.Id == Owner)).SecurityStamp = "after-the-reset";
                await otherRequest.SaveChangesAsync(false);
                return true;
            });
            var clock = Substitute.For<ISystemClock>();
            clock.UtcNow.Returns(_now);

            var result = await new TestGrantService(new UnitOfWork2(_dbContext), access, clock).IssueAsync(Authorization());

            Assert.That(await _dbContext.Set<PersonalAccessToken>().CountAsync(row => row.RevokedAt == null), Is.Zero);
            Assert.That(result.Error, Is.EqualTo("invalid_grant"));
            Assert.That(result.Tokens, Is.Null);
        }

        [Test]
        public async Task A_Code_Without_A_Session_Stamp_Is_Refused()
        {
            var authorization = Authorization();
            authorization.SessionStamp = null;

            Assert.That((await _service.IssueAsync(authorization)).Error, Is.EqualTo("invalid_grant"));
        }

        [Test]
        public async Task Issue_Is_Refused_For_A_User_Of_Another_Organization()
        {
            var authorization = Authorization();
            authorization.OrganizationId = 2;

            Assert.That((await _service.IssueAsync(authorization)).Error, Is.EqualTo("invalid_grant"));
        }

        [Test]
        public async Task Refresh_Rotates_Both_Tokens_And_Slides_The_Connection()
        {
            var issued = await _service.IssueAsync(Authorization());
            _now = _now.AddDays(20);

            var refreshed = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(refreshed.Succeeded, Is.True);
            Assert.That(refreshed.Tokens.AccessToken, Is.Not.EqualTo(issued.Tokens.AccessToken));
            Assert.That(refreshed.Tokens.RefreshToken, Is.Not.EqualTo(issued.Tokens.RefreshToken));
            Assert.That(refreshed.Tokens.Scope, Is.EqualTo(PersonalAccessTokenScope.ReadWrite));
            Assert.That(await _tokens.AuthenticateAsync(refreshed.Tokens.AccessToken), Is.Not.Null);
            Assert.That(await _tokens.AuthenticateAsync(issued.Tokens.AccessToken), Is.Null, "the old access token stops");
            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Succeeded, Is.False, "the old refresh token stops");

            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();
            Assert.That(row.RefreshExpiresAt, Is.EqualTo(_now.AddDays(30)));
        }

        [Test]
        public async Task A_Replaced_Refresh_Token_Coming_Back_Ends_The_Connection()
        {
            var issued = await _service.IssueAsync(Authorization());
            var refreshed = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);
            _now = _now.AddMinutes(5);

            var reused = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(reused.Error, Is.EqualTo("invalid_grant"));
            Assert.That((await _dbContext.Set<PersonalAccessToken>().SingleAsync()).RevokedAt, Is.Not.Null, "someone else holds a copy");
            Assert.That(await _tokens.AuthenticateAsync(refreshed.Tokens.AccessToken), Is.Null);
            Assert.That((await _service.RefreshAsync(refreshed.Tokens.RefreshToken, Client)).Succeeded, Is.False);
        }

        [Test]
        public async Task A_Quick_Retry_With_The_Replaced_Refresh_Token_Is_Only_Refused()
        {
            var issued = await _service.IssueAsync(Authorization());
            var refreshed = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);
            _now = _now.AddSeconds(10);

            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Error, Is.EqualTo("invalid_grant"));
            Assert.That(await _tokens.AuthenticateAsync(refreshed.Tokens.AccessToken), Is.Not.Null, "the app's own retry does not disconnect it");
            Assert.That((await _service.RefreshAsync(refreshed.Tokens.RefreshToken, Client)).Succeeded, Is.True);
        }

        [Test]
        public async Task A_Connection_Ends_A_Year_After_Approval_However_Often_It_Refreshes()
        {
            var issued = await _service.IssueAsync(Authorization());
            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();
            row.Created = _now;
            await _dbContext.SaveChangesAsync();

            _now = _now.AddDays(350);
            row.RefreshExpiresAt = _now.AddDays(1);
            await _dbContext.SaveChangesAsync();
            var refreshed = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(refreshed.Succeeded, Is.True);
            Assert.That((await _dbContext.Set<PersonalAccessToken>().SingleAsync()).RefreshExpiresAt, Is.EqualTo(_now.AddDays(15)));
        }

        [Test]
        public async Task Refresh_Is_Refused_For_Another_Client()
        {
            var issued = await _service.IssueAsync(Authorization());

            var result = await _service.RefreshAsync(issued.Tokens.RefreshToken, "smn_client_other");

            Assert.That(result.Error, Is.EqualTo("invalid_grant"));
            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Succeeded, Is.True, "the right client still can");
        }

        [Test]
        public async Task Refresh_Is_Refused_After_The_User_Disconnects_The_App()
        {
            var issued = await _service.IssueAsync(Authorization());
            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();

            await _tokens.RevokeAsync(row.Id, OwnerOrg);

            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Error, Is.EqualTo("invalid_grant"));
        }

        [Test]
        public async Task Refresh_Is_Refused_Once_The_Connection_Expires()
        {
            var issued = await _service.IssueAsync(Authorization());
            _now = _now.AddDays(30).AddSeconds(1);

            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Error, Is.EqualTo("invalid_grant"));
        }

        [Test]
        public async Task Refresh_Revokes_The_Connection_When_Access_Was_Removed()
        {
            var issued = await _service.IssueAsync(Authorization());
            await _access.RemoveAsync(Owner, AdminOrg);
            await _access.GrantAsync(Owner, AdminOrg);

            var result = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(result.Error, Is.EqualTo("invalid_grant"), "removing access revoked the connection, granting again does not bring it back");
        }

        [Test]
        public async Task A_Lockout_Pauses_The_Connection_Instead_Of_Ending_It()
        {
            var issued = await _service.IssueAsync(Authorization());
            var user = await _dbContext.Set<ApplicationUser>().SingleAsync(candidate => candidate.Id == Owner);
            user.LockoutEnd = _now.AddMinutes(15);
            await _dbContext.SaveChangesAsync();

            var during = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(during.Error, Is.EqualTo("temporarily_unavailable"), "clients drop their tokens on invalid_grant");
            Assert.That(during.IsTemporary, Is.True);
            Assert.That(await _tokens.AuthenticateAsync(issued.Tokens.AccessToken), Is.Null, "no access while locked out");

            _now = _now.AddMinutes(16);
            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Succeeded, Is.True);
        }

        [Test]
        public async Task Refresh_Ends_The_Connection_Of_An_Unconfirmed_User_Even_When_Locked_Out()
        {
            var issued = await _service.IssueAsync(Authorization());
            var user = await _dbContext.Set<ApplicationUser>().SingleAsync(candidate => candidate.Id == Owner);
            user.LockoutEnd = _now.AddMinutes(15);
            user.EmailConfirmed = false;
            await _dbContext.SaveChangesAsync();

            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Error, Is.EqualTo("invalid_grant"));
            Assert.That((await _dbContext.Set<PersonalAccessToken>().SingleAsync()).RevokedAt, Is.Not.Null);
        }

        [Test]
        public async Task A_Refresh_That_Loses_A_Race_Gets_No_Tokens_And_Leaves_The_Winners_Alone()
        {
            var issued = await _service.IssueAsync(Authorization());

            // The other request finishes after this one read the row and before it stores its own pair.
            McpOAuthGrantResult winner = null;
            _service.BeforeRotate = async () => winner = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);
            var loser = await _service.RefreshAsync(issued.Tokens.RefreshToken, Client);

            Assert.That(winner.Succeeded, Is.True);
            Assert.That(loser.Error, Is.EqualTo("invalid_grant"));
            Assert.That(loser.Tokens, Is.Null, "a 200 must only ever carry tokens that were stored");
            Assert.That(await _tokens.AuthenticateAsync(winner.Tokens.AccessToken), Is.Not.Null);
            Assert.That((await _service.RefreshAsync(winner.Tokens.RefreshToken, Client)).Succeeded, Is.True);
        }

        [Test]
        public async Task A_Disconnect_During_A_Refresh_Wins()
        {
            var issued = await _service.IssueAsync(Authorization());
            var id = (await _dbContext.Set<PersonalAccessToken>().SingleAsync()).Id;
            _service.BeforeRotate = () => _tokens.RevokeAsync(id, OwnerOrg);

            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Succeeded, Is.False);
            Assert.That((await _dbContext.Set<PersonalAccessToken>().SingleAsync()).RevokedAt, Is.Not.Null);
        }

        [Test]
        public async Task Revoking_Everything_Stops_Tokens_And_App_Connections()
        {
            var issued = await _service.IssueAsync(Authorization());
            var pasted = await _tokens.CreateAsync(
                new NewPersonalAccessTokenDto { Name = "laptop", ExpiresInDays = 30, Scope = PersonalAccessTokenScope.ReadOnly }, Tenant, OwnerOrg);

            await _tokens.RevokeAllAsync(OwnerOrg);

            Assert.That(await _tokens.AuthenticateAsync(pasted.Token), Is.Null);
            Assert.That(await _tokens.AuthenticateAsync(issued.Tokens.AccessToken), Is.Null);
            Assert.That((await _service.RefreshAsync(issued.Tokens.RefreshToken, Client)).Succeeded, Is.False);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("smn_pat_test_0123")]
        [TestCase("smn_ort_test_notarealtoken")]
        public async Task Refresh_Refuses_Garbage(string refreshToken)
        {
            await _service.IssueAsync(Authorization());

            Assert.That((await _service.RefreshAsync(refreshToken, Client)).Error, Is.EqualTo("invalid_grant"));
        }

        [Test]
        public async Task The_Token_List_Shows_The_Connection_Until_It_Ends_And_It_Does_Not_Count_Towards_The_Limit()
        {
            await _service.IssueAsync(Authorization());

            var listed = (await _tokens.GetAllAsync(OwnerOrg)).Single();

            Assert.That(listed.Kind, Is.EqualTo(PersonalAccessTokenKind.OAuth));
            Assert.That(listed.ExpiresAt, Is.EqualTo(_now.AddDays(30)));
            Assert.That(
                (await _access.GetUsersAsync(AdminOrg)).Single().ActiveTokens,
                Is.EqualTo(1),
                "an OAuth connection stays active while its refresh token lives, past the 1-hour access token");
        }

        /// <summary>
        /// The in-memory database has no ExecuteUpdate, so this applies the same condition by hand. The real
        /// statement is one conditional UPDATE.
        /// </summary>
        private sealed class TestGrantService : McpOAuthGrantService
        {
            private readonly IUnitOfWork2 _uow;

            public TestGrantService(IUnitOfWork2 uow, IMcpAccessService access, ISystemClock clock)
                : base(uow, access, clock)
            {
                _uow = uow;
            }

            /// <summary>Runs once, between reading the row and storing the new pair.</summary>
            public Func<Task> BeforeRotate { get; set; }

            protected override async Task<bool> TryRotateAsync(PersonalAccessToken row, string presentedHash, Rotation rotation, DateTime now)
            {
                if (BeforeRotate != null)
                {
                    var other = BeforeRotate;
                    BeforeRotate = null;
                    await other();
                }

                if (row.RefreshTokenHash != presentedHash || row.RevokedAt != null)
                {
                    return false;
                }

                row.TokenHash = rotation.AccessTokenHash;
                row.ExpiresAt = rotation.AccessTokenExpiresAt;
                row.PreviousRefreshTokenHash = presentedHash;
                row.RefreshTokenHash = rotation.RefreshTokenHash;
                row.RefreshExpiresAt = rotation.RefreshExpiresAt;
                await _uow.SaveChangesAsync(row.UserId);
                return true;
            }
        }

        private static McpOAuthAuthorization Authorization(string codeId = "code-1", string clientId = Client)
        {
            return new McpOAuthAuthorization
            {
                UserId = Owner,
                OrganizationId = 1,
                TenantKey = Tenant,
                ClientId = clientId,
                ClientName = "Claude",
                Scope = PersonalAccessTokenScope.ReadWrite,
                CodeId = codeId,
                SessionStamp = SessionStamp.Of(Stamp)
            };
        }
    }
}
