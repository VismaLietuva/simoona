namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryModel : SoftDeletableModelWithOrg
    {
        public const int MaxNameLength = 150;
        public const int MaxModelNumberLength = 100;

        public string Name { get; set; }

        public string ModelNumber { get; set; }

        public int? CategoryId { get; set; }

        public virtual InventoryListEntry Category { get; set; }

        public int? ManufacturerId { get; set; }

        public virtual InventoryListEntry Manufacturer { get; set; }

        public int? FieldsetId { get; set; }

        public virtual InventoryFieldset Fieldset { get; set; }

        public int? DepreciationMonths { get; set; }
    }
}
