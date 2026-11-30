using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Contracts.DataTransferObjects.Models.Users;

namespace Shrooms.Domain.Services.UserPreferences
{
    public interface IUiPreferencesService
    {
        Task<UiPreferencesDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task SaveAsync(UiPreferencesDto preferences, UserAndOrganizationDto userOrg);
    }
}
