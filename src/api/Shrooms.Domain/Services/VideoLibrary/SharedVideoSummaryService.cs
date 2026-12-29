using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Shrooms.Contracts.Constants;
using Shrooms.Contracts.DAL;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;
using Shrooms.DataLayer.EntityModels.Models.VideoLibrary;
using Shrooms.Domain.Services.Permissions;

namespace Shrooms.Domain.Services.VideoLibrary
{
    // The shared-video cards of a feed page in one query. The soft-delete filter on
    // VideoLibraryItem drops removed videos, so their posts fall back to a plain link.
    public class SharedVideoSummaryService : ISharedVideoSummaryService
    {
        private readonly IPermissionService _permissionService;
        private readonly DbSet<VideoLibraryItem> _videosDbSet;

        public SharedVideoSummaryService(IUnitOfWork2 uow, IPermissionService permissionService)
        {
            _permissionService = permissionService;
            _videosDbSet = uow.GetDbSet<VideoLibraryItem>();
        }

        public async Task<IReadOnlyDictionary<int, SharedVideoSummaryDto>> GetSummariesAsync(
            IReadOnlyCollection<int> videoIds,
            UserAndOrganizationDto userOrg,
            CancellationToken cancellationToken = default)
        {
            var empty = new Dictionary<int, SharedVideoSummaryDto>();

            if (videoIds.Count == 0)
            {
                return empty;
            }

            // The same permissions as VideoLibrary/List: without them the viewer could not open the library either.
            if (!await CanOpenLibraryAsync(userOrg, cancellationToken))
            {
                return empty;
            }

            var ids = videoIds.Distinct().ToList();

            return await _videosDbSet
                .AsNoTracking()
                .Where(v => v.OrganizationId == userOrg.OrganizationId && ids.Contains(v.Id))
                .Select(v => new SharedVideoSummaryDto
                {
                    Id = v.Id,
                    Title = v.Title,
                    Url = v.Url,
                    Description = v.Description,
                    PictureId = v.PictureId,
                    VideoTypeId = v.VideoTypeId,
                    VideoTypeTitle = v.VideoType == null ? null : v.VideoType.Title,
                    RecordedOn = v.RecordedOn
                })
                .ToDictionaryAsync(v => v.Id, cancellationToken);
        }

        private async Task<bool> CanOpenLibraryAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken)
        {
            return await _permissionService.UserHasPermissionAsync(userOrg, BasicPermissions.VideoLibrary, cancellationToken) ||
                   await _permissionService.UserHasPermissionAsync(userOrg, AdministrationPermissions.VideoLibrary, cancellationToken);
        }
    }
}
