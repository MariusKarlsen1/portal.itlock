using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class LagerReservertTilFakturert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RegistrerIApp",
                table: "LagerInnstillinger",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReservertTilFakturertFra",
                table: "LagerInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LagerTrukketDato",
                table: "Arbeidsordre",
                type: "TEXT",
                nullable: true);

            // Ferdigmeldte og fakturerte ordre er alt trukket fra lageret etter den gamle
            // regelen, og varer som er plukket før nå, skal ikke trekkes en gang til.
            migrationBuilder.Sql("UPDATE Arbeidsordre SET LagerTrukketDato = datetime('now','localtime') WHERE Status IN (3, 4);");
            migrationBuilder.Sql("INSERT INTO LagerInnstillinger (ReserverAutomatisk) SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM LagerInnstillinger);");
            migrationBuilder.Sql("UPDATE LagerInnstillinger SET ReservertTilFakturertFra = datetime('now','localtime');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RegistrerIApp",
                table: "LagerInnstillinger");

            migrationBuilder.DropColumn(
                name: "ReservertTilFakturertFra",
                table: "LagerInnstillinger");

            migrationBuilder.DropColumn(
                name: "LagerTrukketDato",
                table: "Arbeidsordre");
        }
    }
}
