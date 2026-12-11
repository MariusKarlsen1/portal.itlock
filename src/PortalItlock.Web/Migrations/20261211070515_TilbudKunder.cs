using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class TilbudKunder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IkkeValgt",
                table: "Tilbud",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Egen SQL: AddForeignKey ville bygget hele Tilbud-tabellen på nytt i SQLite.
            migrationBuilder.Sql("ALTER TABLE \"Tilbud\" ADD COLUMN \"KundeId\" INTEGER NULL REFERENCES \"Kunder\" (\"Id\") ON DELETE SET NULL;");

            migrationBuilder.CreateTable(
                name: "ProsjektTilbudKunder",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProsjektId = table.Column<int>(type: "INTEGER", nullable: false),
                    KundeId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProsjektTilbudKunder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProsjektTilbudKunder_Kunder_KundeId",
                        column: x => x.KundeId,
                        principalTable: "Kunder",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProsjektTilbudKunder_Prosjekter_ProsjektId",
                        column: x => x.ProsjektId,
                        principalTable: "Prosjekter",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tilbud_KundeId",
                table: "Tilbud",
                column: "KundeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProsjektTilbudKunder_KundeId",
                table: "ProsjektTilbudKunder",
                column: "KundeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProsjektTilbudKunder_ProsjektId_KundeId",
                table: "ProsjektTilbudKunder",
                columns: new[] { "ProsjektId", "KundeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tilbud_Kunder_KundeId",
                table: "Tilbud");

            migrationBuilder.DropTable(
                name: "ProsjektTilbudKunder");

            migrationBuilder.DropIndex(
                name: "IX_Tilbud_KundeId",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "IkkeValgt",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "KundeId",
                table: "Tilbud");
        }
    }
}
