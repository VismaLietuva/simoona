using Microsoft.EntityFrameworkCore;
﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using MapsterMapper;
using LinqKit;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Wall;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Moderator;
using Shrooms.Contracts.DataTransferObjects.Users;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Exceptions;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.Domain.Exceptions.Exceptions;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.VideoLibrary;
using MultiwallWall = Shrooms.DataLayer.EntityModels.Models.Multiwall.Wall;

namespace Shrooms.Domain.Services.Wall
{
    public class WallService : IWallService
    {
        private static readonly SemaphoreSlim _semaphoreSlim = new SemaphoreSlim(1, 1);

        private readonly IMapper _mapper;
        private readonly IUnitOfWork2 _uow;
        private readonly IPermissionService _permissionService;
        private readonly ISharedEventSummaryService _sharedEventSummaryService;
        private readonly ISharedVideoSummaryService _sharedVideoSummaryService;

        private readonly DbSet<Post> _postsDbSet;
        private readonly DbSet<Comment> _commentsDbSet;
        private readonly DbSet<WallMember> _wallUsersDbSet;
        private readonly DbSet<ApplicationUser> _usersDbSet;
        private readonly DbSet<WallModerator> _moderatorsDbSet;
        private readonly DbSet<MultiwallWall> _wallsDbSet;
        private readonly DbSet<PostWatcher> _postWatchers;
        private readonly DbSet<Event> _eventsDbSet;

        public WallService(
            IMapper mapper,
            IUnitOfWork2 uow,
            IPermissionService permissionService,
            ISharedEventSummaryService sharedEventSummaryService,
            ISharedVideoSummaryService sharedVideoSummaryService)
        {
            _uow = uow;
            _mapper = mapper;
            _permissionService = permissionService;
            _sharedEventSummaryService = sharedEventSummaryService;
            _sharedVideoSummaryService = sharedVideoSummaryService;

            _postsDbSet = uow.GetDbSet<Post>();
            _commentsDbSet = uow.GetDbSet<Comment>();
            _wallUsersDbSet = uow.GetDbSet<WallMember>();
            _moderatorsDbSet = uow.GetDbSet<WallModerator>();
            _usersDbSet = uow.GetDbSet<ApplicationUser>();
            _wallsDbSet = uow.GetDbSet<DataLayer.EntityModels.Models.Multiwall.Wall>();
            _postWatchers = uow.GetDbSet<PostWatcher>();
            _eventsDbSet = uow.GetDbSet<Event>();
        }

        public async Task<int> CreateNewWallAsync(CreateWallDto newWallDto)
        {
            // Uniqueness is only enforced for user-visible walls (UserCreated/Main).
            // Events and Project walls live in their own naming context and may share
            // a name with each other or with an existing user-created wall.
            if (newWallDto.Type == WallType.UserCreated || newWallDto.Type == WallType.Main)
            {
                var alreadyExists = await _wallsDbSet
                    .AnyAsync(w =>
                        w.OrganizationId == newWallDto.OrganizationId &&
                        w.Name == newWallDto.Name &&
                        (w.Type == WallType.UserCreated ||
                         w.Type == WallType.Main));

                if (alreadyExists)
                {
                    throw new ValidationException(ErrorCodes.WallNameAlreadyExists, "Wall name already exists");
                }
            }

            if (newWallDto.MembersIds == null || newWallDto.MembersIds.Any())
            {
                newWallDto.MembersIds = newWallDto.ModeratorsIds;
            }
            else
            {
                newWallDto.MembersIds = newWallDto.MembersIds.Union(newWallDto.ModeratorsIds);
            }

            var wall = new MultiwallWall
            {
                Access = newWallDto.Access,
                Type = newWallDto.Type == WallType.Main ? WallType.UserCreated : newWallDto.Type,
                OrganizationId = newWallDto.OrganizationId,
                Name = newWallDto.Name,
                Logo = newWallDto.Logo,
                Description = newWallDto.Description,
                Moderators = newWallDto.ModeratorsIds.Select(x => new WallModerator
                {
                    UserId = x
                }).ToList(),
                IsHiddenFromAllWalls = newWallDto.IsHiddenFromAllWalls,
                Members = newWallDto.MembersIds.Select(x => new WallMember
                {
                    UserId = x,
                    AppNotificationsEnabled = true,
                    EmailNotificationsEnabled = true
                }).ToList()
            };

            _wallsDbSet.Add(wall);
            await _uow.SaveChangesAsync(newWallDto.UserId);

            return wall.Id;
        }

