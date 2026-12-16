using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;
using MapsterMapper;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Notification;
using Shrooms.Contracts.Enums;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;
using Shrooms.DataLayer.EntityModels.Models.Notifications;
using Shrooms.Domain.Helpers;
using Shrooms.Domain.Services.Permissions;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.DataTransferObjects.Models.Events;

namespace Shrooms.Premium.Domain.Services.Notifications
{
    public class NotificationService : INotificationService
    {
        private readonly IUnitOfWork2 _uow;

        private readonly DbSet<Notification> _notificationDbSet;
        private readonly DbSet<Wall> _wallDbSet;

        private readonly IWallService _wallService;
        private readonly IPermissionService _permissionService;
        private readonly IMarkdownConverter _markdownConverter;
        private readonly IMapper _mapper;

        public NotificationService(
            IUnitOfWork2 uow,
            IMapper mapper,
            IWallService wallService,
            IMarkdownConverter markdownConverter,
            IPermissionService permissionService)
        {
            _notificationDbSet = uow.GetDbSet<Notification>();
            _wallDbSet = uow.GetDbSet<Wall>();

            _uow = uow;
            _mapper = mapper;
            _wallService = wallService;
            _markdownConverter = markdownConverter;
            _permissionService = permissionService;
        }

        public async Task<NotificationDto> CreateForEventAsync(UserAndOrganizationDto userOrg, CreateEventDto eventDto)
        {
            var mainWallId = await _wallDbSet.Where(w => w.Type == WallType.Main).Select(s => s.Id).SingleAsync();

            var membersToNotify = await _permissionService.FilterUserIdsByPermissionAsync(await _wallService.GetWallMembersIdsAsync(mainWallId, userOrg), BasicPermissions.Event);

            var sourceIds = new Sources { EventId = eventDto.Id };
            var htmlDescription = _markdownConverter.ConvertToHtml(eventDto.Description);
            var newNotification = Notification.Create(eventDto.Name, htmlDescription, eventDto.ImageName, sourceIds, NotificationType.NewEvent, userOrg.OrganizationId, membersToNotify);

            _notificationDbSet.Add(newNotification);

            await _uow.SaveChangesAsync();

            return _mapper.Map<NotificationDto>(newNotification);
        }

        public async Task CreateForEventJoinReminderAsync(IEnumerable<string> usersToNotify, int orgId)
        {
            var eventReaders = await _permissionService.FilterUserIdsByPermissionAsync(usersToNotify, BasicPermissions.Event);

            if (!eventReaders.Any())
            {
                return;
            }

            var newNotification = new Notification
            {
                Title = $"Weekly event reminder",
                Description = "weekly",
                Type = NotificationType.EventReminder,
                OrganizationId = orgId,
                Sources = new Sources(),
                NotificationUsers = MapNotificationUsersFromIds(eventReaders),
                Created = DateTime.UtcNow,
                Modified = DateTime.UtcNow
            };

            _notificationDbSet.Add(newNotification);
            await _uow.SaveChangesAsync(false);
        }

        private static IList<NotificationUser> MapNotificationUsersFromIds(IEnumerable<string> userIds)
        {
            return userIds.Select(x => new NotificationUser
            {
                UserId = x,
                IsAlreadySeen = false
            }).ToList();
        }
    }
}
