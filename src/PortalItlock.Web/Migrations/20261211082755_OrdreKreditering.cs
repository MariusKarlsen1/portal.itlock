using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class OrdreKreditering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "KopiertFraId",
                table: "Arbeidsordre",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrdreKrediteringer",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ArbeidsordreId = table.Column<int>(type: "INTEGER", nullable: false),
                    Dato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Opprettet = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OpprettetAvNavn = table.Column<string>(type: "TEXT", nullable: true),
                    Belop = table.Column<decimal>(type: "TEXT", nullable: false),
                    ErHelt = table.Column<bool>(type: "INTEGER", nullable: false),
                    FakturaNummer = table.Column<string>(type: "TEXT", nullable: true),
                    KreditnotaNummer = table.Column<string>(type: "TEXT", nullable: true),
                    MinusordreNummer = table.Column<string>(type: "TEXT", nullable: true),
                    SendtTil = table.Column<string>(type: "TEXT", nullable: true),
                    Kommentar = table.Column<string>(type: "TEXT", nullable: true),
                    VarerTilLager = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdreKrediteringer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrdreKrediteringer_Arbeidsordre_ArbeidsordreId",
                        column: x => x.ArbeidsordreId,
                        principalTable: "Arbeidsordre",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrdreKrediteringLinjer",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrdreKrediteringId = table.Column<int>(type: "INTEGER", nullable: false),
                    Nokkel = table.Column<string>(type: "TEXT", nullable: false),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    ComponentId = table.Column<int>(type: "INTEGER", nullable: true),
                    Antall = table.Column<decimal>(type: "TEXT", nullable: false),
                    Pris = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdreKrediteringLinjer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrdreKrediteringLinjer_OrdreKrediteringer_OrdreKrediteringId",
                        column: x => x.OrdreKrediteringId,
                        principalTable: "OrdreKrediteringer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrdreKrediteringer_ArbeidsordreId",
                table: "OrdreKrediteringer",
                column: "ArbeidsordreId");

            migrationBuilder.CreateIndex(
                name: "IX_OrdreKrediteringLinjer_OrdreKrediteringId",
                table: "OrdreKrediteringLinjer",
                column: "OrdreKrediteringId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrdreKrediteringLinjer");

            migrationBuilder.DropTable(
                name: "OrdreKrediteringer");

            migrationBuilder.DropColumn(
                name: "KopiertFraId",
                table: "Arbeidsordre");
        }
    }
}
