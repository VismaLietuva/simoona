using System;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssetRowDto
    {
        public int Id { get; set; }

        public string AssetTag { get; set; }

        public string Serial { get; set; }

        public string PictureId { get; set; }

        public InventoryOptionDto Model { get; set; }

        public InventoryOptionDto Category { get; set; }

        public InventoryStatusDto Status { get; set; }

        public InventoryAssigneeDto Assignee { get; set; }

        public bool AwaitsConfirmation { get; set; }

        public InventoryOptionDto Location { get; set; }

        public DateOnly? PurchaseDate { get; set; }

        public DateOnly? WarrantyExpires { get; set; }
    }
}
