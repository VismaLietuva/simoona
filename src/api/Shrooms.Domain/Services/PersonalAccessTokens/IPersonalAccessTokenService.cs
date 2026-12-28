using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.PersonalAccessTokens;

namespace Shrooms.Domain.Services.PersonalAccessTokens
{
    public interface IPersonalAccessTokenService
    {
        Task<IEnumerable<PersonalAccessTokenDto>> GetAllAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<CreatedPersonalAccessTokenDto> CreateAsync(NewPersonalAccessTokenDto input, string tenantKey, UserAndOrganizationDto userOrg);

        Task RevokeAsync(int id, UserAndOrganizationDto userOrg);

        /// <summary>Revokes every token and app connection the user has.</summary>
        Task RevokeAllAsync(UserAndOrganizationDto userOrg);

        /// <summary>
        /// The owner of a usable token, or null when the token is unknown, revoked or expired, the owner
        /// is deleted, locked out or unconfirmed, or the owner is no longer on the organization's MCP access list.
        /// Must run against the token's own tenant database.
        /// </summary>
        Task<PersonalAccessTokenOwner> AuthenticateAsync(string token, CancellationToken cancellationToken = default);
    }
}
