using Microsoft.EntityFrameworkCore;
﻿using System;
using System.Collections.Generic;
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
                    var eventId = await _eventDbSet
                        .Where(x => x.WallId == wallId)
                        .Select(x => (Guid?)x.Id)
                        .FirstOrDefaultAsync();
                    sources.EventId = eventId?.ToString();
                    break;

                case WallType.Project:
                    postType = NotificationType.ProjectPost;
                    var projectId = await _projectDbSet
                        .Where(x => x.WallId == wallId)
                        .Select(x => (int?)x.Id)
                        .FirstOrDefaultAsync();
                    sources.ProjectId = projectId?.ToString();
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
                .AsNoTracking()
                .Where(w => w.UserId == userOrg.UserId &&
                            w.Notification.OrganizationId == userOrg.OrganizationId);

            query = includeRead
                ? query.Where(w => w.Notification.Created >= since || !w.IsAlreadySeen)
                : query.Where(w => !w.IsAlreadySeen);

            // The app shell asks for this on every page render, so read only the columns the
            // bell shows and track nothing.
            var rows = await query
                           .OrderBy(o => o.IsAlreadySeen)
                           .ThenByDescending(o => o.Notification.Created)
                           .Take(BusinessLayerConstants.MaxNotificationsToShow)
                           .Select(o => new
                           {
                               o.Notification.Id,
                               o.Notification.Title,
                               o.Notification.Description,
                               o.Notification.PictureId,
                               o.Notification.Sources,
                               o.Notification.Type,
                               o.Notification.Created,
                               IsRead = o.IsAlreadySeen
                           })
                           .ToListAsync(cancellationToken);

            return rows
                .OrderByDescending(o => o.Created)
                .Select(row => new NotificationDto
                {
                    Id = row.Id,
                    Title = row.Title,
                    Description = row.Description,
                    PictureId = row.PictureId,
                    SourceIds = _mapper.Map<SourcesDto>(row.Sources),
                    Type = row.Type,
                    Created = row.Created,
                    IsRead = row.IsRead
                })
                .ToList();
        }

        public async Task MarkAsReadAsync(UserAndOrganizationDto userOrg, IEnumerable<int> notificationIds)
        {
            var ids = notificationIds?.Distinct().ToList();

            if (ids == null || ids.Count == 0)
            {
                return;
            }

            // One UPDATE. Nothing is loaded, so there is nothing to save.
            await _notificationUserDbSet
                .Where(s => ids.Contains(s.NotificationId) &&
                            s.Notification.OrganizationId == userOrg.OrganizationId &&
                            s.UserId == userOrg.UserId &&
                            !s.IsAlreadySeen)
                .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.IsAlreadySeen, true));
        }

        public async Task MarkAllAsReadAsync(UserAndOrganizationDto userOrg)
        {
            await _notificationUserDbSet
                .Where(s => s.Notification.OrganizationId == userOrg.OrganizationId &&
                            s.UserId == userOrg.UserId &&
                            !s.IsAlreadySeen)
                .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.IsAlreadySeen, true));
        }
    }
}