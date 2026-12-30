using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Shrooms.Contracts.Enums;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryEventDto
    {
        public int Id { get; set; }

        [JsonConverter(typeof(StringEnumConverter))]
        public InventoryEventType Type { get; set; }

        public DateTime Created { get; set; }

        public string ActorName { get; set; }

        public string Note { get; set; }

        public InventoryAssigneeDto Assignee { get; set; }

        public IList<InventoryChangeDto> Changes { get; set; }
    }
}
