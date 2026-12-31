using System.Threading.Tasks;
using Shrooms.Contracts.DataTransferObjects;
using Shrooms.Premium.DataTransferObjects.Models.Inventory;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public interface IInventoryImportService
    {
        /// <summary>
        /// Reads Snipe-IT's Custom Asset Report. A preview does the whole import and rolls it back, so its numbers are the real ones.
        /// </summary>
        /// <param name="file">The report as CSV or Excel.</param>
        /// <param name="updateExisting">Overwrite assets that already exist; otherwise they stay as they are.</param>
        /// <param name="isPreview">Report what would happen without saving.</param>
        /// <param name="userOrg">The manager who imports.</param>
        Task<InventoryImportResultDto> ImportAsync(InventoryImportSource file, bool updateExisting, bool isPreview, UserAndOrganizationDto userOrg);
    }
}
