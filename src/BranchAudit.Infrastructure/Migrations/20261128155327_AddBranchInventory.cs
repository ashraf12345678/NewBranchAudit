using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BranchAudit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBranchInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BranchInventoryDayId",
                table: "StockMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReversalOfId",
                table: "StockMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StockTransferId",
                table: "StockMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DefaultBranchMinQty",
                table: "InventoryItems",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "BranchInventoryDays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Open"),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ClosedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UncountedAtClose = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BranchInventoryDays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BranchInventoryDays_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BranchItemMinimums",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BranchId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    MinQty = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BranchItemMinimums", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BranchItemMinimums_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BranchItemMinimums_InventoryItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "InventoryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BranchInventoryDayReopens",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DayId = table.Column<int>(type: "int", nullable: false),
                    ReopenedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReopenedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BranchInventoryDayReopens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BranchInventoryDayReopens_BranchInventoryDays_DayId",
                        column: x => x.DayId,
                        principalTable: "BranchInventoryDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BranchInventoryEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DayId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    Sales = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    SalesSource = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Manual"),
                    WastageOverStock = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    WastageOverProduction = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ExternalDamage = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    InternalDamage = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    TransferQty = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    TransferToBranchId = table.Column<int>(type: "int", nullable: true),
                    CountedQty = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    WastageReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    NegativeConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    SnapOpening = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SnapOrdered = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SnapReceived = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SnapTransferIn = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SnapClosing = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SnapVariance = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BranchInventoryEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BranchInventoryEntries_BranchInventoryDays_DayId",
                        column: x => x.DayId,
                        principalTable: "BranchInventoryDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BranchInventoryEntries_Branches_TransferToBranchId",
                        column: x => x.TransferToBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BranchInventoryEntries_InventoryItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "InventoryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockTransfers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Number = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FromBranchId = table.Column<int>(type: "int", nullable: false),
                    ToBranchId = table.Column<int>(type: "int", nullable: false),
                    SourceDayId = table.Column<int>(type: "int", nullable: false),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false, defaultValue: "Sent"),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SentBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReceivedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ReceiptNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransfers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockTransfers_BranchInventoryDays_SourceDayId",
                        column: x => x.SourceDayId,
                        principalTable: "BranchInventoryDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransfers_Branches_FromBranchId",
                        column: x => x.FromBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransfers_Branches_ToBranchId",
                        column: x => x.ToBranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockTransferAttachments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TransferId = table.Column<int>(type: "int", nullable: false),
                    FilePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransferAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockTransferAttachments_StockTransfers_TransferId",
                        column: x => x.TransferId,
                        principalTable: "StockTransfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StockTransferLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TransferId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    Sent = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    Received = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsDamaged = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransferLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_InventoryItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "InventoryItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_StockTransfers_TransferId",
                        column: x => x.TransferId,
                        principalTable: "StockTransfers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_BranchInventoryDayId",
                table: "StockMovements",
                column: "BranchInventoryDayId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_LocationId_BusinessDate",
                table: "StockMovements",
                columns: new[] { "LocationId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ReversalOfId",
                table: "StockMovements",
                column: "ReversalOfId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_StockTransferId",
                table: "StockMovements",
                column: "StockTransferId");

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryDayReopens_DayId",
                table: "BranchInventoryDayReopens",
                column: "DayId");

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryDays_BranchId_BusinessDate",
                table: "BranchInventoryDays",
                columns: new[] { "BranchId", "BusinessDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryDays_Status_BranchId",
                table: "BranchInventoryDays",
                columns: new[] { "Status", "BranchId" });

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryEntries_DayId_ItemId",
                table: "BranchInventoryEntries",
                columns: new[] { "DayId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryEntries_ItemId",
                table: "BranchInventoryEntries",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_BranchInventoryEntries_TransferToBranchId",
                table: "BranchInventoryEntries",
                column: "TransferToBranchId");

            migrationBuilder.CreateIndex(
                name: "IX_BranchItemMinimums_BranchId_ItemId",
                table: "BranchItemMinimums",
                columns: new[] { "BranchId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BranchItemMinimums_ItemId",
                table: "BranchItemMinimums",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferAttachments_TransferId",
                table: "StockTransferAttachments",
                column: "TransferId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_ItemId",
                table: "StockTransferLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_TransferId_ItemId",
                table: "StockTransferLines",
                columns: new[] { "TransferId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_FromBranchId",
                table: "StockTransfers",
                column: "FromBranchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_Number",
                table: "StockTransfers",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_SourceDayId_ToBranchId",
                table: "StockTransfers",
                columns: new[] { "SourceDayId", "ToBranchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_ToBranchId_Status",
                table: "StockTransfers",
                columns: new[] { "ToBranchId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_BranchInventoryDays_BranchInventoryDayId",
                table: "StockMovements",
                column: "BranchInventoryDayId",
                principalTable: "BranchInventoryDays",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_StockMovements_ReversalOfId",
                table: "StockMovements",
                column: "ReversalOfId",
                principalTable: "StockMovements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_StockTransfers_StockTransferId",
                table: "StockMovements",
                column: "StockTransferId",
                principalTable: "StockTransfers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_BranchInventoryDays_BranchInventoryDayId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_StockMovements_ReversalOfId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_StockTransfers_StockTransferId",
                table: "StockMovements");

            migrationBuilder.DropTable(
                name: "BranchInventoryDayReopens");

            migrationBuilder.DropTable(
                name: "BranchInventoryEntries");

            migrationBuilder.DropTable(
                name: "BranchItemMinimums");

            migrationBuilder.DropTable(
                name: "StockTransferAttachments");

            migrationBuilder.DropTable(
                name: "StockTransferLines");

            migrationBuilder.DropTable(
                name: "StockTransfers");

            migrationBuilder.DropTable(
                name: "BranchInventoryDays");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_BranchInventoryDayId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_LocationId_BusinessDate",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ReversalOfId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_StockTransferId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "BranchInventoryDayId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "ReversalOfId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "StockTransferId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "DefaultBranchMinQty",
                table: "InventoryItems");
        }
    }
}
