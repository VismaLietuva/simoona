using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryFieldDto
    {
        public int? Id { get; set; }

        public string Name { get; set; }

        public string HelpText { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryFieldElement Element { get; set; }

        public IList<string> Options { get; set; }
    }
}
