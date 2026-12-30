using Microsoft.EntityFrameworkCore;
﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Posts;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Services.Wall.Likes;
using Shrooms.Domain.Services.Wall.Mentions;
using Shrooms.Domain.Services.Wall.Posts.Comments;

namespace Shrooms.Domain.Services.Wall.Posts
{
    public class PostService : IPostService
    {
        private static readonly SemaphoreSlim _postDeleteLock = new SemaphoreSlim(1, 1);

        private readonly ICommentService _commentService;
        private readonly IWallService _wallService;
        private readonly IMentionResolver _mentionResolver;
        private readonly ILikeToggleService _likeToggleService;

        private readonly IUnitOfWork2 _uow;
        private readonly DbSet<Post> _postsDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<DataLayer.EntityModels.Models.Multiwall.Wall> _wallsDbSet;
        private readonly DbSet<PostWatcher> _postWatchers;

        public PostService(
            IUnitOfWork2 uow,
            ICommentService commentService,
            IWallService wallService,
            IMentionResolver mentionResolver,
            ILikeToggleService likeToggleService)
        {
            _uow = uow;
            _commentService = commentService;
            _wallService = wallService;
            _mentionResolver = mentionResolver;
            _likeToggleService = likeToggleService;

            _postsDbSet = uow.GetDbSet<Post>();
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            uow.GetDbSet<WallModerator>();
            _wallsDbSet = uow.GetDbSet<DataLayer.EntityModels.Models.Multiwall.Wall>();
            _postWatchers = uow.GetDbSet<PostWatcher>();
        }

        public async Task<NewlyCreatedPostDto> CreateNewPostAsync(NewPostDto newPostDto)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var wall = await _wallsDbSet.FirstOrDefaultAsync(x => x.Id == newPostDto.WallId && x.OrganizationId == newPostDto.OrganizationId);

                if (wall == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Wall not found");
                }

                var post = new Post
                {
                    AuthorId = newPostDto.UserId,
                    Created = DateTime.UtcNow,
                    LastEdit = DateTime.UtcNow,
                    CreatedBy = newPostDto.UserId,
                    MessageBody = newPostDto.MessageBody,
                    Images = new ImageCollection(newPostDto.Images),
                    SharedEventId = newPostDto.SharedEventId,
                    SharedVideoId = newPostDto.SharedVideoId,
                    LastActivity = DateTime.UtcNow,
                    WallId = newPostDto.WallId,
                    Likes = new LikesCollection()
                };

                _postsDbSet.Add(post);
                await _uow.SaveChangesAsync(newPostDto.UserId);

                _postWatchers.Add(new PostWatcher
                {
                    PostId = post.Id,
                    UserId = newPostDto.UserId
                });

                await _uow.SaveChangesAsync(newPostDto.UserId);

                var postCreator = await _usersDbSet.SingleAsync(user => user.Id == newPostDto.UserId);
                var postCreatorDto = MapUserToDto(postCreator);
                var mentionedUserIds = await _mentionResolver.ResolveAsync(post.MessageBody, newPostDto.MentionedUserIds, newPostDto);
                var newlyCreatedPostDto = MapNewlyCreatedPostToDto(post, postCreatorDto, wall.Type, mentionedUserIds, wall);
                return newlyCreatedPostDto;
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task<PostReactionChangedDto> ToggleLikeAsync(AddLikeDto addLikeDto, UserAndOrganizationDto userOrg)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var post = await _postsDbSet
                    .Include(x => x.Wall)
                    .FirstOrDefaultAsync(x => x.Id == addLikeDto.Id && x.Wall.OrganizationId == userOrg.OrganizationId);

                if (post == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Post does not exist");
                }

                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    post.Wall,
                    post.AuthorId,
                    BasicPermissions.Post,
                    userOrg,
                    checkForAdministrationEventPermission: false);

                await _likeToggleService.ToggleAsync(post.Likes, addLikeDto, userOrg);

                await _uow.SaveChangesAsync(userOrg.UserId);

                return new PostReactionChangedDto { WallId = post.WallId, PostId = post.Id };
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task<IEnumerable<string>> EditPostAsync(EditPostDto editPostDto)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var post = await _postsDbSet
                    .Include(x => x.Wall)
                    .FirstOrDefaultAsync(x =>
                        x.Id == editPostDto.Id &&
                        x.Wall.OrganizationId == editPostDto.OrganizationId);

