using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class OrdreGrupperMonteringEnkelPdf : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnkelVisDelsum",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "EnkelVisMva",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "PdfEnkel",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Rekkefolge",
                table: "ArbeidsordreVarer",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "MonteringJson",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TekstlinjerJson",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnkelVisDelsum",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "EnkelVisMva",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "PdfEnkel",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "Rekkefolge",
                table: "ArbeidsordreVarer");

            migrationBuilder.DropColumn(
                name: "MonteringJson",
                table: "Arbeidsordre");

            migrationBuilder.DropColumn(
                name: "TekstlinjerJson",
                table: "Arbeidsordre");
        }
    }
}
