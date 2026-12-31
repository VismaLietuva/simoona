using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryCheckInDto
    {
        public IList<int> AssetIds { get; set; }

        public int? StatusId { get; set; }

        public int? LocationId { get; set; }

        public string Note { get; set; }
    }
}
