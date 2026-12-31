using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class Elektro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ElektroOppsett",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Timepris = table.Column<decimal>(type: "TEXT", nullable: false),
                    Timekost = table.Column<decimal>(type: "TEXT", nullable: false),
                    Paslag = table.Column<decimal>(type: "TEXT", nullable: false),
                    GyldigDager = table.Column<int>(type: "INTEGER", nullable: false),
                    Forbehold = table.Column<string>(type: "TEXT", nullable: true),
                    Beskrivelse = table.Column<string>(type: "TEXT", nullable: true),
                    Melding = table.Column<string>(type: "TEXT", nullable: true),
                    ForsteMelding = table.Column<string>(type: "TEXT", nullable: true),
                    Svartid = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroOppsett", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ElektroPakker",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    Innhold = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroPakker", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ElektroProdukter",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    Beskrivelse = table.Column<string>(type: "TEXT", nullable: true),
                    Timer = table.Column<decimal>(type: "TEXT", nullable: false),
                    Materiell = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroProdukter", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ElektroTilbud",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nummer = table.Column<int>(type: "INTEGER", nullable: false),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    KundeId = table.Column<int>(type: "INTEGER", nullable: true),
                    KundeNavn = table.Column<string>(type: "TEXT", nullable: false),
                    KundeEpost = table.Column<string>(type: "TEXT", nullable: true),
                    KundeTelefon = table.Column<string>(type: "TEXT", nullable: true),
                    KundeAdresse = table.Column<string>(type: "TEXT", nullable: true),
                    ErPrivat = table.Column<bool>(type: "INTEGER", nullable: false),
                    KontaktId = table.Column<int>(type: "INTEGER", nullable: true),
                    KontaktNavn = table.Column<string>(type: "TEXT", nullable: true),
                    KontaktEpost = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Innhold = table.Column<string>(type: "TEXT", nullable: false),
                    Sum = table.Column<decimal>(type: "TEXT", nullable: false),
                    Beskrivelse = table.Column<string>(type: "TEXT", nullable: true),
                    Melding = table.Column<string>(type: "TEXT", nullable: true),
                    Forbehold = table.Column<string>(type: "TEXT", nullable: true),
                    GyldigDager = table.Column<int>(type: "INTEGER", nullable: false),
                    VisPriser = table.Column<bool>(type: "INTEGER", nullable: false),
                    MedForbehold = table.Column<bool>(type: "INTEGER", nullable: false),
                    MedAngrerett = table.Column<bool>(type: "INTEGER", nullable: false),
                    OpprettetDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndretDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SendtDato = table.Column<DateTime>(type: "TEXT", nullable: true),
                    GyldigTil = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Token = table.Column<string>(type: "TEXT", nullable: true),
                    SendtInnhold = table.Column<string>(type: "TEXT", nullable: true),
                    KundeVisning = table.Column<string>(type: "TEXT", nullable: true),
                    AntallApnet = table.Column<int>(type: "INTEGER", nullable: false),
                    SistApnet = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SignertDato = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SignertAv = table.Column<string>(type: "TEXT", nullable: true),
                    Signatur = table.Column<string>(type: "TEXT", nullable: true),
                    Oppstart = table.Column<string>(type: "TEXT", nullable: true),
                    StartForFrist = table.Column<bool>(type: "INTEGER", nullable: false),
                    ProsjektId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroTilbud", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ElektroTilbud_Kunder_KundeId",
                        column: x => x.KundeId,
                        principalTable: "Kunder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ElektroTilbud_Prosjekter_ProsjektId",
                        column: x => x.ProsjektId,
                        principalTable: "Prosjekter",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ElektroMeldinger",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TilbudId = table.Column<int>(type: "INTEGER", nullable: false),
                    FraKunde = table.Column<bool>(type: "INTEGER", nullable: false),
                    Tekst = table.Column<string>(type: "TEXT", nullable: false),
                    Avsender = table.Column<string>(type: "TEXT", nullable: true),
                    Tid = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Lest = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroMeldinger", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ElektroMeldinger_ElektroTilbud_TilbudId",
                        column: x => x.TilbudId,
                        principalTable: "ElektroTilbud",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ElektroMeldinger_TilbudId",
                table: "ElektroMeldinger",
                column: "TilbudId");

            migrationBuilder.CreateIndex(
                name: "IX_ElektroTilbud_KundeId",
                table: "ElektroTilbud",
                column: "KundeId");

            migrationBuilder.CreateIndex(
                name: "IX_ElektroTilbud_Nummer",
                table: "ElektroTilbud",
                column: "Nummer",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ElektroTilbud_ProsjektId",
                table: "ElektroTilbud",
                column: "ProsjektId");

            migrationBuilder.CreateIndex(
                name: "IX_ElektroTilbud_Token",
                table: "ElektroTilbud",
                column: "Token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ElektroMeldinger");

            migrationBuilder.DropTable(
                name: "ElektroOppsett");

            migrationBuilder.DropTable(
                name: "ElektroPakker");

            migrationBuilder.DropTable(
                name: "ElektroProdukter");

            migrationBuilder.DropTable(
                name: "ElektroTilbud");
        }
    }
}
