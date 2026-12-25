using aberaTech.Fitness.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace aberaTech.Fitness.Data.Migrations
{
    /// <summary>
    /// Gives the bike, ski erg, and rower sessions already stored their own
    /// sport, read from the name the watch gave them. Each now counts toward
    /// the running ceiling at its own discount, where "other" counted as easy
    /// running hour for hour. New sessions get the sport from the importer.
    /// </summary>
    [DbContext(typeof(FitnessDbContext))]
    [Migration("20261223020000_CrossTrainingSports")]
    public partial class CrossTrainingSports : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Activities" SET "Sport" = 'air-bike'
                WHERE "Sport" = 'other' AND (LOWER("Name") LIKE '%assault%' OR LOWER("Name") LIKE '%air bike%'
                    OR LOWER("Name") LIKE '%airbike%' OR LOWER("Name") LIKE '%echo bike%' OR LOWER("Name") LIKE '%fan bike%');
                UPDATE "Activities" SET "Sport" = 'cycle'
                WHERE "Sport" = 'other' AND (LOWER("Name") LIKE '%cycl%' OR LOWER("Name") LIKE '%bike%');
                UPDATE "Activities" SET "Sport" = 'ski'
                WHERE "Sport" = 'other' AND LOWER("Name") LIKE '%ski%';
                UPDATE "Activities" SET "Sport" = 'row'
                WHERE "Sport" = 'other' AND LOWER("Name") LIKE '%rowing%';
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Activities" SET "Sport" = 'other' WHERE "Sport" IN ('cycle', 'air-bike', 'ski', 'row');
                """);
        }
    }
}
