using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryListEntryEntityConfig : IEntityTypeConfiguration<InventoryListEntry>
    {
        public void Configure(EntityTypeBuilder<InventoryListEntry> builder)
        {
            builder.ToTable("InventoryListEntries");

            builder.HasQueryFilter(e => !e.IsDeleted);

            builder.Property(x => x.Name).IsRequired().HasMaxLength(InventoryListEntry.MaxNameLength);
            builder.Property(x => x.Details).HasMaxLength(InventoryListEntry.MaxDetailsLength);
            builder.Property(x => x.Created).HasColumnType("datetime2");
            builder.Property(x => x.Modified).HasColumnType("datetime2");

            builder.HasIndex(x => new { x.OrganizationId, x.Kind, x.Name })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0")
                .HasDatabaseName("IX_InventoryListEntries_OrganizationId_Kind_Name");

            builder.HasOne(x => x.Organization)
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
