using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssigneeInputDto
    {
        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryAssigneeType Type { get; set; }

        public string Id { get; set; }
    }
}
