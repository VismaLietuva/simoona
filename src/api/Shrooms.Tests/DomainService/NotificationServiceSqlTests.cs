using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.Domain.Services.Notifications;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.DomainService
{
    /// <summary>
    /// Runs the bell's read and mark-as-read queries on a real SQL Server (LocalDB), in a
    /// throwaway database built from the application's model. The in-memory provider cannot
    /// run ExecuteUpdateAsync and never checks that a projection translates to SQL. Ignored
    /// where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NotificationServiceSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string Reader = "reader";
        private const string Colleague = "colleague";

        private static readonly DateTime _now = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private CommandCounter _commands;
        private int _organizationId;
        private int _otherOrganizationId;

        private ShroomsDbContext _dbContext;
        private NotificationService _service;
        private UserAndOrganizationDto _userOrg;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "NotificationServiceTests_" + Guid.NewGuid().ToString("N");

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
            _commands = new CommandCounter();
            _options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseSqlServer(Server + ";Database=" + database)
                .AddInterceptors(_commands)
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

        [SetUp]
        public void TestInitializer()
        {
            _dbContext = new ShroomsDbContext(_options);
            _dbContext.Database.ExecuteSqlRaw("DELETE FROM dbo.NotificationUsers; DELETE FROM dbo.Notifications;");

            var systemClock = Substitute.For<ISystemClock>();
            systemClock.UtcNow.Returns(_now);

            _service = new NotificationService(
                new UnitOfWork2(_dbContext),
                ModelMapper.Create(),
                Substitute.For<IWallService>(),
                systemClock,
                Substitute.For<IPermissionService>());

            _userOrg = new UserAndOrganizationDto { UserId = Reader, OrganizationId = _organizationId };
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task GetAllAsync_ByDefault_ReturnsOnlyUnread_NewestFirst()
        {
            var older = AddNotification(_now.AddDays(-2), title: "Older", readers: (Reader, false));
            var newer = AddNotification(_now.AddDays(-1), title: "Newer", readers: (Reader, false));
            AddNotification(_now.AddHours(-1), title: "Read", readers: (Reader, true));

            var result = (await _service.GetAllAsync(_userOrg, includeRead: false)).ToList();

            Assert.That(result.Select(n => n.Id), Is.EqualTo(new[] { newer, older }));
            Assert.That(result.Select(n => n.IsRead), Is.All.False);
        }

        [Test]
        public async Task GetAllAsync_ReturnsEveryFieldTheBellShows()
        {
            var created = _now.AddHours(-3);
            var id = AddNotification(
                created,
                title: "Jonas Jonaitis",
                description: "Main wall",
                pictureId: "picture.jpg",
                type: NotificationType.EventPost,
                sources: new Sources { PostId = 7, EventId = "event-id", ProjectId = "project-id", WallId = 3, VacationRequestId = 11 },
                readers: (Reader, false));

            var notification = (await _service.GetAllAsync(_userOrg, includeRead: false)).Single();

            Assert.Multiple(() =>
            {
                Assert.That(notification.Id, Is.EqualTo(id));
                Assert.That(notification.Title, Is.EqualTo("Jonas Jonaitis"));
                Assert.That(notification.Description, Is.EqualTo("Main wall"));
                Assert.That(notification.PictureId, Is.EqualTo("picture.jpg"));
                Assert.That(notification.Type, Is.EqualTo(NotificationType.EventPost));
                Assert.That(notification.Created, Is.EqualTo(created));
                Assert.That(notification.IsRead, Is.False);
                Assert.That(notification.SourceIds.PostId, Is.EqualTo(7));
                Assert.That(notification.SourceIds.EventId, Is.EqualTo("event-id"));
                Assert.That(notification.SourceIds.ProjectId, Is.EqualTo("project-id"));
                Assert.That(notification.SourceIds.WallId, Is.EqualTo(3));
                Assert.That(notification.SourceIds.VacationRequestId, Is.EqualTo(11));
            });
        }

        [Test]
        public async Task GetAllAsync_WithRead_AddsReadOnesFromTheHistoryWindow()
        {
            var history = BusinessLayerConstants.NotificationHistoryDays;
            var recentRead = AddNotification(_now.AddDays(-(history - 1)), readers: (Reader, true));
            AddNotification(_now.AddDays(-(history + 1)), readers: (Reader, true));
            var oldUnread = AddNotification(_now.AddDays(-(history + 5)), readers: (Reader, false));

            var result = (await _service.GetAllAsync(_userOrg, includeRead: true)).ToList();

            Assert.That(result.Select(n => n.Id), Is.EqualTo(new[] { recentRead, oldUnread }));
            Assert.That(result.Select(n => n.IsRead), Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public async Task GetAllAsync_LeavesOutOtherUsersAndDeletedNotifications()
        {
            AddNotification(_now.AddDays(-1), readers: (Colleague, false));
            AddNotification(_now.AddDays(-1), isDeleted: true, readers: (Reader, false));
            var own = AddNotification(_now.AddDays(-1), readers: new[] { (Reader, false), (Colleague, false) });

            var result = (await _service.GetAllAsync(_userOrg, includeRead: true)).ToList();

            Assert.That(result.Select(n => n.Id), Is.EqualTo(new[] { own }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task GetAllAsync_LeavesOutAnotherOrganization(bool includeRead)
        {
            AddNotification(_now.AddHours(-1), organizationId: _otherOrganizationId, readers: (Reader, false));
            var own = AddNotification(_now.AddDays(-1), readers: (Reader, false));

            var result = (await _service.GetAllAsync(_userOrg, includeRead)).ToList();

            Assert.That(result.Select(n => n.Id), Is.EqualTo(new[] { own }));
        }

        [Test]
        public async Task GetAllAsync_OverTheLimit_KeepsUnreadBeforeRead()
        {
            var limit = BusinessLayerConstants.MaxNotificationsToShow;

            for (var i = 0; i < 5; i++)
            {
                AddNotification(_now.AddMinutes(-i), readers: (Reader, true));
            }

            for (var i = 0; i < limit; i++)
            {
                AddNotification(_now.AddDays(-1).AddMinutes(-i), readers: (Reader, false));
            }

            var result = (await _service.GetAllAsync(_userOrg, includeRead: true)).ToList();

            Assert.That(result, Has.Count.EqualTo(limit));
            Assert.That(result.Select(n => n.IsRead), Is.All.False);
            Assert.That(result.Select(n => n.Created), Is.Ordered.Descending);
        }

        [Test]
        public async Task GetAllAsync_RunsOneQuery_AndTracksNothing()
        {
            AddNotification(_now.AddDays(-1), readers: (Reader, false));
            AddNotification(_now.AddDays(-2), readers: (Reader, true));
            _dbContext.ChangeTracker.Clear();
            _commands.Reset();

            _ = (await _service.GetAllAsync(_userOrg, includeRead: true)).ToList();

            Assert.That(_commands.Count, Is.EqualTo(1));
            Assert.That(_dbContext.ChangeTracker.Entries(), Is.Empty);
        }

        [Test]
        public void GetAllAsync_CancelledToken_Throws()
        {
            AddNotification(_now.AddDays(-1), readers: (Reader, false));

            Assert.That(
                async () => await _service.GetAllAsync(_userOrg, includeRead: false, new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void Model_IndexesNotificationUsersByUserAndSeenFlag()
        {
            // The bell read filters one user's rows by IsAlreadySeen. Without the flag in the index
            // SQL Server scans the table. The composite index also stands in for the foreign key's.
            var keyColumns = _dbContext.Database
                .SqlQueryRaw<string>(
                    @"SELECT STRING_AGG(c.name, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal) AS [Value]
                      FROM sys.indexes i
                      JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                      JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                      WHERE i.object_id = OBJECT_ID(N'dbo.NotificationUsers') AND i.type = 2
                      GROUP BY i.name")
                .ToList();

            Assert.That(keyColumns, Does.Contain("UserId, IsAlreadySeen"));
            Assert.That(keyColumns, Does.Not.Contain("UserId"));
        }

        [Test]
        public async Task MarkAsReadAsync_MarksOnlyTheGivenIdsOfTheCaller()
        {
            var first = AddNotification(_now.AddDays(-1), readers: new[] { (Reader, false), (Colleague, false) });
            var second = AddNotification(_now.AddDays(-2), readers: (Reader, false));
            var untouched = AddNotification(_now.AddDays(-3), readers: (Reader, false));
            _commands.Reset();

            await _service.MarkAsReadAsync(_userOrg, new[] { first, second, second });

            Assert.Multiple(() =>
            {
                Assert.That(_commands.Count, Is.EqualTo(1));
                Assert.That(IsSeen(first, Reader), Is.True);
                Assert.That(IsSeen(second, Reader), Is.True);
                Assert.That(IsSeen(untouched, Reader), Is.False);
                Assert.That(IsSeen(first, Colleague), Is.False, "another reader of the same notification keeps it unread");
            });
        }

        [Test]
        public async Task MarkAsReadAsync_IgnoresAnotherOrganizationAndDeletedNotifications()
        {
            var otherOrganization = AddNotification(_now.AddDays(-1), organizationId: _otherOrganizationId, readers: (Reader, false));
            var deleted = AddNotification(_now.AddDays(-1), isDeleted: true, readers: (Reader, false));

            await _service.MarkAsReadAsync(_userOrg, new[] { otherOrganization, deleted });

            Assert.That(IsSeen(otherOrganization, Reader), Is.False);
            Assert.That(IsSeen(deleted, Reader), Is.False);
        }

        [Test]
        public async Task MarkAsReadAsync_WithoutIds_SendsNothing()
        {
            var unread = AddNotification(_now.AddDays(-1), readers: (Reader, false));
            _commands.Reset();

            await _service.MarkAsReadAsync(_userOrg, Array.Empty<int>());
            await _service.MarkAsReadAsync(_userOrg, null);

            Assert.That(_commands.Count, Is.Zero);
            Assert.That(IsSeen(unread, Reader), Is.False);
        }

        [Test]
        public async Task MarkAllAsReadAsync_MarksEveryUnreadOfTheCaller_InOneStatement()
        {
            var first = AddNotification(_now.AddDays(-1), readers: new[] { (Reader, false), (Colleague, false) });
            var second = AddNotification(_now.AddDays(-40), readers: (Reader, false));
            var otherOrganization = AddNotification(_now.AddDays(-1), organizationId: _otherOrganizationId, readers: (Reader, false));
            _commands.Reset();

            await _service.MarkAllAsReadAsync(_userOrg);

            Assert.Multiple(() =>
            {
                Assert.That(_commands.Count, Is.EqualTo(1));
                Assert.That(IsSeen(first, Reader), Is.True);
                Assert.That(IsSeen(second, Reader), Is.True);
                Assert.That(IsSeen(first, Colleague), Is.False);
                Assert.That(IsSeen(otherOrganization, Reader), Is.False);
            });
        }

        [Test]
        public async Task MarkAllAsReadAsync_ThenGetAll_ShowsThemAsRead()
        {
            AddNotification(_now.AddDays(-1), readers: (Reader, false));
            AddNotification(_now.AddDays(-2), readers: (Reader, false));

            await _service.MarkAllAsReadAsync(_userOrg);

            Assert.That(await _service.GetAllAsync(_userOrg, includeRead: false), Is.Empty);
            Assert.That((await _service.GetAllAsync(_userOrg, includeRead: true)).Select(n => n.IsRead), Is.EqualTo(new[] { true, true }));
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

            context.Set<ApplicationUser>().AddRange(NewUser(Reader, _organizationId), NewUser(Colleague, _organizationId));
            context.SaveChanges(false);
        }

        private static ApplicationUser NewUser(string id, int organizationId) => new ApplicationUser
        {
            Id = id,
            UserName = id,
            Email = id + "@example.com",
            FirstName = id,
            LastName = "Tester",
            OrganizationId = organizationId
        };

        private int AddNotification(
            DateTime created,
            (string UserId, bool Seen) readers,
            string title = "Title",
            string description = "Description",
            string pictureId = null,
            NotificationType type = NotificationType.WallPost,
            Sources sources = null,
            int? organizationId = null,
            bool isDeleted = false)
        {
            return AddNotification(created, new[] { readers }, title, description, pictureId, type, sources, organizationId, isDeleted);
        }

        private int AddNotification(
            DateTime created,
            IEnumerable<(string UserId, bool Seen)> readers,
            string title = "Title",
            string description = "Description",
            string pictureId = null,
            NotificationType type = NotificationType.WallPost,
            Sources sources = null,
            int? organizationId = null,
            bool isDeleted = false)
        {
            // A context of its own, so the service's context starts every call with nothing tracked.
            using var context = new ShroomsDbContext(_options);

            var notification = new Notification
            {
                Title = title,
                Description = description,
                PictureId = pictureId,
                Type = type,
                Sources = sources ?? new Sources { PostId = 1 },
                OrganizationId = organizationId ?? _organizationId,
                Created = created,
                Modified = created,
                IsDeleted = isDeleted,
                NotificationUsers = readers
                    .Select(reader => new NotificationUser { UserId = reader.UserId, IsAlreadySeen = reader.Seen })
                    .ToList()
            };

            context.Set<Notification>().Add(notification);
            context.SaveChanges(false);

            return notification.Id;
        }

        private bool IsSeen(int notificationId, string userId)
        {
            using var context = new ShroomsDbContext(_options);

            return context.Set<NotificationUser>()
                .Where(x => x.NotificationId == notificationId && x.UserId == userId)
                .Select(x => x.IsAlreadySeen)
                .Single();
        }

        private static void Execute(SqlConnection connection, string sql)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private sealed class CommandCounter : DbCommandInterceptor
        {
            private int _count;

            public int Count => _count;

            public void Reset() => _count = 0;

            public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            {
                _count++;
                return base.ReaderExecuting(command, eventData, result);
            }

            public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
            {
                _count++;
                return base.NonQueryExecuting(command, eventData, result);
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                _count++;
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                _count++;
                return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
            }
        }
    }
}
