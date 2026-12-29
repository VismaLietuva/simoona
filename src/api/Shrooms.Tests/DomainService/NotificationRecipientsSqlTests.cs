using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.EmailTemplateViewModels;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Posts;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Email.Posting;
using Shrooms.Domain.Services.Notifications;
using Shrooms.Domain.Services.Organizations;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Roles;
using Shrooms.Domain.Services.UserService;
using Shrooms.Domain.Services.Wall;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Domain.Services.Wall.Mentions;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Domain.Services.Wall.Posts.Comments;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.DomainService
{
    /// <summary>
    /// Runs the queries that pick who hears about a new post or comment on a real SQL Server
    /// (LocalDB), in a throwaway database built from the application's model. The in-memory
    /// provider never checks that a query translates to SQL. Ignored where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NotificationRecipientsSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string Author = "author";
        private const string Member = "member";
        private const string Muted = "muted";
        private const string NewUser = "newuser";
        private const string External = "external";
        private const string Deleted = "deleted";

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private CommandRecorder _commands;
        private int _organizationId;
        private int _wallId;
        private int _eventWallId;
        private int _projectWallId;
        private int _postId;
        private int _commentId;
        private Guid _eventId;
        private int _projectId;

        private ShroomsDbContext _dbContext;
        private UserService _userService;
        private PostService _postService;
        private IPermissionService _permissionService;
        private IOrganizationService _organizationService;
        private IMailingService _mailingService;
        private List<EmailDto> _sent;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "NotificationRecipientsTests_" + Guid.NewGuid().ToString("N");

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
            _commands = new CommandRecorder();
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
            var uow = new UnitOfWork2(_dbContext);

            _userService = new UserService(uow, null, Substitute.For<IRoleService>());
            _postService = new PostService(
                uow,
                Substitute.For<ICommentService>(),
                Substitute.For<IWallService>(),
                Substitute.For<IMentionResolver>(),
                Substitute.For<ILikeToggleService>());

            _permissionService = Substitute.For<IPermissionService>();
            _permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
                .Returns(call => Task.FromResult<IList<string>>(call.Arg<IEnumerable<string>>().ToList()));
            _permissionService.FilterUserIdsByPermissionAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
                .Returns(call => Task.FromResult<IList<string>>(call.Arg<IEnumerable<string>>().ToList()));

            _organizationService = Substitute.For<IOrganizationService>();
            _organizationService.GetOrganizationByIdAsync(_organizationId)
                .Returns(new Organization { Id = _organizationId, ShortName = "main" });

            _sent = new List<EmailDto>();
            _mailingService = Substitute.For<IMailingService>();
            _mailingService.SendEmailAsync(Arg.Do<EmailDto>(_sent.Add)).Returns(Task.CompletedTask);

            _commands.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task GetWallUsersEmailsAsync_LeavesOutSenderMutedNewDeletedAndExternalMembers()
        {
            var emails = await _userService.GetWallUsersEmailsAsync(EmailOf(Author), new Wall { Id = _wallId, Type = WallType.UserCreated });

            Assert.That(emails, Is.EquivalentTo(new[] { EmailOf(Member) }));
        }

        [Test]
        public async Task GetWallUsersEmailsAsync_OnAnEventWall_KeepsExternalMembers()
        {
            var emails = await _userService.GetWallUsersEmailsAsync(EmailOf(Author), new Wall { Id = _eventWallId, Type = WallType.Events });

            Assert.That(emails, Is.EquivalentTo(new[] { EmailOf(Member), EmailOf(External) }));
        }

        [Test]
        public async Task GetWallUsersEmailsAsync_FiltersRolesInSql()
        {
            await _userService.GetWallUsersEmailsAsync(EmailOf(Author), new Wall { Id = _wallId, Type = WallType.UserCreated });

            // The two role ids, then the emails: role memberships never leave the database.
            Assert.That(_commands.Texts, Has.Count.EqualTo(2));
            Assert.That(_commands.Texts[1], Does.Contain("NOT EXISTS"));
            Assert.That(_dbContext.ChangeTracker.Entries(), Is.Empty);
        }

        [Test]
        public async Task GetUserContactAsync_ReturnsWhatAnEmailShowsAboutItsAuthor()
        {
            var contact = await _userService.GetUserContactAsync(Author);

            Assert.Multiple(() =>
            {
                Assert.That(contact.Id, Is.EqualTo(Author));
                Assert.That(contact.FullName, Is.EqualTo("author Tester"));
                Assert.That(contact.Email, Is.EqualTo(EmailOf(Author)));
                Assert.That(contact.PictureId, Is.EqualTo("author.jpg"));
                Assert.That(contact.OrganizationId, Is.EqualTo(_organizationId));
                Assert.That(_dbContext.ChangeTracker.Entries(), Is.Empty);
                Assert.That(_commands.Texts.Single(), Does.Not.Contain("PasswordHash"));
            });
        }

        [Test]
        public async Task GetUsersWithMentionNotificationsAsync_LeavesOutUsersWhoTurnedMentionsOff()
        {
            var mentioned = await _userService.GetUsersWithMentionNotificationsAsync(new[] { Member, Muted, External, Deleted });

            Assert.That(mentioned.Select(u => u.Id), Is.EquivalentTo(new[] { Member, External }));
            Assert.That(mentioned.Single(u => u.Id == Member).FullName, Is.EqualTo("member Tester"));
            Assert.That(_dbContext.ChangeTracker.Entries(), Is.Empty);
        }

        [Test]
        public async Task GetUsersWithMentionNotificationsAsync_WithoutIds_RunsNoQuery()
        {
            Assert.That(await _userService.GetUsersWithMentionNotificationsAsync(Array.Empty<string>()), Is.Empty);
            Assert.That(_commands.Texts, Is.Empty);
        }

        [Test]
        public async Task GetPostWatcherEmailsAsync_LeavesOutTheGivenUserMutedAndDeletedWatchers()
        {
            var emails = await _postService.GetPostWatcherEmailsAsync(_postId, Author);

            Assert.That(emails, Is.EquivalentTo(new[] { EmailOf(Member), EmailOf(External) }));
            Assert.That(_commands.Texts, Has.Count.EqualTo(1));
            Assert.That(_dbContext.ChangeTracker.Entries(), Is.Empty);
        }

        [TestCase(WallType.Events)]
        [TestCase(WallType.Project)]
        [TestCase(WallType.UserCreated)]
        public async Task CreateForPostAsync_LinksToTheEventOrProjectOfTheWall(WallType wallType)
        {
            var wallId = wallType switch
            {
                WallType.Events => _eventWallId,
                WallType.Project => _projectWallId,
                _ => _wallId
            };
            var service = new NotificationService(
                new UnitOfWork2(_dbContext),
                ModelMapper.Create(),
                Substitute.For<IWallService>(),
                Substitute.For<ISystemClock>(),
                _permissionService);
            var post = new NewlyCreatedPostDto { Id = _postId, WallType = wallType, User = new UserDto { FullName = "author Tester" } };

            var notification = await service.CreateForPostAsync(
                new UserAndOrganizationDto { UserId = Author, OrganizationId = _organizationId }, post, wallId, new[] { Member });

            Assert.Multiple(() =>
            {
                Assert.That(notification.SourceIds.PostId, Is.EqualTo(_postId));
                Assert.That(notification.SourceIds.EventId, Is.EqualTo(wallType == WallType.Events ? _eventId.ToString() : null));
                Assert.That(notification.SourceIds.ProjectId, Is.EqualTo(wallType == WallType.Project ? _projectId.ToString() : null));
                Assert.That(_dbContext.ChangeTracker.Entries<Event>(), Is.Empty);
                Assert.That(_dbContext.ChangeTracker.Entries<Project>(), Is.Empty);
            });
        }

        [Test]
        public async Task NotifyAboutNewPostAsync_EmailsSubscribersOnce_AndMentionedUsersSeparately()
        {
            var service = new PostNotificationService(
                new UnitOfWork2(_dbContext),
                _userService,
                _postService,
                Substitute.For<IMailTemplate>(),
                _mailingService,
                Substitute.For<IApplicationSettings>(),
                _organizationService,
                Substitute.For<IEmailMarkdownRenderer>(),
                _permissionService);

            await service.NotifyAboutNewPostAsync(new NewlyCreatedPostDto
            {
                Id = _postId,
                WallId = _eventWallId,
                WallType = WallType.Events,
                User = new UserDto { UserId = Author },
                MentionedUsersIds = new[] { External, Muted }
            });

            Assert.That(_sent, Has.Count.EqualTo(2));
            Assert.That(_sent[0].Receivers, Is.EqualTo(new[] { EmailOf(Member) }));
            Assert.That(_sent[0].Subject, Does.Contain("author Tester"));
            Assert.That(_sent[1].Receivers, Is.EqualTo(new[] { EmailOf(External) }));
        }

        [Test]
        public async Task NotifyAboutNewCommentAsync_EmailsWatchersExceptTheAuthor_AndMentionedUsersSeparately()
        {
            var service = new CommentNotificationService(
                new UnitOfWork2(_dbContext),
                _userService,
                Substitute.For<ICommentService>(),
                Substitute.For<IMailTemplate>(),
                _mailingService,
                Substitute.For<IApplicationSettings>(),
                _organizationService,
                _postService,
                Substitute.For<IEmailMarkdownRenderer>(),
                _permissionService);

            await service.NotifyAboutNewCommentAsync(new CommentCreatedDto
            {
                CommentId = _commentId,
                CommentAuthor = Author,
                PostId = _postId,
                WallId = _wallId,
                WallType = WallType.UserCreated,
                MentionedUserIds = new[] { External }
            });

            Assert.That(_sent, Has.Count.EqualTo(2));
            Assert.That(_sent[0].Receivers, Is.EqualTo(new[] { EmailOf(Member) }));
            Assert.That(_sent[0].Subject, Does.Contain("author Tester"));
            Assert.That(_sent[1].Receivers, Is.EqualTo(new[] { EmailOf(External) }));
        }

        private static string EmailOf(string userId) => userId + "@example.com";

        private void CreateSchemaAndSeed()
        {
            using var context = new ShroomsDbContext(_options);
            context.Database.EnsureCreated();

            var organization = new Organization { Name = "Main", ShortName = "main", WelcomeEmail = "Welcome" };
            context.Set<Organization>().Add(organization);
            context.SaveChanges(false);
            _organizationId = organization.Id;

            var userIds = new[] { Author, Member, Muted, NewUser, External, Deleted };
            context.Set<ApplicationUser>().AddRange(userIds.Select(CreateUser));
            context.Set<ApplicationRole>().AddRange(
                new ApplicationRole { Id = "newUserRole", Name = Roles.NewUser, NormalizedName = "NEWUSER", OrganizationId = _organizationId },
                new ApplicationRole { Id = "externalRole", Name = Roles.External, NormalizedName = "EXTERNAL", OrganizationId = _organizationId });
            context.SaveChanges(false);

            context.Set<IdentityUserRole<string>>().AddRange(
                new IdentityUserRole<string> { UserId = NewUser, RoleId = "newUserRole" },
                new IdentityUserRole<string> { UserId = External, RoleId = "externalRole" });

            var wall = CreateWall("Books", WallType.UserCreated, userIds);
            var eventWall = CreateWall("Game night", WallType.Events, userIds);
            var projectWall = CreateWall("Simoona", WallType.Project, userIds);
            var eventType = new EventType { Name = "Fun", OrganizationId = _organizationId };
            context.Set<Wall>().AddRange(wall, eventWall, projectWall);
            context.Set<EventType>().Add(eventType);
            context.SaveChanges(false);

            _wallId = wall.Id;
            _eventWallId = eventWall.Id;
            _projectWallId = projectWall.Id;

            var now = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
            var @event = new Event
            {
                OrganizationId = _organizationId,
                Name = "Game night",
                Place = "6th floor",
                ImageName = "cover.jpg",
                StartDate = now,
                EndDate = now.AddHours(3),
                RegistrationDeadline = now,
                MaxParticipants = 20,
                EventTypeId = eventType.Id,
                ResponsibleUserId = Author,
                WallId = _eventWallId,
                Offices = "[]"
            };
            var project = new Project { Name = "Simoona", OrganizationId = _organizationId, OwnerId = Author, WallId = _projectWallId };
            var post = new Post { AuthorId = Author, WallId = _wallId, MessageBody = "Hello", LastActivity = now, LastEdit = now };
            context.Set<Event>().Add(@event);
            context.Set<Project>().Add(project);
            context.Set<Post>().Add(post);
            context.SaveChanges(false);

            _eventId = @event.Id;
            _projectId = project.Id;
            _postId = post.Id;

            var comment = new Comment { AuthorId = Author, PostId = _postId, MessageBody = "Hi", LastEdit = now };
            context.Set<Comment>().Add(comment);
            context.Set<PostWatcher>().AddRange(new[] { Author, Member, Muted, External, Deleted }
                .Select(userId => new PostWatcher { PostId = _postId, UserId = userId }));
            context.SaveChanges(false);
            _commentId = comment.Id;

            Execute((SqlConnection)context.Database.GetDbConnection(), $"UPDATE dbo.AspNetUsers SET IsDeleted = 1 WHERE Id = '{Deleted}'");
        }

        private ApplicationUser CreateUser(string id) => new ApplicationUser
        {
            Id = id,
            UserName = id,
            Email = EmailOf(id),
            FirstName = id,
            LastName = "Tester",
            PictureId = id + ".jpg",
            OrganizationId = _organizationId,

            // Everyone else has no settings row, which counts as everything turned on.
            NotificationsSettings = id == Muted ? new NotificationsSettings { OrganizationId = _organizationId } : null
        };

        private Wall CreateWall(string name, WallType type, IEnumerable<string> memberIds) => new Wall
        {
            Name = name,
            Type = type,
            OrganizationId = _organizationId,
            Members = memberIds
                .Select(id => new WallMember { UserId = id, AppNotificationsEnabled = true, EmailNotificationsEnabled = id != Muted })
                .ToList()
        };

        private static void Execute(SqlConnection connection, string sql)
        {
            if (connection.State != System.Data.ConnectionState.Open)
            {
                connection.Open();
            }

            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private sealed class CommandRecorder : DbCommandInterceptor
        {
            public List<string> Texts { get; } = new List<string>();

            public void Reset() => Texts.Clear();

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                Texts.Add(command.CommandText);
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }
    }
}
