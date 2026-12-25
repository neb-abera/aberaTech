using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations;

/// <inheritdoc />
public partial class _20261223002042_PredictionFilings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Filings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                FiledAt = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                FiledOn = table.Column<LocalDate>(type: "date", nullable: false),
                Json = table.Column<string>(type: "text", nullable: false),
                NotionUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Filings", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Filings_FiledAt",
            table: "Filings",
            column: "FiledAt");

        // A filing is read only below the application too: no delete, and
        // no change but setting the Notion link the first time.
        if (migrationBuilder.IsNpgsql())
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION filings_read_only() RETURNS trigger AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'A filed prediction is never deleted.';
                    END IF;
                    IF NEW."Id" IS DISTINCT FROM OLD."Id"
                       OR NEW."FiledAt" IS DISTINCT FROM OLD."FiledAt"
                       OR NEW."FiledOn" IS DISTINCT FROM OLD."FiledOn"
                       OR NEW."Json" IS DISTINCT FROM OLD."Json"
                       OR (OLD."NotionUrl" IS NOT NULL AND NEW."NotionUrl" IS DISTINCT FROM OLD."NotionUrl") THEN
                        RAISE EXCEPTION 'A filed prediction is read only.';
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER filings_read_only
                    BEFORE UPDATE OR DELETE ON "Filings"
                    FOR EACH ROW EXECUTE FUNCTION filings_read_only();
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        if (migrationBuilder.IsNpgsql())
        {
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS filings_read_only ON "Filings"; DROP FUNCTION IF EXISTS filings_read_only();""");
        }

        migrationBuilder.DropTable(
            name: "Filings");
    }
}
