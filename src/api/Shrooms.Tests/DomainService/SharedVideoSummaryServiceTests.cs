using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.DataLayer.EntityModels.Models.VideoLibrary;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.VideoLibrary;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class SharedVideoSummaryServiceTests
    {
        private const int OrganizationId = 2;

        private DbSet<VideoLibraryItem> _videosDbSet;
        private IPermissionService _permissionService;
        private SharedVideoSummaryService _service;

        [SetUp]
        public void SetUp()
        {
            var uow = Substitute.For<IUnitOfWork2>();
            _videosDbSet = uow.MockDbSetForAsync<VideoLibraryItem>();
            _permissionService = Substitute.For<IPermissionService>();
            MockPermissions(basic: true, administration: false);

            _service = new SharedVideoSummaryService(uow, _permissionService);
        }

        [Test]
        public async Task Should_Return_The_Card_Fields_For_Each_Video()
        {
            var type = new VideoType { Id = 4, Title = "All-Hands meetings", OrganizationId = OrganizationId };
            var video = NewVideo(7);
            video.Description = "Quarterly update";
            video.PictureId = "cover.jpg";
            video.VideoTypeId = type.Id;
            video.VideoType = type;
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { video });

            var summary = (await _service.GetSummariesAsync(new[] { 7 }, Viewer()))[7];

            Assert.That(summary.Id, Is.EqualTo(7));
            Assert.That(summary.Title, Is.EqualTo("Video 7"));
            Assert.That(summary.Url, Is.EqualTo("https://drive.google.com/file/d/7/view"));
            Assert.That(summary.Description, Is.EqualTo("Quarterly update"));
            Assert.That(summary.PictureId, Is.EqualTo("cover.jpg"));
            Assert.That(summary.VideoTypeId, Is.EqualTo(4));
            Assert.That(summary.VideoTypeTitle, Is.EqualTo("All-Hands meetings"));
            Assert.That(summary.RecordedOn, Is.EqualTo(new DateOnly(2026, 4, 2)));
        }

        [Test]
        public async Task Should_Leave_The_Type_Empty_For_An_Uncategorised_Video()
        {
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { NewVideo(7) });

            var summary = (await _service.GetSummariesAsync(new[] { 7 }, Viewer()))[7];

            Assert.That(summary.VideoTypeId, Is.Null);
            Assert.That(summary.VideoTypeTitle, Is.Null);
        }

        [Test]
        public async Task Should_Leave_Out_Videos_Of_Another_Organization_And_Unknown_Ids()
        {
            var theirs = NewVideo(8);
            theirs.OrganizationId = 3;
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { NewVideo(7), theirs });

            var summaries = await _service.GetSummariesAsync(new[] { 7, 8, 999 }, Viewer());

            Assert.That(summaries.Keys, Is.EquivalentTo(new[] { 7 }));
        }

        [Test]
        public async Task Should_Return_Videos_To_A_Video_Library_Administrator_Without_The_Basic_Permission()
        {
            MockPermissions(basic: false, administration: true);
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { NewVideo(7) });

            var summaries = await _service.GetSummariesAsync(new[] { 7 }, Viewer());

            Assert.That(summaries.Keys, Is.EquivalentTo(new[] { 7 }));
        }

        [Test]
        public async Task Should_Return_Nothing_To_A_Viewer_Who_Cannot_Open_The_Video_Library()
        {
            MockPermissions(basic: false, administration: false);
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { NewVideo(7) });

            var summaries = await _service.GetSummariesAsync(new[] { 7 }, Viewer());

            Assert.That(summaries, Is.Empty);
        }

        [Test]
        public async Task Should_Not_Query_Without_Video_Ids()
        {
            var summaries = await _service.GetSummariesAsync(Array.Empty<int>(), Viewer());

            Assert.That(summaries, Is.Empty);
            await _permissionService.DidNotReceiveWithAnyArgs().UserHasPermissionAsync(default, default, default);
        }

        [Test]
        public void Should_Stop_The_Query_When_The_Token_Is_Cancelled()
        {
            _videosDbSet.SetDbSetDataForAsync(new List<VideoLibraryItem> { NewVideo(7) });

            Assert.That(
                async () => await _service.GetSummariesAsync(new[] { 7 }, Viewer(), new CancellationToken(true)),
                Throws.InstanceOf<OperationCanceledException>());
        }

        private void MockPermissions(bool basic, bool administration)
        {
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), BasicPermissions.VideoLibrary, Arg.Any<CancellationToken>()).Returns(basic);
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.VideoLibrary, Arg.Any<CancellationToken>()).Returns(administration);
        }

        private static UserAndOrganizationDto Viewer()
        {
            return new UserAndOrganizationDto { UserId = "viewer", OrganizationId = OrganizationId };
        }

        private static VideoLibraryItem NewVideo(int id)
        {
            return new VideoLibraryItem
            {
                Id = id,
                Title = $"Video {id}",
                Url = $"https://drive.google.com/file/d/{id}/view",
                RecordedOn = new DateOnly(2026, 4, 2),
                OrganizationId = OrganizationId
            };
        }
    }
}
