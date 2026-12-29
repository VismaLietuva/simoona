using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.VideoLibrary;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels.Wall.Posts;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.VideoLibrary;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Presentation.Api.BackgroundWorkers;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Presentation.Api.Filters;
using Shrooms.Contracts.ViewModels;
using Shrooms.Presentation.Common.Filters;
using X.PagedList;
using Shrooms.Presentation.WebViewModels.Models.VideoLibrary;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;

namespace Shrooms.Tests.Controllers.WebApi
{
    [TestFixture]
    public class VideoLibraryControllerTests
    {
        private VideoLibraryController _videoLibraryController;
        private IVideoLibraryService _videoLibraryService;
        private IPostService _postService;
        private IAsyncRunner _asyncRunner;

        [SetUp]
        public void TestInitializer()
        {
            _videoLibraryService = Substitute.For<IVideoLibraryService>();
            _postService = Substitute.For<IPostService>();
            _asyncRunner = Substitute.For<IAsyncRunner>();

            _videoLibraryController = new VideoLibraryController(ModelMapper.Create(), _videoLibraryService, _postService, _asyncRunner);
            _videoLibraryController.SetUpControllerForTesting();
        }

        [Test]
        public async Task List_Should_Return_A_Page_Of_Mapped_Videos()
        {
            StubPage(totalItemCount: 30, pageSize: 24);

            var result = await _videoLibraryController.List(new VideoLibraryListArgsViewModel());

            Assert.That(result, Is.InstanceOf<OkObjectResult>());

            var paged = ((OkObjectResult)result).Value as PagedViewModel<VideoLibraryItemViewModel>;

            Assert.That(paged, Is.Not.Null);
            Assert.That(paged.PagedList.Single().Title, Is.EqualTo("All-Hands April"));
            Assert.That(paged.PagedList.Single().VideoTypeTitle, Is.EqualTo("All-Hands meetings"));
        }

        [Test]
        public async Task List_Should_Report_The_Whole_Library_Size_So_The_Caller_Can_Page()
        {
            StubPage(totalItemCount: 30, pageSize: 24);

            var result = await _videoLibraryController.List(new VideoLibraryListArgsViewModel());
            var paged = ((OkObjectResult)result).Value as PagedViewModel<VideoLibraryItemViewModel>;

            Assert.That(paged.ItemCount, Is.EqualTo(30));
            Assert.That(paged.PageCount, Is.EqualTo(2));
            Assert.That(paged.PageSize, Is.EqualTo(24));
        }

        [Test]
        public async Task List_Should_Pass_The_Query_Arguments_Through_To_The_Service()
        {
            StubPage(totalItemCount: 1, pageSize: 5);

            await _videoLibraryController.List(new VideoLibraryListArgsViewModel
            {
                Search = "all-hands",
                VideoTypeId = 3,
                Page = 2,
                PageSize = 5
            });

            await _videoLibraryService.Received(1).GetVideosAsync(Arg.Is<VideoLibraryListArgsDto>(args =>
                args.Search == "all-hands" &&
                args.VideoTypeId == 3 &&
                args.Page == 2 &&
                args.PageSize == 5 &&
                args.UserId == "1" &&
                args.OrganizationId == TestConstants.DefaultOrganizationId));
        }

        [TestCase(0)]
        [TestCase(-1)]
        public async Task List_Should_Reject_A_Page_That_Cannot_Exist(int page)
        {
            var argsViewModel = new VideoLibraryListArgsViewModel { Page = page };
            _videoLibraryController.Validate(argsViewModel);

            var result = await _videoLibraryController.List(argsViewModel);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().GetVideosAsync(Arg.Any<VideoLibraryListArgsDto>());
        }

        [Test]
        public async Task List_Should_Refuse_To_Serve_An_Unbounded_Page_Size()
        {
            var argsViewModel = new VideoLibraryListArgsViewModel
            {
                PageSize = VideoLibraryListArgsViewModel.MaxPageSize + 1
            };
            _videoLibraryController.Validate(argsViewModel);

            var result = await _videoLibraryController.List(argsViewModel);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().GetVideosAsync(Arg.Any<VideoLibraryListArgsDto>());
        }

