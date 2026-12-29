using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class PakkeKomponenttype : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Kolonne og fremmednøkkel i ett, så SQLite slipper å bygge hele tabellen på nytt.
            migrationBuilder.Sql("ALTER TABLE \"PackageComponents\" ADD COLUMN \"ComponentTypeId\" INTEGER NULL CONSTRAINT \"FK_PackageComponents_ComponentTypes_ComponentTypeId\" REFERENCES \"ComponentTypes\" (\"Id\") ON DELETE SET NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_PackageComponents_ComponentTypeId",
                table: "PackageComponents",
                column: "ComponentTypeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PackageComponents_ComponentTypes_ComponentTypeId",
                table: "PackageComponents");

            migrationBuilder.DropIndex(
                name: "IX_PackageComponents_ComponentTypeId",
                table: "PackageComponents");

            migrationBuilder.DropColumn(
                name: "ComponentTypeId",
                table: "PackageComponents");
        }
    }
}
