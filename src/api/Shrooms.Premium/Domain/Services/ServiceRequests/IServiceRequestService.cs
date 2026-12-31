using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.Enums;
using Shrooms.Premium.DataTransferObjects.Models.ServiceRequest;

namespace Shrooms.Premium.Domain.Services.ServiceRequests
{
    public interface IServiceRequestService
    {
        Task CreateCommentAsync(ServiceRequestCommentDto comment, UserAndOrganizationDto userAndOrganizationDto);

        Task CreateNewServiceRequestAsync(ServiceRequestDto newServiceRequestDto, UserAndOrganizationDto userAndOrganizationDto);

        Task UpdateServiceRequestAsync(ServiceRequestDto serviceRequestDto, UserAndOrganizationDto userAndOrganizationDto);

        Task<IEnumerable<ServiceRequestCategoryDto>> GetCategoriesAsync(CancellationToken cancellationToken = default);

        Task<int> GetTeamPendingCountAsync(UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default);

        Task<int[]> GetIdsNeedingMyApprovalAsync(IEnumerable<int> requestIds, UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default);

        Task<bool> CanDecideAsCoachAsync(int requestId, UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default);

        Task SetCoachDecisionAsync(int requestId, ServiceRequestCoachDecision decision, UserAndOrganizationDto userAndOrganizationDto);

        Task CreateCategoryAsync(ServiceRequestCategoryDto category, string userId);

        Task<ServiceRequestCategoryDto> GetCategoryAsync(int categoryId);

        Task EditCategoryAsync(ServiceRequestCategoryDto modelDto, string userId);

        Task DeleteCategoryAsync(int categoryId, string userId);

        Task MoveRequestToDoneAsync(int requestId, UserAndOrganizationDto userAndOrganizationDto);

        /// <summary>
        /// How many of the requests the caller can see are still open or in progress:
        /// every request for an administrator, and for everyone else their own requests,
        /// the ones in categories they are assigned to and their reports' Additional Hardware requests.
        /// </summary>
        Task<int> GetPendingCountAsync(UserAndOrganizationDto userAndOrganizationDto, CancellationToken cancellationToken = default);
    }
}
