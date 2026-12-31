namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryFieldsetField
    {
        public int FieldsetId { get; set; }

        public virtual InventoryFieldset Fieldset { get; set; }

        public int FieldId { get; set; }

        public virtual InventoryField Field { get; set; }

        public int Position { get; set; }
    }
}
