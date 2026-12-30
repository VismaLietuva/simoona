using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryImportResultDto
    {
        /// <summary>False for a preview, and when a file could not be read.</summary>
        public bool IsSaved { get; set; }

        public IList<InventoryImportFileDto> Files { get; set; } = new List<InventoryImportFileDto>();
    }
}
