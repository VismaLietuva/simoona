using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryCheckOutDto
    {
        public IList<int> AssetIds { get; set; }

        public InventoryAssigneeInputDto Assignee { get; set; }

        public int? StatusId { get; set; }

        public string Note { get; set; }
    }
}
