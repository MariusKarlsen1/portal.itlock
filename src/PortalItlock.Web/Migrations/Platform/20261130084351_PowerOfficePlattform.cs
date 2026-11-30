using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations.Platform
{
    /// <inheritdoc />
    public partial class PowerOfficePlattform : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PowerOfficeBrukTest",
                table: "TenantInnstillinger",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeFirma",
                table: "TenantInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeKlientnokkelKryptert",
                table: "TenantInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PowerOfficeKunderHentetUtc",
                table: "TenantInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeTestKlientnokkelKryptert",
                table: "TenantInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PowerOfficeTestet",
                table: "TenantInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeAbonnementKryptert",
                table: "PlattformInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeAppKeyKryptert",
                table: "PlattformInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeTestAbonnementKryptert",
                table: "PlattformInnstillinger",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PowerOfficeTestAppKeyKryptert",
                table: "PlattformInnstillinger",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PowerOfficeBrukTest",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeFirma",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeKlientnokkelKryptert",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeKunderHentetUtc",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeTestKlientnokkelKryptert",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeTestet",
                table: "TenantInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeAbonnementKryptert",
                table: "PlattformInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeAppKeyKryptert",
                table: "PlattformInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeTestAbonnementKryptert",
                table: "PlattformInnstillinger");

            migrationBuilder.DropColumn(
                name: "PowerOfficeTestAppKeyKryptert",
                table: "PlattformInnstillinger");
        }
    }
}
