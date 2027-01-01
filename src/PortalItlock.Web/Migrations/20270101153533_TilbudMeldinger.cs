using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class TilbudMeldinger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TilbudMeldinger",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TilbudId = table.Column<int>(type: "INTEGER", nullable: false),
                    TilbudUtsendingId = table.Column<int>(type: "INTEGER", nullable: true),
                    ForesporselId = table.Column<int>(type: "INTEGER", nullable: true),
                    FraKunde = table.Column<bool>(type: "INTEGER", nullable: false),
                    Avsender = table.Column<string>(type: "TEXT", nullable: true),
                    Tekst = table.Column<string>(type: "TEXT", nullable: false),
                    Tid = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PaEpost = table.Column<bool>(type: "INTEGER", nullable: false),
                    KundeLest = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TilbudMeldinger", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TilbudMeldinger_Foresporsler_ForesporselId",
                        column: x => x.ForesporselId,
                        principalTable: "Foresporsler",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TilbudMeldinger_Tilbud_TilbudId",
                        column: x => x.TilbudId,
                        principalTable: "Tilbud",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TilbudMeldinger_ForesporselId",
                table: "TilbudMeldinger",
                column: "ForesporselId");

            migrationBuilder.CreateIndex(
                name: "IX_TilbudMeldinger_TilbudId",
                table: "TilbudMeldinger",
                column: "TilbudId");

            // Meldingene som er skrevet før tabellen kom, ligger bare i Forespørsler.
            migrationBuilder.Sql("""
                INSERT INTO TilbudMeldinger (TilbudId, TilbudUtsendingId, ForesporselId, FraKunde, Avsender, Tekst, Tid, PaEpost)
                SELECT f.TilbudId, f.TilbudUtsendingId, f.Id, 1, COALESCE(NULLIF(f.FraNavn, ''), f.FraEpost), f.Innhold, f.MottattDato, 0
                FROM Foresporsler f WHERE f.TilbudUtsendingId IS NOT NULL AND f.TilbudId IN (SELECT Id FROM Tilbud);
                INSERT INTO TilbudMeldinger (TilbudId, TilbudUtsendingId, ForesporselId, FraKunde, Avsender, Tekst, Tid, PaEpost, KundeLest)
                SELECT f.TilbudId, f.TilbudUtsendingId, f.Id, 0, (SELECT Navn FROM Brukere b WHERE b.Id = n.OpprettetAvBrukerId), substr(n.Tekst, 23), n.OpprettetDato, 1, n.OpprettetDato
                FROM ForesporselNotater n JOIN Foresporsler f ON f.Id = n.ForesporselId
                WHERE n.Tekst LIKE 'Svar sendt på e-post: %' AND f.TilbudUtsendingId IS NOT NULL AND f.TilbudId IN (SELECT Id FROM Tilbud);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TilbudMeldinger");
        }
    }
}
