using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class SkisseRegler : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SkisseRegler",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nokkel = table.Column<string>(type: "TEXT", nullable: false),
                    Del = table.Column<string>(type: "TEXT", nullable: false),
                    Skjult = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkisseRegler", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SkisseRegelTyper",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SkisseRegelId = table.Column<int>(type: "INTEGER", nullable: false),
                    ComponentTypeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Antall = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkisseRegelTyper", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SkisseRegelTyper_ComponentTypes_ComponentTypeId",
                        column: x => x.ComponentTypeId,
                        principalTable: "ComponentTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SkisseRegelTyper_SkisseRegler_SkisseRegelId",
                        column: x => x.SkisseRegelId,
                        principalTable: "SkisseRegler",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SkisseRegelTyper_ComponentTypeId",
                table: "SkisseRegelTyper",
                column: "ComponentTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_SkisseRegelTyper_SkisseRegelId",
                table: "SkisseRegelTyper",
                column: "SkisseRegelId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SkisseRegelTyper");

            migrationBuilder.DropTable(
                name: "SkisseRegler");
        }
    }
}
