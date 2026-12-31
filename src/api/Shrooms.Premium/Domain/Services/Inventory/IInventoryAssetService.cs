using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;
using X.PagedList;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public interface IInventoryAssetService
    {
        Task<IPagedList<InventoryAssetRowDto>> GetPageAsync(InventoryAssetArgsDto args, CancellationToken cancellationToken = default);

        Task<IList<InventoryMyAssetDto>> GetMineAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<int> GetMyPendingCountAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<InventoryAssetDto> GetAsync(int id, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<IList<InventoryEventDto>> GetHistoryAsync(int id, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<IList<InventoryOptionDto>> SearchAsync(string search, UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<string> GetNextTagAsync(UserAndOrganizationDto userOrg, CancellationToken cancellationToken = default);

        Task<FileExportDto> ExportAsync(InventoryAssetArgsDto args, CancellationToken cancellationToken = default);

        Task<int> CreateAsync(InventoryAssetInputDto input, UserAndOrganizationDto userOrg);

        Task UpdateAsync(int id, InventoryAssetInputDto input, UserAndOrganizationDto userOrg);

        Task DeleteAsync(int id, UserAndOrganizationDto userOrg);

        Task CheckOutAsync(InventoryCheckOutDto input, UserAndOrganizationDto userOrg);

        Task ConfirmAsync(int id, UserAndOrganizationDto userOrg);

        Task CheckInAsync(InventoryCheckInDto input, UserAndOrganizationDto userOrg);

        Task AddNoteAsync(int id, string note, UserAndOrganizationDto userOrg);
    }
}
