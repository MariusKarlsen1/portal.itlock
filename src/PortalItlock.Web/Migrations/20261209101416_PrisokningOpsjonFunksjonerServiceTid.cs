using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class PrisokningOpsjonFunksjonerServiceTid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PrisokningProsent",
                table: "Tilbud",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Minutter",
                table: "ServicePrisKategorier",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Minutter",
                table: "ServiceavtaleLinjer",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "KlarVarslet",
                table: "ProsjektAkontoer",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpsjonFunksjonIder",
                table: "Dorer",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrisokningProsent",
                table: "Tilbud");

            migrationBuilder.DropColumn(
                name: "Minutter",
                table: "ServicePrisKategorier");

            migrationBuilder.DropColumn(
                name: "Minutter",
                table: "ServiceavtaleLinjer");

            migrationBuilder.DropColumn(
                name: "KlarVarslet",
                table: "ProsjektAkontoer");

            migrationBuilder.DropColumn(
                name: "OpsjonFunksjonIder",
                table: "Dorer");
        }
    }
}
