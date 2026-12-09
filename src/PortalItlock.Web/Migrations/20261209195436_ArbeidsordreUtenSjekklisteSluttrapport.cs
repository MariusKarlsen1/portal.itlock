using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ArbeidsordreUtenSjekklisteSluttrapport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UtenSjekkliste",
                table: "Arbeidsordre",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "UtenSluttrapport",
                table: "Arbeidsordre",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UtenSjekkliste",
                table: "Arbeidsordre");

            migrationBuilder.DropColumn(
                name: "UtenSluttrapport",
                table: "Arbeidsordre");
        }
    }
}
