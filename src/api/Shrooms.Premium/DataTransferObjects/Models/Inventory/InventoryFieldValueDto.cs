namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryFieldValueDto
    {
        public int FieldId { get; set; }

        public string Name { get; set; }

        /// <summary>One line per ticked choice when the field is a checkbox.</summary>
        public string Value { get; set; }
    }
}
