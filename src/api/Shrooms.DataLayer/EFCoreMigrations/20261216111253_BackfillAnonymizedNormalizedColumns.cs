using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <summary>
    /// Anonymisation used to replace Email and UserName but leave NormalizedEmail and NormalizedUserName holding the
    /// original address. That kept the address in the database and, since email changes check soft-deleted users too,
    /// made it impossible to give the address to anyone else. Anonymised values are random GUIDs, so UPPER matches the
    /// normalizer.
    /// </summary>
    public partial class BackfillAnonymizedNormalizedColumns : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE [dbo].[AspNetUsers]
SET [NormalizedEmail] = UPPER([Email]), [NormalizedUserName] = UPPER([UserName])
WHERE [IsAnonymized] = 1");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original addresses are gone by design.
        }
    }
}
