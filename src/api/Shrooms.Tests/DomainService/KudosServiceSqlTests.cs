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
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Kudos;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.Infrastructure.Email;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Email;
using Shrooms.Domain.Services.Email.Kudos;
using Shrooms.Domain.Services.FilterPresets;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Domain.ServiceValidators.Validators.Kudos;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.DomainService
{
    /// <summary>
    /// Runs sending kudos and recalculating kudos profiles on a real SQL Server (LocalDB), in a
    /// throwaway database built from the application's model, to check the sums SQL Server
    /// computes and how many commands each operation sends. Ignored where LocalDB is not available.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class KudosServiceSqlTests
    {
        private const string Server = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;Connect Timeout=15;Pooling=false";
        private const string Sender = "sender";
        private const int ReceiverCount = 15;
        private const int MonthlyLimit = 100;

        private static readonly DateTime _employed = DateTime.UtcNow.Date.AddYears(-2);

        private string _database;
        private DbContextOptions<ShroomsDbContext> _options;
        private CommandCounter _commands;
        private int _organizationId;
        private int _otherOrganizationId;
        private int _basketId;
        private int _sendTypeId;
        private int _refundTypeId;

        private ShroomsDbContext _dbContext;
        private IAsyncRunner _asyncRunner;
        private KudosService _service;
        private UserAndOrganizationDto _userOrg;

        [OneTimeSetUp]
        public void CreateDatabase()
        {
            var database = "KudosServiceTests_" + Guid.NewGuid().ToString("N");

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
            _dbContext.Database.ExecuteSqlRaw(
                "DELETE FROM dbo.KudosLogs; UPDATE dbo.AspNetUsers SET TotalKudos = 0, SpentKudos = 0, RemainingKudos = 0, ModifiedBy = NULL, IsDeleted = 0;");

            var settings = Substitute.For<IApplicationSettings>();
            settings.KudosAvailableToSendPerMonth.Returns(MonthlyLimit);

            _asyncRunner = Substitute.For<IAsyncRunner>();

            var uow = new UnitOfWork2(_dbContext);
            _service = new KudosService(
                uow,
                Substitute.For<IUnitOfWork>(),
                ModelMapper.Create(),
                Substitute.For<IPermissionService>(),
                new KudosServiceValidator(),
                _asyncRunner,
                Substitute.For<IFilterPresetService>(),
                settings,
                new LikeToggleService(uow));

            _userOrg = new UserAndOrganizationDto { UserId = Sender, OrganizationId = _organizationId };
        }

        [TearDown]
        public void TearDown()
        {
            _dbContext.Dispose();
        }

        [Test]
        public async Task AddKudosLogAsync_Send_RecalculatesTheSenderAndEveryReceiver()
        {
            AddLogs(
                Log(Sender, KudosTypeEnum.Ordinary, 80),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 7),
                Log(Receiver(1), KudosTypeEnum.Minus, 3));
            SetRemaining(Sender, 80);

            await _service.AddKudosLogAsync(Send(multiplyBy: 10, Receiver(0), Receiver(1)));

            Assert.Multiple(() =>
            {
                Assert.That(Profile(Sender), Is.EqualTo((80m, 20m, 60m)));
                Assert.That(Profile(Receiver(0)), Is.EqualTo((17m, 0m, 17m)));
                Assert.That(Profile(Receiver(1)), Is.EqualTo((10m, 3m, 7m)));
                Assert.That(ModifiedBy(Sender), Is.EqualTo(Sender));
                Assert.That(ModifiedBy(Receiver(0)), Is.EqualTo(Sender));
            });
        }

        [Test]
        public async Task AddKudosLogAsync_Send_WritesAPlusAndAMinusLogForEachReceiver()
        {
            SetRemaining(Sender, 80);

            await _service.AddKudosLogAsync(Send(multiplyBy: 10, Receiver(0), Receiver(1)));

            var logs = Logs();
            Assert.Multiple(() =>
            {
                Assert.That(logs, Has.Count.EqualTo(4));
                Assert.That(logs.Select(log => log.Status), Is.All.EqualTo(KudosStatus.Approved));
                Assert.That(logs.Select(log => log.Points), Is.All.EqualTo(10));
                Assert.That(
                    logs.Where(log => log.KudosSystemType == KudosTypeEnum.Send).Select(log => log.EmployeeId),
                    Is.EquivalentTo(new[] { Receiver(0), Receiver(1) }));
                Assert.That(
                    logs.Where(log => log.KudosSystemType == KudosTypeEnum.Minus).Select(log => (log.EmployeeId, log.SentToId)),
                    Is.EquivalentTo(new[] { (Sender, Receiver(0)), (Sender, Receiver(1)) }));
            });
            _asyncRunner.ReceivedWithAnyArgs(1).Run<IKudosNotificationService>(default, default);
        }

        [TestCase(20, true)]
        [TestCase(21, false)]
        public async Task AddKudosLogAsync_Send_CountsEveryReceiverAgainstTheMonthlyLimit(int multiplyBy, bool isAllowed)
        {
            // 60 of the 100 were sent earlier this month, so two receivers may get 20 each.
            AddLogs(Log(Receiver(5), KudosTypeEnum.Send, 60, createdBy: Sender));
            SetRemaining(Sender, 1000);

            var send = Send(multiplyBy, Receiver(0), Receiver(1));

            if (isAllowed)
            {
                await _service.AddKudosLogAsync(send);
                Assert.That(Logs(), Has.Count.EqualTo(5));
            }
            else
            {
                await Assert.ThrowsAsync<ValidationException>(async () => await _service.AddKudosLogAsync(send));
                Assert.That(Logs(), Has.Count.EqualTo(1));
                _asyncRunner.DidNotReceiveWithAnyArgs().Run<IKudosNotificationService>(default, default);
            }
        }

        [Test]
        public async Task UpdateProfilesFromUserIdsAsync_CountsOnlyTheLogsThatBelongInEachProfile()
        {
            AddLogs(
                Log(Receiver(0), KudosTypeEnum.Ordinary, 50),
                Log(Receiver(0), KudosTypeEnum.Send, 10.5m),
                Log(Receiver(0), KudosTypeEnum.Minus, 20),
                Log(Receiver(0), KudosTypeEnum.Refund, 5),
                Log(Receiver(0), KudosTypeEnum.Other, 4, basketId: _basketId),
                Log(Receiver(0), KudosTypeEnum.Refund, 2, basketId: _basketId),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 1000, status: KudosStatus.Pending),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 1000, status: KudosStatus.Rejected),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 1000, created: _employed.AddDays(-1)),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 1000, organizationId: _otherOrganizationId),
                Log(Receiver(1), KudosTypeEnum.Ordinary, 8));

            await _service.UpdateProfilesFromUserIdsAsync(new[] { Receiver(0), Receiver(1), Receiver(0) }, _userOrg);
            await _dbContext.SaveChangesAsync(Sender);

            Assert.Multiple(() =>
            {
                // 50 + 10.5, rounded away from zero; 20 + 4 + 2 spent, less the 5 refunded.
                Assert.That(Profile(Receiver(0)), Is.EqualTo((61m, 21m, 40m)));
                Assert.That(Profile(Receiver(1)), Is.EqualTo((8m, 0m, 8m)));
            });
        }

        [Test]
        public async Task UpdateProfilesFromUserIdsAsync_ResetsAUserWithNothingToCount()
        {
            AddLogs(Log("no-employment-date", KudosTypeEnum.Ordinary, 9));
            SetRemaining("no-employment-date", 30);
            SetRemaining(Receiver(0), 30);

            await _service.UpdateProfilesFromUserIdsAsync(new[] { Receiver(0), "no-employment-date" }, _userOrg);
            await _dbContext.SaveChangesAsync(Sender);

            Assert.Multiple(() =>
            {
                Assert.That(Profile(Receiver(0)), Is.EqualTo((0m, 0m, 0m)));
                Assert.That(Profile("no-employment-date"), Is.EqualTo((0m, 0m, 0m)));
            });
        }

        [Test]
        public async Task UpdateProfilesFromUserIdsAsync_GivesEveryUserTheirOwnSums_AcrossSeveralQueries()
        {
            var ids = Enumerable.Range(0, 120).Select(i => "many-" + i).ToList();
            AddUsers(ids);
            AddLogs(ids.Select((id, i) => Log(id, KudosTypeEnum.Ordinary, i + 1)).ToArray());

            _commands.Reset();
            await _service.UpdateProfilesFromUserIdsAsync(ids, _userOrg);
            var commands = _commands.Count;
            await _dbContext.SaveChangesAsync(Sender);

            Assert.Multiple(() =>
            {
                Assert.That(commands, Is.EqualTo(4), "the users, then the sums of 50, 50 and 20 of them");
                Assert.That(ids.Select(id => Profile(id).Total), Is.EqualTo(Enumerable.Range(1, 120)));
            });
        }

        [Test]
        public async Task UpdateProfileKudosAsync_RecalculatesAndSavesOneUser()
        {
            AddLogs(
                Log(Receiver(0), KudosTypeEnum.Ordinary, 50),
                Log(Receiver(0), KudosTypeEnum.Minus, 20),
                Log(Receiver(0), KudosTypeEnum.Refund, 5),
                Log(Receiver(0), KudosTypeEnum.Ordinary, 1000, created: _employed.AddDays(-1)));
            var user = await _dbContext.Users.FirstAsync(x => x.Id == Receiver(0));

            await _service.UpdateProfileKudosAsync(user, _userOrg);

            Assert.That(Profile(Receiver(0)), Is.EqualTo((50m, 15m, 35m)));
        }

        [Test]
        public async Task AddRefundKudosLogsAsync_AddsAnApprovedLogForEachReceiver()
        {
            await _service.AddRefundKudosLogsAsync(new[] { Refund(Receiver(0), 4), Refund(Receiver(1), 6) });
            await _dbContext.SaveChangesAsync(Sender);

            Assert.That(
                Logs().Select(log => (log.EmployeeId, log.Points, log.KudosSystemType, log.Status, log.CreatedBy)),
                Is.EquivalentTo(new[]
                {
                    (Receiver(0), 4m, KudosTypeEnum.Refund, KudosStatus.Approved, Sender),
                    (Receiver(1), 6m, KudosTypeEnum.Refund, KudosStatus.Approved, Sender)
                }));
        }

        // The lottery abort job relies on this: it saves nothing and flags the refund as failed.
        [Test]
        public async Task RefundAndRecalculation_FailWhenAReceiverIsDeleted()
        {
            _dbContext.Database.ExecuteSqlRaw("UPDATE dbo.AspNetUsers SET IsDeleted = 1 WHERE Id = {0}", Receiver(1));

            await Assert.CatchAsync(async () =>
                await _service.AddRefundKudosLogsAsync(new[] { Refund(Receiver(0), 4), Refund(Receiver(1), 6) }));
            await Assert.CatchAsync(async () =>
                await _service.UpdateProfilesFromUserIdsAsync(new[] { Receiver(0), Receiver(1) }, _userOrg));
        }

        [TestCase(1)]
        [TestCase(ReceiverCount)]
        public async Task Cost_Send_DoesNotDependOnTheNumberOfReceivers(int receivers)
        {
            SetRemaining(Sender, 1000);
            var send = Send(multiplyBy: 1, Enumerable.Range(0, receivers).Select(Receiver).ToArray());

            _commands.Reset();
            await _service.AddKudosLogAsync(send);

            // Type, sender, receivers, minus type, monthly sum, save the logs, sum the profiles, save them.
            Assert.That(_commands.Count, Is.EqualTo(8));
        }

        [TestCase(1)]
        [TestCase(ReceiverCount)]
        public async Task Cost_SendNotification_DoesNotDependOnTheNumberOfReceivers(int receivers)
        {
            Func<IKudosNotificationService, Task> notify = null;
            _asyncRunner.Run(Arg.Do<Func<IKudosNotificationService, Task>>(action => notify = action), Arg.Any<string>());
            var mailingService = Substitute.For<IMailingService>();
            var notifier = new KudosNotificationService(
                new UnitOfWork2(_dbContext),
                mailingService,
                Substitute.For<IApplicationSettings>(),
                Substitute.For<IMailTemplate>(),
                Substitute.For<IEmailMarkdownRenderer>(),
                PermissionServiceThatAllowsEveryone());
            SetRemaining(Sender, 1000);
            await _service.AddKudosLogAsync(Send(multiplyBy: 1, Enumerable.Range(0, receivers).Select(Receiver).ToArray()));

            _commands.Reset();
            await notify(notifier);

            // The permission check adds one more query for all the receivers.
            Assert.That(_commands.Count, Is.EqualTo(2), "the receivers' emails and the organization");
            await mailingService.ReceivedWithAnyArgs(receivers).SendEmailAsync(default);
        }

        [Test]
        public async Task Cost_UpdateProfilesFromUserIds_ReadsTheUsersAndTheSumsOnce()
        {
            _commands.Reset();
            await _service.UpdateProfilesFromUserIdsAsync(Enumerable.Range(0, ReceiverCount).Select(Receiver), _userOrg);

            Assert.That(_commands.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Cost_AddRefundKudosLogs_ReadsTheUsersAndTheTypeOnce()
        {
            _commands.Reset();
            await _service.AddRefundKudosLogsAsync(Enumerable.Range(0, ReceiverCount).Select(i => Refund(Receiver(i), 1)));

            Assert.That(_commands.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Cost_UpdateProfileKudos_SumsOneUserInOneQuery()
        {
            AddLogs(Log(Receiver(0), KudosTypeEnum.Ordinary, 50));
            var user = await _dbContext.Users.FirstAsync(x => x.Id == Receiver(0));

            _commands.Reset();
            await _service.UpdateProfileKudosAsync(user, _userOrg);

            Assert.That(_commands.Count, Is.EqualTo(2), "one sum and one save");
        }

        private static IPermissionService PermissionServiceThatAllowsEveryone()
        {
            var permissionService = Substitute.For<IPermissionService>();
            permissionService.FilterEmailsByPermissionAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>())
                .Returns(call => Task.FromResult<IList<string>>(call.Arg<IEnumerable<string>>().ToList()));

            return permissionService;
        }

        private static string Receiver(int index) => "receiver-" + index;

        private AddKudosLogDto Send(int multiplyBy, params string[] receivers) => new()
        {
            UserId = Sender,
            OrganizationId = _organizationId,
            ReceivingUserIds = receivers,
            PointsTypeId = _sendTypeId,
            MultiplyBy = multiplyBy,
            Comment = "Thanks"
        };

        private AddKudosLogDto Refund(string receiver, int amount) => new()
        {
            UserId = Sender,
            OrganizationId = _organizationId,
            ReceivingUserIds = new[] { receiver },
            PointsTypeId = _refundTypeId,
            MultiplyBy = amount,
            Comment = "Refund"
        };

        private KudosLog Log(
            string employeeId,
            KudosTypeEnum type,
            decimal points,
            KudosStatus status = KudosStatus.Approved,
            DateTime? created = null,
            int? organizationId = null,
            int? basketId = null,
            string createdBy = "someone") => new()
        {
            EmployeeId = employeeId,
            KudosSystemType = type,
            KudosTypeName = type.ToString(),
            KudosTypeValue = 1,
            MultiplyBy = 1,
            Points = points,
            Status = status,
            Comments = "Comment",
            Created = created ?? DateTime.UtcNow,
            Modified = created ?? DateTime.UtcNow,
            CreatedBy = createdBy,
            OrganizationId = organizationId ?? _organizationId,
            KudosBasketId = basketId
        };

        // Reads and writes below use a context of their own, so the service's context starts every
        // call with nothing tracked and the assertions see what was saved.
        private void AddLogs(params KudosLog[] logs)
        {
            using var context = new ShroomsDbContext(_options);
            context.Set<KudosLog>().AddRange(logs);
            context.SaveChanges(false);
        }

        private void AddUsers(IEnumerable<string> ids)
        {
            using var context = new ShroomsDbContext(_options);
            context.Users.AddRange(ids.Select(id => NewUser(id, _employed)));
            context.SaveChanges(false);
        }

        private List<KudosLog> Logs()
        {
            using var context = new ShroomsDbContext(_options);
            return context.Set<KudosLog>().AsNoTracking().ToList();
        }

        private void SetRemaining(string userId, int amount)
        {
            _dbContext.Database.ExecuteSqlRaw(
                "UPDATE dbo.AspNetUsers SET TotalKudos = {1}, SpentKudos = 0, RemainingKudos = {1} WHERE Id = {0}", userId, amount);
        }

        private (decimal Total, decimal Spent, decimal Remaining) Profile(string userId)
        {
            using var context = new ShroomsDbContext(_options);
            var user = context.Users.AsNoTracking().Single(x => x.Id == userId);
            return (user.TotalKudos, user.SpentKudos, user.RemainingKudos);
        }

        private string ModifiedBy(string userId)
        {
            using var context = new ShroomsDbContext(_options);
            return context.Users.Where(x => x.Id == userId).Select(x => x.ModifiedBy).Single();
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

            var users = Enumerable.Range(0, ReceiverCount).Select(Receiver).Append(Sender).Select(id => NewUser(id, _employed));
            context.Users.AddRange(users);
            context.Users.Add(NewUser("no-employment-date", null));

            var send = NewType(KudosTypeEnum.Send);
            var refund = NewType(KudosTypeEnum.Refund);
            var basket = new KudosBasket { Title = "Basket", Description = "Basket", IsActive = true, OrganizationId = _organizationId };
            context.AddRange(send, refund, NewType(KudosTypeEnum.Minus), basket);
            context.SaveChanges(false);

            _sendTypeId = send.Id;
            _refundTypeId = refund.Id;
            _basketId = basket.Id;
        }

        private static KudosType NewType(KudosTypeEnum type) => new() { Name = type.ToString(), Value = 1, Type = type, IsActive = true };

        private ApplicationUser NewUser(string id, DateTime? employmentDate) => new()
        {
            Id = id,
            UserName = id,
            Email = id + "@example.com",
            FirstName = id,
            LastName = "Tester",
            EmploymentDate = employmentDate,
            OrganizationId = _organizationId
        };

        private static void Execute(SqlConnection connection, string sql)
        {
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private sealed class CommandCounter : DbCommandInterceptor
        {
            public int Count { get; private set; }

            public void Reset() => Count = 0;

            public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            {
                Count++;
                return base.ReaderExecuting(command, eventData, result);
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                Count++;
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }
    }
}
