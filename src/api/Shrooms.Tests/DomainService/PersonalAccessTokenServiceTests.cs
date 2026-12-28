using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.Domain.Services.McpAccess;
using Shrooms.Domain.Services.PersonalAccessTokens;
using DataAnnotations = System.ComponentModel.DataAnnotations;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class PersonalAccessTokenServiceTests
    {
        private const string Owner = "owner";
        private const string Colleague = "colleague";
        private const string Tenant = "test";

        private static readonly UserAndOrganizationDto OwnerOrg = new UserAndOrganizationDto { UserId = Owner, OrganizationId = 1 };
        private static readonly UserAndOrganizationDto ColleagueOrg = new UserAndOrganizationDto { UserId = Colleague, OrganizationId = 1 };
        private static readonly UserAndOrganizationDto AdminOrg = new UserAndOrganizationDto { UserId = "admin", OrganizationId = 1 };

        private ShroomsDbContext _dbContext;
        private ISystemClock _clock;
        private DateTime _now;
        private McpAccessService _access;
        private PersonalAccessTokenService _service;

        [SetUp]
        public void SetUp()
        {
            var options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            _dbContext = new ShroomsDbContext(options);

            _dbContext.Set<Organization>().Add(new Organization { Id = 1, ShortName = "Test", Name = "TestOrg", WelcomeEmail = "Welcome" });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = Owner, UserName = Owner, OrganizationId = 1, EmailConfirmed = true });
            _dbContext.Set<ApplicationUser>().Add(new ApplicationUser { Id = Colleague, UserName = Colleague, OrganizationId = 1, EmailConfirmed = true });
            _dbContext.SaveChanges(false);

            _now = new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
            _clock = Substitute.For<ISystemClock>();
            _clock.UtcNow.Returns(_ => _now);

            var uow = new UnitOfWork2(_dbContext);
            _access = new McpAccessService(uow, _clock);
            _service = new PersonalAccessTokenService(uow, _access, _clock);
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task Create_Returns_A_Token_Carrying_The_Tenant_And_Stores_Only_Its_Hash()
        {
            await GrantAccessAsync(Owner, Colleague);

            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            Assert.That(created.Token, Does.StartWith("smn_pat_test_"));
            Assert.That(PersonalAccessTokenFormat.TryGetTenant(created.Token, out var tenant), Is.True);
            Assert.That(tenant, Is.EqualTo(Tenant));

            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();
            Assert.That(row.TokenHash, Is.EqualTo(PersonalAccessTokenFormat.Hash(created.Token)));
            Assert.That(row.TokenHash, Does.Not.Contain(created.Token.Substring(created.Token.LastIndexOf('_') + 1)));
            Assert.That(row.UserId, Is.EqualTo(Owner));
            Assert.That(row.Name, Is.EqualTo("MCP"));
            Assert.That(row.ExpiresAt, Is.EqualTo(_now.AddDays(30)));
        }

        [TestCase(0, true)]
        [TestCase(1, true)]
        [TestCase(7, false)]
        [TestCase(-1, false)]
        public void Only_A_Real_Access_Level_Passes_Validation(int scope, bool valid)
        {
            // ASP.NET Core answers 400 when this fails.
            var input = NewToken(scope: (PersonalAccessTokenScope)scope);

            Assert.That(
                DataAnnotations.Validator.TryValidateObject(input, new DataAnnotations.ValidationContext(input), null, validateAllProperties: true),
                Is.EqualTo(valid));
        }

        [Test]
        public async Task Create_Is_Refused_Without_Mcp_Access()
        {
            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(NewToken(), Tenant, OwnerOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.McpAccessNotGranted));
        }

        [Test]
        public async Task Create_Is_Allowed_Only_For_Users_On_The_Access_List()
        {
            await GrantAccessAsync(Owner);

            Assert.That(await _service.CreateAsync(NewToken(), Tenant, OwnerOrg), Is.Not.Null);
            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(NewToken(), Tenant, ColleagueOrg));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.McpAccessNotGranted));
        }

        [TestCase(0)]
        [TestCase(91)]
        public async Task Create_Refuses_A_Lifetime_Outside_The_Allowed_Range(int days)
        {
            await GrantAccessAsync(Owner, Colleague);

            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(NewToken(days), Tenant, OwnerOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.PersonalAccessTokenInvalidExpiry));
        }

        [Test]
        public async Task Create_Refuses_More_Than_The_Active_Token_Limit_But_Ignores_Revoked_Ones()
        {
            await GrantAccessAsync(Owner, Colleague);
            for (var i = 0; i < PersonalAccessTokenConstants.MaxActiveTokensPerUser; i++)
            {
                await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);
            }

            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.CreateAsync(NewToken(), Tenant, OwnerOrg));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.PersonalAccessTokenLimitReached));

            var first = await _dbContext.Set<PersonalAccessToken>().FirstAsync();
            await _service.RevokeAsync(first.Id, OwnerOrg);

            Assert.That(await _service.CreateAsync(NewToken(), Tenant, OwnerOrg), Is.Not.Null);
        }

        [Test]
        public async Task Authenticate_Returns_The_Owner_And_Scope_Of_A_Valid_Token()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(scope: PersonalAccessTokenScope.ReadWrite), Tenant, OwnerOrg);

            var owner = await _service.AuthenticateAsync(created.Token);

            Assert.That(owner, Is.Not.Null);
            Assert.That(owner.User.Id, Is.EqualTo(Owner));
            Assert.That(owner.TokenId, Is.EqualTo(created.Id));
            Assert.That(owner.Scope, Is.EqualTo(PersonalAccessTokenScope.ReadWrite));
        }

        [Test]
        public async Task Authenticate_Refuses_A_Token_That_Differs_In_One_Character()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);
            var last = created.Token[^1];
            var tampered = created.Token[..^1] + (last == 'a' ? 'b' : 'a');

            Assert.That(await _service.AuthenticateAsync(tampered), Is.Null);
        }

        [Test]
        public async Task Authenticate_Refuses_A_Revoked_Token()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            await _service.RevokeAsync(created.Id, OwnerOrg);

            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Null);
        }

        [Test]
        public async Task Authenticate_Refuses_An_Expired_Token()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(days: 1), Tenant, OwnerOrg);

            _now = _now.AddDays(1);

            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Null);
        }

        [Test]
        public async Task Authenticate_Refuses_The_Tokens_Of_A_User_Taken_Off_The_Access_List()
        {
            await GrantAccessAsync(Owner);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            await _access.RemoveAsync(Owner, AdminOrg);

            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Null);
        }

        [Test]
        public async Task Granting_Access_Again_Does_Not_Bring_Old_Tokens_Back()
        {
            await GrantAccessAsync(Owner);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            await _access.RemoveAsync(Owner, AdminOrg);
            await GrantAccessAsync(Owner);

            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Null);
        }

        [TestCase("deleted")]
        [TestCase("unconfirmed")]
        [TestCase("locked")]
        public async Task Authenticate_Refuses_A_Token_Whose_Owner_Can_No_Longer_Sign_In(string state)
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            var user = await _dbContext.Set<ApplicationUser>().SingleAsync(u => u.Id == Owner);
            switch (state)
            {
                case "deleted":
                    user.IsDeleted = true;
                    break;
                case "unconfirmed":
                    user.EmailConfirmed = false;
                    break;
                case "locked":
                    user.LockoutEnd = new DateTimeOffset(_now.AddMinutes(10));
                    break;
            }

            await _dbContext.SaveChangesAsync(false);

            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Null);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("eyJhbGciOiJIUzI1NiJ9.e30.sig")]
        [TestCase("smn_pat_test_not-hex")]
        public async Task Authenticate_Refuses_Values_That_Are_Not_Tokens(string value)
        {
            await GrantAccessAsync(Owner, Colleague);

            Assert.That(await _service.AuthenticateAsync(value), Is.Null);
        }

        [Test]
        public async Task Authenticate_Records_Use_At_Most_Once_Per_Five_Minutes_Without_Touching_Modified()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);
            var row = await _dbContext.Set<PersonalAccessToken>().SingleAsync();
            var modified = row.Modified;

            await _service.AuthenticateAsync(created.Token);
            Assert.That(row.LastUsedAt, Is.EqualTo(_now));

            var firstUse = _now;
            _now = _now.AddMinutes(4);
            await _service.AuthenticateAsync(created.Token);
            Assert.That(row.LastUsedAt, Is.EqualTo(firstUse));

            _now = _now.AddMinutes(1);
            await _service.AuthenticateAsync(created.Token);
            Assert.That(row.LastUsedAt, Is.EqualTo(_now));
            Assert.That(row.Modified, Is.EqualTo(modified));
        }

        [Test]
        public async Task Authenticate_Honours_A_Cancelled_Request()
        {
            await GrantAccessAsync(Owner, Colleague);
            var token = PersonalAccessTokenFormat.Create(Tenant);

            Assert.That(
                async () => await _service.AuthenticateAsync(token, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public async Task Revoke_Cannot_Touch_Another_Users_Token()
        {
            await GrantAccessAsync(Owner, Colleague);
            var created = await _service.CreateAsync(NewToken(), Tenant, OwnerOrg);

            var ex = await Assert.ThrowsAsync<ValidationException>(() => _service.RevokeAsync(created.Id, ColleagueOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.PersonalAccessTokenNotFound));
            Assert.That(await _service.AuthenticateAsync(created.Token), Is.Not.Null);
        }

        [Test]
        public async Task GetAll_Lists_Only_The_Callers_Tokens_Without_Secrets()
        {
            await GrantAccessAsync(Owner, Colleague);
            await _service.CreateAsync(NewToken(name: "mine"), Tenant, OwnerOrg);
            await _service.CreateAsync(NewToken(name: "theirs"), Tenant, ColleagueOrg);

            var tokens = (await _service.GetAllAsync(OwnerOrg)).ToList();

            Assert.That(tokens.Select(t => t.Name), Is.EqualTo(new[] { "mine" }));
            Assert.That(tokens.Single(), Is.Not.InstanceOf<CreatedPersonalAccessTokenDto>());
        }

        [Test]
        public void GetAll_Honours_A_Cancelled_Request()
        {
            Assert.That(
                async () => await _service.GetAllAsync(OwnerOrg, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        private static NewPersonalAccessTokenDto NewToken(int days = 30, PersonalAccessTokenScope scope = PersonalAccessTokenScope.ReadOnly, string name = "MCP")
        {
            return new NewPersonalAccessTokenDto { Name = name, ExpiresInDays = days, Scope = scope };
        }

        private async Task GrantAccessAsync(params string[] userIds)
        {
            foreach (var userId in userIds)
            {
                await _access.GrantAsync(userId, AdminOrg);
            }
        }
    }
}
