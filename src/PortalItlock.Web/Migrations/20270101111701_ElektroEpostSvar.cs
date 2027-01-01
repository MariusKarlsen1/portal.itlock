using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ElektroEpostSvar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EpostId",
                table: "ElektroMeldinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PaEpost",
                table: "ElektroMeldinger",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MeldingId",
                table: "ElektroFiler",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ElektroFiler_MeldingId",
                table: "ElektroFiler",
                column: "MeldingId");

            migrationBuilder.AddForeignKey(
                name: "FK_ElektroFiler_ElektroMeldinger_MeldingId",
                table: "ElektroFiler",
                column: "MeldingId",
                principalTable: "ElektroMeldinger",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ElektroFiler_ElektroMeldinger_MeldingId",
                table: "ElektroFiler");

            migrationBuilder.DropIndex(
                name: "IX_ElektroFiler_MeldingId",
                table: "ElektroFiler");

            migrationBuilder.DropColumn(
                name: "EpostId",
                table: "ElektroMeldinger");

            migrationBuilder.DropColumn(
                name: "PaEpost",
                table: "ElektroMeldinger");

            migrationBuilder.DropColumn(
                name: "MeldingId",
                table: "ElektroFiler");
        }
    }
}