        [Test]
        public async Task Filters_Should_Return_Whole_Library_Counts()
        {
            _videoLibraryService.GetFiltersAsync(Arg.Any<VideoLibraryFiltersArgsDto>())
                .Returns(new VideoLibraryFiltersDto
                {
                    Types = new[] { new VideoTypeDto { Id = 3, Title = "All-Hands meetings", VideoCount = 7 } },
                    UncategorisedCount = 2,
                    TotalCount = 9
                });

            var result = await _videoLibraryController.Filters(new VideoLibraryFiltersArgsViewModel());

            Assert.That(result, Is.InstanceOf<OkObjectResult>());

            var filters = ((OkObjectResult)result).Value as VideoLibraryFiltersViewModel;

            Assert.That(filters.TotalCount, Is.EqualTo(9));
            Assert.That(filters.UncategorisedCount, Is.EqualTo(2));
            Assert.That(filters.Types.Single().VideoCount, Is.EqualTo(7));
        }

        [Test]
        public async Task Filters_Should_Pass_The_Search_And_Period_To_The_Service()
        {
            _videoLibraryService.GetFiltersAsync(Arg.Any<VideoLibraryFiltersArgsDto>())
                .Returns(new VideoLibraryFiltersDto { Types = Array.Empty<VideoTypeDto>() });

            await _videoLibraryController.Filters(new VideoLibraryFiltersArgsViewModel
            {
                Search = "hub",
                From = new DateOnly(2024, 1, 1),
                To = new DateOnly(2024, 12, 31)
            });

            await _videoLibraryService.Received(1).GetFiltersAsync(Arg.Is<VideoLibraryFiltersArgsDto>(a =>
                a.Search == "hub" &&
                a.From == new DateOnly(2024, 1, 1) &&
                a.To == new DateOnly(2024, 12, 31)));
        }

        [Test]
        public async Task Filters_Should_Reject_A_Period_That_Ends_Before_It_Starts()
        {
            var argsViewModel = new VideoLibraryFiltersArgsViewModel
            {
                From = new DateOnly(2024, 12, 31),
                To = new DateOnly(2024, 1, 1)
            };
            _videoLibraryController.Validate(argsViewModel);

            var result = await _videoLibraryController.Filters(argsViewModel);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().GetFiltersAsync(Arg.Any<VideoLibraryFiltersArgsDto>());
        }

        private void StubPage(int totalItemCount, int pageSize)
        {
            var video = new VideoLibraryItemDto
            {
                Id = 1,
                Title = "All-Hands April",
                Url = "https://drive.google.com/file/d/abc/view",
                VideoTypeId = 3,
                VideoTypeTitle = "All-Hands meetings",
                Created = new DateTime(2026, 4, 1)
            };

            _videoLibraryService.GetVideosAsync(Arg.Any<VideoLibraryListArgsDto>())
                .Returns(new StaticPagedList<VideoLibraryItemDto>(new[] { video }, 1, pageSize, totalItemCount));
        }

        [Test]
        public async Task Create_Should_Return_BadRequest_If_Invalid_ModelState()
        {
            _videoLibraryController.ModelState.AddModelError("Url", "error");

            var result = await _videoLibraryController.Create(new NewVideoLibraryItemViewModel());

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().CreateVideoAsync(Arg.Any<VideoLibraryItemDto>());
        }

        [Test]
        public async Task Create_Should_Pass_The_Current_User_And_Organization_To_The_Service()
        {
            var viewModel = new NewVideoLibraryItemViewModel
            {
                Title = "New video",
                Url = "https://drive.google.com/file/d/abc/view",
                VideoTypeId = 2
            };

            var result = await _videoLibraryController.Create(viewModel);

            Assert.That(result, Is.InstanceOf<OkResult>());

            await _videoLibraryService.Received(1).CreateVideoAsync(Arg.Is<VideoLibraryItemDto>(dto =>
                dto.Title == "New video" &&
                dto.Url == "https://drive.google.com/file/d/abc/view" &&
                dto.VideoTypeId == 2 &&
                dto.UserId == "1" &&
                dto.OrganizationId == TestConstants.DefaultOrganizationId));
        }

