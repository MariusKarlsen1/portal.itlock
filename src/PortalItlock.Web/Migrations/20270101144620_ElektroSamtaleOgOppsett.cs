using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ElektroSamtaleOgOppsett : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Moderne",
                table: "ElektroOppsett",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "KundeLest",
                table: "ElektroMeldinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TilbudId",
                table: "ElektroFiler",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ElektroFiler_TilbudId",
                table: "ElektroFiler",
                column: "TilbudId");

            migrationBuilder.AddForeignKey(
                name: "FK_ElektroFiler_ElektroTilbud_TilbudId",
                table: "ElektroFiler",
                column: "TilbudId",
                principalTable: "ElektroTilbud",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ElektroFiler_ElektroTilbud_TilbudId",
                table: "ElektroFiler");

            migrationBuilder.DropIndex(
                name: "IX_ElektroFiler_TilbudId",
                table: "ElektroFiler");

            migrationBuilder.DropColumn(
                name: "Moderne",
                table: "ElektroOppsett");

            migrationBuilder.DropColumn(
                name: "KundeLest",
                table: "ElektroMeldinger");

            migrationBuilder.DropColumn(
                name: "TilbudId",
                table: "ElektroFiler");
        }
    }
}
