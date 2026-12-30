using System.Collections.Generic;

namespace Shrooms.Premium.DataTransferObjects.Models.Inventory
{
    public class InventoryImportFileDto
    {
        public string FileName { get; set; }

        /// <summary>"categories", "fieldsets", "fields", "models" or "assets"; null when the columns match none of them.</summary>
        public string Type { get; set; }

        public int Created { get; set; }

        public int Updated { get; set; }

        public int Unchanged { get; set; }

        public int Skipped { get; set; }

        /// <summary>Records of other lists the file brought along, such as models named in a fieldset.</summary>
        public IDictionary<string, int> AlsoCreated { get; set; } = new Dictionary<string, int>();

        public IList<string> IgnoredColumns { get; set; } = new List<string>();

        public IList<InventoryImportIssueDto> Issues { get; set; } = new List<InventoryImportIssueDto>();
    }
}
