using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ElektroTegning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ElektroTegneoppsett",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Innhold = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroTegneoppsett", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ElektroTegninger",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    TilbudId = table.Column<int>(type: "INTEGER", nullable: true),
                    Innhold = table.Column<string>(type: "TEXT", nullable: false),
                    AntallUtstyr = table.Column<int>(type: "INTEGER", nullable: false),
                    Sum = table.Column<decimal>(type: "TEXT", nullable: false),
                    OpprettetDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndretDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Versjon = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroTegninger", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ElektroTegninger_ElektroTilbud_TilbudId",
                        column: x => x.TilbudId,
                        principalTable: "ElektroTilbud",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ElektroFiler",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TegningId = table.Column<int>(type: "INTEGER", nullable: true),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<byte[]>(type: "BLOB", nullable: false),
                    Storrelse = table.Column<long>(type: "INTEGER", nullable: false),
                    Dato = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElektroFiler", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ElektroFiler_ElektroTegninger_TegningId",
                        column: x => x.TegningId,
                        principalTable: "ElektroTegninger",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ElektroFiler_TegningId",
                table: "ElektroFiler",
                column: "TegningId");

            migrationBuilder.CreateIndex(
                name: "IX_ElektroTegninger_TilbudId",
                table: "ElektroTegninger",
                column: "TilbudId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ElektroFiler");

            migrationBuilder.DropTable(
                name: "ElektroTegneoppsett");

            migrationBuilder.DropTable(
                name: "ElektroTegninger");
        }
    }
}