        [Test]
        public async Task Create_Should_Surface_The_Validation_Error_From_The_Service()
        {
            _videoLibraryService.CreateVideoAsync(Arg.Any<VideoLibraryItemDto>())
                .Returns<Task>(_ => throw new ValidationException(ErrorCodes.InvalidType, "bad link"));

            var result = await _videoLibraryController.Create(new NewVideoLibraryItemViewModel
            {
                Title = "New video",
                Url = "not-a-url"
            });

            AssertBadRequestWithErrorCode(result, ErrorCodes.InvalidType);
        }

        [Test]
        public async Task Update_Should_Return_BadRequest_If_Invalid_ModelState()
        {
            _videoLibraryController.ModelState.AddModelError("Title", "error");

            var result = await _videoLibraryController.Update(new VideoLibraryItemViewModel());

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().UpdateVideoAsync(Arg.Any<VideoLibraryItemDto>());
        }

        [TestCase(0)]
        [TestCase(-1)]
        public async Task Update_Should_Reject_An_Id_That_Cannot_Exist(int id)
        {
            var viewModel = new VideoLibraryItemViewModel
            {
                Id = id,
                Title = "Updated",
                Url = "https://drive.google.com/file/d/abc/view"
            };
            _videoLibraryController.Validate(viewModel);

            var result = await _videoLibraryController.Update(viewModel);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _videoLibraryService.DidNotReceive().UpdateVideoAsync(Arg.Any<VideoLibraryItemDto>());
        }

        [Test]
        public async Task Update_Should_Accept_A_Real_Id()
        {
            var viewModel = new VideoLibraryItemViewModel
            {
                Id = 1,
                Title = "Updated",
                Url = "https://drive.google.com/file/d/abc/view"
            };
            _videoLibraryController.Validate(viewModel);

            var result = await _videoLibraryController.Update(viewModel);

            Assert.That(result, Is.InstanceOf<OkResult>());
        }

        [Test]
        public async Task Update_Should_Return_Ok()
        {
            var result = await _videoLibraryController.Update(new VideoLibraryItemViewModel
            {
                Id = 1,
                Title = "Updated",
                Url = "https://drive.google.com/file/d/abc/view"
            });

            Assert.That(result, Is.InstanceOf<OkResult>());
            await _videoLibraryService.Received(1).UpdateVideoAsync(Arg.Is<VideoLibraryItemDto>(dto => dto.Id == 1));
        }

        [TestCase(0)]
        [TestCase(-1)]
        public async Task Delete_Should_Return_BadRequest_For_Ids_That_Cannot_Exist(int id)
        {
            var result = await _videoLibraryController.Delete(id);

            Assert.That(result, Is.InstanceOf<BadRequestResult>());
            await _videoLibraryService.DidNotReceive().RemoveVideoAsync(Arg.Any<int>(), Arg.Any<UserAndOrganizationDto>());
        }

        [Test]
        public async Task Delete_Should_Return_Ok()
        {
            var result = await _videoLibraryController.Delete(1);

            Assert.That(result, Is.InstanceOf<OkResult>());
            await _videoLibraryService.Received(1).RemoveVideoAsync(1, Arg.Is<UserAndOrganizationDto>(userOrg =>
                userOrg.UserId == "1" && userOrg.OrganizationId == TestConstants.DefaultOrganizationId));
        }

        [Test]
        public async Task Delete_Should_Surface_The_Validation_Error_From_The_Service()
        {
            _videoLibraryService.RemoveVideoAsync(Arg.Any<int>(), Arg.Any<UserAndOrganizationDto>())
                .Returns<Task>(_ => throw new ValidationException(ErrorCodes.ContentDoesNotExist, "not found"));

            var result = await _videoLibraryController.Delete(1);

            AssertBadRequestWithErrorCode(result, ErrorCodes.ContentDoesNotExist);
        }

