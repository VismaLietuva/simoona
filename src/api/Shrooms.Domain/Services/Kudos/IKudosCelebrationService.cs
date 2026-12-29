using System;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Kudos;

namespace Shrooms.Domain.Services.Kudos
{
    public interface IKudosCelebrationService
    {
        Task<KudosCelebrationDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task MarkSeenAsync(DateTime seenAt, UserAndOrganizationDto userOrg);
    }
}
