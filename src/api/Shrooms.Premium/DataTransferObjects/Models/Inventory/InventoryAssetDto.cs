using System;
using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssetDto : InventoryAssetRowDto
    {
        public string ModelNumber { get; set; }

        public InventoryOptionDto Manufacturer { get; set; }

        public string SupportUrl { get; set; }

        public InventoryOptionDto Company { get; set; }

        public InventoryOptionDto DefaultLocation { get; set; }

        public string LocationAddress { get; set; }

        public string Notes { get; set; }

        public bool IsRequestable { get; set; }

        public string OrderNumber { get; set; }

        public double? PurchaseCost { get; set; }

        public double? CurrentValue { get; set; }

        public InventoryOptionDto Supplier { get; set; }

        public DateOnly? EolDate { get; set; }

        public int? WarrantyMonths { get; set; }

        public int? DepreciationMonths { get; set; }

        public DateOnly? FullyDepreciated { get; set; }

        public DateTime? CheckedOutAt { get; set; }

        public DateOnly? ExpectedCheckin { get; set; }

        public DateTime Created { get; set; }

        public DateTime Modified { get; set; }

        public int CheckoutCount { get; set; }

        public int CheckinCount { get; set; }

        public IList<InventoryFieldValueDto> Values { get; set; }

        public IList<InventoryAssetRowDto> AssignedAssets { get; set; }
    }
}
