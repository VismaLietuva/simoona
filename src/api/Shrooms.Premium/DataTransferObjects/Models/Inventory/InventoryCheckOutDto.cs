using System;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryCheckOutDto
    {
        public InventoryAssigneeInputDto Assignee { get; set; }

        public int? StatusId { get; set; }

        public DateOnly? ExpectedCheckin { get; set; }

        public string Note { get; set; }
    }
}
