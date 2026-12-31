using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryImportResultDto
    {
        /// <summary>False for a preview, and when the file could not be read.</summary>
        public bool IsSaved { get; set; }

        /// <summary>"unreadableFile" or "unknownFile" when nothing could be imported; otherwise null.</summary>
        public string Error { get; set; }

        public int Created { get; set; }

        public int Updated { get; set; }

        public int Unchanged { get; set; }

        public int Skipped { get; set; }

        /// <summary>Records of other lists the report brought along, such as models and locations.</summary>
        public IDictionary<string, int> AlsoCreated { get; set; } = new Dictionary<string, int>();

        public IList<string> IgnoredColumns { get; set; } = new List<string>();

        public IList<InventoryImportIssueDto> Issues { get; set; } = new List<InventoryImportIssueDto>();
    }
}
