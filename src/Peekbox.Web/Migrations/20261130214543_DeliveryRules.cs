using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Peekbox.Web.Migrations
{
    /// <inheritdoc />
    public partial class DeliveryRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeliveryDays",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Limit = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryDays", x => x.Date);
                    table.CheckConstraint("CK_DeliveryDays_Limit", "(\"Kind\" = 'Limited' AND \"Limit\" BETWEEN 1 AND 1000) OR (\"Kind\" <> 'Limited' AND \"Limit\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "DeliveryRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    MinDaysAhead = table.Column<int>(type: "integer", nullable: false),
                    CutoffTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryRules", x => x.Id);
                    table.CheckConstraint("CK_DeliveryRules_Row", "\"Id\" = 1 AND \"MinDaysAhead\" BETWEEN 1 AND 14");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeliveryDays");

            migrationBuilder.DropTable(
                name: "DeliveryRules");
        }
    }
}
