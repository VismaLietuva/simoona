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
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Posts;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Domain.Services.Wall.Mentions;
using Shrooms.Domain.Services.Wall.Posts;
using Shrooms.Domain.Services.Wall.Posts.Comments;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Tests.Extensions;

namespace Shrooms.Tests.DomainService
{
    [TestFixture]
    public class PostServiceTests
    {
        private DbSet<Post> _postsDbSet;
        private DbSet<Wall> _wallsDbSet;
        private DbSet<ApplicationUser> _usersDbSet;
        private DbSet<WallModerator> _wallModeratorsDbSet;
        private IPostService _postService;
        private IWallService _wallService;

        private readonly string _userId = Guid.NewGuid().ToString();

        [SetUp]
        public void TestInitializer()
        {
            var uow = Substitute.For<IUnitOfWork2>();

            _postsDbSet = uow.MockDbSetForAsync<Post>();
            _wallsDbSet = uow.MockDbSetForAsync<Wall>();
            _usersDbSet = uow.MockDbSetForAsync<ApplicationUser>();
            _wallModeratorsDbSet = uow.MockDbSetForAsync<WallModerator>();

            _wallService = Substitute.For<IWallService>();

            var commentService = Substitute.For<ICommentService>();

            var mentionResolver = Substitute.For<IMentionResolver>();
            mentionResolver
                .ResolveAsync(Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Enumerable.Empty<string>());
            mentionResolver
                .ResolveAddedAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<UserAndOrganizationDto>())
                .Returns(Enumerable.Empty<string>());

            _postService = new PostService(uow, commentService, _wallService, mentionResolver, new LikeToggleService(uow));
        }

        [Test]
        public async Task Should_Like_Post()
        {
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection(),
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(_postsDbSet.First().Likes.First().UserId, Is.EqualTo("user1"));
        }

        [Test]
        public async Task Should_Return_The_Post_And_Its_Wall_When_Reacting_To_A_Post()
        {
            var post = new Post
            {
                Id = 1,
                WallId = 7,
                Likes = new LikesCollection(),
                Wall = new Wall { Id = 7, OrganizationId = 2 }
            };
            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());

