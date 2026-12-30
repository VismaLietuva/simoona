using System.Collections.Generic;
using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public interface IInventoryImportService
    {
        /// <summary>
        /// Reads Snipe-IT exports. A preview does the whole import and rolls it back, so its numbers are the real ones.
        /// </summary>
        /// <param name="files">CSV or Excel files, in any order.</param>
        /// <param name="updateExisting">Overwrite records that already exist; otherwise only their empty fields are filled in.</param>
        /// <param name="isPreview">Report what would happen without saving.</param>
        /// <param name="userOrg">The manager who imports.</param>
        Task<InventoryImportResultDto> ImportAsync(IReadOnlyList<InventoryImportSource> files, bool updateExisting, bool isPreview, UserAndOrganizationDto userOrg);
    }
}