                if (post == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Post not found");
                }

                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    post.Wall,
                    post.CreatedBy,
                    AdministrationPermissions.Post,
                    userOrg: editPostDto,
                    checkForAdministrationEventPermission: true);

                var previousMessageBody = post.MessageBody;

                post.MessageBody = editPostDto.MessageBody;
                post.Images = new ImageCollection(editPostDto.Images);
                post.LastEdit = DateTime.UtcNow;

                var addedMentions = await _mentionResolver.ResolveAddedAsync(
                    editPostDto.MessageBody,
                    previousMessageBody,
                    editPostDto.MentionedUserIds,
                    editPostDto);

                await _uow.SaveChangesAsync(editPostDto.UserId);

                return addedMentions;
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task<string> GetPostBodyAsync(int postId)
        {
            return (await _postsDbSet.FirstOrDefaultAsync(p => p.Id == postId))?.MessageBody;
        }

        public async Task DeleteWallPostAsync(int postId, UserAndOrganizationDto userOrg)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var post = await _postsDbSet
                    .Include(x => x.Wall)
                    .FirstOrDefaultAsync(s =>
                        s.Id == postId &&
                        s.Wall.OrganizationId == userOrg.OrganizationId);

                if (post == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Post not found");
                }

                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    post.Wall,
                    post.CreatedBy,
                    AdministrationPermissions.Post,
                    userOrg,
                    checkForAdministrationEventPermission: true);

                await _commentService.DeleteCommentsByPostAsync(post.Id);
                _postsDbSet.Remove(post);

                await _uow.SaveChangesAsync(userOrg.UserId);
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task HideWallPostAsync(int postId, UserAndOrganizationDto userOrg)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var post = await _postsDbSet
                    .Include(x => x.Wall)
                    .FirstOrDefaultAsync(s => s.Id == postId && s.Wall.OrganizationId == userOrg.OrganizationId);

                if (post == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Post not found");
                }

                await _wallService.CheckIfUserIsAllowedToModifyWallContentAsync(
                    post.Wall,
                    post.CreatedBy,
                    AdministrationPermissions.Post,
                    userOrg,
                    checkForAdministrationEventPermission: true);

                post.IsHidden = true;
                post.LastEdit = DateTime.UtcNow;

                await _uow.SaveChangesAsync(userOrg.UserId);
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task ToggleWatchAsync(int postId, UserAndOrganizationDto userAndOrg, bool shouldWatch)
        {
            await _postDeleteLock.WaitAsync();

            try
            {
                var entity = await _postWatchers.FindAsync(postId, userAndOrg.UserId);

                if (shouldWatch && entity == null)
                {
                    entity = new PostWatcher
                    {
                        PostId = postId,
                        UserId = userAndOrg.UserId
                    };
                    _postWatchers.Add(entity);
                }

                if (!shouldWatch && entity != null)
                {
                    _postWatchers.Remove(entity);
                }

                await _uow.SaveChangesAsync();
            }
            finally
            {
                _postDeleteLock.Release();
            }
        }

        public async Task<IList<string>> GetPostWatchersForAppNotificationsAsync(int postId)
        {
            return await _postWatchers
                .Where(w => w.PostId == postId && (w.User.NotificationsSettings == null || w.User.NotificationsSettings.FollowingPostsAppNotifications))
                .Select(s => s.UserId)
                .ToListAsync();
        }

        public async Task<IList<string>> GetPostWatcherEmailsAsync(int postId, string excludedUserId)
        {
            return await _postWatchers
                .Where(w => w.PostId == postId &&
                            w.UserId != excludedUserId &&
                            w.User != null &&
                            (w.User.NotificationsSettings == null || w.User.NotificationsSettings.FollowingPostsEmailNotifications))
                .Select(w => w.User.Email)
                .ToListAsync();
        }

        public async Task<ApplicationUserDto> GetPostCreatorByIdAsync(int postId)
        {
            var post = await _postsDbSet
                .Include(post => post.Author)
                .SingleOrDefaultAsync(post => post.Id == postId);

            if (post == null)
            {
                return null;
            }

            var author = post.Author;

            return new ApplicationUserDto
            {
                Id = author.Id,
                FirstName = author.FirstName,
                LastName = author.LastName,
                UserName = author.UserName,
                Email = author.Email,
                PictureId = author.PictureId,
                EmploymentDate = author.EmploymentDate,
                TotalKudos = author.TotalKudos,
                RemainingKudos = author.RemainingKudos,
                SpentKudos = author.SpentKudos
            };
        }

        private static UserDto MapUserToDto(ApplicationUser user)
        {
            var userDto = new UserDto
            {
                UserId = user.Id,
                // ReSharper disable once HeapView.BoxingAllocation (Don't change to string interpolation, since EF won't handle project it to SQL)
                FullName = user.FirstName + ' ' + user.LastName,
                PictureId = user.PictureId
            };

            return userDto;
        }

        private static NewlyCreatedPostDto MapNewlyCreatedPostToDto(
            Post post,
            UserDto user,
            WallType wallType,
            IEnumerable<string> mentionedUserIds,
            DataLayer.EntityModels.Models.Multiwall.Wall wall)
        {
            var newlyCreatedPostDto = new NewlyCreatedPostDto
            {
                Id = post.Id,
                MessageBody = post.MessageBody,
                Images = post.Images,
                Created = post.Created,
                CreatedBy = post.CreatedBy,
                User = user,
                WallType = wallType,
                WallId = post.WallId,
                MentionedUsersIds = mentionedUserIds,
                SharedEventId = post.SharedEventId,
                SharedVideoId = post.SharedVideoId,
                WallName = wall.Name
            };

            return newlyCreatedPostDto;
        }
    }
}
