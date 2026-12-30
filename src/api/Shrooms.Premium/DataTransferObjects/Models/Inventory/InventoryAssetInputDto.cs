using System;
using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssetInputDto
    {
        public string AssetTag { get; set; }

        public string Serial { get; set; }

        public int ModelId { get; set; }

        public int StatusId { get; set; }

        public int? CompanyId { get; set; }

        public int? LocationId { get; set; }

        public int? DefaultLocationId { get; set; }

        public string Notes { get; set; }

        public bool IsRequestable { get; set; }

        public string PictureId { get; set; }

        public string OrderNumber { get; set; }

        public DateOnly? PurchaseDate { get; set; }

        public decimal? PurchaseCost { get; set; }

        public int? SupplierId { get; set; }

        public DateOnly? EolDate { get; set; }

        public int? WarrantyMonths { get; set; }

        public DateOnly? ExpectedCheckin { get; set; }

        public IList<InventoryFieldValueInputDto> Values { get; set; }

        /// <summary>Only read when the asset is created; later it changes through check-out and check-in.</summary>
        public InventoryAssigneeInputDto Assignee { get; set; }
    }
}
