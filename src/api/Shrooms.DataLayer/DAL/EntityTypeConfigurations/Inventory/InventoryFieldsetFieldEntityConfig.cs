using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Inventory;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations.Inventory
{
    internal class InventoryFieldsetFieldEntityConfig : IEntityTypeConfiguration<InventoryFieldsetField>
    {
        public void Configure(EntityTypeBuilder<InventoryFieldsetField> builder)
        {
            builder.ToTable("InventoryFieldsetFields");

            builder.HasKey(x => new { x.FieldsetId, x.FieldId });

            builder.HasQueryFilter(x => !x.Fieldset.IsDeleted && !x.Field.IsDeleted);

            builder.HasOne(x => x.Fieldset)
                .WithMany(x => x.Fields)
                .HasForeignKey(x => x.FieldsetId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.Field)
                .WithMany()
                .HasForeignKey(x => x.FieldId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
