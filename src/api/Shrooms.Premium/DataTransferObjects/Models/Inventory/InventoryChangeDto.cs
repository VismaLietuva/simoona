namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryChangeDto
    {
        /// <summary>A key such as "serial", or the field's own name when <see cref="IsCustom"/> is set.</summary>
        public string Field { get; set; }

        public bool IsCustom { get; set; }

        public string From { get; set; }

        public string To { get; set; }
    }
}
