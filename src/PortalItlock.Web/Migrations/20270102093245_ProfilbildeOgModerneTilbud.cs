using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ProfilbildeOgModerneTilbud : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KundeVisning",
                table: "TilbudUtsendinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Oppstart",
                table: "TilbudUtsendinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BildeId",
                table: "ElektroProdukter",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Produktbilde",
                table: "ElektroFiler",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "BildeDato",
                table: "Brukere",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Telefon",
                table: "Brukere",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BrukerBilder",
                columns: table => new
                {
                    BrukerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Data = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrukerBilder", x => x.BrukerId);
                    table.ForeignKey(
                        name: "FK_BrukerBilder_Brukere_BrukerId",
                        column: x => x.BrukerId,
                        principalTable: "Brukere",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrukerBilder");

            migrationBuilder.DropColumn(
                name: "KundeVisning",
                table: "TilbudUtsendinger");

            migrationBuilder.DropColumn(
                name: "Oppstart",
                table: "TilbudUtsendinger");

            migrationBuilder.DropColumn(
                name: "BildeId",
                table: "ElektroProdukter");

            migrationBuilder.DropColumn(
                name: "Produktbilde",
                table: "ElektroFiler");

            migrationBuilder.DropColumn(
                name: "BildeDato",
                table: "Brukere");

            migrationBuilder.DropColumn(
                name: "Telefon",
                table: "Brukere");
        }
    }
}
