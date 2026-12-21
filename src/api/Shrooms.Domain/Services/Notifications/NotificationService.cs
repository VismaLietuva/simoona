using Microsoft.EntityFrameworkCore;
﻿using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Wall.Comments;
using Shrooms.Contracts.DataTransferObjects.Notification;
using Shrooms.Contracts.DataTransferObjects.Wall;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Enums;
using Shrooms.Contracts.Infrastructure;
using Shrooms.DataLayer.EntityModels.Models;
using Shrooms.DataLayer.EntityModels.Models.Events;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;

namespace Shrooms.Domain.Services.Notifications
{
    public class NotificationService : INotificationService
    {
        private readonly DbSet<Notification> _notificationDbSet;
        private readonly DbSet<NotificationUser> _notificationUserDbSet;
        private readonly DbSet<ApplicationUser> _userDbSet;
        private readonly DbSet<DataLayer.EntityModels.Models.Multiwall.Wall> _wallDbSet;
        private readonly DbSet<Event> _eventDbSet;
        private readonly DbSet<Project> _projectDbSet;

        private readonly IWallService _wallService;
        private readonly IPermissionService _permissionService;

        private readonly IMapper _mapper;

        private readonly IUnitOfWork2 _uow;

        private readonly ISystemClock _systemClock;

        public NotificationService(IUnitOfWork2 uow, IMapper mapper, IWallService wallService, ISystemClock systemClock, IPermissionService permissionService)
        {
            _notificationDbSet = uow.GetDbSet<Notification>();
            _notificationUserDbSet = uow.GetDbSet<NotificationUser>();
            _wallDbSet = uow.GetDbSet<DataLayer.EntityModels.Models.Multiwall.Wall>();
            _userDbSet = uow.GetDbSet<ApplicationUser>();
            _eventDbSet = uow.GetDbSet<Event>();
            _projectDbSet = uow.GetDbSet<Project>();
            _uow = uow;

            _mapper = mapper;

            _wallService = wallService;
            _permissionService = permissionService;

            _systemClock = systemClock;
        }

        public async Task<NotificationDto> CreateForPostAsync(
            UserAndOrganizationDto userOrg,
            NewlyCreatedPostDto post,
            int wallId,
            IEnumerable<string> membersToNotify)
        {
            var postType = NotificationType.WallPost;
            var sources = new Sources { PostId = post.Id };

            switch (post.WallType)
            {
                case WallType.Events:
                    postType = NotificationType.EventPost;
                    sources.EventId = _eventDbSet.FirstOrDefault(x => x.WallId == wallId)?.Id.ToString();
                    break;

                case WallType.Project:
                    postType = NotificationType.ProjectPost;
                    sources.ProjectId = _projectDbSet.FirstOrDefault(x => x.WallId == wallId)?.Id.ToString();
                    break;
            }

            var wallName = await _wallDbSet
                               .Where(x => x.Id == wallId && x.OrganizationId == userOrg.OrganizationId)
                               .Select(s => s.Name)
                               .SingleAsync();

            var readers = await _permissionService.FilterUserIdsByPermissionAsync(membersToNotify, WallReadPermission.For(post.WallType));
            var newNotification = Notification.Create(post.User.FullName, wallName, post.User.PictureId, sources, postType, userOrg.OrganizationId, readers);

            _notificationDbSet.Add(newNotification);

            await _uow.SaveChangesAsync();

            return _mapper.Map<NotificationDto>(newNotification);
        }

