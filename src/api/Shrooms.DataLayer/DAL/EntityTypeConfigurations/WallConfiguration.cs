using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Multiwall;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations
{
    internal class WallConfiguration : IEntityTypeConfiguration<Wall>
    {
        public void Configure(EntityTypeBuilder<Wall> builder)
        {
            builder.HasQueryFilter(e => !e.IsDeleted);

            builder.HasOne(x => x.Organization)
               .WithMany()
               .OnDelete(DeleteBehavior.Restrict);

            // The sidebar list and the feed's wall-id lookup read one organization's Main and
            // UserCreated walls. Event walls are most of the rows, so the index lets both skip them.
            // It starts with OrganizationId, so it also serves as the foreign key's index.
            builder.HasIndex(x => new { x.OrganizationId, x.Type })
                .IncludeProperties(x => new { x.IsHiddenFromAllWalls, x.IsDeleted });
        }
    }
}
