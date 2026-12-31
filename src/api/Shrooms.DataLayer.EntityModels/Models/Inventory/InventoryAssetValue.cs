namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryAssetValue
    {
        public const int MaxValueLength = 1000;

        public int AssetId { get; set; }

        public virtual InventoryAsset Asset { get; set; }

        public int FieldId { get; set; }

        public virtual InventoryField Field { get; set; }

        public string Value { get; set; }
    }
}
