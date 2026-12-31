using System.Collections.Generic;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public record InventoryTableRow(int Number, IReadOnlyList<string> Cells);
}
