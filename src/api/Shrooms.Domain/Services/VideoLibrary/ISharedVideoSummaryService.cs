using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Wall.Posts;

namespace Shrooms.Domain.Services.VideoLibrary
{
    public interface ISharedVideoSummaryService
    {
        // Videos that were removed, belong to another organization, or that the viewer may not
        // open (no video library permission) are left out of the result.
        Task<IReadOnlyDictionary<int, SharedVideoSummaryDto>> GetSummariesAsync(
            IReadOnlyCollection<int> videoIds,
            UserAndOrganizationDto userOrg,
            CancellationToken cancellationToken = default);
    }
}
