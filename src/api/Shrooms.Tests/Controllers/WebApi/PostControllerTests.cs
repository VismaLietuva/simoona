using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels.Wall.Likes;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Presentation.Api.BackgroundWorkers;
using Shrooms.Presentation.Api.Controllers;
using Shrooms.Tests.Extensions;
using Shrooms.Tests.ModelMappings;
using System;
using System.Threading.Tasks;
using System.Threading;

namespace Shrooms.Tests.Controllers.WebApi
{
    [TestFixture]
    public class PostControllerTests
    {
        private PostController _postController;

        private IPostService _postService;
        private IWallService _wallService;
        private IPermissionService _permissionService;
        private IAsyncRunner _asyncRunner;

        [SetUp]
        public void TestInitializer()
        {
            _postService = Substitute.For<IPostService>();
            _wallService = Substitute.For<IWallService>();
            _permissionService = Substitute.For<IPermissionService>();
            _asyncRunner = Substitute.For<IAsyncRunner>();

            _postController = new PostController(ModelMapper.Create(), _wallService, _postService,
                _permissionService, _asyncRunner);
            _postController.SetUpControllerForTesting();
        }

        [Test]
        public async Task GetPost_Should_Pass_The_Request_Token_Down()
        {
            // Arrange
            using var source = new CancellationTokenSource();
            _wallService.GetWallPostAsync(Arg.Any<UserAndOrganizationDto>(), 1, source.Token).Returns(new PostDto { Id = 1 });
            _permissionService.UserHasPermissionAsync(Arg.Any<UserAndOrganizationDto>(), BasicPermissions.Post, source.Token).Returns(true);

            // Act
            var result = await _postController.GetPost(1, source.Token);

            // Assert
            Assert.That(result, Is.InstanceOf<OkObjectResult>());
        }

        [Test]
        public async Task ToggleLike_Should_Return_BadRequest()
        {
            // Arrange
            var addLikeViewModel = new AddLikeViewModel
            {
                Id = 1,
                Type = (LikeTypeEnum)int.MaxValue
            };

            _postController.ModelState.AddModelError("Type", "Invalid value");

            // Act
            var result = await _postController.ToggleLike(addLikeViewModel);

            // Assert
            Assert.That(result, Is.InstanceOf<BadRequestResult>());
        }

        [Test]
        public async Task ToggleLike_Should_Return_Ok()
        {
            // Arrange
            var addLikeViewModel = new AddLikeViewModel
            {
                Id = 1,
                Type = LikeTypeEnum.Like
            };

            // Act
            var result = await _postController.ToggleLike(addLikeViewModel);

            // Assert
            Assert.That(result, Is.InstanceOf<OkResult>());
        }

        [Test]
        public async Task ToggleLike_Should_Refresh_The_Post_For_Other_Viewers()
        {
            await _postController.ToggleLike(new AddLikeViewModel { Id = 1, Type = LikeTypeEnum.Like });

            _asyncRunner.Received(1).Run(Arg.Any<Func<ReactionNotifier, Task>>(), Arg.Any<string>());
        }

        [Test]
        public async Task ToggleLike_Should_Not_Refresh_Anything_When_The_Reaction_Was_Rejected()
        {
            _postService.ToggleLikeAsync(Arg.Any<AddLikeDto>(), Arg.Any<UserAndOrganizationDto>())
                .ThrowsAsync(new ValidationException(ErrorCodes.ContentDoesNotExist, "Post does not exist"));

            var result = await _postController.ToggleLike(new AddLikeViewModel { Id = 1, Type = LikeTypeEnum.Like });

            Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
            _asyncRunner.DidNotReceive().Run(Arg.Any<Func<ReactionNotifier, Task>>(), Arg.Any<string>());
        }
    }
}