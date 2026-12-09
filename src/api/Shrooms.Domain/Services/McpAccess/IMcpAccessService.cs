using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.McpAccess;

namespace Shrooms.Domain.Services.McpAccess
{
    public interface IMcpAccessService
    {
        Task<IEnumerable<McpAccessUserDto>> GetUsersAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        /// <summary>Allows the user to use the MCP server. Does nothing when they already may.</summary>
        Task GrantAsync(string userId, UserAndOrganizationDto userOrg);

        /// <summary>Takes the access away and revokes every token the user still has.</summary>
        Task RemoveAsync(string userId, UserAndOrganizationDto userOrg);

        Task<bool> HasAccessAsync(UserAndOrganizationDto user, CancellationToken cancellationToken = default);
    }
}
