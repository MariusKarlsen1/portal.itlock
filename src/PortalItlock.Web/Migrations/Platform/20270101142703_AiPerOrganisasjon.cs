using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations.Platform
{
    /// <inheritdoc />
    public partial class AiPerOrganisasjon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AiDollarkurs",
                table: "PlattformInnstillinger",
                type: "TEXT",
                nullable: false,
                defaultValue: 11m);

            migrationBuilder.CreateTable(
                name: "AiForbruk",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TenantId = table.Column<int>(type: "INTEGER", nullable: false),
                    Maaned = table.Column<int>(type: "INTEGER", nullable: false),
                    Formaal = table.Column<string>(type: "TEXT", nullable: false),
                    Antall = table.Column<int>(type: "INTEGER", nullable: false),
                    TokensInn = table.Column<long>(type: "INTEGER", nullable: false),
                    TokensUt = table.Column<long>(type: "INTEGER", nullable: false),
                    Kroner = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiForbruk", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiForbruk_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TenantAi",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TenantId = table.Column<int>(type: "INTEGER", nullable: false),
                    Pa = table.Column<bool>(type: "INTEGER", nullable: false),
                    MaksKroner = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantAi", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TenantAi_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiForbruk_TenantId_Maaned_Formaal",
                table: "AiForbruk",
                columns: new[] { "TenantId", "Maaned", "Formaal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TenantAi_TenantId",
                table: "TenantAi",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiForbruk");

            migrationBuilder.DropTable(
                name: "TenantAi");

            migrationBuilder.DropColumn(
                name: "AiDollarkurs",
                table: "PlattformInnstillinger");
        }
    }
}
