using System;
using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    /// <summary>What an employee sees of an item they hold. Order details and costs stay with the managers.</summary>
    public class InventoryMyAssetDto
    {
        public int Id { get; set; }

        public string AssetTag { get; set; }

        public string Serial { get; set; }

        public string PictureId { get; set; }

        public string ModelName { get; set; }

        public string CategoryName { get; set; }

        public string ManufacturerName { get; set; }

        public DateTime? CheckedOutAt { get; set; }

        public DateOnly? ExpectedCheckin { get; set; }

        public DateOnly? WarrantyExpires { get; set; }

        public IList<InventoryFieldValueDto> Values { get; set; }
    }
}
