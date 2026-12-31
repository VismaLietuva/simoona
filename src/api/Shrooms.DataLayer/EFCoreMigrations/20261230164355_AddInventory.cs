using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shrooms.DataLayer.EFCoreMigrations
{
    /// <inheritdoc />
    public partial class AddInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventoryFields",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    HelpText = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Element = table.Column<int>(type: "int", nullable: false),
                    Options = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryFields_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryFieldsets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryFieldsets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryFieldsets_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryListEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryListEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryListEntries_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryStatuses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryStatuses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryStatuses_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryFieldsetFields",
                columns: table => new
                {
                    FieldsetId = table.Column<int>(type: "int", nullable: false),
                    FieldId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryFieldsetFields", x => new { x.FieldsetId, x.FieldId });
                    table.ForeignKey(
                        name: "FK_InventoryFieldsetFields_InventoryFields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "InventoryFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryFieldsetFields_InventoryFieldsets_FieldsetId",
                        column: x => x.FieldsetId,
                        principalTable: "InventoryFieldsets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InventoryModels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ModelNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    ManufacturerId = table.Column<int>(type: "int", nullable: true),
                    FieldsetId = table.Column<int>(type: "int", nullable: true),
                    DepreciationMonths = table.Column<int>(type: "int", nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryModels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryModels_InventoryFieldsets_FieldsetId",
                        column: x => x.FieldsetId,
                        principalTable: "InventoryFieldsets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryModels_InventoryListEntries_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryModels_InventoryListEntries_ManufacturerId",
                        column: x => x.ManufacturerId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryModels_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryAssets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssetTag = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Serial = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    ModelId = table.Column<int>(type: "int", nullable: false),
                    StatusId = table.Column<int>(type: "int", nullable: false),
                    CompanyId = table.Column<int>(type: "int", nullable: true),
                    LocationId = table.Column<int>(type: "int", nullable: true),
                    DefaultLocationId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    IsRequestable = table.Column<bool>(type: "bit", nullable: false),
                    PictureId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OrderNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PurchaseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PurchaseCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    SupplierId = table.Column<int>(type: "int", nullable: true),
                    EolDate = table.Column<DateOnly>(type: "date", nullable: true),
                    WarrantyMonths = table.Column<int>(type: "int", nullable: true),
                    WarrantyExpires = table.Column<DateOnly>(type: "date", nullable: true),
                    AssigneeType = table.Column<int>(type: "int", nullable: true),
                    AssignedUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    AssignedAssetId = table.Column<int>(type: "int", nullable: true),
                    AssignedLocationId = table.Column<int>(type: "int", nullable: true),
                    CheckedOutAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExpectedCheckin = table.Column<DateOnly>(type: "date", nullable: true),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Modified = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryAssets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_AspNetUsers_AssignedUserId",
                        column: x => x.AssignedUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryAssets_AssignedAssetId",
                        column: x => x.AssignedAssetId,
                        principalTable: "InventoryAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryListEntries_AssignedLocationId",
                        column: x => x.AssignedLocationId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryListEntries_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryListEntries_DefaultLocationId",
                        column: x => x.DefaultLocationId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryListEntries_LocationId",
                        column: x => x.LocationId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryListEntries_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryModels_ModelId",
                        column: x => x.ModelId,
                        principalTable: "InventoryModels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_InventoryStatuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "InventoryStatuses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssets_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryAssetEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    Created = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AssigneeType = table.Column<int>(type: "int", nullable: true),
                    AssignedUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    AssignedAssetId = table.Column<int>(type: "int", nullable: true),
                    AssignedLocationId = table.Column<int>(type: "int", nullable: true),
                    Changes = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryAssetEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryAssetEvents_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssetEvents_AspNetUsers_AssignedUserId",
                        column: x => x.AssignedUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssetEvents_InventoryAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InventoryAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InventoryAssetEvents_InventoryAssets_AssignedAssetId",
                        column: x => x.AssignedAssetId,
                        principalTable: "InventoryAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryAssetEvents_InventoryListEntries_AssignedLocationId",
                        column: x => x.AssignedLocationId,
                        principalTable: "InventoryListEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryAssetValues",
                columns: table => new
                {
                    AssetId = table.Column<int>(type: "int", nullable: false),
                    FieldId = table.Column<int>(type: "int", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryAssetValues", x => new { x.AssetId, x.FieldId });
                    table.ForeignKey(
                        name: "FK_InventoryAssetValues_InventoryAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "InventoryAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InventoryAssetValues_InventoryFields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "InventoryFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetEvents_ActorId",
                table: "InventoryAssetEvents",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetEvents_AssetId_Created",
                table: "InventoryAssetEvents",
                columns: new[] { "AssetId", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetEvents_AssignedAssetId",
                table: "InventoryAssetEvents",
                column: "AssignedAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetEvents_AssignedLocationId",
                table: "InventoryAssetEvents",
                column: "AssignedLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetEvents_AssignedUserId",
                table: "InventoryAssetEvents",
                column: "AssignedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_AssignedAssetId",
                table: "InventoryAssets",
                column: "AssignedAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_AssignedLocationId",
                table: "InventoryAssets",
                column: "AssignedLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_AssignedUserId",
                table: "InventoryAssets",
                column: "AssignedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_CompanyId",
                table: "InventoryAssets",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_DefaultLocationId",
                table: "InventoryAssets",
                column: "DefaultLocationId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_LocationId",
                table: "InventoryAssets",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_ModelId",
                table: "InventoryAssets",
                column: "ModelId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_OrganizationId_AssetTag",
                table: "InventoryAssets",
                columns: new[] { "OrganizationId", "AssetTag" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_OrganizationId_Serial",
                table: "InventoryAssets",
                columns: new[] { "OrganizationId", "Serial" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [Serial] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_StatusId",
                table: "InventoryAssets",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssets_SupplierId",
                table: "InventoryAssets",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryAssetValues_FieldId",
                table: "InventoryAssetValues",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryFields_OrganizationId_Name",
                table: "InventoryFields",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryFieldsetFields_FieldId",
                table: "InventoryFieldsetFields",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryFieldsets_OrganizationId_Name",
                table: "InventoryFieldsets",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryListEntries_OrganizationId_Kind_Name",
                table: "InventoryListEntries",
                columns: new[] { "OrganizationId", "Kind", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryModels_CategoryId",
                table: "InventoryModels",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryModels_FieldsetId",
                table: "InventoryModels",
                column: "FieldsetId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryModels_ManufacturerId",
                table: "InventoryModels",
                column: "ManufacturerId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryModels_OrganizationId_Name",
                table: "InventoryModels",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryStatuses_OrganizationId_Name",
                table: "InventoryStatuses",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Name = N'INVENTORY_BASIC')
BEGIN
    INSERT dbo.Permissions ([Name], [Created], [CreatedBy], [Modified], [ModifiedBy], [IsDeleted], [Scope], [ModuleId])
    VALUES (N'INVENTORY_BASIC', GETDATE(), NULL, GETDATE(), NULL, 0, N'basic', NULL)
END

IF NOT EXISTS (SELECT 1 FROM dbo.Permissions WHERE Name = N'INVENTORY_ADMINISTRATION')
BEGIN
    INSERT dbo.Permissions ([Name], [Created], [CreatedBy], [Modified], [ModifiedBy], [IsDeleted], [Scope], [ModuleId])
    VALUES (N'INVENTORY_ADMINISTRATION', GETDATE(), NULL, GETDATE(), NULL, 0, N'admin', NULL)
END

DECLARE @basicId  INT = (SELECT Id FROM dbo.Permissions WHERE Name = N'INVENTORY_BASIC')
DECLARE @adminId  INT = (SELECT Id FROM dbo.Permissions WHERE Name = N'INVENTORY_ADMINISTRATION')
DECLARE @employeeId INT = (SELECT Id FROM dbo.Permissions WHERE Name = N'EMPLOYEELIST_BASIC')
DECLARE @organizationAdminId INT = (SELECT Id FROM dbo.Permissions WHERE Name = N'ORGANIZATION_ADMINISTRATION')

INSERT dbo.RolePermissions ([PermissionId], [RoleId])
SELECT DISTINCT @basicId, rp.RoleId
FROM   dbo.RolePermissions rp
WHERE  rp.PermissionId IN (@employeeId, @organizationAdminId)
  AND  NOT EXISTS (
           SELECT 1 FROM dbo.RolePermissions rp2
           WHERE  rp2.PermissionId = @basicId AND rp2.RoleId = rp.RoleId
       )

INSERT dbo.RolePermissions ([PermissionId], [RoleId])
SELECT @adminId, rp.RoleId
FROM   dbo.RolePermissions rp
WHERE  rp.PermissionId = @organizationAdminId
  AND  NOT EXISTS (
           SELECT 1 FROM dbo.RolePermissions rp2
           WHERE  rp2.PermissionId = @adminId AND rp2.RoleId = rp.RoleId
       )

INSERT dbo.InventoryStatuses ([Name], [Type], [Created], [Modified], [IsDeleted], [OrganizationId])
SELECT s.Name, s.Type, GETUTCDATE(), GETUTCDATE(), 0, o.Id
FROM   dbo.Organizations o
CROSS JOIN (VALUES (N'Deployed', 1), (N'Ready to Deploy', 2), (N'Pending', 3), (N'Archived', 5)) s (Name, Type)
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DECLARE @ids TABLE (Id INT)
INSERT @ids SELECT Id FROM dbo.Permissions WHERE Name IN (N'INVENTORY_BASIC', N'INVENTORY_ADMINISTRATION')

DELETE FROM dbo.RolePermissions WHERE PermissionId IN (SELECT Id FROM @ids)
DELETE FROM dbo.Permissions     WHERE Id IN (SELECT Id FROM @ids)
");

            migrationBuilder.DropTable(
                name: "InventoryAssetEvents");

            migrationBuilder.DropTable(
                name: "InventoryAssetValues");

            migrationBuilder.DropTable(
                name: "InventoryFieldsetFields");

            migrationBuilder.DropTable(
                name: "InventoryAssets");

            migrationBuilder.DropTable(
                name: "InventoryFields");

            migrationBuilder.DropTable(
                name: "InventoryModels");

            migrationBuilder.DropTable(
                name: "InventoryStatuses");

            migrationBuilder.DropTable(
                name: "InventoryFieldsets");

            migrationBuilder.DropTable(
                name: "InventoryListEntries");
        }
    }
}
