using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.DAL;
using Shrooms.DataLayer.EntityModels.Models.Kudos;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;

namespace Shrooms.Tests.DomainService
{
    /// <summary>
    /// The kudos celebration reads <c>KudosLog.Modified</c> as the time a kudos was
    /// approved: <c>KudosLog.Approve</c> stamps it, and a kudos that is approved on
    /// creation has it equal to <c>Created</c>. That only holds while nothing else
    /// moves it afterwards. Reactions are the one write an approved kudos still
    /// gets, saved the way <c>KudosService.ToggleLikeAsync</c> saves them.
    /// </summary>
    [TestFixture]
    public class KudosLogApprovalTimeTests
    {
        private const int OrganizationId = 1;

        private DbContextOptions<ShroomsDbContext> _options;

        [SetUp]
        public void TestInitializer()
        {
            _options = new DbContextOptionsBuilder<ShroomsDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
        }

        [Test]
        public async Task FirstReaction_LeavesModifiedAlone()
        {
            // A new kudos is stored with an empty collection, not without one.
            var approvedAt = await AddApprovedKudosAsync(new LikesCollection());

            await ReactAsync("liker");

            Assert.That(await ReadModifiedAsync(), Is.EqualTo(approvedAt));
        }

        [Test]
        public async Task LaterReaction_LeavesModifiedAlone()
        {
            var approvedAt = await AddApprovedKudosAsync(new LikesCollection { new Like("first-liker", LikeTypeEnum.Like) });

            await ReactAsync("second-liker");

            Assert.That(await ReadModifiedAsync(), Is.EqualTo(approvedAt));
        }

        private async Task<DateTime> AddApprovedKudosAsync(LikesCollection likes)
        {
            var approvedAt = DateTime.UtcNow.AddDays(-3);

            await using var context = new ShroomsDbContext(_options);
            context.KudosLogs.Add(new KudosLog
            {
                Id = 1,
                OrganizationId = OrganizationId,
                EmployeeId = "receiver",
                Comments = "Thanks",
                KudosTypeName = "Send",
                KudosSystemType = KudosTypeEnum.Send,
                Status = KudosStatus.Approved,
                Created = approvedAt,
                Modified = approvedAt,
                Likes = likes
            });

            // Without meta tracking, so the timestamps stay the ones set above.
            await context.SaveChangesAsync(false);

            return approvedAt;
        }

        private async Task ReactAsync(string userId)
        {
            await using var context = new ShroomsDbContext(_options);
            var kudosLog = await context.KudosLogs.IgnoreQueryFilters().FirstAsync(log => log.Id == 1);

            kudosLog.Likes ??= new LikesCollection();
            kudosLog.Likes.Add(new Like(userId, LikeTypeEnum.Like));

            await context.SaveChangesAsync(userId);
        }

        private async Task<DateTime> ReadModifiedAsync()
        {
            await using var context = new ShroomsDbContext(_options);
            var kudosLog = await context.KudosLogs.IgnoreQueryFilters().AsNoTracking().FirstAsync(log => log.Id == 1);

            Assert.That(kudosLog.Likes, Is.Not.Null.And.Not.Empty, "the reaction was saved");

            return kudosLog.Modified;
        }
    }
}
