using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ProsjektRevisjon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Mottaker",
                table: "LagredePdfer",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RevisjonNr",
                table: "LagredePdfer",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProsjektRevisjoner",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProsjektId = table.Column<int>(type: "INTEGER", nullable: false),
                    Nr = table.Column<int>(type: "INTEGER", nullable: false),
                    Notat = table.Column<string>(type: "TEXT", nullable: true),
                    OpprettetDato = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LagetAv = table.Column<string>(type: "TEXT", nullable: true),
                    Innhold = table.Column<string>(type: "TEXT", nullable: true),
                    ForMontorer = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProsjektRevisjoner", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProsjektRevisjoner_Prosjekter_ProsjektId",
                        column: x => x.ProsjektId,
                        principalTable: "Prosjekter",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProsjektRevisjoner_ProsjektId_Nr",
                table: "ProsjektRevisjoner",
                columns: new[] { "ProsjektId", "Nr" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProsjektRevisjoner");

            migrationBuilder.DropColumn(
                name: "Mottaker",
                table: "LagredePdfer");

            migrationBuilder.DropColumn(
                name: "RevisjonNr",
                table: "LagredePdfer");
        }
    }
}
