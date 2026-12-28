using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <summary>
    /// Deleting a user used to leave their desk and upcoming bookings behind. The map hides both, so the desk looked
    /// free while every booking was refused.
    /// </summary>
    public partial class ReleaseSeatsOfDeletedUsers : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE [release]
FROM [dbo].[SeatReleases] [release]
INNER JOIN [dbo].[Seats] [seat] ON [seat].[Id] = [release].[SeatId]
INNER JOIN [dbo].[AspNetUsers] [owner] ON [owner].[Id] = [seat].[OwnerId]
WHERE [owner].[IsDeleted] = 1;

UPDATE [seat]
SET [OwnerId] = NULL
FROM [dbo].[Seats] [seat]
INNER JOIN [dbo].[AspNetUsers] [owner] ON [owner].[Id] = [seat].[OwnerId]
WHERE [owner].[IsDeleted] = 1;

DELETE [reservation]
FROM [dbo].[SeatReservations] [reservation]
INNER JOIN [dbo].[AspNetUsers] [holder] ON [holder].[Id] = [reservation].[ApplicationUserId]
WHERE [holder].[IsDeleted] = 1 AND [reservation].[Day] >= CAST(SYSUTCDATETIME() AT TIME ZONE 'UTC' AT TIME ZONE 'FLE Standard Time' AS date);");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Which deleted user held which desk is not kept.
        }
    }
}
