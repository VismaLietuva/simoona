using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryFieldsetDto
    {
        public int? Id { get; set; }

        public string Name { get; set; }

        public IList<int> FieldIds { get; set; }

        public int ModelCount { get; set; }
    }
}
