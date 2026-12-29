using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <summary>
    /// Where the kudos celebration ("while you were away") left off, per user. It was a
    /// cookie, so every browser celebrated the same kudos again and a new browser started
    /// over. The column starts empty: a user's first visit sets it without showing anything,
    /// the same way a browser without the cookie did.
    /// </summary>
    public partial class AddUserSettingsKudosCelebratedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "KudosCelebratedAt",
                table: "UserSettings",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KudosCelebratedAt",
                table: "UserSettings");
        }
    }
}