        public async Task UpdateWallAsync(UpdateWallDto updateWallDto)
        {
            var wall = await _wallsDbSet
                .Include(w => w.Moderators)
                .Include(w => w.Members)
                .FirstOrDefaultAsync(w =>
                    w.Id == updateWallDto.Id &&
                    w.OrganizationId == updateWallDto.OrganizationId);

            if (wall == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Wall not found");
            }

            await CheckIfUserIsAllowedToModifyWallContentAsync(wall, updateWallDto);

            IEnumerable<string> newMembersIds = new List<string>();
            IEnumerable<string> newModeratorsIds = new List<string>();
            ICollection<WallModerator> removedModerators = new List<WallModerator>();

            if (updateWallDto.ModeratorsIds != null)
            {
                newMembersIds = updateWallDto.ModeratorsIds.Where(x => !wall.Members.Select(m => m.UserId).Contains(x));
                newModeratorsIds = updateWallDto.ModeratorsIds.Where(x => !wall.Moderators.Select(m => m.UserId).Contains(x));
                removedModerators = wall.Moderators.Where(x => !updateWallDto.ModeratorsIds.Contains(x.UserId)).ToList();
            }

            wall.Description = updateWallDto.Description;
            wall.Logo = updateWallDto.Logo;
            wall.Name = updateWallDto.Name;
            wall.IsHiddenFromAllWalls = updateWallDto.IsHiddenFromAllWalls;

            foreach (var newMemberId in newMembersIds)
            {
                wall.Members.Add(new WallMember { UserId = newMemberId });
            }

            foreach (var newModeratorId in newModeratorsIds)
            {
                wall.Moderators.Add(new WallModerator { UserId = newModeratorId });
            }

            foreach (var removedModerator in removedModerators)
            {
                _moderatorsDbSet.Remove(removedModerator);
                wall.Moderators.Remove(removedModerator);
            }

            await _uow.SaveChangesAsync(updateWallDto.UserId);
        }

        public async Task<WallDto> GetWallAsync(int wallId, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var wall = await _wallsDbSet
                .Where(x => x.Id == wallId && x.OrganizationId == userOrg.OrganizationId)
                .Select(x => new WallDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    Description = x.Description,
                    Type = x.Type,
                    Logo = x.Logo
                })
                .SingleOrDefaultAsync(cancellationToken);

            return wall;
        }

        public async Task<WallDto> GetWallDetailsAsync(int wallId, UserAndOrganizationDto userOrg)
        {
            var wall = await _wallsDbSet
                .Include(w => w.Members)
                .Where(x => x.Id == wallId && x.OrganizationId == userOrg.OrganizationId)
                .Where(x => x.Type == WallType.Main || x.Type == WallType.UserCreated)
                .Select(x => new WallDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    Description = x.Description,
                    Type = x.Type,
                    IsFollowing = x.Type == WallType.Main || x.Members.Any(m => m.UserId == userOrg.UserId),
                    Logo = x.Logo,
                    TotalMembers = x.Members.Count,
                    IsHiddenFromAllWalls = x.IsHiddenFromAllWalls,
                    CreatedBy = x.CreatedBy
                })
                .SingleOrDefaultAsync();

