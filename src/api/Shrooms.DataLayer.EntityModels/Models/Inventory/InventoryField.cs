using Shrooms.Contracts.Enums;

namespace Shrooms.DataLayer.EntityModels.Models.Inventory
{
    public class InventoryField : SoftDeletableModelWithOrg
    {
        public const int MaxNameLength = 100;
        public const int MaxHelpTextLength = 300;

        public string Name { get; set; }

        public string HelpText { get; set; }

        public InventoryFieldElement Element { get; set; }

        /// <summary>The choices of a list or checkbox field, one per line.</summary>
        public string Options { get; set; }
    }
}
