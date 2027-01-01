using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class MeldingSvar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ErSvar",
                table: "ForesporselNotater",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Ren SQL: AddForeignKey ville kopiert hele tabellen, med alle vedleggene.
            migrationBuilder.Sql("ALTER TABLE ForesporselMedia ADD COLUMN NotatId INTEGER NULL REFERENCES ForesporselNotater (Id) ON DELETE CASCADE;");

            migrationBuilder.CreateIndex(
                name: "IX_ForesporselMedia_NotatId",
                table: "ForesporselMedia",
                column: "NotatId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ForesporselMedia_ForesporselNotater_NotatId",
                table: "ForesporselMedia");

            migrationBuilder.DropIndex(
                name: "IX_ForesporselMedia_NotatId",
                table: "ForesporselMedia");

            migrationBuilder.DropColumn(
                name: "ErSvar",
                table: "ForesporselNotater");

            migrationBuilder.DropColumn(
                name: "NotatId",
                table: "ForesporselMedia");
        }
    }
}
