using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryAssetValueEntityConfig : IEntityTypeConfiguration<InventoryAssetValue>
    {
        public void Configure(EntityTypeBuilder<InventoryAssetValue> builder)
        {
            builder.ToTable("InventoryAssetValues");

            builder.HasKey(x => new { x.AssetId, x.FieldId });

            builder.HasQueryFilter(x => !x.Asset.IsDeleted && !x.Field.IsDeleted);

            builder.Property(x => x.Value).IsRequired().HasMaxLength(InventoryAssetValue.MaxValueLength);

            builder.HasOne(x => x.Asset)
                .WithMany(x => x.Values)
                .HasForeignKey(x => x.AssetId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.Field)
                .WithMany()
                .HasForeignKey(x => x.FieldId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
