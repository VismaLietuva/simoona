using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryListEntryDto
    {
        public int? Id { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryListKind Kind { get; set; }

        public string Name { get; set; }

        public string Details { get; set; }

        /// <summary>Assets that use the entry, directly or through their model.</summary>
        public int AssetCount { get; set; }
    }
}