            if (wall == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist);
            }

            await MapModeratorsToWallsAsync(new List<WallDto> { wall });
            wall.IsWallModerator = wall.Moderators.Any(m => m.Id == userOrg.UserId);

            return wall;
        }

        public async Task<IEnumerable<WallDto>> GetWallsListAsync(UserAndOrganizationDto userOrg, WallsListFilter filter)
        {
            var query = _wallsDbSet.Where(BuildWallsListScope(userOrg, filter));

            // The followed list has always been returned unordered.
            if (filter != WallsListFilter.Followed)
            {
                query = query
                    .OrderBy(x => x.Type)
                    .ThenBy(w => w.Name.ToLower());
            }

            var walls = await query
                .Select(w => new WallDto
                {
                    Id = w.Id,
                    Name = w.Name,
                    Description = w.Description,
                    // Don't simplify, since it's EF projection
                    IsFollowing = w.Type == WallType.Main ? true : w.Members.Any(m => m.UserId == userOrg.UserId),
                    Type = w.Type,
                    Logo = w.Logo,
                    TotalMembers = w.Members.Count,
                    PostsCount = w.Posts.Count,
                    IsHiddenFromAllWalls = w.IsHiddenFromAllWalls,
                    CreatedBy = w.CreatedBy
                })
                .ToListAsync();

            await MapModeratorsToWallsAsync(walls);

            return walls;
        }

        public async Task<IEnumerable<PostDto>> GetWallPostsAsync(int pageNumber, int pageSize, UserAndOrganizationDto userOrg, int? wallId, CancellationToken cancellationToken = default)
        {
            return await QueryForPostsAsync(userOrg, pageNumber, pageSize, wallId, null, WallsListFilter.None, cancellationToken: cancellationToken);
        }

        public async Task<IEnumerable<PostDto>> GetAllPostsAsync(int pageNumber, int pageSize, UserAndOrganizationDto userOrg, WallsListFilter filter, CancellationToken cancellationToken = default)
        {
            return await QueryForPostsAsync(userOrg, pageNumber, pageSize, null, null, filter, cancellationToken: cancellationToken);
        }

        public async Task<PostDto> GetWallPostAsync(UserAndOrganizationDto userOrg, int postId, CancellationToken cancellationToken = default)
        {
            var post = await _postsDbSet
                .Include(p => p.Wall)
                .Include(p => p.Comments)
                .Include(p => p.Wall)
                .FirstOrDefaultAsync(
                    p =>
                        p.Wall.OrganizationId == userOrg.OrganizationId &&
                        p.Id == postId,
                    cancellationToken);

            if (post == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Post not found");
            }

            var postInList = new List<Post> { post };
            var moderatedWallIds = await GetModeratedWallIdsAsync(userOrg.UserId, postInList, cancellationToken);
            var watchedPosts = await RetrieveWatchedPostsAsync(userOrg.UserId, postInList, cancellationToken);
            var users = await GetUsersAsync(postInList, cancellationToken);
            var posts = MapPostsWithChildEntitiesToDto(userOrg.UserId, postInList, users, moderatedWallIds, watchedPosts).ToList();

            await AssignEventIdsAsync(posts, userOrg, cancellationToken);
            await AssignSharedEventsAsync(posts, userOrg, cancellationToken);
            await AssignSharedVideosAsync(posts, userOrg, cancellationToken);

            return posts.FirstOrDefault();
        }

        public async Task<IEnumerable<PostDto>> SearchWallAsync(string searchString, UserAndOrganizationDto userOrg, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
        {
            // A post is found by its text, by its author's name ("Jonas", "Jonas Jon") or through
            // its comments; a hidden post only through its comments.
            Expression<Func<Post, bool>> exp = post =>
                (!post.IsHidden && post.MessageBody.Contains(searchString)) ||
                (!post.IsHidden && post.Author != null && (post.Author.FirstName + " " + post.Author.LastName).Contains(searchString)) ||
                post.Comments.Any(comment =>
                    !comment.IsHidden &&
                    comment.MessageBody.Contains(searchString) &&
                    comment.AuthorId != null);

            return await QueryForPostsAsync(userOrg, pageNumber, pageSize, null, exp, WallsListFilter.All, includeJoinedEventWalls: true, cancellationToken);
        }

        public async Task<IEnumerable<WallMemberDto>> GetWallMembersAsync(int wallId, UserAndOrganizationDto userOrg)
        {
            var wallExists = await _wallsDbSet
                .AnyAsync(wall =>
                    wall.Id == wallId &&
                    wall.OrganizationId == userOrg.OrganizationId);

            if (!wallExists)
            {
                throw new ValidationException(ErrorCodes.WallNotFound, "Wall not found");
            }

            var wallMembers = await _wallUsersDbSet
                .Include(u => u.Wall.Moderators)
                .Include(u => u.User.JobPosition)
                .Where(u =>
                    u.WallId == wallId &&
                    u.Wall.OrganizationId == userOrg.OrganizationId)
                .Select(u => new WallMemberDto
                {
                    Id = u.UserId,
                    JobTitle = u.User.JobPosition.Title ?? string.Empty,
                    IsModerator = u.Wall.Moderators.Any(m => m.UserId == u.UserId),
                    FullName = u.User.FirstName + " " + u.User.LastName,
                    ProfilePicture = u.User.PictureId,
                    IsCurrentUser = u.UserId == userOrg.UserId
                })
                .OrderBy(m => m.FullName)
                .ToListAsync();

            return wallMembers;
        }

        public async Task<IEnumerable<string>> GetWallMembersIdsAsync(int wallId, UserAndOrganizationDto userOrg)
        {
            var wallExists = await _wallsDbSet.AnyAsync(wall =>
                    wall.Id == wallId &&
                    wall.OrganizationId == userOrg.OrganizationId);

            if (!wallExists)
            {
                throw new ValidationException(ErrorCodes.WallNotFound, "Wall not found");
            }

            var wallMembers = await _wallUsersDbSet
                .Include(u => u.Wall)
                .Include(u => u.User)
                .Where(u =>
                    u.WallId == wallId &&
                    u.Wall.OrganizationId == userOrg.OrganizationId)
                .Where(u => u.UserId != userOrg.UserId)
                .Select(u => u.UserId)
                .Distinct()
                .ToListAsync();

            return wallMembers;
        }

        public async Task<ApplicationUserMinimalDto> JoinOrLeaveWallAsync(int wallId, string attendeeId, string actorId, int tenantId, bool isEventWall)
        {
            await _semaphoreSlim.WaitAsync();

            try
            {
                var wallTypeFilter = isEventWall
                    ? (Expression<Func<DataLayer.EntityModels.Models.Multiwall.Wall, bool>>)(w => w.Type == WallType.Events)
                    : (w => w.Type != WallType.Events && w.Type != WallType.Polls);

                var wall = await _wallsDbSet
                    .Include(w => w.Members)
                    .Include(w => w.Moderators)
                    .Where(wallTypeFilter)
                    .FirstOrDefaultAsync(w => w.Id == wallId && w.OrganizationId == tenantId);

                if (wall == null)
                {
                    throw new ValidationException(ErrorCodes.ContentDoesNotExist, "wall does not exist");
                }

                if (attendeeId != actorId)
                {
                    var isModerator = wall.Moderators.Any(m => m.UserId == actorId);
                    var isWallAdmin = await _permissionService.UserHasPermissionAsync(new UserAndOrganizationDto { OrganizationId = tenantId, UserId = actorId }, AdministrationPermissions.Wall);

                    if (isModerator || isWallAdmin)
                    {
                        var attendingUserExists = await _usersDbSet.AnyAsync(u => u.Id == attendeeId && u.OrganizationId == tenantId);

                        if (!attendingUserExists)
                        {
                            throw new ValidationException(ErrorCodes.ContentDoesNotExist, "user not found");
                        }
                    }
                    else
                    {
                        throw new UnauthorizedException();
                    }
                }

                if (wall.Members.Any(u => u.UserId == attendeeId))
                {
                    LeaveWall(attendeeId, wall);
                }
                else
                {
                    JoinWall(attendeeId, wall);
                }

                await _uow.SaveChangesAsync(actorId);

                var userInfo = await _usersDbSet
                    .Include(u => u.JobPosition)
                    .Where(u => u.Id == attendeeId && u.OrganizationId == tenantId)
                    .Select(u => new ApplicationUserMinimalDto
                    {
                        Id = u.Id,
                        FirstName = u.FirstName,
                        LastName = u.LastName,
                        PictureId = u.PictureId,
                        JobPosition = u.JobPosition.Title ?? string.Empty
                    })
                    .FirstAsync();

                return userInfo;
            }
            finally
            {
                _semaphoreSlim.Release();
            }
        }

        public async Task DeleteWallAsync(int wallId, UserAndOrganizationDto userOrg, WallType type)
        {
            var wall = await _wallsDbSet
                .Include(x => x.Moderators)
                .Include(x => x.Members)
                .Include(x => x.Posts).ThenInclude(y => y.Comments)
                .FirstOrDefaultAsync(x => x.Id == wallId &&
                                     x.OrganizationId == userOrg.OrganizationId &&
                                     x.Type == type);

            if (wall == null)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist);
            }

            await CheckIfUserIsAllowedToModifyWallContentAsync(wall, userOrg);

            _wallsDbSet.Remove(wall);

            await _uow.SaveChangesAsync(userOrg.UserId);
        }

        public async Task RemoveModeratorAsync(int wallId, string responsibleUserId, UserAndOrganizationDto userAndOrg)
        {
            var wall = await _wallsDbSet
                .Include(x => x.Moderators)
                .SingleAsync(x => x.Id == wallId && x.OrganizationId == userAndOrg.OrganizationId);

            var moderator = wall.Moderators.SingleOrDefault(x => x.UserId == responsibleUserId);
            if (moderator == null)
            {
                return;
            }

            _moderatorsDbSet.Remove(moderator);
            await _uow.SaveChangesAsync(userAndOrg.UserId);
        }

        public async Task AddModeratorAsync(int wallId, string responsibleUserId, UserAndOrganizationDto userId)
        {
            var wall = await _wallsDbSet
                .Include(x => x.Moderators)
                .SingleAsync(x => x.Id == wallId && x.OrganizationId == userId.OrganizationId);

            if (wall.Moderators.Any(x => x.UserId == responsibleUserId))
            {
                return;
            }

            var newModerator = new WallModerator
            {
                WallId = wallId,
                UserId = responsibleUserId
            };

            await AddMemberToWallsAsync(responsibleUserId, new List<int> { wallId });

            _moderatorsDbSet.Add(newModerator);

            await _uow.SaveChangesAsync(userId.UserId);
        }

        public async Task AddMemberToWallsAsync(string userId, List<int> wallIds)
        {
            if (!wallIds.Any())
            {
                return;
            }

            var wallMembers = await _wallUsersDbSet
                .Where(x => wallIds.Contains(x.WallId) && x.UserId == userId)
                .ToListAsync();

            foreach (var wallId in wallIds)
            {
                if (wallMembers.Any(x => x.WallId == wallId))
                {
                    continue;
                }

                var wallMember = new WallMember
                {
                    AppNotificationsEnabled = true,
                    EmailNotificationsEnabled = true,
                    UserId = userId,
                    WallId = wallId
                };

                _wallUsersDbSet.Add(wallMember);
            }
        }

        public async Task RemoveMemberFromWallAsync(string userId, int wallId)
        {
            await RemoveMemberFromWallsAsync(userId, new List<int> { wallId });
        }

        public async Task RemoveMemberFromWallsAsync(string userId, List<int> wallIds)
        {
            if (!wallIds.Any())
            {
                return;
            }

            var wallModerators = await _moderatorsDbSet
                .Where(x => wallIds.Contains(x.WallId) && x.UserId == userId)
                .ToListAsync();

            var wallMembers = await _wallUsersDbSet
                .Where(x => wallIds.Contains(x.WallId) && x.UserId == userId)
                .ToListAsync();

            foreach (var member in wallMembers)
            {
                if (!wallModerators.Any(x => x.UserId == member.UserId && x.WallId == member.WallId))
                {
                    wallMembers.ForEach(x => _wallUsersDbSet.Remove(x));
                }
            }
        }

        public async Task ReplaceMembersInWallAsync(IEnumerable<ApplicationUser> newMembers, int wallId, string currentUserId)
        {
            var wallModerators = await _moderatorsDbSet
                .Where(x => x.WallId == wallId)
                .ToListAsync();

            var currentWallMembers = await _wallUsersDbSet.Where(x => x.WallId == wallId).ToListAsync();
            var membersToRemove = currentWallMembers.Where(x => !newMembers.Select(y => y.Id).Contains(x.UserId) &&
                                                                !wallModerators.Select(y => y.UserId).Contains(x.UserId));

            foreach (var member in membersToRemove)
            {
                _wallUsersDbSet.Remove(member);
            }

            var membersToAdd = newMembers.Where(x => !currentWallMembers.Select(y => y.UserId).Contains(x.Id));

            foreach (var member in membersToAdd)
            {
                var newMember = new WallMember
                {
                    UserId = member.Id,
                    WallId = wallId,
                    AppNotificationsEnabled = true,
                    EmailNotificationsEnabled = true
                };

                _wallUsersDbSet.Add(newMember);
            }

            await _uow.SaveChangesAsync(currentUserId);
        }

        private async Task MapModeratorsToWallsAsync(IList<WallDto> walls)
        {
            var wallsIds = walls.Select(w => w.Id).ToList();

            var moderators = await _moderatorsDbSet
                .Include(m => m.User)
                .Where(m => wallsIds.Contains(m.WallId))
                .Select(m => new
                {
                    Id = m.User.Id,
                    WallId = m.WallId,
                    Fullname = string.IsNullOrEmpty(m.User.FirstName) && string.IsNullOrEmpty(m.User.LastName) ? string.Empty : m.User.FirstName + " " + m.User.LastName
                })
                .ToListAsync();

            foreach (var wall in walls)
            {
                wall.Moderators = moderators
                    .Where(m => m.WallId == wall.Id)
                    .Select(m => new ModeratorDto
                    {
                        Id = m.Id,
                        Fullname = m.Fullname
                    })
                    .ToList();
            }
        }

        public async Task<IEnumerable<WallMemberEmailReceiverDto>> GetWallMembersWithEnabledEmailNotificationsAsync(int wallId, int organizationId)
        {
            return await _wallUsersDbSet
                .Where(member =>
                    member.WallId == wallId &&
                    member.EmailNotificationsEnabled)
                .Select(member => new WallMemberEmailReceiverDto
                {
                    Id = member.UserId,
                    Email = member.User.Email,
                    TimeZoneKey = member.User.Settings.TimeZone
                })
                .ToListAsync();
        }

        public async Task CheckIfUserIsAllowedToModifyWallContentAsync(
            MultiwallWall wall,
            string createdBy,
            string permission,
            UserAndOrganizationDto userOrg,
            bool checkForAdministrationEventPermission = true)
        {
            var isModerator = createdBy == userOrg.UserId || await _moderatorsDbSet
                .AnyAsync(moderator =>
                    moderator.UserId == userOrg.UserId &&
                    moderator.WallId == wall.Id);

            await CheckIfUserIsAllowedToModifyWallContentAsync(
                wall,
                isModerator,
                permission,
                userOrg,
                checkForAdministrationEventPermission);
        }

        private async Task CheckIfUserIsAllowedToModifyWallContentAsync(MultiwallWall wall, UserAndOrganizationDto userOrg)
        {
            var isModerator = wall.CreatedBy == userOrg.UserId || wall.Moderators.Any(m => m.UserId == userOrg.UserId);

            await CheckIfUserIsAllowedToModifyWallContentAsync(wall, isModerator, AdministrationPermissions.Wall, userOrg, true);
        }

        private async Task CheckIfUserIsAllowedToModifyWallContentAsync(
            MultiwallWall wall,
            bool isModerator,
            string permission,
            UserAndOrganizationDto userOrg,
            bool checkForAdministrationEventPermission)
        {
            if (isModerator)
            {
                return;
            }

            var eventPermission = checkForAdministrationEventPermission ?
                AdministrationPermissions.Event :
                BasicPermissions.Event;

            var pollPermission = checkForAdministrationEventPermission ?
                AdministrationPermissions.Poll :
                BasicPermissions.Poll;

            var requiredPermission = wall.Type switch
            {
                WallType.Events => eventPermission,
                WallType.Polls => pollPermission,
                _ => permission
            };

            var hasRequiredPermission = await _permissionService.UserHasPermissionAsync(userOrg, requiredPermission);

            if (!hasRequiredPermission)
            {
                throw new UnauthorizedException();
            }
        }

        private static void JoinWall(string userId, MultiwallWall wall)
        {
            var newMember = new WallMember
            {
                UserId = userId,
                WallId = wall.Id,
                AppNotificationsEnabled = true,
                EmailNotificationsEnabled = true
            };

            wall.Members.Add(newMember);
        }

        private void LeaveWall(string userId, MultiwallWall wall)
        {
            var isModerator = wall.Moderators.Any(m => m.UserId == userId && m.WallId == wall.Id);

            if (isModerator && wall.Type == WallType.UserCreated)
            {
                throw new ValidationException(ErrorCodes.WallModeratorCanNotLeave, "Moderator can not leave wall");
            }

            if (wall.Type == WallType.Main)
            {
                throw new ValidationException(ErrorCodes.WallCannotLeaveMain, "Can not leave main wall");
            }

            var member = wall.Members.First(x => x.UserId == userId);
            _wallUsersDbSet.Remove(member);
        }

        private async Task<IEnumerable<PostDto>> QueryForPostsAsync(UserAndOrganizationDto userOrg, int pageNumber, int pageSize, int? wallId, Expression<Func<Post, bool>> filter, WallsListFilter wallsListFilter, bool includeJoinedEventWalls = false, CancellationToken cancellationToken = default)
        {
            if (filter == null)
            {
                filter = post => true;
            }

            Expression<Func<Post, bool>> wallScope;

            if (wallId.HasValue)
            {
                await EnsureWallExistsAsync(userOrg, wallId.Value, cancellationToken);
                wallScope = post => post.WallId == wallId.Value;
            }
            else
            {
                // The endpoint is gated on BasicPermissions.Post, so a user who can see events but cannot post still gets nothing here.
                var includeEventWalls = (wallsListFilter == WallsListFilter.Followed || includeJoinedEventWalls) &&
                                        await _permissionService.UserHasPermissionAsync(userOrg, BasicPermissions.Event, cancellationToken);

                // Read the wall ids on their own first. With the wall filter inlined, SQL Server reads and sorts
                // every post of every matching wall to return one page; an id list lets it walk IX_LastActivity
                // newest first and stop after the page.
                var wallIds = await _wallsDbSet
                    .Where(BuildWallsListScope(userOrg, wallsListFilter))
                    .Select(wall => wall.Id)
                    .ToListAsync(cancellationToken);

                wallScope = BuildFeedScope(userOrg, wallIds, includeEventWalls);
            }

            var entriesCountToSkip = (pageNumber - 1) * pageSize;

            // The Id tiebreak keeps pages stable when posts share a LastActivity.
            var posts = await _postsDbSet
                .AsNoTracking()
                .Include(post => post.Wall)
                .Where(wallScope)
                .Where(filter)
                .OrderByDescending(x => x.LastActivity)
                .ThenByDescending(x => x.Id)
                .Skip(entriesCountToSkip)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            await LoadCommentsAsync(posts, cancellationToken);

            var moderatedWallIds = await GetModeratedWallIdsAsync(userOrg.UserId, posts, cancellationToken);
            var watchedPosts = await RetrieveWatchedPostsAsync(userOrg.UserId, posts, cancellationToken);
            var users = await GetUsersAsync(posts, cancellationToken);

            var mappedPosts = MapPostsWithChildEntitiesToDto(userOrg.UserId, posts, users, moderatedWallIds, watchedPosts).ToList();

            await AssignEventIdsAsync(mappedPosts, userOrg, cancellationToken);
            await AssignSharedEventsAsync(mappedPosts, userOrg, cancellationToken);
            await AssignSharedVideosAsync(mappedPosts, userOrg, cancellationToken);

            return mappedPosts;
        }

        // One query for every event shared on the page, so clients don't fetch each event's details per post.
        private async Task AssignSharedEventsAsync(IList<PostDto> posts, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var sharedEventIds = posts
                .Select(post => Guid.TryParse(post.SharedEventId, out var eventId) ? eventId : (Guid?)null)
                .Where(eventId => eventId.HasValue)
                .Select(eventId => eventId.Value)
                .Distinct()
                .ToList();

            if (sharedEventIds.Count == 0)
            {
                return;
            }

            var summaries = await _sharedEventSummaryService.GetSummariesAsync(sharedEventIds, userOrg, cancellationToken);

            foreach (var post in posts)
            {
                if (Guid.TryParse(post.SharedEventId, out var eventId) && summaries.TryGetValue(eventId, out var summary))
                {
                    post.SharedEvent = summary;
                }
            }
        }

        // The same for shared videos: one query for the page, and no card for a video that is gone.
        private async Task AssignSharedVideosAsync(IList<PostDto> posts, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var sharedVideoIds = posts
                .Where(post => post.SharedVideoId.HasValue)
                .Select(post => post.SharedVideoId.Value)
                .Distinct()
                .ToList();

            if (sharedVideoIds.Count == 0)
            {
                return;
            }

            var summaries = await _sharedVideoSummaryService.GetSummariesAsync(sharedVideoIds, userOrg, cancellationToken);

            foreach (var post in posts)
            {
                if (post.SharedVideoId.HasValue && summaries.TryGetValue(post.SharedVideoId.Value, out var summary))
                {
                    post.SharedVideo = summary;
                }
            }
        }

        // Event walls have no wall page, so posts from them carry the event id to
        // link to instead.
        private async Task AssignEventIdsAsync(IList<PostDto> posts, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default)
        {
            var eventPosts = posts.Where(post => post.WallType == WallType.Events).ToList();

            if (!eventPosts.Any())
            {
                return;
            }

            var eventWallIds = eventPosts.Select(post => post.WallId).Distinct().ToList();

            // Nothing enforces one event per wall, so group and pick the latest
            // rather than letting a duplicate throw or vary between requests.
            var eventIdsByWallId = (await _eventsDbSet
                    .Where(@event => @event.OrganizationId == userOrg.OrganizationId &&
                                     eventWallIds.Contains(@event.WallId))
                    .Select(@event => new { @event.WallId, @event.Id, @event.EndDate })
                    .ToListAsync(cancellationToken))
                .GroupBy(x => x.WallId)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderByDescending(x => x.EndDate).ThenBy(x => x.Id).First().Id);

            foreach (var post in eventPosts)
            {
                if (eventIdsByWallId.TryGetValue(post.WallId, out var eventId))
                {
                    post.EventId = eventId;
                }
            }
        }

        // Event walls are added here rather than in BuildWallsListScope: they must stay out of the sidebar.
        private static Expression<Func<Post, bool>> BuildFeedScope(UserAndOrganizationDto userOrg, List<int> wallIds, bool includeEventWalls)
        {
            if (!includeEventWalls)
            {
                return post => wallIds.Contains(post.WallId);
            }

            return post => wallIds.Contains(post.WallId) ||
                           (post.Wall.Type == WallType.Events &&
                            post.Wall.OrganizationId == userOrg.OrganizationId &&
                            post.Wall.Members.Any(member => member.UserId == userOrg.UserId));
        }

        // Comments are read by the ids of the posts already on the page, in their own query so post columns
        // don't repeat per comment. A split query would repeat the paged selection instead, and activity in
        // between could move a different post onto the page and leave a selected one without its comments.
        private async Task LoadCommentsAsync(List<Post> posts, CancellationToken cancellationToken)
        {
            var postIds = posts.Select(post => post.Id).ToList();

            var commentsByPostId = (await _commentsDbSet
                    .AsNoTracking()
                    .Where(comment => postIds.Contains(comment.PostId))
                    .OrderBy(comment => comment.Id)
                    .ToListAsync(cancellationToken))
                .ToLookup(comment => comment.PostId);

            foreach (var post in posts)
            {
                post.Comments = commentsByPostId[post.Id].ToList();
            }
        }

        private async Task<HashSet<int>> GetModeratedWallIdsAsync(string userId, IReadOnlyCollection<Post> posts, CancellationToken cancellationToken = default)
        {
            var postWallIds = posts.Select(post => post.WallId).Distinct().ToList();

            var moderatedWallIds = await _moderatorsDbSet
                .Where(moderator => moderator.UserId == userId && postWallIds.Contains(moderator.WallId))
                .Select(moderator => moderator.WallId)
                .ToListAsync(cancellationToken);

            return new HashSet<int>(moderatedWallIds);
        }

        private async Task<Dictionary<string, UserDto>> GetUsersAsync(IReadOnlyCollection<Post> posts, CancellationToken cancellationToken = default)
        {
            var comments = posts.SelectMany(s => s.Comments).ToList();

            var usersIdsFromLikes = posts
                .Select(x => x.Likes)
                .Concat(comments.Select(x => x.Likes))
                .SelectMany(l => l.Select(x => x.UserId));

            var postUserIds = posts.Select(user => user.AuthorId);
            var commentUserIds = comments.Select(user => user.AuthorId);

            var userIds = postUserIds
                .Union(commentUserIds)
                .Union(usersIdsFromLikes)
                .Distinct()
                .ToList();

            return await _usersDbSet
                .Where(user => userIds.Contains(user.Id))
                .Select(user => new UserDto
                {
                    UserId = user.Id,
                    FullName = user.FirstName + " " + user.LastName,
                    PictureId = user.PictureId,
                    UserName = user.UserName
                })
                .ToDictionaryAsync(user => user.UserId, cancellationToken);
        }

        private IEnumerable<PostDto> MapPostsWithChildEntitiesToDto(string userId, List<Post> posts, Dictionary<string, UserDto> users, HashSet<int> moderatedWallIds, HashSet<int> watchedPosts)
        {
            foreach (var post in posts)
            {
                var postDto = _mapper.Map<PostDto>(post);

                if (postDto.IsHidden)
                {
                    postDto.MessageBody = string.Empty;
                    postDto.Images = null;
                }

                postDto.IsEdited = post.LastEdit > post.Created;
                postDto.Author = MapUserToDto(post.AuthorId, users);
                postDto.Likes = MapLikesToDto(post.Likes, users);
                postDto.IsLiked = post.IsLikedByUser(userId);
                postDto.CanModerate = moderatedWallIds.Contains(post.WallId) || post.CreatedBy == userId;
                postDto.SharedEventId = post.IsHidden ? null : post.SharedEventId;
                postDto.SharedVideoId = post.IsHidden ? null : post.SharedVideoId;
                postDto.Comments = post.Comments.Select(c => new CommentDto
                {
                    Id = c.Id,
                    Likes = MapLikesToDto(c.Likes, users),
                    Author = MapUserToDto(c.AuthorId, users),
                    IsLiked = c.IsLikedByUser(userId),
                    MessageBody = c.IsHidden
                        ? string.Empty
                        : c.MessageBody,
                    Images = c.IsHidden
                        ? null
                        : c.Images,
                    Created = c.Created,
                    PostId = c.PostId,
                    CanModerate = moderatedWallIds.Contains(post.WallId) || c.AuthorId == userId,
                    IsEdited = c.LastEdit > c.Created,
                    LastEdit = c.LastEdit,
                    IsHidden = c.IsHidden
                });
                postDto.IsWatched = watchedPosts.Contains(post.Id);

                yield return postDto;
            }
        }

        private async Task<HashSet<int>> RetrieveWatchedPostsAsync(string userId, List<Post> posts, CancellationToken cancellationToken = default)
        {
            var postIds = posts.Select(s => s.Id).ToList();
            var watchedList = await _postWatchers.Where(w => w.UserId == userId && postIds.Contains(w.PostId)).Select(s => s.PostId).ToListAsync(cancellationToken);

            return new HashSet<int>(watchedList);
        }

        private static UserDto MapUserToDto(string userId, Dictionary<string, UserDto> users)
        {
            return userId != null && users.TryGetValue(userId, out var user)
                ? user
                : new UserDto { FullName = BusinessLayerConstants.DeletedUserName };
        }

        private static IEnumerable<LikeDto> MapLikesToDto(LikesCollection likes, Dictionary<string, UserDto> users)
        {
            return likes
                .Where(like => like.UserId != null && users.ContainsKey(like.UserId))
                .Select(like =>
                {
                    var user = users[like.UserId];

                    return new LikeDto
                    {
                        UserId = user.UserId,
                        FullName = user.FullName,
                        PictureId = user.PictureId,
                        Type = like.Type,
                        EmojiName = like.EmojiName
                    };
                })
                .ToList();
        }

        private async Task EnsureWallExistsAsync(UserAndOrganizationDto userOrg, int wallId, CancellationToken cancellationToken)
        {
            var wallExists = await _wallsDbSet.AnyAsync(w => w.Id == wallId && w.OrganizationId == userOrg.OrganizationId, cancellationToken);
            if (!wallExists)
            {
                throw new ValidationException(ErrorCodes.ContentDoesNotExist, "Wall not found");
            }
        }

        // The walls a list filter covers. The aggregated feed reuses it so the feed and the sidebar always agree.
        private static Expression<Func<MultiwallWall, bool>> BuildWallsListScope(UserAndOrganizationDto userOrg, WallsListFilter filter)
        {
            Expression<Func<MultiwallWall, bool>> filterScope = filter switch
            {
                WallsListFilter.All => w => true,
                WallsListFilter.Followed => w => w.Type == WallType.Main || w.Members.Any(m => m.UserId == userOrg.UserId),
                WallsListFilter.NotHiddenFromAllWalls => w => !w.IsHiddenFromAllWalls || w.Members.Any(m => m.UserId == userOrg.UserId),
                WallsListFilter.NotFollowed => w => w.Members.All(m => m.UserId != userOrg.UserId),
                _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unsupported walls list filter")
            };

            Expression<Func<MultiwallWall, bool>> scope = w =>
                w.OrganizationId == userOrg.OrganizationId &&
                (w.Type == WallType.Main || w.Type == WallType.UserCreated) &&
                filterScope.Invoke(w);

            return scope.Expand();
        }
    }
}
