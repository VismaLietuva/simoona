using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    /// <summary>A named choice on the asset forms: a category, company, manufacturer, supplier or location.</summary>
    public class InventoryListEntry : SoftDeletableModelWithOrg
    {
        public const int MaxNameLength = 150;
        public const int MaxDetailsLength = 500;

        public InventoryListKind Kind { get; set; }

        public string Name { get; set; }

        /// <summary>The address of a location, or the support page of a manufacturer, where {serial} stands for the asset's serial.</summary>
        public string Details { get; set; }
    }
}
