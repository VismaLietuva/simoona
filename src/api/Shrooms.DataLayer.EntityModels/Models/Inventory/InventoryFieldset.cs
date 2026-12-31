using System.Collections.Generic;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryFieldset : SoftDeletableModelWithOrg
    {
        public const int MaxNameLength = 100;

        public string Name { get; set; }

        public virtual ICollection<InventoryFieldsetField> Fields { get; set; } = new List<InventoryFieldsetField>();
    }
}
