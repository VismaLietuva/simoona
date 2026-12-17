using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <inheritdoc />
    public partial class AddNotificationUsersUserSeenIndex : Migration
    {
        // Every tenant database predating InitialBaseline was restored from the EF6 schema, where
        // the single-column index is called IX_UserId rather than the IX_NotificationUsers_UserId
        // that EF Core scaffolds. A plain DropIndex fails with error 3701 on those, so both steps
        // below are written as guarded SQL, the same way AddWallsOrganizationTypeIndex does it:
        // they locate the redundant index by shape instead of by name and do nothing when it is
        // already gone.
        private const string CompositeIndexName = "IX_NotificationUsers_UserId_IsAlreadySeen";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Create the replacement first. The composite leads with UserId, so it serves every
            // seek the single-column index served; dropping first would leave the table with no
            // index on UserId while the new one builds.
            migrationBuilder.Sql($@"
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificationUsers') AND name = N'{CompositeIndexName}')
BEGIN
    CREATE NONCLUSTERED INDEX [{CompositeIndexName}] ON [dbo].[NotificationUsers] ([UserId], [IsAlreadySeen]);
END
");

            migrationBuilder.Sql(DropRedundantUserIdIndexSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restore a single-column index before removing the composite one currently covering
            // those seeks. It comes back under the name EF Core expects, not the EF6 name, because
            // that is what the model describes once this migration is rolled back.
            migrationBuilder.Sql(@"
IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.NotificationUsers')
      AND i.type = 2
      AND i.is_unique = 0
      AND i.is_primary_key = 0
      AND i.is_unique_constraint = 0
      AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id) = 1
      AND EXISTS (
          SELECT 1
          FROM sys.index_columns ic
          JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
          WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND c.name = N'UserId')
)
BEGIN
    CREATE NONCLUSTERED INDEX [IX_NotificationUsers_UserId] ON [dbo].[NotificationUsers] ([UserId]);
END
");

            migrationBuilder.Sql($@"
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificationUsers') AND name = N'{CompositeIndexName}')
BEGIN
    DROP INDEX [{CompositeIndexName}] ON [dbo].[NotificationUsers];
END
");
        }

        // Matches a nonclustered, non-unique index on NotificationUsers whose single column is
        // UserId and which carries no included columns. The composite index created above has two
        // key columns, so it can never match.
        private const string DropRedundantUserIdIndexSql = @"
DECLARE @redundantIndex sysname = (
    SELECT TOP 1 i.name
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.NotificationUsers')
      AND i.type = 2
      AND i.is_unique = 0
      AND i.is_primary_key = 0
      AND i.is_unique_constraint = 0
      AND i.has_filter = 0
      AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id) = 1
      AND EXISTS (
          SELECT 1
          FROM sys.index_columns ic
          JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
          WHERE ic.object_id = i.object_id
            AND ic.index_id = i.index_id
            AND ic.is_included_column = 0
            AND c.name = N'UserId')
    ORDER BY i.name);

IF @redundantIndex IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'DROP INDEX ' + QUOTENAME(@redundantIndex) + N' ON [dbo].[NotificationUsers];';
    EXEC sp_executesql @sql;
END
";
    }
}
