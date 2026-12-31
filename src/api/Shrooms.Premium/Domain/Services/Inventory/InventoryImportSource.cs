using System.IO;

namespace Shrooms.Premium.Domain.Services.Inventory
{
    public record InventoryImportSource(string FileName, Stream Content);
}
