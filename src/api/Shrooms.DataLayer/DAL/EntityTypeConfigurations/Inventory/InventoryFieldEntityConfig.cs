using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryFieldEntityConfig : IEntityTypeConfiguration<InventoryField>
    {
        public void Configure(EntityTypeBuilder<InventoryField> builder)
        {
            builder.ToTable("InventoryFields");

            builder.HasQueryFilter(e => !e.IsDeleted);

            builder.Property(x => x.Name).IsRequired().HasMaxLength(InventoryField.MaxNameLength);
            builder.Property(x => x.HelpText).HasMaxLength(InventoryField.MaxHelpTextLength);
            builder.Property(x => x.Created).HasColumnType("datetime2");
            builder.Property(x => x.Modified).HasColumnType("datetime2");

            builder.HasIndex(x => new { x.OrganizationId, x.Name })
                .IsUnique()
                .HasFilter("[IsDeleted] = 0")
                .HasDatabaseName("IX_InventoryFields_OrganizationId_Name");

            builder.HasOne(x => x.Organization)
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
