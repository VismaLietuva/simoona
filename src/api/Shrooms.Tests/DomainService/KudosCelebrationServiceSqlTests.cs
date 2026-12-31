using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Kudos;

namespace Shrooms.Tests.DomainService
{
    /// <summary>
    /// Marks kudos as seen on a real SQL Server (LocalDB), in a throwaway database built
    /// from the application's model: the in-memory provider cannot run ExecuteUpdateAsync.
    /// Ignored where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class KudosCelebrationServiceSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string UserId = "receiver";
        private const string SenderId = "sender";

        private static readonly DateTime _lastSeen = DateTime.UtcNow.AddDays(-2);

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private int _organizationId;
        private ShroomsDbContext _dbContext;
        private KudosCelebrationService _sut;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "KudosCelebrationTests_" + Guid.NewGuid().ToString("N");

            try
            {
                ExecuteOnMaster($"CREATE DATABASE [{database}]");
            }
            catch (Exception e) when (e is SqlException or PlatformNotSupportedException or InvalidOperationException)
            {
                Assert.Ignore("Needs SQL Server LocalDB: " + e.Message);
            }

            _database = database;
            _options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseSqlServer(Server + ";Database=" + database)
                .Options;

            try
            {
                CreateSchemaAndSeed();
            }
            catch
            {
                // NUnit skips OneTimeTearDown when OneTimeSetUp throws.
                DropDatabase();
                throw;
            }
        }

        [OneTimeTearDown]
        public void DropDatabase()
        {
            if (_database == null)
            {
                return;
            }

            ExecuteOnMaster($"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
            _database = null;
        }

        [SetUp]
        public void TestInitializer()
        {
            _dbContext = new ShroomsDbContext(_options);
            _dbContext.Database.ExecuteSqlRaw("DELETE FROM dbo.KudosLogs; DELETE FROM dbo.UserSettings;");
            SaveSettings(_lastSeen);
            _sut = new KudosCelebrationService(new UnitOfWork2(_dbContext));
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task MarkSeenAsync_WhatWasShown_IsNotReturnedAgain()
        {
            AddKudos(approved: _lastSeen.AddHours(1));
            var shown = await _sut.GetAsync(UserOrg());

            await _sut.MarkSeenAsync(shown.AsOf, UserOrg());

            Assert.That(shown.Entries, Has.Count.EqualTo(1));
            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(shown.AsOf));
            Assert.That(Stored().ModifiedBy, Is.EqualTo(UserId));
            Assert.That((await _sut.GetAsync(UserOrg())).Entries, Is.Empty);
        }

        [Test]
        public async Task MarkSeenAsync_KudosSavedAfterTheRead_IsStillShownLater()
        {
            // Approved a moment before the read, but not saved until after it.
            var approved = DateTime.UtcNow;
            var read = await _sut.GetAsync(UserOrg());
            AddKudos(approved);

            await _sut.MarkSeenAsync(read.AsOf, UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.LessThan(approved));
        }

        [Test]
        public async Task MarkSeenAsync_FirstVisit_StartsFromThatMoment()
        {
            SaveSettings(celebratedAt: null);
            var first = await _sut.GetAsync(UserOrg());

            await _sut.MarkSeenAsync(first.AsOf, UserOrg());

            Assert.That(first.IsFirstVisit, Is.True);
            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(first.AsOf));
            Assert.That((await _sut.GetAsync(UserOrg())).IsFirstVisit, Is.False);
        }

        [Test]
        public async Task MarkSeenAsync_UserWithoutSettingsRow_CreatesIt()
        {
            await _dbContext.Set<UserSettings>().ExecuteDeleteAsync();
            var seenAt = DateTime.UtcNow.AddMinutes(-1);

            await _sut.MarkSeenAsync(seenAt, UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(seenAt));
        }

        [Test]
        public async Task MarkSeenAsync_NotLaterThanStored_KeepsWhatIsStored()
        {
            await _sut.MarkSeenAsync(_lastSeen.AddHours(-3), UserOrg());
            await _sut.MarkSeenAsync(_lastSeen, UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(_lastSeen));
        }

        [Test]
        public async Task MarkSeenAsync_AnotherRequestSavedALaterMomentMeanwhile_KeepsTheLaterOne()
        {
            // This request has already read the old marker when the other one saves.
            await _dbContext.Set<ApplicationUser>().Include(user => user.Settings).LoadAsync();
            var later = _lastSeen.AddHours(5);

            using (var otherContext = new ShroomsDbContext(_options))
            {
                await new KudosCelebrationService(new UnitOfWork2(otherContext)).MarkSeenAsync(later, UserOrg());
            }

            await _sut.MarkSeenAsync(_lastSeen.AddHours(1), UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(later));
        }

        [Test]
        public async Task MarkSeenAsync_LeavesTheOtherSettingsAlone()
        {
            await _sut.MarkSeenAsync(_lastSeen.AddHours(1), UserOrg());

            Assert.That(Stored().Preferences, Is.EqualTo("{\"theme\":\"dark\"}"));
        }

        [Test]
        public async Task MarkSeenAsync_InTheFuture_IsHeldToThePresent()
        {
            var before = DateTime.UtcNow;
            await _sut.MarkSeenAsync(DateTime.UtcNow.AddYears(5), UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.InRange(before, DateTime.UtcNow));
        }

        [Test]
        public async Task MarkSeenAsync_TimeWithoutAZone_IsUtc()
        {
            var seenAt = DateTime.UtcNow.AddMinutes(-1);

            await _sut.MarkSeenAsync(DateTime.SpecifyKind(seenAt, DateTimeKind.Unspecified), UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(seenAt));
        }

        [Test]
        public async Task MarkSeenAsync_LocalTime_IsConvertedToUtc()
        {
            var seenAt = DateTime.UtcNow.AddMinutes(-1);

            await _sut.MarkSeenAsync(seenAt.ToLocalTime(), UserOrg());

            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(seenAt));
        }

        [Test]
        public async Task MarkSeenAsync_UserInAnotherOrganization_Throws()
        {
            var otherOrg = new UserAndOrganizationDto { UserId = UserId, OrganizationId = _organizationId + 1 };

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _sut.MarkSeenAsync(DateTime.UtcNow, otherOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UserNotFound));
            Assert.That(Stored().KudosCelebratedAt, Is.EqualTo(_lastSeen));
        }

        private void CreateSchemaAndSeed()
        {
            using var context = new ShroomsDbContext(_options);
            context.Database.EnsureCreated();

            var organization = new Organization { Name = "Main", ShortName = "main", WelcomeEmail = "Welcome" };
            context.Set<Organization>().Add(organization);
            context.SaveChanges(false);
            _organizationId = organization.Id;

            context.Set<ApplicationUser>().AddRange(NewUser(UserId), NewUser(SenderId));
            context.SaveChanges(false);
        }

        private ApplicationUser NewUser(string id) => new ApplicationUser
        {
            Id = id,
            UserName = id,
            Email = id + "@example.com",
            FirstName = id,
            LastName = "Tester",
            OrganizationId = _organizationId
        };

        // A context of its own each time, so the service's context starts with nothing tracked.
        private void SaveSettings(DateTime? celebratedAt)
        {
            using var context = new ShroomsDbContext(_options);
            context.Set<UserSettings>().Where(settings => settings.UserId == UserId).ExecuteDelete();
            context.Set<UserSettings>().Add(new UserSettings { UserId = UserId, KudosCelebratedAt = celebratedAt, Preferences = "{\"theme\":\"dark\"}" });
            context.SaveChanges(false);
        }

        private UserSettings Stored()
        {
            using var context = new ShroomsDbContext(_options);

            return context.Set<UserSettings>().AsNoTracking().Single(settings => settings.UserId == UserId);
        }

        private void AddKudos(DateTime approved)
        {
            using var context = new ShroomsDbContext(_options);
            context.Set<KudosLog>().Add(new KudosLog
            {
                EmployeeId = UserId,
                OrganizationId = _organizationId,
                CreatedBy = SenderId,
                Status = KudosStatus.Approved,
                KudosSystemType = KudosTypeEnum.Send,
                KudosTypeName = "Send",
                KudosTypeValue = 1,
                Comments = "Thanks",
                Points = 1,
                MultiplyBy = 1,
                Created = approved,
                Modified = approved
            });
            context.SaveChanges(false);
        }

        private UserAndOrganizationDto UserOrg() => new UserAndOrganizationDto { UserId = UserId, OrganizationId = _organizationId };

        private static void ExecuteOnMaster(string sql)
        {
            using var connection = new SqlConnection(Server + ";Database=master");
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }
}
