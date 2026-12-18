using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <inheritdoc />
    public partial class AddServiceRequestCoachDecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CoachDecision",
                table: "ServiceRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CoachDecisionAt",
                table: "ServiceRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoachDecisionById",
                table: "ServiceRequests",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_CoachDecisionById",
                table: "ServiceRequests",
                column: "CoachDecisionById");

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRequests_AspNetUsers_CoachDecisionById",
                table: "ServiceRequests",
                column: "CoachDecisionById",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRequests_AspNetUsers_CoachDecisionById",
                table: "ServiceRequests");

            migrationBuilder.DropIndex(
                name: "IX_ServiceRequests_CoachDecisionById",
                table: "ServiceRequests");

            migrationBuilder.DropColumn(
                name: "CoachDecision",
                table: "ServiceRequests");

            migrationBuilder.DropColumn(
                name: "CoachDecisionAt",
                table: "ServiceRequests");

            migrationBuilder.DropColumn(
                name: "CoachDecisionById",
                table: "ServiceRequests");
        }
    }
}
