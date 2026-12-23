using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.Domain.Services.Kudos;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class KudosCelebrationServiceTests
    {
        private const string UserId = "receiver";
        private const string SenderId = "sender";
        private const int OrganizationId = 2;

        private static readonly DateTime _lastSeen = DateTime.UtcNow.AddDays(-2);

        private IUnitOfWork2 _uow;
        private ApplicationUser _user;
        private int _nextLogId;

        [SetUp]
        public void TestInitializer()
        {
            _uow = Substitute.For<IUnitOfWork2>();
            _nextLogId = 1;
            _user = new ApplicationUser
            {
                Id = UserId,
                OrganizationId = OrganizationId,
                Settings = new UserSettings { KudosCelebratedAt = _lastSeen }
            };

            _uow.MockDbSetForAsync(new List<ApplicationUser>
            {
                _user,
                new ApplicationUser { Id = SenderId, OrganizationId = OrganizationId, FirstName = "Sen", LastName = "Der", PictureId = "sender.jpg", Settings = new UserSettings() }
            });
        }

        [Test]
        public async Task GetAsync_ApprovedSinceLastSeen_AreReturnedNewestFirst()
        {
            var older = Kudos(approved: _lastSeen.AddHours(1), points: 10);
            var newer = Kudos(approved: _lastSeen.AddHours(5), points: 100);
            var sut = CreateSut(older, newer);

            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries.Select(entry => entry.Id), Is.EqualTo(new[] { newer.Id, older.Id }));
            Assert.That(celebration.Points, Is.EqualTo(110));
            Assert.That(celebration.IsFirstVisit, Is.False);
        }

        [Test]
        public async Task GetAsync_Entry_CarriesWhatTheDialogShows()
        {
            var kudos = Kudos(approved: _lastSeen.AddHours(1));
            kudos.Comments = "Thanks for the review";
            kudos.Points = 3;
            kudos.PictureId = "kudos.jpg";
            var sut = CreateSut(kudos);

            var entry = (await sut.GetAsync(UserOrg())).Entries.Single();

            Assert.That(entry.Comment, Is.EqualTo("Thanks for the review"));
            Assert.That(entry.Points, Is.EqualTo(3));
            Assert.That(entry.PictureId, Is.EqualTo("kudos.jpg"));
            Assert.That(entry.Created, Is.EqualTo(kudos.Created));
            Assert.That(entry.Type.Type, Is.EqualTo(KudosTypeEnum.Send));
            Assert.That(entry.Sender.Id, Is.EqualTo(SenderId));
            Assert.That(entry.Sender.FullName, Is.EqualTo("Sen Der"));
            Assert.That(entry.Sender.PictureId, Is.EqualTo("sender.jpg"));
        }

        [Test]
        public async Task GetAsync_SentBeforeLastSeenButApprovedAfter_IsReturned()
        {
            // Waited for approval while the user came and went: it reached them only now.
            var kudos = Kudos(approved: _lastSeen.AddHours(1), created: _lastSeen.AddDays(-7), type: KudosTypeEnum.Ordinary);
            var sut = CreateSut(kudos);

            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries.Select(entry => entry.Id), Is.EqualTo(new[] { kudos.Id }));
        }

        [Test]
        public async Task GetAsync_ApprovedUpToLastSeen_IsNotReturned()
        {
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(-1)), Kudos(approved: _lastSeen));

            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries, Is.Empty);
            Assert.That(celebration.Points, Is.Zero);
            Assert.That(celebration.IsFirstVisit, Is.False);
        }

        [Test]
        public async Task GetAsync_ApprovedAfterTheRead_IsLeftForTheNextOne()
        {
            var sut = CreateSut(Kudos(approved: DateTime.UtcNow.AddMinutes(5)));

            var before = DateTime.UtcNow;
            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries, Is.Empty);
            Assert.That(celebration.AsOf, Is.InRange(before, DateTime.UtcNow));
            Assert.That(celebration.AsOf.Kind, Is.EqualTo(DateTimeKind.Utc));
        }

        [TestCase(KudosStatus.Pending)]
        [TestCase(KudosStatus.Rejected)]
        public async Task GetAsync_NotApproved_IsNotReturned(KudosStatus status)
        {
            var kudos = Kudos(approved: _lastSeen.AddHours(1));
            kudos.Status = status;
            var sut = CreateSut(kudos);

            Assert.That((await sut.GetAsync(UserOrg())).Entries, Is.Empty);
        }

        [TestCase(KudosTypeEnum.Minus)]
        [TestCase(KudosTypeEnum.Other)]
        [TestCase(KudosTypeEnum.Welcome)]
        [TestCase(KudosTypeEnum.Refund)]
        public async Task GetAsync_NotRecognitionFromAColleague_IsNotReturned(KudosTypeEnum type)
        {
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(1), type: type));

            Assert.That((await sut.GetAsync(UserOrg())).Entries, Is.Empty);
        }

        [Test]
        public async Task GetAsync_KudosOfSomeoneElseOrAnotherOrganization_AreNotReturned()
        {
            var someoneElses = Kudos(approved: _lastSeen.AddHours(1));
            someoneElses.EmployeeId = "someone-else";
            var otherOrganizations = Kudos(approved: _lastSeen.AddHours(1));
            otherOrganizations.OrganizationId = OrganizationId + 1;
            var sut = CreateSut(someoneElses, otherOrganizations);

            Assert.That((await sut.GetAsync(UserOrg())).Entries, Is.Empty);
        }

        [Test]
        public async Task GetAsync_MoreThanFit_ReturnsTheNewestAndThePointsOfAll()
        {
            var all = Enumerable.Range(1, KudosCelebrationService.MaxEntries + 2)
                .Select(hour => Kudos(approved: _lastSeen.AddHours(hour), points: 2))
                .ToArray();
            var sut = CreateSut(all);

            var celebration = await sut.GetAsync(UserOrg());

            var newest = all.Reverse().Take(KudosCelebrationService.MaxEntries).Select(kudos => kudos.Id);
            Assert.That(celebration.Entries.Select(entry => entry.Id), Is.EqualTo(newest));
            Assert.That(celebration.Points, Is.EqualTo(all.Length * 2));
        }

        [Test]
        public async Task GetAsync_Points_LeaveOutWhatIsNotCelebrated()
        {
            var pending = Kudos(approved: _lastSeen.AddHours(1), points: 100);
            pending.Status = KudosStatus.Pending;
            var sut = CreateSut(
                Kudos(approved: _lastSeen.AddHours(1), points: 3),
                Kudos(approved: _lastSeen.AddHours(-1), points: 20),
                Kudos(approved: _lastSeen.AddHours(1), type: KudosTypeEnum.Welcome, points: 50),
                pending);

            Assert.That((await sut.GetAsync(UserOrg())).Points, Is.EqualTo(3));
        }

        [Test]
        public async Task GetAsync_FractionalPoints_AreNotRounded()
        {
            var sut = CreateSut(
                Kudos(approved: _lastSeen.AddHours(1), points: 0.5m),
                Kudos(approved: _lastSeen.AddHours(2), points: 0.5m),
                Kudos(approved: _lastSeen.AddHours(3), points: 0.5m));

            Assert.That((await sut.GetAsync(UserOrg())).Points, Is.EqualTo(1.5m));
        }

        [Test]
        public async Task GetAsync_SenderIsGone_ReturnsTheKudosWithoutAName()
        {
            var kudos = Kudos(approved: _lastSeen.AddHours(1));
            kudos.CreatedBy = "deleted-user";
            var sut = CreateSut(kudos);

            var entry = (await sut.GetAsync(UserOrg())).Entries.Single();

            Assert.That(entry.Sender.FullName, Is.Empty);
            Assert.That(entry.Sender.PictureId, Is.Null);
        }

        [Test]
        public async Task GetAsync_FirstVisit_ShowsNothingAndSaysSo()
        {
            // Kudos from before anyone kept track are history, not news.
            _user.Settings.KudosCelebratedAt = null;
            var sut = CreateSut(Kudos(approved: DateTime.UtcNow.AddDays(-30)));

            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries, Is.Empty);
            Assert.That(celebration.IsFirstVisit, Is.True);
        }

        [Test]
        public async Task GetAsync_SwitchedOff_ReturnsNothing()
        {
            _user.Settings.Preferences = "{\"kudosCelebration\":false}";
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(1)));

            var celebration = await sut.GetAsync(UserOrg());

            Assert.That(celebration.Entries, Is.Empty);
            Assert.That(celebration.Points, Is.Zero);
        }

        [Test]
        public async Task GetAsync_SwitchedOffBeforeTheFirstVisit_DoesNotAskToStart()
        {
            _user.Settings.KudosCelebratedAt = null;
            _user.Settings.Preferences = "{\"kudosCelebration\":false}";
            var sut = CreateSut();

            Assert.That((await sut.GetAsync(UserOrg())).IsFirstVisit, Is.False);
        }

        [Test]
        public async Task GetAsync_SwitchedOn_ReturnsTheKudos()
        {
            _user.Settings.Preferences = "{\"theme\":\"dark\",\"kudosCelebration\":true}";
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(1)));

            Assert.That((await sut.GetAsync(UserOrg())).Entries, Has.Count.EqualTo(1));
        }

        [Test]
        public void GetAsync_CancelledToken_StopsTheQuery()
        {
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(1)));

            Assert.That(
                async () => await sut.GetAsync(UserOrg(), new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public async Task MarkSeenAsync_WhatWasShown_IsNotReturnedAgain()
        {
            var sut = CreateSut(Kudos(approved: _lastSeen.AddHours(1)));
            var shown = await sut.GetAsync(UserOrg());

            await sut.MarkSeenAsync(shown.AsOf, UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(shown.AsOf));
            Assert.That((await sut.GetAsync(UserOrg())).Entries, Is.Empty);
            await _uow.Received(1).SaveChangesAsync(UserId);
        }

        [Test]
        public async Task MarkSeenAsync_FirstVisit_StartsFromThatMoment()
        {
            _user.Settings.KudosCelebratedAt = null;
            var sut = CreateSut();
            var first = await sut.GetAsync(UserOrg());

            await sut.MarkSeenAsync(first.AsOf, UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(first.AsOf));
            Assert.That((await sut.GetAsync(UserOrg())).IsFirstVisit, Is.False);
        }

        [Test]
        public async Task MarkSeenAsync_UserWithoutSettingsRow_CreatesIt()
        {
            _user.Settings = null;
            var seenAt = DateTime.UtcNow.AddMinutes(-1);
            var sut = CreateSut();

            await sut.MarkSeenAsync(seenAt, UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(seenAt));
        }

        [Test]
        public async Task MarkSeenAsync_NotLaterThanStored_KeepsWhatIsStored()
        {
            var sut = CreateSut();

            await sut.MarkSeenAsync(_lastSeen.AddHours(-3), UserOrg());
            await sut.MarkSeenAsync(_lastSeen, UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(_lastSeen));
            await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<string>());
        }

        [Test]
        public async Task MarkSeenAsync_InTheFuture_IsHeldToThePresent()
        {
            var sut = CreateSut();

            var before = DateTime.UtcNow;
            await sut.MarkSeenAsync(DateTime.UtcNow.AddYears(5), UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.InRange(before, DateTime.UtcNow));
        }

        [Test]
        public async Task MarkSeenAsync_TimeWithoutAZone_IsUtc()
        {
            var seenAt = DateTime.SpecifyKind(DateTime.UtcNow.AddMinutes(-1), DateTimeKind.Unspecified);
            var sut = CreateSut();

            await sut.MarkSeenAsync(seenAt, UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(seenAt));
            Assert.That(_user.Settings.KudosCelebratedAt.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        }

        [Test]
        public async Task MarkSeenAsync_LocalTime_IsConvertedToUtc()
        {
            var seenAt = DateTime.UtcNow.AddMinutes(-1);
            var sut = CreateSut();

            await sut.MarkSeenAsync(seenAt.ToLocalTime(), UserOrg());

            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(seenAt));
        }

        [Test]
        public async Task MarkSeenAsync_UserInAnotherOrganization_Throws()
        {
            var otherOrg = new UserAndOrganizationDto { UserId = UserId, OrganizationId = OrganizationId + 1 };
            var sut = CreateSut();

            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await sut.MarkSeenAsync(DateTime.UtcNow, otherOrg));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.UserNotFound));
            Assert.That(_user.Settings.KudosCelebratedAt, Is.EqualTo(_lastSeen));
        }

        // The service takes its DbSets in the constructor, so the logs are mocked first.
        private KudosCelebrationService CreateSut(params KudosLog[] logs)
        {
            _uow.MockDbSetForAsync(logs.ToList());

            return new KudosCelebrationService(_uow);
        }

        // A kudos that is approved on creation has Modified equal to Created; one that
        // waited for approval was created earlier.
        private KudosLog Kudos(DateTime approved, DateTime? created = null, KudosTypeEnum type = KudosTypeEnum.Send, decimal points = 1)
        {
            return new KudosLog
            {
                Id = _nextLogId++,
                EmployeeId = UserId,
                OrganizationId = OrganizationId,
                CreatedBy = SenderId,
                Status = KudosStatus.Approved,
                KudosSystemType = type,
                KudosTypeName = type.ToString(),
                Comments = "Thanks",
                Points = points,
                MultiplyBy = 1,
                Created = created ?? approved,
                Modified = approved
            };
        }

        private static UserAndOrganizationDto UserOrg()
        {
            return new UserAndOrganizationDto { UserId = UserId, OrganizationId = OrganizationId };
        }
    }
}
