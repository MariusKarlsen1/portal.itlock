using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class PowerOffice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PowerOfficeOrdreId",
                table: "ProsjektAkontoer",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PowerOfficeKundeId",
                table: "Kunder",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PowerOfficeKundenummer",
                table: "Kunder",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PowerOfficeOrdreId",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PowerOfficeOrdreId",
                table: "ProsjektAkontoer");

            migrationBuilder.DropColumn(
                name: "PowerOfficeKundeId",
                table: "Kunder");

            migrationBuilder.DropColumn(
                name: "PowerOfficeKundenummer",
                table: "Kunder");

            migrationBuilder.DropColumn(
                name: "PowerOfficeOrdreId",
                table: "Arbeidsordre");
        }
    }
}
