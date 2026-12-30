using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryStatus : SoftDeletableModelWithOrg
    {
        public const int MaxNameLength = 100;

        public string Name { get; set; }

        public InventoryStatusType Type { get; set; }
    }
}