            var changedPost = await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(changedPost.PostId, Is.EqualTo(1));
            Assert.That(changedPost.WallId, Is.EqualTo(7));
        }

        [Test]
        public async Task Should_Add_Emoji_Reaction_To_Post()
        {
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection(),
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Emoji, EmojiName = "tada" },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(post.Likes.Single().EmojiName, Is.EqualTo("tada"));
        }

        [Test]
        public async Task Should_Unlike_Post()
        {
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection { new Like("user1", LikeTypeEnum.Like) },
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            Assert.That(_postsDbSet.First().Likes.Count, Is.EqualTo(0));
        }

        [Test]
        public async Task Should_Add_Second_Reaction_Of_Different_Type()
        {
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection { new Like("user1", LikeTypeEnum.Like) },
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Love },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            var likes = _postsDbSet.First().Likes;
            Assert.That(likes.Count, Is.EqualTo(2));
            Assert.That(likes.Any(l => l.UserId == "user1" && l.Type == LikeTypeEnum.Like), Is.True);
            Assert.That(likes.Any(l => l.UserId == "user1" && l.Type == LikeTypeEnum.Love), Is.True);
        }

        [Test]
        public async Task Should_Remove_Only_Matching_Type_When_User_Has_Multiple_Reactions()
        {
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection
                {
                    new Like("user1", LikeTypeEnum.Like),
                    new Like("user1", LikeTypeEnum.Love),
                },
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            var likes = _postsDbSet.First().Likes;
            Assert.That(likes.Count, Is.EqualTo(1));
            Assert.That(likes.Single().Type, Is.EqualTo(LikeTypeEnum.Love));
        }

        [Test]
        public async Task Should_Throw_If_There_Is_No_Post_To_Be_Liked()
        {
            _postsDbSet.SetDbSetDataForAsync(new List<Post>().AsQueryable());

            var ex = await Assert.ThrowsAsync<ValidationException>(async () =>
                await _postService.ToggleLikeAsync(new AddLikeDto { Id = 1, Type = LikeTypeEnum.Like },
                    new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 }));

            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public void Should_Create_New_Wall_Post()
        {
            // Setup
            var walls = new List<Wall>
            {
                new()
                    { Id = 1, OrganizationId = 2 }
            };
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // ReSharper disable once CollectionNeverUpdated.Local
            var posts = new List<Post>();
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = _userId }
            };
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());

            var newPostDto = new NewPostDto
            {
                MessageBody = "test",
                OrganizationId = 2,
                Images = new List<string>(),
                UserId = _userId,
                WallId = walls.First().Id
            };

            // Act
            _postService.CreateNewPostAsync(newPostDto);

            // Assert
            _postsDbSet.Received().Add(
                Arg.Is<Post>(x =>
                    x.MessageBody == newPostDto.MessageBody &&
                    x.WallId == newPostDto.WallId &&
                    x.AuthorId == newPostDto.UserId));
        }

        [Test]
        public async Task Should_Throw_If_There_Is_No_Wall_To_Add_Posts_To()
        {
            // Setup
            // ReSharper disable once CollectionNeverUpdated.Local
            var walls = new List<Wall>();
            _wallsDbSet.SetDbSetDataForAsync(walls.AsQueryable());

            // ReSharper disable once CollectionNeverUpdated.Local
            var posts = new List<Post>();
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "testUser" }
            };
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());

            var newPostDto = new NewPostDto
            {
                MessageBody = "test",
                OrganizationId = 2,
                Images = new List<string>(),
                UserId = "testUser",
                WallId = 1
            };

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _postService.CreateNewPostAsync(newPostDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_There_Is_No_Post_To_Be_Hidden()
        {
            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user1",
                OrganizationId = 2
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post>().AsQueryable());
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _postService.HideWallPostAsync(1, userOrg));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_Not_Authorized_To_Hide_Wall_Post()
        {
            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user1",
                OrganizationId = 2
            };

            var wall = new Wall { Id = 1, OrganizationId = 2 };

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };

            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user2", IsHidden = false },
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user2", IsHidden = false }
            };

            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user1" },
                new()
                    { Id = "user2" }
            };

            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());

            _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                Arg.Any<Wall>(),
                Arg.Any<string>(),
                Arg.Is(AdministrationPermissions.Post),
                Arg.Any<UserAndOrganizationDto>(),
                Arg.Any<bool>())
                .Returns(Task.FromException(new UnauthorizedException()));

            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _postService.HideWallPostAsync(1, userOrg));
        }

        [Test]
        public async Task Should_Hide_Wall_Post()
        {
            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user1",
                OrganizationId = 2
            };

            var wall = new Wall { Id = 1, OrganizationId = 2 };

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user1" }
            };

            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1", IsHidden = false },
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1", IsHidden = false }
            };

            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var users = new List<ApplicationUser>
            {
                new()
                    { Id = "user1" }
            };
            _usersDbSet.SetDbSetDataForAsync(users.AsQueryable());

            await _postService.HideWallPostAsync(1, userOrg);

            Assert.That(true, Is.EqualTo(posts[0].IsHidden));
            Assert.That(false, Is.EqualTo(posts[1].IsHidden));
        }

        [Test]
        public async Task Should_Not_Throw_If_Moderator_Edits_Other_User_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1", WallId = wall.Id }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editPostDto = new EditPostDto
            {
                Id = 1,
                MessageBody = "edited post",
                UserId = "user2",
                OrganizationId = 2,
                Images = new List<string>()
            };

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _postService.EditPostAsync(editPostDto));
        }

        [Test]
        public async Task Should_Not_Throw_If_Administrator_Edits_Other_User_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1" }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editPostDto = new EditPostDto
            {
                Id = 1,
                MessageBody = "edited post",
                UserId = "user3",
                OrganizationId = 2,
                Images = new List<string>()
            };

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _postService.EditPostAsync(editPostDto));
        }

        [Test]
        public async Task Should_Throw_If_User_Edits_Other_User_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1" }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var wallModerators = new List<WallModerator>
            {
                new()
                    { WallId = wall.Id, UserId = "user2" }
            };
            _wallModeratorsDbSet.SetDbSetDataForAsync(wallModerators.AsQueryable());

            var editPostDto = new EditPostDto
            {
                Id = 1,
                MessageBody = "edited post",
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
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _postService.EditPostAsync(editPostDto));
        }

        [Test]
        public async Task Should_Throw_If_Post_To_Be_Edited_Does_Not_Exist()
        {
            // Setup
            // ReSharper disable once CollectionNeverUpdated.Local
            var posts = new List<Post>();
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var editPostDto = new EditPostDto
            {
                Id = 1,
                MessageBody = "edited post",
                UserId = "user3",
                OrganizationId = 2
            };

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _postService.EditPostAsync(editPostDto));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_Post_To_Be_Deleted_Does_Not_Exist()
        {
            // Setup
            // ReSharper disable once CollectionNeverUpdated.Local
            var posts = new List<Post>();
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

            var userOrg = new UserAndOrganizationDto
            {
                UserId = "user1",
                OrganizationId = 2
            };

            // Act
            // Assert
            var ex = await Assert.ThrowsAsync<ValidationException>(async () => await _postService.DeleteWallPostAsync(1, userOrg));
            Assert.That(ex.ErrorCode, Is.EqualTo(ErrorCodes.ContentDoesNotExist));
        }

        [Test]
        public async Task Should_Throw_If_User_Deletes_Other_User_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1" }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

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

            // Act
            // Assert
            await Assert.ThrowsAsync<UnauthorizedException>(async () => await _postService.DeleteWallPostAsync(1, userOrg));
        }

        [Test]
        public async Task Should_Not_Throw_If_Administrator_Deletes_Other_User_Wall_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1" }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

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

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _postService.DeleteWallPostAsync(1, userOrg));
        }

        [Test]
        public async Task Should_Not_Throw_If_Moderator_Deletes_Other_User_Post()
        {
            // Setup
            var wall = new Wall { Id = 1, OrganizationId = 2 };
            var posts = new List<Post>
            {
                new()
                    { Id = 1, Wall = wall, MessageBody = "post", AuthorId = "user1", WallId = wall.Id }
            };
            _postsDbSet.SetDbSetDataForAsync(posts.AsQueryable());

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

            // Act
            // Assert
            await Assert.DoesNotThrowAsync(async () => await _postService.DeleteWallPostAsync(1, userOrg));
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
            var post = new Post
            {
                Id = 1,
                Likes = new LikesCollection(),
                Wall = new Wall
                {
                    OrganizationId = 2
                }
            };

            _postsDbSet.SetDbSetDataForAsync(new List<Post> { post }.AsQueryable());

            // Act
            await _postService.ToggleLikeAsync(new AddLikeDto { Id = post.Id, Type = (LikeTypeEnum)likeType },
                new UserAndOrganizationDto { UserId = "user1", OrganizationId = 2 });

            // Assert
            Assert.That(_postsDbSet.First().Likes.First().Type, Is.EqualTo(expectedType));
        }
    }
}
