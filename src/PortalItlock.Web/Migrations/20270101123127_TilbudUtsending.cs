using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class TilbudUtsending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TilbudUtsendingId",
                table: "Foresporsler",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TilbudUtsendinger",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TilbudId = table.Column<int>(type: "INTEGER", nullable: false),
                    Token = table.Column<string>(type: "TEXT", nullable: false),
                    Aktiv = table.Column<bool>(type: "INTEGER", nullable: false),
                    TilEpost = table.Column<string>(type: "TEXT", nullable: true),
                    PaEpost = table.Column<bool>(type: "INTEGER", nullable: false),
                    Tekst = table.Column<string>(type: "TEXT", nullable: false),
                    SendtDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    SendtAvBrukerId = table.Column<int>(type: "INTEGER", nullable: true),
                    SendtAvNavn = table.Column<string>(type: "TEXT", nullable: true),
                    Tittel = table.Column<string>(type: "TEXT", nullable: false),
                    KundeNavn = table.Column<string>(type: "TEXT", nullable: false),
                    Sum = table.Column<decimal>(type: "TEXT", nullable: false),
                    GyldigTil = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PdfId = table.Column<int>(type: "INTEGER", nullable: false),
                    Avtrykk = table.Column<string>(type: "TEXT", nullable: false),
                    AntallApnet = table.Column<int>(type: "INTEGER", nullable: false),
                    SistApnet = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SignertDato = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SignertAv = table.Column<string>(type: "TEXT", nullable: true),
                    Signatur = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TilbudUtsendinger", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TilbudUtsendinger_Tilbud_TilbudId",
                        column: x => x.TilbudId,
                        principalTable: "Tilbud",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TilbudUtsendinger_TilbudId",
                table: "TilbudUtsendinger",
                column: "TilbudId");

            migrationBuilder.CreateIndex(
                name: "IX_TilbudUtsendinger_Token",
                table: "TilbudUtsendinger",
                column: "Token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TilbudUtsendinger");

            migrationBuilder.DropColumn(
                name: "TilbudUtsendingId",
                table: "Foresporsler");
        }
    }
}
