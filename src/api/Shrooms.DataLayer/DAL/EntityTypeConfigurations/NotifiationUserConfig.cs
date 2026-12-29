using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shrooms.DataLayer.EntityModels.Models.Notifications;

namespace Shrooms.DataLayer.DAL.EntityTypeConfigurations
{
    internal class NotifiationUserConfig : IEntityTypeConfiguration<NotificationUser>
    {
        public void Configure(EntityTypeBuilder<NotificationUser> builder)
        {
            builder.HasKey(x => new { x.NotificationId, x.UserId });

            builder.HasIndex(x => x.IsAlreadySeen)
                .HasDatabaseName("ix_notification_IsAlreadySeen");

            // The bell reads one user's rows on every page render and needs IsAlreadySeen for each.
            // With UserId alone the lookup for that flag cost more than a scan, so SQL Server read
            // the whole table. It starts with UserId, so it also serves as the foreign key's index.
            builder.HasIndex(x => new { x.UserId, x.IsAlreadySeen });
        }
    }
}
