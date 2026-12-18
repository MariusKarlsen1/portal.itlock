using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class MontorKjop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MontorKjop",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ArbeidsordreId = table.Column<int>(type: "INTEGER", nullable: false),
                    ComponentId = table.Column<int>(type: "INTEGER", nullable: true),
                    Navn = table.Column<string>(type: "TEXT", nullable: false),
                    Antall = table.Column<int>(type: "INTEGER", nullable: false),
                    Pris = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    Butikk = table.Column<string>(type: "TEXT", nullable: true),
                    KvitteringMediaId = table.Column<int>(type: "INTEGER", nullable: true),
                    BrukerId = table.Column<int>(type: "INTEGER", nullable: true),
                    BrukerNavn = table.Column<string>(type: "TEXT", nullable: true),
                    Registrert = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    BehandletAv = table.Column<string>(type: "TEXT", nullable: true),
                    Behandlet = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ArbeidsordreVareId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MontorKjop", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MontorKjop_Arbeidsordre_ArbeidsordreId",
                        column: x => x.ArbeidsordreId,
                        principalTable: "Arbeidsordre",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MontorKjop_Components_ComponentId",
                        column: x => x.ComponentId,
                        principalTable: "Components",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MontorKjop_ArbeidsordreId",
                table: "MontorKjop",
                column: "ArbeidsordreId");

            migrationBuilder.CreateIndex(
                name: "IX_MontorKjop_ComponentId",
                table: "MontorKjop",
                column: "ComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_MontorKjop_Status",
                table: "MontorKjop",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MontorKjop");
        }
    }
}
