using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryAssetEventEntityConfig : IEntityTypeConfiguration<InventoryAssetEvent>
    {
        public void Configure(EntityTypeBuilder<InventoryAssetEvent> builder)
        {
            builder.ToTable("InventoryAssetEvents");

            builder.HasQueryFilter(x => !x.Asset.IsDeleted);

            builder.Property(x => x.Created).HasColumnType("datetime2");
            builder.Property(x => x.Note).HasMaxLength(InventoryAssetEvent.MaxNoteLength);

            builder.HasIndex(x => new { x.AssetId, x.Created })
                .HasDatabaseName("IX_InventoryAssetEvents_AssetId_Created");

            builder.HasOne(x => x.Asset)
                .WithMany(x => x.Events)
                .HasForeignKey(x => x.AssetId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.Actor)
                .WithMany()
                .HasForeignKey(x => x.ActorId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.AssignedUser)
                .WithMany()
                .HasForeignKey(x => x.AssignedUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.AssignedAsset)
                .WithMany()
                .HasForeignKey(x => x.AssignedAssetId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.AssignedLocation)
                .WithMany()
                .HasForeignKey(x => x.AssignedLocationId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