        [Test]
        public void List_Should_Not_Be_Restricted_To_Administrators()
        {
            var list = typeof(VideoLibraryController).GetMethod(nameof(VideoLibraryController.List));

            Assert.That(list.GetCustomAttribute<PermissionAnyOfAuthorizeAttribute>(), Is.Not.Null);
            Assert.That(list.GetCustomAttribute<PermissionAuthorizeAttribute>(), Is.Null);
        }

        [Test]
        public void Create_Should_Not_Be_Restricted_To_Administrators()
        {
            var create = typeof(VideoLibraryController).GetMethod(nameof(VideoLibraryController.Create));

            Assert.That(create.GetCustomAttribute<PermissionAnyOfAuthorizeAttribute>(), Is.Not.Null);
            Assert.That(create.GetCustomAttribute<PermissionAuthorizeAttribute>(), Is.Null);
        }

        // Uploaders may edit and delete their own videos; the service decides whose video it is.
        [TestCase(nameof(VideoLibraryController.Update))]
        [TestCase(nameof(VideoLibraryController.Delete))]
        public void Editing_Actions_Should_Not_Be_Restricted_To_Administrators(string actionName)
        {
            var action = typeof(VideoLibraryController).GetMethod(actionName);

            Assert.That(action.GetCustomAttribute<PermissionAnyOfAuthorizeAttribute>(), Is.Not.Null);
            Assert.That(action.GetCustomAttribute<PermissionAuthorizeAttribute>(), Is.Null);
        }

        [Test]
        public async Task Update_Should_Return_Forbidden_For_Someone_Elses_Video()
        {
            _videoLibraryService.UpdateVideoAsync(Arg.Any<VideoLibraryItemDto>())
                .Returns<Task>(_ => throw new UnauthorizedException());

            var result = await _videoLibraryController.Update(new VideoLibraryItemViewModel
            {
                Id = 1,
                Title = "Not mine",
                Url = "https://drive.google.com/file/d/abc/view"
            });

            Assert.That(((StatusCodeResult)result).StatusCode, Is.EqualTo(403));
        }

        [Test]
        public async Task Create_Should_Leave_The_Materials_Limit_To_The_Service()
        {
            _videoLibraryService.CreateVideoAsync(Arg.Any<VideoLibraryItemDto>())
                .Returns<Task>(_ => throw new ValidationException(ErrorCodes.VideoMaterialsTooMany, "too many"));
            var viewModel = new NewVideoLibraryItemViewModel
            {
                Title = "New video",
                Url = "https://drive.google.com/file/d/abc/view",
                Materials = ElevenMaterials()
            };
            _videoLibraryController.Validate(viewModel);

            var result = await _videoLibraryController.Create(viewModel);

            AssertBadRequestWithErrorCode(result, ErrorCodes.VideoMaterialsTooMany);
        }

        [Test]
        public async Task Update_Should_Leave_The_Materials_Limit_To_The_Service()
        {
            _videoLibraryService.UpdateVideoAsync(Arg.Any<VideoLibraryItemDto>())
                .Returns<Task>(_ => throw new ValidationException(ErrorCodes.VideoMaterialsTooMany, "too many"));
            var viewModel = new VideoLibraryItemViewModel
            {
                Id = 1,
                Title = "Updated",
                Url = "https://drive.google.com/file/d/abc/view",
                Materials = ElevenMaterials()
            };
            _videoLibraryController.Validate(viewModel);

            var result = await _videoLibraryController.Update(viewModel);

            AssertBadRequestWithErrorCode(result, ErrorCodes.VideoMaterialsTooMany);
        }

        [Test]
        public async Task Delete_Should_Return_Forbidden_For_Someone_Elses_Video()
        {
            _videoLibraryService.RemoveVideoAsync(Arg.Any<int>(), Arg.Any<UserAndOrganizationDto>())
                .Returns<Task>(_ => throw new UnauthorizedException());

            var result = await _videoLibraryController.Delete(1);

            Assert.That(((StatusCodeResult)result).StatusCode, Is.EqualTo(403));
        }

