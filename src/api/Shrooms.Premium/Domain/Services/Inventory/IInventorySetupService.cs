using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public interface IInventorySetupService
    {
        Task<InventorySetupDto> GetAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<int> SaveEntryAsync(InventoryListEntryDto input, UserAndOrganizationDto userOrg);

        Task DeleteEntryAsync(int id, UserAndOrganizationDto userOrg);

        Task<int> SaveStatusAsync(InventoryStatusInputDto input, UserAndOrganizationDto userOrg);

        Task DeleteStatusAsync(int id, UserAndOrganizationDto userOrg);

        Task<int> SaveFieldAsync(InventoryFieldDto input, UserAndOrganizationDto userOrg);

        Task DeleteFieldAsync(int id, UserAndOrganizationDto userOrg);

        Task<int> SaveFieldsetAsync(InventoryFieldsetDto input, UserAndOrganizationDto userOrg);

        Task DeleteFieldsetAsync(int id, UserAndOrganizationDto userOrg);

        Task<int> SaveModelAsync(InventoryModelDto input, UserAndOrganizationDto userOrg);

        Task DeleteModelAsync(int id, UserAndOrganizationDto userOrg);
    }
}
