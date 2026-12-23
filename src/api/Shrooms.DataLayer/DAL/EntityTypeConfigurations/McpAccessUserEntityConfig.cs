using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations
{
    internal class McpAccessUserEntityConfig : IEntityTypeConfiguration<McpAccessUser>
    {
        public void Configure(EntityTypeBuilder<McpAccessUser> builder)
        {
            builder.ToTable("McpAccessUsers");

            builder.Property(x => x.UserId).IsRequired();
            builder.Property(x => x.Created).HasColumnType("datetime2");
            builder.Property(x => x.Modified).HasColumnType("datetime2");

            // Every personal-access-token request checks this pair.
            builder.HasIndex(x => new { x.OrganizationId, x.UserId })
                .IsUnique()
                .HasDatabaseName("IX_McpAccessUsers_OrganizationId_UserId");

            builder.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Organization)
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
