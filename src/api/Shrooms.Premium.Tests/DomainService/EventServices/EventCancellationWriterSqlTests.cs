using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Premium.Domain.Services.Events;

namespace Shrooms.Premium.Tests.DomainService.EventServices
{
    /// <summary>
    /// Runs the cancellation UPDATE on a real SQL Server (LocalDB), in a throwaway database
    /// built from the application's model. The in-memory provider cannot run
    /// ExecuteUpdateAsync, and the point of the statement is what its WHERE does in SQL.
    /// Ignored where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class EventCancellationWriterSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string HostId = "host";

        private static readonly DateTime _now = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private int _organizationId;
        private int _otherOrganizationId;
        private int _eventTypeId;
        private int _wallId;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "EventCancellationWriterTests_" + Guid.NewGuid().ToString("N");

            try
            {
                using var master = new SqlConnection(Server + ";Database=master");
                master.Open();
                Execute(master, $"CREATE DATABASE [{database}]");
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

            using var master = new SqlConnection(Server + ";Database=master");
            master.Open();
            Execute(master, $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]");
            _database = null;
        }

        [Test]
        public async Task TryCancelAsync_EventNotCancelledYet_WritesTheCancellation()
        {
            var eventId = AddEvent();

            var cancelled = await TryCancelAsync(eventId, _organizationId, _now, "Venue closed", HostId);

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(cancelled, Is.True);
                Assert.That(stored.CancelledAt, Is.EqualTo(_now));
                Assert.That(stored.CancellationReason, Is.EqualTo("Venue closed"));
                Assert.That(stored.Modified, Is.EqualTo(_now));
                Assert.That(stored.ModifiedBy, Is.EqualTo(HostId));
            });
        }

        [Test]
        public async Task TryCancelAsync_SecondAttempt_ChangesNothingAndSaysSo()
        {
            var eventId = AddEvent();
            await TryCancelAsync(eventId, _organizationId, _now, "First reason", HostId);

            var cancelledAgain = await TryCancelAsync(eventId, _organizationId, _now.AddMinutes(5), "Second reason", "someone-else");

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(cancelledAgain, Is.False);
                Assert.That(stored.CancelledAt, Is.EqualTo(_now));
                Assert.That(stored.CancellationReason, Is.EqualTo("First reason"));
                Assert.That(stored.ModifiedBy, Is.EqualTo(HostId));
            });
        }

        [Test]
        public async Task TryCancelAsync_TwoRequestsAtOnce_ExactlyOneWins()
        {
            var eventId = AddEvent();

            // Each on its own connection, as two HTTP requests would be.
            var results = await Task.WhenAll(
                Task.Run(() => TryCancelAsync(eventId, _organizationId, _now, "First", HostId)),
                Task.Run(() => TryCancelAsync(eventId, _organizationId, _now.AddSeconds(1), "Second", HostId)));

            var stored = Read(eventId);
            Assert.Multiple(() =>
            {
                Assert.That(results.Count(won => won), Is.EqualTo(1));
                Assert.That(stored.CancellationReason, Is.EqualTo(results[0] ? "First" : "Second"));
            });
        }

        [Test]
        public async Task TryCancelAsync_NoReason_StoresNull()
        {
            var eventId = AddEvent();

            var cancelled = await TryCancelAsync(eventId, _organizationId, _now, null, HostId);

            Assert.That(cancelled, Is.True);
            Assert.That(Read(eventId).CancellationReason, Is.Null);
        }

        [Test]
        public async Task TryCancelAsync_AnotherOrganizationOrADeletedEvent_IsLeftAlone()
        {
            var otherOrganizations = AddEvent();
            var deleted = AddEvent(isDeleted: true);

            var wrongOrganization = await TryCancelAsync(otherOrganizations, _otherOrganizationId, _now, null, HostId);
            var deletedEvent = await TryCancelAsync(deleted, _organizationId, _now, null, HostId);

            Assert.Multiple(() =>
            {
                Assert.That(wrongOrganization, Is.False);
                Assert.That(deletedEvent, Is.False);
                Assert.That(Read(otherOrganizations).CancelledAt, Is.Null);
                Assert.That(Read(deleted).CancelledAt, Is.Null);
            });
        }

        private async Task<bool> TryCancelAsync(Guid eventId, int organizationId, DateTime cancelledAt, string reason, string userId)
        {
            await using var context = new ShroomsDbContext(_options);
            var writer = new EventCancellationWriter(new UnitOfWork2(context));

            return await writer.TryCancelAsync(eventId, organizationId, cancelledAt, reason, userId);
        }

        private Event Read(Guid eventId)
        {
            using var context = new ShroomsDbContext(_options);
            return context.Set<Event>().IgnoreQueryFilters().AsNoTracking().Single(e => e.Id == eventId);
        }

        private Guid AddEvent(bool isDeleted = false)
        {
            using var context = new ShroomsDbContext(_options);
            var created = _now.AddDays(-7);
            var @event = new Event
            {
                OrganizationId = _organizationId,
                Name = "Game night",
                Place = "6th floor",
                ImageName = "cover.jpg",
                Created = created,
                CreatedBy = HostId,
                Modified = created,
                ModifiedBy = "creator",
                StartDate = _now.AddDays(2),
                EndDate = _now.AddDays(2).AddHours(3),
                RegistrationDeadline = _now.AddDays(1),
                EventTypeId = _eventTypeId,
                ResponsibleUserId = HostId,
                WallId = _wallId,
                Offices = "[]",
                IsDeleted = isDeleted
            };

            context.Set<Event>().Add(@event);
            context.SaveChanges(false);

            return @event.Id;
        }

        private void CreateSchemaAndSeed()
        {
            using var context = new ShroomsDbContext(_options);
            context.Database.EnsureCreated();

            var organization = new Organization { Name = "Main", ShortName = "main", WelcomeEmail = "Welcome" };
            var otherOrganization = new Organization { Name = "Other", ShortName = "other", WelcomeEmail = "Welcome" };
            context.Set<Organization>().AddRange(organization, otherOrganization);
            context.SaveChanges(false);

            _organizationId = organization.Id;
            _otherOrganizationId = otherOrganization.Id;

            context.Set<ApplicationUser>().Add(new ApplicationUser
            {
                Id = HostId,
                UserName = HostId,
                Email = HostId + "@example.com",
                FirstName = "Host",
                LastName = "Tester",
                OrganizationId = _organizationId
            });

            var eventType = new EventType { Name = "Fun", OrganizationId = _organizationId };
            var wall = new Wall { Name = "Game night", OrganizationId = _organizationId, Type = WallType.Events, Access = WallAccess.Private };
            context.Set<EventType>().Add(eventType);
            context.Set<Wall>().Add(wall);
            context.SaveChanges(false);

            _eventTypeId = eventType.Id;
            _wallId = wall.Id;
        }

        private static void Execute(SqlConnection connection, string sql)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }
}
