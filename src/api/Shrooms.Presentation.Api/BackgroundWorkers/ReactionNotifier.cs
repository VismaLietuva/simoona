using JetBrains.Annotations;
using Microsoft.AspNetCore.SignalR;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall.Likes;
using Shrooms.Contracts.Infrastructure;
using Shrooms.Domain.Services.Wall;
using Shrooms.Presentation.Common.Hubs;
using System.Linq;
using System.Threading.Tasks;

namespace Shrooms.Presentation.Api.BackgroundWorkers
{
    [UsedImplicitly]
    public class ReactionNotifier : IBackgroundWorker
    {
        private readonly IWallService _wallService;
        private readonly IHubContext<NotificationHub> _hubContext;

        public ReactionNotifier(IWallService wallService, IHubContext<NotificationHub> hubContext)
        {
            _wallService = wallService;
            _hubContext = hubContext;
        }

        /// <summary>
        /// Refreshes the post for wall members who have it open. A reaction creates no bell notification or email.
        /// </summary>
        public async Task NotifyAboutReactionAsync(PostReactionChangedDto changedPost, UserAndOrganizationHubDto userHubDto)
        {
            var otherMembersIds = await _wallService.GetWallMembersIdsAsync(changedPost.WallId, userHubDto);

            // The person who reacted gets the event too: someone else's update can arrive while their
            // own reaction is still being saved, and their other tabs know nothing about it.
            var recipientIds = otherMembersIds.Append(userHubDto.UserId).ToHashSet();

            await NotificationHub.SendPostUpdatedAsync(_hubContext, changedPost.PostId, recipientIds, userHubDto);
        }
    }
}
