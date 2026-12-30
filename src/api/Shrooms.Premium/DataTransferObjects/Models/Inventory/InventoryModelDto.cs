namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryModelDto
    {
        public int? Id { get; set; }

        public string Name { get; set; }

        public string ModelNumber { get; set; }

        public int? CategoryId { get; set; }

        public int? ManufacturerId { get; set; }

        public int? FieldsetId { get; set; }

        public int? DepreciationMonths { get; set; }

        public int AssetCount { get; set; }
    }
}