        [Test]
        public async Task Share_Should_Post_The_Video_To_The_Wall()
        {
            _postService.CreateNewPostAsync(Arg.Any<NewPostDto>())
                .Returns(new NewlyCreatedPostDto { Id = 42, WallId = 3, MessageBody = "Watch this", SharedVideoId = 7 });

            var result = await _videoLibraryController.Share(new ShareVideoViewModel { Id = 7, WallId = 3, MessageBody = "Watch this" });

            Assert.That(result, Is.InstanceOf<OkObjectResult>());
            var post = (WallPostViewModel)((OkObjectResult)result).Value;
            Assert.That(post.Id, Is.EqualTo(42));
            Assert.That(post.SharedVideoId, Is.EqualTo(7));

            await _videoLibraryService.Received(1).CheckIfVideoExistsAsync(7, 1);
            await _postService.Received(1).CreateNewPostAsync(Arg.Is<NewPostDto>(dto =>
                dto.SharedVideoId == 7 &&
                dto.SharedEventId == null &&
                dto.WallId == 3 &&
                dto.MessageBody == "Watch this" &&
                dto.UserId == "1" &&
                dto.OrganizationId == 1 &&
                dto.MentionedUserIds != null));
        }

        [Test]
        public async Task Share_Should_Notify_Wall_Followers_Like_Any_New_Post()
        {
            _postService.CreateNewPostAsync(Arg.Any<NewPostDto>()).Returns(new NewlyCreatedPostDto { Id = 42 });

            await _videoLibraryController.Share(new ShareVideoViewModel { Id = 7, WallId = 3, MessageBody = "Watch this" });

            _asyncRunner.Received(1).Run(Arg.Any<Func<PostNotifier, Task>>(), Arg.Any<string>());
        }

        [Test]
        public async Task Share_Should_Not_Post_A_Video_That_Does_Not_Exist()
        {
            _videoLibraryService.CheckIfVideoExistsAsync(Arg.Any<int>(), Arg.Any<int>())
                .Returns<Task>(_ => throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Video not found"));

            var result = await _videoLibraryController.Share(new ShareVideoViewModel { Id = 7, WallId = 3, MessageBody = "Watch this" });

            AssertBadRequestWithErrorCode(result, ErrorCodes.ContentDoesNotExist);
            await _postService.DidNotReceive().CreateNewPostAsync(Arg.Any<NewPostDto>());
            _asyncRunner.DidNotReceive().Run(Arg.Any<Func<PostNotifier, Task>>(), Arg.Any<string>());
        }

        [Test]
        public async Task Share_Should_Return_Bad_Request_Without_A_Message()
        {
            var viewModel = new ShareVideoViewModel { Id = 7, WallId = 3, MessageBody = "" };
            _videoLibraryController.Validate(viewModel);

            var result = await _videoLibraryController.Share(viewModel);

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            await _postService.DidNotReceive().CreateNewPostAsync(Arg.Any<NewPostDto>());
        }

        // Sharing writes a wall post, so it needs Post as well as access to the library.
        [Test]
        public void Share_Should_Need_Post_And_Video_Library_Permissions()
        {
            var share = typeof(VideoLibraryController).GetMethod(nameof(VideoLibraryController.Share));
            var attribute = share.GetCustomAttribute<PermissionAuthorizeAttribute>();

            Assert.That(attribute, Is.Not.Null);
            Assert.That(attribute.Permission, Is.EqualTo(BasicPermissions.Post));
            Assert.That(attribute.AnyOf, Is.EquivalentTo(new[] { BasicPermissions.VideoLibrary, AdministrationPermissions.VideoLibrary }));
        }

        private static List<VideoLibraryMaterialViewModel> ElevenMaterials()
        {
            return Enumerable.Range(1, 11)
                .Select(i => new VideoLibraryMaterialViewModel { Title = $"Link {i}", Url = $"https://example.com/{i}" })
                .ToList();
        }

        private static void AssertBadRequestWithErrorCode(IActionResult result, int expectedErrorCode)
        {
            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());

            var value = ((BadRequestObjectResult)result).Value;
            var errorCode = value.GetType().GetProperty("ErrorCode").GetValue(value);

            Assert.That(errorCode, Is.EqualTo(expectedErrorCode));
        }
    }
}
