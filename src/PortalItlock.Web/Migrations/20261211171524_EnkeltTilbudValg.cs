using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class EnkeltTilbudValg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnkelVisBelop",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "EnkelVisDorer",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EnkelVisVarenr",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnkelVisBelop",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "EnkelVisDorer",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "EnkelVisVarenr",
                table: "Tilbud");
        }
    }
}
