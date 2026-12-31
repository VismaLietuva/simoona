namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryImportIssueDto
    {
        public int? Row { get; set; }

        /// <summary>A key the web app translates, for example "serialTaken".</summary>
        public string Code { get; set; }

        public string Value { get; set; }

        /// <summary>How many assets it is about.</summary>
        public int Count { get; set; } = 1;

        /// <summary>True when the row was left out because of it.</summary>
        public bool IsError { get; set; }
    }
}
