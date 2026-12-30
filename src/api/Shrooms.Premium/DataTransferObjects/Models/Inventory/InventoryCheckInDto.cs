namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryCheckInDto
    {
        public int? StatusId { get; set; }

        public int? LocationId { get; set; }

        public string Note { get; set; }
    }
}
