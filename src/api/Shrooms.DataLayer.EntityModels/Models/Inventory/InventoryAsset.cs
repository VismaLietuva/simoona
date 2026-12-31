using System;
using System.Collections.Generic;
using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryAsset : SoftDeletableModelWithOrg
    {
        public const int MaxTagLength = 100;
        public const int MaxSerialLength = 150;
        public const int MaxOrderNumberLength = 100;
        public const int MaxNotesLength = 4000;
        public const int MaxMonths = 240;

        public string AssetTag { get; set; }

        public string Serial { get; set; }

        public int ModelId { get; set; }

        public virtual InventoryModel Model { get; set; }

        public int StatusId { get; set; }

        public virtual InventoryStatus Status { get; set; }

        public int? LocationId { get; set; }

        public virtual InventoryListEntry Location { get; set; }

        public int? DefaultLocationId { get; set; }

        public virtual InventoryListEntry DefaultLocation { get; set; }

        public string Notes { get; set; }

        public bool IsRequestable { get; set; }

        public string PictureId { get; set; }

        public string OrderNumber { get; set; }

        public DateOnly? PurchaseDate { get; set; }

        public decimal? PurchaseCost { get; set; }

        public int? SupplierId { get; set; }

        public virtual InventoryListEntry Supplier { get; set; }

        public DateOnly? EolDate { get; set; }

        public int? WarrantyMonths { get; set; }

        /// <summary>Purchase date plus warranty, stored so the list can sort and filter by it.</summary>
        public DateOnly? WarrantyExpires { get; set; }

        public InventoryAssigneeType? AssigneeType { get; set; }

        public string AssignedUserId { get; set; }

        public virtual ApplicationUser AssignedUser { get; set; }

        public int? AssignedAssetId { get; set; }

        public virtual InventoryAsset AssignedAsset { get; set; }

        public int? AssignedLocationId { get; set; }

        public virtual InventoryListEntry AssignedLocation { get; set; }

        public DateTime? CheckedOutAt { get; set; }

        /// <summary>Handed to a person who hasn't confirmed it yet. Until then it is pending, not deployed.</summary>
        public bool AwaitsConfirmation { get; set; }

        public virtual ICollection<InventoryAssetValue> Values { get; set; } = new List<InventoryAssetValue>();

        public virtual ICollection<InventoryAssetEvent> Events { get; set; } = new List<InventoryAssetEvent>();
    }
}
