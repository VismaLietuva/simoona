using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.VideoLibrary;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models.VideoLibrary;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Picture;
using Shrooms.Domain.Services.VideoLibrary;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class VideoLibraryServiceTests
    {
        private const int OtherOrganizationId = 2;

        private static readonly DateTime Now = new(2026, 6, 10, 12, 0, 0);
        private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

        private IVideoLibraryService _videoLibraryService;
        private DbSet<VideoLibraryItem> _videosDbSet;
        private IUnitOfWork2 _uow;
        private IPictureService _pictureService;
        private IPermissionService _permissionService;

        private List<VideoLibraryItem> _videos;

        [SetUp]
        public void TestInitializer()
        {
            var allHands = new VideoType
            {
                Id = 1,
                Title = "All-Hands meetings",
                OrganizationId = TestConstants.DefaultOrganizationId
            };

            var foreignType = new VideoType
            {
                Id = 2,
                Title = "Foreign type",
                OrganizationId = OtherOrganizationId
            };

            _videos = new List<VideoLibraryItem>
            {
                new()
                {
                    Id = 1,
                    Title = "Older video",
                    Url = "https://drive.google.com/file/d/older/view",
                    Created = new DateTime(2026, 1, 1),
                    RecordedOn = new DateOnly(2026, 1, 1),
                    VideoTypeId = allHands.Id,
                    VideoType = allHands,
                    CreatedBy = "someoneElse",
                    OrganizationId = TestConstants.DefaultOrganizationId,
                    Materials = new List<VideoLibraryMaterial>
                    {
                        new() { Id = 11, Title = "Q&A notes", Url = "https://docs.google.com/document/d/notes/edit", SortOrder = 1 },
                        new() { Id = 10, Title = "Slides", Url = "https://docs.google.com/presentation/d/slides/edit", SortOrder = 0 }
                    }
                },
                new()
                {
                    Id = 2,
                    Title = "Newer video",
                    Url = "https://drive.google.com/file/d/newer/view",
                    Description = "Description",
                    PictureId = "picture.jpg",
                    CreatedBy = "testUser",
                    Created = new DateTime(2026, 5, 1),
                    RecordedOn = new DateOnly(2026, 5, 1),
                    OrganizationId = TestConstants.DefaultOrganizationId
                },
                new()
                {
                    Id = 3,
                    Title = "Video of another organization",
                    Url = "https://drive.google.com/file/d/foreign/view",
                    Created = new DateTime(2026, 6, 1),
                    RecordedOn = new DateOnly(2026, 6, 1),
                    OrganizationId = OtherOrganizationId
                }
            };

            allHands.Videos = _videos.Where(v => v.VideoTypeId == allHands.Id).ToList();
            foreignType.Videos = _videos.Where(v => v.VideoTypeId == foreignType.Id).ToList();

            _uow = Substitute.For<IUnitOfWork2>();
            _videosDbSet = _uow.MockDbSetForAsync(_videos);
            _uow.MockDbSetForAsync(new List<VideoType> { allHands, foreignType });

            _pictureService = Substitute.For<IPictureService>();

            var systemClock = Substitute.For<ISystemClock>();
            systemClock.UtcNow.Returns(Now);

            // Administrator unless a test says otherwise, so the CRUD tests below are not about ownership.
            _permissionService = Substitute.For<IPermissionService>();
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.VideoLibrary).Returns(true);

            _videoLibraryService = new VideoLibraryService(_uow, _pictureService, systemClock, _permissionService);
        }

        [Test]
        public async Task Should_Return_Only_Videos_Of_The_Requesting_Organization()
        {
            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.Select(v => v.Id), Is.EquivalentTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task Should_Return_Newest_Videos_First()
        {
            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.First().Id, Is.EqualTo(2));
            Assert.That(result.Last().Id, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Place_An_Old_Recording_Added_Recently_By_Its_Recording_Date()
        {
            _videos.First(v => v.Id == 2).RecordedOn = new DateOnly(2025, 6, 1);

            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.Select(v => v.Id), Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task Should_Order_Videos_Recorded_The_Same_Day_By_Added_Date()
        {
            _videos.First(v => v.Id == 1).RecordedOn = new DateOnly(2025, 6, 1);
            _videos.First(v => v.Id == 2).RecordedOn = new DateOnly(2025, 6, 1);

            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.Select(v => v.Id), Is.EqualTo(new[] { 2, 1 }));
        }

        [Test]
        public async Task Should_Filter_By_Recording_Date_Including_Both_Ends()
        {
            _videos.First(v => v.Id == 2).RecordedOn = new DateOnly(2025, 6, 1);

            var result = await _videoLibraryService.GetVideosAsync(
                ListArgs(from: new DateOnly(2025, 6, 1), to: new DateOnly(2026, 1, 1)));

            Assert.That(result.Select(v => v.Id), Is.EquivalentTo(new[] { 1, 2 }));
            Assert.That(result.TotalItemCount, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Filter_By_Recording_Date_With_Only_One_End()
        {
            var since = await _videoLibraryService.GetVideosAsync(ListArgs(from: new DateOnly(2026, 2, 1)));
            var until = await _videoLibraryService.GetVideosAsync(ListArgs(to: new DateOnly(2026, 2, 1)));

            Assert.That(since.Select(v => v.Id), Is.EqualTo(new[] { 2 }));
            Assert.That(until.Select(v => v.Id), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task Should_Return_Recording_Date()
        {
            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.First(v => v.Id == 1).RecordedOn, Is.EqualTo(new DateOnly(2026, 1, 1)));
        }

        [Test]
        public async Task Should_Map_Video_Type_Title_And_Leave_It_Null_When_Untyped()
        {
            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            var typed = result.First(v => v.Id == 1);
            var untyped = result.First(v => v.Id == 2);

            Assert.That(typed.VideoTypeTitle, Is.EqualTo("All-Hands meetings"));
            Assert.That(untyped.VideoTypeId, Is.Null);
            Assert.That(untyped.VideoTypeTitle, Is.Null);
        }

        [Test]
        public async Task Should_Return_Only_The_Requested_Page()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(pageSize: 1));

            Assert.That(page.Count, Is.EqualTo(1));
            Assert.That(page.First().Id, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Report_The_Whole_Library_Size_Alongside_A_Page()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(pageSize: 1));

            Assert.That(page.TotalItemCount, Is.EqualTo(2));
            Assert.That(page.PageCount, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Walk_Through_Pages_Without_Repeating_A_Video()
        {
            var first = await _videoLibraryService.GetVideosAsync(ListArgs(page: 1, pageSize: 1));
            var second = await _videoLibraryService.GetVideosAsync(ListArgs(page: 2, pageSize: 1));

            Assert.That(first.Single().Id, Is.EqualTo(2));
            Assert.That(second.Single().Id, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Return_Nothing_Past_The_Last_Page()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(page: 99));

            Assert.That(page, Is.Empty);
            Assert.That(page.TotalItemCount, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Filter_The_Page_By_Video_Type()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(videoTypeId: 1));

            Assert.That(page.Single().Id, Is.EqualTo(1));
            Assert.That(page.TotalItemCount, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Filter_The_Page_Down_To_Uncategorised_Videos()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(uncategorised: true));

            Assert.That(page.Single().Id, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Search_Across_Title_Description_And_Type()
        {
            var byTitle = await _videoLibraryService.GetVideosAsync(ListArgs(search: "Older"));
            var byDescription = await _videoLibraryService.GetVideosAsync(ListArgs(search: "Description"));
            var byType = await _videoLibraryService.GetVideosAsync(ListArgs(search: "All-Hands"));

            Assert.That(byTitle.Single().Id, Is.EqualTo(1));
            Assert.That(byDescription.Single().Id, Is.EqualTo(2));
            Assert.That(byType.Single().Id, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Not_Search_Material_Titles()
        {
            var result = await _videoLibraryService.GetVideosAsync(ListArgs(search: "Q&A"));

            Assert.That(result, Is.Empty);
        }

        [Test]
        public async Task Should_Return_Materials_In_Their_Order()
        {
            var result = await _videoLibraryService.GetVideosAsync(ListArgs());

            var materials = result.First(v => v.Id == 1).Materials;

            Assert.That(materials.Select(m => m.Title), Is.EqualTo(new[] { "Slides", "Q&A notes" }));
            Assert.That(materials.First().Url, Is.EqualTo("https://docs.google.com/presentation/d/slides/edit"));
        }

        [Test]
        public async Task Should_Return_An_Empty_Material_List_For_A_Video_Without_Any()
        {
            var result = await _videoLibraryService.GetVideosAsync(ListArgs());

            Assert.That(result.First(v => v.Id == 2).Materials, Is.Empty);
        }

        [Test]
        public async Task Should_Ignore_A_Blank_Search()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(search: "   "));

            Assert.That(page.TotalItemCount, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Not_Leak_Another_Organizations_Videos_Through_Search()
        {
            var page = await _videoLibraryService.GetVideosAsync(ListArgs(search: "another organization"));

            Assert.That(page, Is.Empty);
        }

        [Test]
        public async Task Should_Narrow_To_Videos_Added_In_The_Last_Two_Weeks()
        {
            _videos.First(v => v.Id == 1).Created = Now.AddDays(-13);
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-15);

            var result = await _videoLibraryService.GetVideosAsync(ListArgs(recent: true));

            Assert.That(result.Select(v => v.Id), Is.EqualTo(new[] { 1 }));
            Assert.That(result.TotalItemCount, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Order_Recently_Added_Videos_By_When_They_Were_Added()
        {
            var old = _videos.First(v => v.Id == 1);
            old.RecordedOn = new DateOnly(2020, 1, 1);
            old.Created = Now.AddHours(-1);
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-1);

            var result = await _videoLibraryService.GetVideosAsync(ListArgs(recent: true));

            Assert.That(result.Select(v => v.Id), Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public async Task Should_Not_Show_Another_Organizations_Recently_Added_Videos()
        {
            _videos.First(v => v.Id == 3).Created = Now.AddDays(-1);

            var result = await _videoLibraryService.GetVideosAsync(ListArgs(recent: true));

            Assert.That(result.Select(v => v.Id), Does.Not.Contain(3));
        }

        [Test]
        public async Task Should_Mark_Videos_Added_In_The_Last_Two_Weeks_As_New()
        {
            _videos.First(v => v.Id == 1).Created = Now.AddDays(-13);
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-15);

            var result = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();

            Assert.That(result.First(v => v.Id == 1).IsNew, Is.True);
            Assert.That(result.First(v => v.Id == 2).IsNew, Is.False);
        }

        [Test]
        public async Task Should_Mark_As_New_Exactly_The_Videos_The_Recent_Filter_Returns()
        {
            _videos.First(v => v.Id == 1).Created = Now.AddDays(-VideoLibraryService.RecentVideoDays).AddMinutes(1);
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-VideoLibraryService.RecentVideoDays).AddMinutes(-1);

            var all = (await _videoLibraryService.GetVideosAsync(ListArgs())).ToList();
            var recent = await _videoLibraryService.GetVideosAsync(ListArgs(recent: true));

            Assert.That(all.Where(v => v.IsNew).Select(v => v.Id), Is.EquivalentTo(recent.Select(v => v.Id)));
        }

        [Test]
        public async Task Should_Count_Recently_Added_Videos_In_Filters()
        {
            _videos.First(v => v.Id == 1).Created = Now.AddDays(-1);
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-15);
            _videos.First(v => v.Id == 3).Created = Now.AddDays(-1);

            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs());

            Assert.That(filters.RecentCount, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Count_Filters_Across_The_Whole_Library_Not_One_Page()
        {
            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs());

            Assert.That(filters.TotalCount, Is.EqualTo(2));
            Assert.That(filters.UncategorisedCount, Is.EqualTo(1));
            Assert.That(filters.Types.Single().Title, Is.EqualTo("All-Hands meetings"));
            Assert.That(filters.Types.Single().VideoCount, Is.EqualTo(1));
        }

        [Test]
        public async Task Should_Narrow_Filter_Counts_To_The_Search()
        {
            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs(search: "Older"));

            Assert.That(filters.TotalCount, Is.EqualTo(1));
            Assert.That(filters.Types.Single().VideoCount, Is.EqualTo(1));
            Assert.That(filters.UncategorisedCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Narrow_Filter_Counts_To_The_Recording_Period()
        {
            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs(from: new DateOnly(2026, 2, 1)));

            Assert.That(filters.TotalCount, Is.EqualTo(1));
            Assert.That(filters.UncategorisedCount, Is.EqualTo(1));
            Assert.That(filters.Types.Single().VideoCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Keep_Offering_A_Type_The_Filters_Leave_Empty()
        {
            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs(to: new DateOnly(2025, 12, 31)));

            Assert.That(filters.Types.Single().Title, Is.EqualTo("All-Hands meetings"));
            Assert.That(filters.Types.Single().VideoCount, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Say_Whether_The_Library_Has_Uncategorised_And_Recent_Videos_Whatever_The_Filters()
        {
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-1);

            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs(search: "Older"));

            Assert.That(filters.UncategorisedCount, Is.EqualTo(0));
            Assert.That(filters.HasUncategorised, Is.True);
            Assert.That(filters.RecentCount, Is.EqualTo(0));
            Assert.That(filters.HasRecent, Is.True);
        }

        [Test]
        public async Task Should_Say_When_The_Library_Has_No_Uncategorised_Or_Recent_Videos()
        {
            _videos.First(v => v.Id == 2).VideoTypeId = 1;

            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs());

            Assert.That(filters.HasUncategorised, Is.False);
            Assert.That(filters.HasRecent, Is.False);
        }

        [Test]
        public async Task Should_Count_Zero_When_Nothing_Matches_The_Filters()
        {
            _videos.First(v => v.Id == 2).Created = Now.AddDays(-1);

            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs(search: "no such video"));

            Assert.That(filters.TotalCount, Is.EqualTo(0));
            Assert.That(filters.UncategorisedCount, Is.EqualTo(0));
            Assert.That(filters.RecentCount, Is.EqualTo(0));
            Assert.That(filters.HasUncategorised, Is.True);
            Assert.That(filters.HasRecent, Is.True);
        }

        [Test]
        public async Task Should_Report_An_Empty_Library()
        {
            _videos.RemoveAll(v => v.OrganizationId == TestConstants.DefaultOrganizationId);

            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs());

            Assert.That(filters.TotalCount, Is.EqualTo(0));
            Assert.That(filters.HasUncategorised, Is.False);
            Assert.That(filters.HasRecent, Is.False);
        }

        [Test]
        public async Task Should_Not_Offer_A_Filter_For_Another_Organizations_Type()
        {
            var filters = await _videoLibraryService.GetFiltersAsync(FiltersArgs());

            Assert.That(filters.Types.Select(t => t.Title), Does.Not.Contain("Foreign type"));
        }

        [Test]
        public async Task Should_Create_Video_With_Values_From_The_Dto()
        {
            var dto = NewVideoDto();
            dto.VideoTypeId = 1;

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v =>
                v.Title == dto.Title &&
                v.Url == dto.Url &&
                v.Description == dto.Description &&
                v.PictureId == dto.PictureId &&
                v.VideoTypeId == 1 &&
                v.CreatedBy == dto.UserId &&
                v.OrganizationId == TestConstants.DefaultOrganizationId));

            await _uow.Received(1).SaveChangesAsync(dto.UserId);
        }

        [Test]
        public async Task Should_Create_Video_With_The_Recording_Date()
        {
            var dto = NewVideoDto();
            dto.RecordedOn = new DateOnly(2024, 3, 12);

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v => v.RecordedOn == new DateOnly(2024, 3, 12)));
        }

        [Test]
        public async Task Should_Default_Recording_Date_To_Today_When_Not_Given()
        {
            var dto = NewVideoDto();
            dto.RecordedOn = null;

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v => v.RecordedOn == Today));
        }

        [Test]
        public async Task Should_Not_Create_Video_Recorded_In_The_Future()
        {
            var dto = NewVideoDto();
            dto.RecordedOn = Today.AddDays(2);

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoRecordedInFuture));
            _videosDbSet.DidNotReceive().Add(Arg.Any<VideoLibraryItem>());
        }

        [Test]
        public async Task Should_Accept_Tomorrow_As_Recording_Date_For_Viewers_Ahead_Of_Utc()
        {
            var dto = NewVideoDto();
            dto.RecordedOn = Today.AddDays(1);

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Any<VideoLibraryItem>());
        }

        [Test]
        public async Task Should_Create_Video_Without_A_Type()
        {
            var dto = NewVideoDto();
            dto.VideoTypeId = null;

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v => v.VideoTypeId == null));
        }

        [TestCase("javascript:alert(1)")]
        [TestCase("ftp://drive.google.com/file")]
        [TestCase("drive.google.com/file/d/abc/view")]
        [TestCase("/relative/path")]
        [TestCase("not a url at all")]
        [TestCase("")]
        public async Task Should_Reject_Links_That_Are_Not_Absolute_Http_Urls(string url)
        {
            var dto = NewVideoDto();
            dto.Url = url;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoLinkInvalid));
            _videosDbSet.DidNotReceive().Add(Arg.Any<VideoLibraryItem>());
        }

        [TestCase("http://drive.google.com/file/d/abc/view")]
        [TestCase("https://drive.google.com/file/d/abc/view")]
        public async Task Should_Accept_Absolute_Http_And_Https_Links(string url)
        {
            var dto = NewVideoDto();
            dto.Url = url;

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v => v.Url == url));
        }

        [Test]
        public async Task Should_Not_Create_Video_With_Unknown_Video_Type()
        {
            var dto = NewVideoDto();
            dto.VideoTypeId = 999;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
            _videosDbSet.DidNotReceive().Add(Arg.Any<VideoLibraryItem>());
        }

        [Test]
        public async Task Should_Not_Create_Video_With_A_Video_Type_From_Another_Organization()
        {
            var dto = NewVideoDto();
            dto.VideoTypeId = 2;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Find_An_Existing_Video_Of_The_Organization()
        {
            await _videoLibraryService.CheckIfVideoExistsAsync(2, TestConstants.DefaultOrganizationId);
        }

        [TestCase(3, Description = "another organization's video")]
        [TestCase(999, Description = "unknown id")]
        public async Task Should_Not_Find_A_Video_Outside_The_Organization(int id)
        {
            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CheckIfVideoExistsAsync(id, TestConstants.DefaultOrganizationId));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Create_Video_With_Trimmed_Materials_In_The_Given_Order()
        {
            var dto = NewVideoDto();
            dto.Materials = new List<VideoLibraryMaterialDto>
            {
                new() { Title = " Slides ", Url = " https://docs.google.com/presentation/d/a/edit " },
                new() { Title = "Report", Url = "https://drive.google.com/file/d/b/view" }
            };

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v =>
                v.Materials.Count == 2 &&
                v.Materials.First().Title == "Slides" &&
                v.Materials.First().Url == "https://docs.google.com/presentation/d/a/edit" &&
                v.Materials.First().SortOrder == 0 &&
                v.Materials.Last().Title == "Report" &&
                v.Materials.Last().SortOrder == 1));
        }

        [Test]
        public async Task Should_Create_Video_Without_Materials_When_None_Are_Sent()
        {
            var dto = NewVideoDto();
            dto.Materials = null;

            await _videoLibraryService.CreateVideoAsync(dto);

            _videosDbSet.Received(1).Add(Arg.Is<VideoLibraryItem>(v => v.Materials.Count == 0));
        }

        [TestCase("not a url")]
        [TestCase("/relative/path")]
        [TestCase("ftp://example.com/slides.pdf")]
        [TestCase("javascript:alert(1)")]
        public async Task Should_Reject_Material_Links_That_Are_Not_Absolute_Http_Urls(string url)
        {
            var dto = NewVideoDto();
            dto.Materials = new List<VideoLibraryMaterialDto> { new() { Title = "Slides", Url = url } };

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoMaterialLinkInvalid));
            _videosDbSet.DidNotReceive().Add(Arg.Any<VideoLibraryItem>());
        }

        [Test]
        public async Task Should_Reject_More_Than_Ten_Materials()
        {
            var dto = NewVideoDto();
            dto.Materials = Enumerable.Range(1, VideoLibraryMaterial.MaxPerVideo + 1)
                .Select(i => new VideoLibraryMaterialDto { Title = $"Material {i}", Url = $"https://example.com/{i}" })
                .ToList();

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoMaterialsTooMany));
        }

        [Test]
        public async Task Should_Keep_Materials_When_The_Update_Does_Not_Send_Them()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = null;

            await _videoLibraryService.UpdateVideoAsync(dto);

            Assert.That(_videos.First(v => v.Id == 1).Materials.Select(m => m.Id), Is.EquivalentTo(new[] { 10, 11 }));
        }

        [Test]
        public async Task Should_Clear_Materials_When_The_Update_Sends_An_Empty_List()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = new List<VideoLibraryMaterialDto>();

            await _videoLibraryService.UpdateVideoAsync(dto);

            Assert.That(_videos.First(v => v.Id == 1).Materials, Is.Empty);
        }

        [Test]
        public async Task Should_Replace_Materials_Reusing_Existing_Rows_By_Position()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = new List<VideoLibraryMaterialDto>
            {
                new() { Title = "Recording notes", Url = "https://docs.google.com/document/d/notes/edit" }
            };

            await _videoLibraryService.UpdateVideoAsync(dto);

            var material = _videos.First(v => v.Id == 1).Materials.Single();

            Assert.That(material.Id, Is.EqualTo(10));
            Assert.That(material.Title, Is.EqualTo("Recording notes"));
            Assert.That(material.Url, Is.EqualTo("https://docs.google.com/document/d/notes/edit"));
            Assert.That(material.SortOrder, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Add_Materials_Beyond_The_Stored_Ones_On_Update()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = new List<VideoLibraryMaterialDto>
            {
                new() { Title = "Slides", Url = "https://docs.google.com/presentation/d/slides/edit" },
                new() { Title = "Q&A notes", Url = "https://docs.google.com/document/d/notes/edit" },
                new() { Title = "Demo repo", Url = "https://github.com/example/demo" }
            };

            await _videoLibraryService.UpdateVideoAsync(dto);

            var materials = _videos.First(v => v.Id == 1).Materials.OrderBy(m => m.SortOrder).ToList();

            Assert.That(materials.Select(m => m.Title), Is.EqualTo(new[] { "Slides", "Q&A notes", "Demo repo" }));
            Assert.That(materials.Take(2).Select(m => m.Id), Is.EqualTo(new[] { 10, 11 }));
        }

        [Test]
        public async Task Should_Not_Update_Materials_With_An_Invalid_Link()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = new List<VideoLibraryMaterialDto> { new() { Title = "Slides", Url = "not a url" } };

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoMaterialLinkInvalid));
            Assert.That(_videos.First(v => v.Id == 1).Materials.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Reject_A_Null_Material_On_Create()
        {
            var dto = NewVideoDto();
            dto.Materials = new List<VideoLibraryMaterialDto> { null };

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.CreateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoMaterialLinkInvalid));
            _videosDbSet.DidNotReceive().Add(Arg.Any<VideoLibraryItem>());
        }

        [Test]
        public async Task Should_Reject_A_Null_Material_On_Update()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Materials = new List<VideoLibraryMaterialDto> { new() { Title = "Slides", Url = "https://example.com/s" }, null };

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoMaterialLinkInvalid));
            Assert.That(_videos.First(v => v.Id == 1).Materials.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Let_The_Uploader_Update_Their_Own_Video()
        {
            NotAnAdministrator();
            var dto = NewVideoDto();
            dto.Id = 2;
            dto.Title = "Fixed by the uploader";

            await _videoLibraryService.UpdateVideoAsync(dto);

            Assert.That(_videos.First(v => v.Id == 2).Title, Is.EqualTo("Fixed by the uploader"));
        }

        [Test]
        public async Task Should_Not_Let_A_User_Update_Someone_Elses_Video()
        {
            NotAnAdministrator();
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Title = "Not mine";

            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(_videos.First(v => v.Id == 1).Title, Is.EqualTo("Older video"));
            Assert.That(_videos.First(v => v.Id == 1).Materials.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task Should_Refuse_Someone_Elses_Video_Before_Validating_The_Update()
        {
            NotAnAdministrator();
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Url = "not a url";
            dto.Materials = new List<VideoLibraryMaterialDto> { null };

            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _videoLibraryService.UpdateVideoAsync(dto));
        }

        [Test]
        public async Task Should_Let_The_Uploader_Delete_Their_Own_Video()
        {
            NotAnAdministrator();

            await _videoLibraryService.RemoveVideoAsync(2, UserOrg());

            Assert.That(_videos.First(v => v.Id == 2).IsDeleted, Is.True);
        }

        [Test]
        public async Task Should_Not_Let_A_User_Delete_Someone_Elses_Video()
        {
            NotAnAdministrator();

            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _videoLibraryService.RemoveVideoAsync(1, UserOrg()));

            Assert.That(_videos.First(v => v.Id == 1).IsDeleted, Is.False);
        }

        [Test]
        public async Task Should_Let_An_Administrator_Delete_Any_Video()
        {
            await _videoLibraryService.RemoveVideoAsync(1, UserOrg());

            Assert.That(_videos.First(v => v.Id == 1).IsDeleted, Is.True);
        }

        [Test]
        public async Task Should_Mark_Only_The_Users_Own_Videos_As_Editable()
        {
            NotAnAdministrator();

            var result = await _videoLibraryService.GetVideosAsync(ListArgs());

            Assert.That(result.First(v => v.Id == 2).CanEdit, Is.True);
            Assert.That(result.First(v => v.Id == 1).CanEdit, Is.False);
        }

        [Test]
        public async Task Should_Mark_Every_Video_As_Editable_For_An_Administrator()
        {
            var result = await _videoLibraryService.GetVideosAsync(ListArgs());

            Assert.That(result.All(v => v.CanEdit), Is.True);
        }

        [Test]
        public async Task Should_Update_Video_Fields()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.Title = "Updated title";
            dto.Url = "https://drive.google.com/file/d/updated/view";
            dto.Description = "Updated description";
            dto.PictureId = "updated.jpg";
            dto.VideoTypeId = null;

            await _videoLibraryService.UpdateVideoAsync(dto);

            var updated = _videos.First(v => v.Id == 1);

            Assert.That(updated.Title, Is.EqualTo("Updated title"));
            Assert.That(updated.Url, Is.EqualTo("https://drive.google.com/file/d/updated/view"));
            Assert.That(updated.Description, Is.EqualTo("Updated description"));
            Assert.That(updated.PictureId, Is.EqualTo("updated.jpg"));
            Assert.That(updated.VideoTypeId, Is.Null);

            await _uow.Received(1).SaveChangesAsync(dto.UserId);
        }

        [Test]
        public async Task Should_Update_Recording_Date()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.RecordedOn = new DateOnly(2023, 9, 1);

            await _videoLibraryService.UpdateVideoAsync(dto);

            Assert.That(_videos.First(v => v.Id == 1).RecordedOn, Is.EqualTo(new DateOnly(2023, 9, 1)));
        }

        [Test]
        public async Task Should_Keep_Recording_Date_When_The_Update_Does_Not_Send_One()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.RecordedOn = null;

            await _videoLibraryService.UpdateVideoAsync(dto);

            Assert.That(_videos.First(v => v.Id == 1).RecordedOn, Is.EqualTo(new DateOnly(2026, 1, 1)));
        }

        [Test]
        public async Task Should_Not_Update_Video_To_A_Future_Recording_Date()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.RecordedOn = Today.AddDays(2);

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.VideoRecordedInFuture));
            Assert.That(_videos.First(v => v.Id == 1).RecordedOn, Is.EqualTo(new DateOnly(2026, 1, 1)));
        }

        [Test]
        public async Task Should_Delete_The_Thumbnail_A_Video_No_Longer_Uses()
        {
            var dto = NewVideoDto();
            dto.Id = 2;
            dto.PictureId = "replacement.jpg";

            await _videoLibraryService.UpdateVideoAsync(dto);

            await _pictureService.Received(1).RemoveImageAsync("picture.jpg", TestConstants.DefaultOrganizationId);
        }

        [Test]
        public async Task Should_Delete_The_Thumbnail_When_It_Is_Cleared_Outright()
        {
            var dto = NewVideoDto();
            dto.Id = 2;
            dto.PictureId = null;

            await _videoLibraryService.UpdateVideoAsync(dto);

            await _pictureService.Received(1).RemoveImageAsync("picture.jpg", TestConstants.DefaultOrganizationId);
        }

        [Test]
        public async Task Should_Keep_The_Thumbnail_When_The_Update_Leaves_It_Alone()
        {
            var dto = NewVideoDto();
            dto.Id = 2;
            dto.PictureId = "picture.jpg";
            dto.Title = "Only the title changed";

            await _videoLibraryService.UpdateVideoAsync(dto);

            await _pictureService.DidNotReceive().RemoveImageAsync(Arg.Any<string>(), Arg.Any<int>());
        }

        [Test]
        public async Task Should_Not_Try_To_Delete_A_Thumbnail_That_Never_Existed()
        {
            var dto = NewVideoDto();
            dto.Id = 1;
            dto.PictureId = "first-picture.jpg";

            await _videoLibraryService.UpdateVideoAsync(dto);

            await _pictureService.DidNotReceive().RemoveImageAsync(Arg.Any<string>(), Arg.Any<int>());
        }

        [Test]
        public async Task Should_Keep_The_Thumbnail_Of_A_Soft_Deleted_Video()
        {
            await _videoLibraryService.RemoveVideoAsync(2, UserOrg());

            await _pictureService.DidNotReceive().RemoveImageAsync(Arg.Any<string>(), Arg.Any<int>());
        }

        [Test]
        public async Task Should_Not_Update_Video_Belonging_To_Another_Organization()
        {
            var dto = NewVideoDto();
            dto.Id = 3;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Not_Update_Video_That_Does_Not_Exist()
        {
            var dto = NewVideoDto();
            dto.Id = 999;

            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.UpdateVideoAsync(dto));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Soft_Delete_Video_Instead_Of_Removing_It()
        {
            await _videoLibraryService.RemoveVideoAsync(1, UserOrg());

            Assert.That(_videos.First(v => v.Id == 1).IsDeleted, Is.True);

            _videosDbSet.DidNotReceive().Remove(Arg.Any<VideoLibraryItem>());
            await _uow.Received(1).SaveChangesAsync("testUser");
        }

        [Test]
        public async Task Should_Not_Delete_Video_Belonging_To_Another_Organization()
        {
            var exception = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _videoLibraryService.RemoveVideoAsync(3, UserOrg()));

            Assert.That(exception.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
            Assert.That(_videos.First(v => v.Id == 3).IsDeleted, Is.False);
        }

        private void NotAnAdministrator()
        {
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), AdministrationPermissions.VideoLibrary).Returns(false);
        }

        private static VideoLibraryListArgsDto ListArgs(
            string search = null,
            int? videoTypeId = null,
            bool uncategorised = false,
            int page = 1,
            int pageSize = 24,
            bool recent = false,
            DateOnly? from = null,
            DateOnly? to = null)
        {
            return new VideoLibraryListArgsDto
            {
                Search = search,
                VideoTypeId = videoTypeId,
                Uncategorised = uncategorised,
                Recent = recent,
                From = from,
                To = to,
                Page = page,
                PageSize = pageSize,
                UserId = "testUser",
                OrganizationId = TestConstants.DefaultOrganizationId
            };
        }

        private static VideoLibraryFiltersArgsDto FiltersArgs(
            string search = null,
            DateOnly? from = null,
            DateOnly? to = null)
        {
            return new VideoLibraryFiltersArgsDto
            {
                Search = search,
                From = from,
                To = to,
                UserId = "testUser",
                OrganizationId = TestConstants.DefaultOrganizationId
            };
        }

        private static UserAndOrganizationDto UserOrg()
        {
            return new UserAndOrganizationDto
            {
                UserId = "testUser",
                OrganizationId = TestConstants.DefaultOrganizationId
            };
        }

        private static VideoLibraryItemDto NewVideoDto()
        {
            return new VideoLibraryItemDto
            {
                Title = "New video",
                Url = "https://drive.google.com/file/d/new/view",
                Description = "Some description",
                PictureId = "picture.jpg",
                UserId = "testUser",
                OrganizationId = TestConstants.DefaultOrganizationId
            };
        }
    }
}
