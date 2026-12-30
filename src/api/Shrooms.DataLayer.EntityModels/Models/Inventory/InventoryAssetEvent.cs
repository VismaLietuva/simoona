using System;
using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryAssetEvent
    {
        public const int MaxNoteLength = 1000;

        public int Id { get; set; }

        public int AssetId { get; set; }

        public virtual InventoryAsset Asset { get; set; }

        public InventoryEventType Type { get; set; }

        public DateTime Created { get; set; }

        public string ActorId { get; set; }

        public virtual ApplicationUser Actor { get; set; }

        public string Note { get; set; }

        public InventoryAssigneeType? AssigneeType { get; set; }

        public string AssignedUserId { get; set; }

        public virtual ApplicationUser AssignedUser { get; set; }

        public int? AssignedAssetId { get; set; }

        public virtual InventoryAsset AssignedAsset { get; set; }

        public int? AssignedLocationId { get; set; }

        public virtual InventoryListEntry AssignedLocation { get; set; }

        /// <summary>The changed fields of an update, as JSON.</summary>
        public string Changes { get; set; }
    }
}
