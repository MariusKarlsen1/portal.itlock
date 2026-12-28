using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class VareTyperOgBeslagslistenavn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Kolonne og fremmednøkkel i ett, så SQLite slipper å bygge hele tabellen på nytt.
            migrationBuilder.Sql("ALTER TABLE \"DorKomponenter\" ADD COLUMN \"ComponentTypeId\" INTEGER NULL CONSTRAINT \"FK_DorKomponenter_ComponentTypes_ComponentTypeId\" REFERENCES \"ComponentTypes\" (\"Id\") ON DELETE SET NULL;");

            migrationBuilder.AddColumn<string>(
                name: "AndreTypeIder",
                table: "Components",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Beslagslistenavn",
                table: "Components",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DorKomponenter_ComponentTypeId",
                table: "DorKomponenter",
                column: "ComponentTypeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DorKomponenter_ComponentTypes_ComponentTypeId",
                table: "DorKomponenter");

            migrationBuilder.DropIndex(
                name: "IX_DorKomponenter_ComponentTypeId",
                table: "DorKomponenter");

            migrationBuilder.DropColumn(
                name: "ComponentTypeId",
                table: "DorKomponenter");

            migrationBuilder.DropColumn(
                name: "AndreTypeIder",
                table: "Components");

            migrationBuilder.DropColumn(
                name: "Beslagslistenavn",
                table: "Components");
        }
    }
}
