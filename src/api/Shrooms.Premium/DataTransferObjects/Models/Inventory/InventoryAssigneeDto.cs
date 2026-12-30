using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryAssigneeDto
    {
        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryAssigneeType Type { get; set; }

        public string Id { get; set; }

        public string Name { get; set; }

        public string Email { get; set; }

        public string PictureId { get; set; }

        public bool HasLeft { get; set; }
    }
}
