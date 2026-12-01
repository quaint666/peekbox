using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Peekbox.Web.Migrations
{
    /// <inheritdoc />
    public partial class OrderInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InvoiceAddress",
                table: "Orders",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceCompanyName",
                table: "Orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceTaxCode",
                table: "Orders",
                type: "character varying(14)",
                maxLength: 14,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_Invoice",
                table: "Orders",
                sql: "(\"InvoiceCompanyName\" IS NULL AND \"InvoiceTaxCode\" IS NULL AND \"InvoiceAddress\" IS NULL) OR (\"InvoiceCompanyName\" IS NOT NULL AND \"InvoiceTaxCode\" IS NOT NULL AND \"InvoiceAddress\" IS NOT NULL AND char_length(\"InvoiceCompanyName\") BETWEEN 1 AND 200 AND \"InvoiceTaxCode\" ~ '^[0-9]{10}(-[0-9]{3})?$' AND char_length(\"InvoiceAddress\") BETWEEN 1 AND 300)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_Invoice",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "InvoiceAddress",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "InvoiceCompanyName",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "InvoiceTaxCode",
                table: "Orders");
        }
    }
}
