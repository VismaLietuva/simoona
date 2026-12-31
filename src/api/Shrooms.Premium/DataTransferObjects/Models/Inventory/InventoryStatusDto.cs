using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryStatusDto
    {
        public int Id { get; set; }

        public string Name { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryStatusType Type { get; set; }

        public int AssetCount { get; set; }
    }
}
