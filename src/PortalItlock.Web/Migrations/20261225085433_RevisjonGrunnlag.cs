using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class RevisjonGrunnlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Grunnlag",
                table: "ProsjektRevisjoner",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlantegningArkiv",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProsjektId = table.Column<int>(type: "INTEGER", nullable: false),
                    PlantegningId = table.Column<int>(type: "INTEGER", nullable: false),
                    Revisjon = table.Column<int>(type: "INTEGER", nullable: false),
                    Filnavn = table.Column<string>(type: "TEXT", nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlantegningArkiv", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlantegningArkiv_Prosjekter_ProsjektId",
                        column: x => x.ProsjektId,
                        principalTable: "Prosjekter",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlantegningArkiv_ProsjektId",
                table: "PlantegningArkiv",
                column: "ProsjektId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlantegningArkiv");

            migrationBuilder.DropColumn(
                name: "Grunnlag",
                table: "ProsjektRevisjoner");
        }
    }
}
