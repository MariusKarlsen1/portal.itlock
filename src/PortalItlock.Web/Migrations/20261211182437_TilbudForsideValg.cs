using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class TilbudForsideValg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PdfForside",
                table: "Tilbud",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TilbudForsideOppsett",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Mal = table.Column<string>(type: "TEXT", nullable: true),
                    Farge = table.Column<string>(type: "TEXT", nullable: true),
                    Felt = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TilbudForsideOppsett", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TilbudForsideOppsett");

            migrationBuilder.DropColumn(
                name: "PdfForside",
                table: "Tilbud");
        }
    }
}
