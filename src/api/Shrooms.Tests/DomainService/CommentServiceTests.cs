using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using NUnit.Framework;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Domain.Services.Wall.Mentions;
using Shrooms.Domain.Services.Wall.Posts.Comments;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService
{
    internal class CommentServiceTests
    {
        private DbSet<Post> _postsDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<Comment> _commentsDbSet;
        private DbSet<WallModerator> _wallModeratorsDbSet;
        private ISystemClock _systemClock;
        private IPermissionService _permissionService;
        private ICommentService _commentService;
        private IWallService _wallService;
        private IMentionResolver _mentionResolver;

        private readonly string _userId = Guid.NewGuid().ToString();

        [SetUp]
        public void TestInitializer()
        {
            var uow = Substitute.For<IUnitOfWork2>();

            _postsDbSet = uow.MockDbSetForAsync<Post>();
            _usersDbSet = uow.MockDbSetForAsync<ApplicationUser>();
            _commentsDbSet = uow.MockDbSetForAsync<Comment>();
            _wallModeratorsDbSet = uow.MockDbSetForAsync<WallModerator>();
            _ = uow.MockDbSetForAsync<PostWatcher>();

            _systemClock = Substitute.For<ISystemClock>();
            _permissionService = Substitute.For<IPermissionService>();

            _wallService = Substitute.For<IWallService>();

            _mentionResolver = Substitute.For<IMentionResolver>();
            _mentionResolver
                .ResolveAsync(Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Enumerable.Empty<string>());
            _mentionResolver
                .ResolveAddedAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Enumerable.Empty<string>());

            _commentService = new CommentService(uow, _systemClock, _wallService, _mentionResolver, new LikeToggleService(uow));
        }

        [Test]
        public async Task Should_Return_The_Commented_Post_And_Its_Wall_When_Reacting_To_A_Comment()
        {
            var comment = new Comment
            {
                Id = 1,
                PostId = 42,
                Likes = new LikesCollection(),
                Post = new Post { Id = 42, WallId = 7, Wall = new Wall { Id = 7, OrganizationId = 2 } }
            };
            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            var changedPost = await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(changedPost.PostId, Is.EqualTo(42));
            Assert.That(changedPost.WallId, Is.EqualTo(7));
        }

        [Test]
        public async Task Should_Add_Emoji_Reaction_To_Comment()
        {
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection(),
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Emoji, EmojiName = "tada" },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(comment.Likes.Single().EmojiName, Is.EqualTo("tada"));
        }

        [Test]
        public async Task Should_Like_Comment()
        {
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection(),
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That((await _commentsDbSet.FirstAsync()).Likes.First().UserId, Is.EqualTo("user1"));
        }

        [Test]
        public async Task Should_Add_Second_Reaction_Of_Different_Type_On_Comment()
        {
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection { new Like("user1", LikeTypeEnum.Like) },
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Love },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            var likes = (await _commentsDbSet.FirstAsync()).Likes;
            Assert.That(likes.Count, Is.EqualTo(2));
            Assert.That(likes.Any(l => l.UserId == "user1" && l.Type == LikeTypeEnum.Like), Is.True);
            Assert.That(likes.Any(l => l.UserId == "user1" && l.Type == LikeTypeEnum.Love), Is.True);
        }

        [Test]
        public async Task Should_Remove_Only_Matching_Type_When_User_Has_Multiple_Reactions_On_Comment()
        {
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection
                {
                    new Like("user1", LikeTypeEnum.Like),
                    new Like("user1", LikeTypeEnum.Love),
                },
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            var likes = (await _commentsDbSet.FirstAsync()).Likes;
            Assert.That(likes.Count, Is.EqualTo(1));
            Assert.That(likes.Single().Type, Is.EqualTo(LikeTypeEnum.Love));
        }

        [Test]
        public async Task Should_Throw_If_There_Is_No_Comment_To_Be_Liked()
        {
            _commentsDbSet.SetDbSetDataForAsync(new List<Comment>().AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                    new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 }));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Unlike_Post()
        {
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection { new Like("user1", LikeTypeEnum.Like) },
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That((await _commentsDbSet.FirstAsync()).Likes.Count, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Create_New_Comment()
        {
            // Setup
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = new Wall { OrganizationId = 2 } }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var users = new List<ApplicationUser>
            {
                new()
                {
                    Id = _userId
                }
            };
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());

            var expectedDateTime = DateTime.UtcNow;
            _systemClock.UtcNow.Returns(expectedDateTime);

            var newCommentDto = new NewCommentDto
            {
                MessageBody = "test",
                OrganizationId = 2,
                Images = new List<string>(),
                PostId = 1,
                UserId = _userId
            };

            // Act
            await _commentService.CreateCommentAsync(newCommentDto);

            // Assert
            _commentsDbSet.Received(1)
                .Add(Arg.Is<Comment>(c => c.AuthorId == _userId && c.MessageBody == "test" && c.PostId == 1));

            Assert.That(expectedDateTime, Is.EqualTo((await _postsDbSet.FirstAsync()).LastActivity));
        }

        [Test]
        public async Task Should_Not_Throw_If_Moderator_Edits_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editCommentDto = new EditCommentDto
            {
                Id = 1,
                MessageBody = "edited comment",
                UserId = "user2",
                OrganizationId = 2,
                Images = new List<string>()
            };

            _permissionService.UserHasPermissionAsync(editCommentDto, AdministrationPermissions.Post).Returns(false);

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _commentService.EditCommentAsync(editCommentDto));
        }

        [Test]
        public async Task Should_Not_Throw_If_Administrator_Edits_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editCommentDto = new EditCommentDto
            {
                Id = 1,
                MessageBody = "edited comment",
                UserId = "user3",
                OrganizationId = 2,
                Images = new List<string>()
            };

            _permissionService.UserHasPermissionAsync(editCommentDto, AdministrationPermissions.Post).Returns(true);

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _commentService.EditCommentAsync(editCommentDto));
        }

        [Test]
        public async Task Should_Throw_If_User_Edits_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editCommentDto = new EditCommentDto
            {
                Id = 1,
                MessageBody = "edited comment",
                UserId = "user3",
                OrganizationId = 2
            };

            _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                Arg.Any<Wall>(),
                Arg.Any<string>(),
                Arg.Is(AdministrationPermissions.Post),
                Arg.Any<UserAndOrganizationDto>(),
                Arg.Any<bool>())
                .Returns(Task.FromException(new UnauthorizedException()));

            // Act
            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _commentService.EditCommentAsync(editCommentDto));
        }

        [Test]
        public async Task Should_Throw_If_Comment_To_Be_Edited_Does_Not_Exist()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };

            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var editCommentDto = new EditCommentDto
            {
                Id = 2,
                MessageBody = "edited comment",
                UserId = "user1",
                OrganizationId = 2
            };

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _commentService.EditCommentAsync(editCommentDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_Comment_To_Be_Deleted_Does_Not_Exist()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };

            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user1",
                OrganizationId = 2
            };

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _commentService.DeleteCommentAsync(2, userOrg));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_User_Deletes_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user3",
                OrganizationId = 2
            };

            _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                  Arg.Any<Wall>(),
                  Arg.Any<string>(),
                  Arg.Is(AdministrationPermissions.Post),
                  Arg.Any<UserAndOrganizationDto>(),
                  Arg.Any<bool>())
                  .Returns(Task.FromException(new UnauthorizedException()));

            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _commentService.DeleteCommentAsync(1, userOrg));
        }

        [Test]
        public async Task Should_Not_Throw_If_Administrator_Deletes_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user3",
                OrganizationId = 2
            };

            _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Post).Returns(true);

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _commentService.DeleteCommentAsync(1, userOrg));
        }

        [Test]
        public async Task Should_Not_Throw_If_Moderator_Deletes_Other_User_Comment()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var post = new Post { Id = 1, Wall = wall, WallId = wall.Id };
            var comments = new List<Comment>
            {
                new()
                    { Id = 1, AuthorId = "user1", Post = post }
            };
            _commentsDbSet.SetDbSetDataForAsync(comments.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user2",
                OrganizationId = 2
            };

            _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.Post).Returns(false);

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _commentService.DeleteCommentAsync(1, userOrg));
        }

        [TestCase(0, LikeTypeEnum.Like)]
        [TestCase(1, LikeTypeEnum.Love)]
        [TestCase(2, LikeTypeEnum.Lol)]
        [TestCase(3, LikeTypeEnum.Wow)]
        [TestCase(4, LikeTypeEnum.Congrats)]
        [TestCase(5, LikeTypeEnum.Sad)]
        [TestCase(6, LikeTypeEnum.GrumpyCat)]
        public async Task Should_Set_Correct_LikeType(int likeType, LikeTypeEnum expectedType)
        {
            // Setup
            var comment = new Comment
            {
                Id = 1,
                Likes = new LikesCollection(),
                Post = new Post
                {
                    Wall = new Wall
                    {
                        OrganizationId = 2
                    }
                }
            };

            _commentsDbSet.SetDbSetDataForAsync(new List<Comment> { comment }.AsQueryable());

            // Act
            await _commentService.ToggleLikeAsync(new AddLikeDto { Id = comment.Id, Type = (LikeTypeEnum)likeType },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            // Assert
            Assert.That(_commentsDbSet.First().Likes.First().Type, Is.EqualTo(expectedType));
        }
    }
}
