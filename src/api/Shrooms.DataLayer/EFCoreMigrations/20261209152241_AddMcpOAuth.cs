using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <inheritdoc />
    public partial class AddMcpOAuth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthorizationCodeId",
                table: "PersonalAccessTokens",
                type: "char(64)",
                unicode: false,
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientKey",
                table: "PersonalAccessTokens",
                type: "char(64)",
                unicode: false,
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "PersonalAccessTokens",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "PreviousRefreshTokenHash",
                table: "PersonalAccessTokens",
                type: "char(64)",
                unicode: false,
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RefreshExpiresAt",
                table: "PersonalAccessTokens",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefreshTokenHash",
                table: "PersonalAccessTokens",
                type: "char(64)",
                unicode: false,
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonalAccessTokens_AuthorizationCodeId",
                table: "PersonalAccessTokens",
                column: "AuthorizationCodeId",
                unique: true,
                filter: "[AuthorizationCodeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonalAccessTokens_PreviousRefreshTokenHash",
                table: "PersonalAccessTokens",
                column: "PreviousRefreshTokenHash",
                filter: "[PreviousRefreshTokenHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonalAccessTokens_RefreshTokenHash",
                table: "PersonalAccessTokens",
                column: "RefreshTokenHash",
                unique: true,
                filter: "[RefreshTokenHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PersonalAccessTokens_AuthorizationCodeId",
                table: "PersonalAccessTokens");

            migrationBuilder.DropIndex(
                name: "IX_PersonalAccessTokens_PreviousRefreshTokenHash",
                table: "PersonalAccessTokens");

            migrationBuilder.DropIndex(
                name: "IX_PersonalAccessTokens_RefreshTokenHash",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "AuthorizationCodeId",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "ClientKey",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "PreviousRefreshTokenHash",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "RefreshExpiresAt",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "RefreshTokenHash",
                table: "PersonalAccessTokens");
        }
    }
}
