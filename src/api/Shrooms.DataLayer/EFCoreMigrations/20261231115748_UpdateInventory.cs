using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <inheritdoc />
    public partial class UpdateInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_InventoryAssets_InventoryListEntries_CompanyId",
                table: "InventoryAssets");

            migrationBuilder.DropIndex(
                name: "IX_InventoryAssets_CompanyId",
                table: "InventoryAssets");

            migrationBuilder.DropColumn(
                name: "CompanyId",
                table: "InventoryAssets");

            // Kind 2 was the company list, which no longer exists.
            migrationBuilder.Sql("DELETE FROM [InventoryListEntries] WHERE [Kind] = 2;");

            migrationBuilder.DropColumn(
                name: "ExpectedCheckin",
                table: "InventoryAssets");

            migrationBuilder.AddColumn<bool>(
                name: "AwaitsConfirmation",
                table: "InventoryAssets",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AwaitsConfirmation",
                table: "InventoryAssets");

            migrationBuilder.AddColumn<int>(
                name: "CompanyId",
                table: "InventoryAssets",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpectedCheckin",
                table: "InventoryAssets",
                type: "date",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_CompanyId",
                table: "InventoryAssets",
                column: "CompanyId");

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryAssets_InventoryListEntries_CompanyId",
                table: "InventoryAssets",
                column: "CompanyId",
                principalTable: "InventoryListEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
