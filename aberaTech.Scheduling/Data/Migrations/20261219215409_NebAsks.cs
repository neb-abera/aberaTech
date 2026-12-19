using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Scheduling.Data.Migrations;

/// <inheritdoc />
public partial class _20261219215409_NebAsks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NebAsks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Session = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                SessionId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                Machine = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Action = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Link = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                ClearedAt = table.Column<Instant>(type: "timestamp with time zone", nullable: true),
                ClearedBy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                Receipt = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NebAsks", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_NebAsks_ClearedAt_ExpiresAt",
            table: "NebAsks",
            columns: new[] { "ClearedAt", "ExpiresAt" });

        migrationBuilder.CreateIndex(
            name: "IX_NebAsks_SessionId",
            table: "NebAsks",
            column: "SessionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NebAsks");
    }
}
