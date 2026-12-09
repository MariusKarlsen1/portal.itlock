using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class ArbeidsordreOverfortOgOrdreimport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OrdreimportDato",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverfortBelop",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OverfortInnestaaende",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OverfortSomAkonto",
                table: "Arbeidsordre",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrdreimportDato",
                table: "Arbeidsordre");

            migrationBuilder.DropColumn(
                name: "OverfortBelop",
                table: "Arbeidsordre");

            migrationBuilder.DropColumn(
                name: "OverfortInnestaaende",
                table: "Arbeidsordre");

            migrationBuilder.DropColumn(
                name: "OverfortSomAkonto",
                table: "Arbeidsordre");
        }
    }
}