        public async Task<NotificationDto> CreateForCommentAsync(UserAndOrganizationDto userOrg, CommentCreatedDto comment, NotificationType type, IEnumerable<string> membersToNotify)
        {
            var sources = new Sources { PostId = comment.PostId };

            var wallName = await _wallDbSet
                               .Where(x => x.Id == comment.WallId && x.OrganizationId == userOrg.OrganizationId)
                               .Select(s => s.Name)
                               .SingleAsync();

            var commentCreator = await _userDbSet
                                     .Where(x => x.Id == comment.CommentAuthor)
                                     .Select(c => new { c.FirstName, c.LastName, c.PictureId })
                                     .SingleAsync();
            var commentCreatorApplicationUser = new ApplicationUser
            {
                FirstName = commentCreator.FirstName,
                LastName = commentCreator.LastName,
                PictureId = commentCreator.PictureId
            };

            var readers = await _permissionService.FilterUserIdsByPermissionAsync(membersToNotify, WallReadPermission.For(comment.WallType));
            var newNotification = Notification.Create(commentCreatorApplicationUser.FullName, wallName, commentCreatorApplicationUser.PictureId, sources, type, userOrg.OrganizationId, readers);

            _notificationDbSet.Add(newNotification);

            await _uow.SaveChangesAsync();

            return _mapper.Map<NotificationDto>(newNotification);
        }

        public async Task<NotificationDto> CreateForWallAsync(UserAndOrganizationDto userOrg, CreateWallDto wallDto, int wallId)
        {
            var mainWallId = await _wallDbSet.Where(w => w.Type == WallType.Main).Select(s => s.Id).SingleAsync();
            var membersToNotify = await _permissionService.FilterUserIdsByPermissionAsync(await _wallService.GetWallMembersIdsAsync(mainWallId, userOrg), BasicPermissions.Wall);
            var newNotification = Notification.Create(wallDto.Name, wallDto.Description, wallDto.Logo, new Sources { WallId = wallId }, NotificationType.NewWall, userOrg.OrganizationId, membersToNotify);

            _notificationDbSet.Add(newNotification);

            await _uow.SaveChangesAsync();

            return _mapper.Map<NotificationDto>(newNotification);
        }

        public async Task<IEnumerable<NotificationDto>> GetAllAsync(UserAndOrganizationDto userOrg, bool includeRead, CancellationToken cancellationToken = default)
        {
            var since = _systemClock.UtcNow.AddDays(-BusinessLayerConstants.NotificationHistoryDays);

            var query = _notificationUserDbSet
                .Include(x => x.Notification)
                .Where(w => w.UserId == userOrg.UserId);

            query = includeRead
                ? query.Where(w => w.Notification.Created >= since || !w.IsAlreadySeen)
                : query.Where(w => !w.IsAlreadySeen);

            var result = await query
                             .OrderBy(o => o.IsAlreadySeen)
                             .ThenByDescending(o => o.Notification.Created)
                             .Take(BusinessLayerConstants.MaxNotificationsToShow)
                             .ToListAsync(cancellationToken);

            return result
                .OrderByDescending(o => o.Notification.Created)
                .Select(notificationUser =>
                {
                    var notification = _mapper.Map<NotificationDto>(notificationUser.Notification);
                    notification.IsRead = notificationUser.IsAlreadySeen;
                    return notification;
                });
        }

        public async Task MarkAsReadAsync(UserAndOrganizationDto userOrg, IEnumerable<int> notificationIds)
        {
            var notificationUsers = _notificationUserDbSet
                .Include(i => i.Notification)
                .Where(s => notificationIds.Contains(s.NotificationId) &&
                            s.Notification.OrganizationId == userOrg.OrganizationId &&
                            s.UserId == userOrg.UserId &&
                            !s.IsAlreadySeen).ToList();

            if (notificationUsers.Count == 0)
            {
                return;
            }

            foreach (var user in notificationUsers)
            {
                user.IsAlreadySeen = true;
            }

            await _uow.SaveChangesAsync();
        }

        public async Task MarkAllAsReadAsync(UserAndOrganizationDto userOrg)
        {
            var notificationUsers = await _notificationUserDbSet
                                        .Include(i => i.Notification)
                                        .Where(s => s.Notification.OrganizationId == userOrg.OrganizationId &&
                                                    s.UserId == userOrg.UserId &&
                                                    !s.IsAlreadySeen)
                                        .ToListAsync();

            if (!notificationUsers.Any())
            {
                return;
            }

            foreach (var notificationUser in notificationUsers)
            {
                notificationUser.IsAlreadySeen = true;
            }

            await _uow.SaveChangesAsync();
        }
    }
}