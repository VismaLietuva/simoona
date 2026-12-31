using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventorySetupDto
    {
        public IList<InventoryListEntryDto> Entries { get; set; }

        public IList<InventoryStatusDto> Statuses { get; set; }

        public IList<InventoryFieldDto> Fields { get; set; }

        public IList<InventoryFieldsetDto> Fieldsets { get; set; }

        public IList<InventoryModelDto> Models { get; set; }
    }
}
