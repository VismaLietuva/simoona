using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryAssetEntityConfig : IEntityTypeConfiguration<InventoryAsset>
    {
        public void Configure(EntityTypeBuilder<InventoryAsset> builder)
        {
            builder.ToTable("InventoryAssets");

            builder.HasQueryFilter(e => !e.IsDeleted);

            builder.Property(x => x.AssetTag).IsRequired().HasMaxLength(InventoryAsset.MaxTagLength);
            builder.Property(x => x.Serial).HasMaxLength(InventoryAsset.MaxSerialLength);
            builder.Property(x => x.OrderNumber).HasMaxLength(InventoryAsset.MaxOrderNumberLength);
            builder.Property(x => x.Notes).HasMaxLength(InventoryAsset.MaxNotesLength);
            builder.Property(x => x.PictureId).HasMaxLength(200);
            builder.Property(x => x.PurchaseCost).HasPrecision(18, 2);
            builder.Property(x => x.CheckedOutAt).HasColumnType("datetime2");
            builder.Property(x => x.Created).HasColumnType("datetime2");

            // Two managers changing one asset at once: the second save fails instead of overwriting the first.
            builder.Property(x => x.Modified).HasColumnType("datetime2").IsConcurrencyToken();

            builder.HasIndex(x => new { x.OrganizationId, x.AssetTag })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0")
                .HasDatabaseName("IX_InventoryAssets_OrganizationId_AssetTag");

            builder.HasIndex(x => new { x.OrganizationId, x.Serial })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0 AND [Serial] IS NOT NULL")
                .HasDatabaseName("IX_InventoryAssets_OrganizationId_Serial");

            builder.HasOne(x => x.Organization)
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Model)
                .WithMany()
                .HasForeignKey(x => x.ModelId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Status)
                .WithMany()
                .HasForeignKey(x => x.StatusId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Location)
                .WithMany()
                .HasForeignKey(x => x.LocationId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.DefaultLocation)
                .WithMany()
                .HasForeignKey(x => x.DefaultLocationId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Supplier)
                .WithMany()
                .HasForeignKey(x => x.SupplierId)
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
