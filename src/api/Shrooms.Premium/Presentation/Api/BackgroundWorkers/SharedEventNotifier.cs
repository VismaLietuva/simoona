using System;
using System.Linq;
using System.Threading.Tasks;
using MapsterMapper;
using Microsoft.AspNetCore.SignalR;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Events;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Contracts.ViewModels.Notifications;
using Shrooms.Domain.Services.Notifications;
using Shrooms.Domain.Services.Wall;
using Shrooms.Premium.Domain.Services.Email.Event;
using Shrooms.Premium.Domain.Services.Events;
using Shrooms.Presentation.Common.Hubs;

namespace Shrooms.Premium.Presentation.Api.BackgroundWorkers
{
    public class SharedEventNotifier : IBackgroundWorker
    {
        private readonly IMapper _mapper;
        private readonly IWallService _wallService;
        private readonly INotificationService _notificationService;
        private readonly IEventNotificationService _eventNotificationService;
        private readonly IEventService _eventService;
        private readonly IHubContext<NotificationHub> _hubContext;

        public SharedEventNotifier(
            IMapper mapper,
            IWallService wallService,
            INotificationService notificationService,
            IEventNotificationService eventNotificationService,
            IEventService eventService,
            IHubContext<NotificationHub> hubContext)
        {
            _mapper = mapper;
            _wallService = wallService;
            _notificationService = notificationService;
            _eventNotificationService = eventNotificationService;
            _eventService = eventService;
            _hubContext = hubContext;
        }

        public async Task NotifyAsync(NewlyCreatedPostDto createdPost, UserAndOrganizationHubDto userHubDto)
        {
            var wallMembers = await _wallService.GetWallMembersWithEnabledEmailNotificationsAsync(createdPost.WallId, userHubDto.OrganizationId);
            var eventDetails = await _eventService.GetSharedEventDetailsAsync(Guid.Parse(createdPost.SharedEventId), userHubDto.OrganizationId);
            var shareEventEmailDto = new SharedEventEmailDto
            {
                CreatedPost = createdPost,
                Receivers = wallMembers,
                Details = eventDetails
            };
            await _eventNotificationService.NotifySharedEventAsync(shareEventEmailDto, userHubDto);

            var wallMemberIds = wallMembers.Select(member => member.Id).ToList();
            var notificationDto = await _notificationService.CreateForPostAsync(userHubDto, createdPost, createdPost.WallId, wallMemberIds);
            var notificationViewModel = _mapper.Map<NotificationViewModel>(notificationDto);
            await NotificationHub.SendNotificationToParticularUsersAsync(_hubContext, notificationViewModel, userHubDto, wallMemberIds);
            await NotificationHub.SendWallNotificationAsync(_hubContext, createdPost.WallId, wallMemberIds, createdPost.WallType, userHubDto);
        }
    }
}
