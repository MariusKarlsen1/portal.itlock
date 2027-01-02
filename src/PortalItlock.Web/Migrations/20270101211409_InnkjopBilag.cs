using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class InnkjopBilag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Gebyr",
                table: "Innkjopsordrer",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GebyrTekst",
                table: "Innkjopsordrer",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InnkjopBilag",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Mottatt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Avsender = table.Column<string>(type: "TEXT", nullable: true),
                    UkjentAvsender = table.Column<bool>(type: "INTEGER", nullable: false),
                    EmailId = table.Column<string>(type: "TEXT", nullable: true),
                    Filnavn = table.Column<string>(type: "TEXT", nullable: false),
                    Data = table.Column<byte[]>(type: "BLOB", nullable: false),
                    Lest = table.Column<string>(type: "TEXT", nullable: true),
                    Feil = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    InnkjopsordreId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InnkjopBilag", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InnkjopBilag_EmailId",
                table: "InnkjopBilag",
                column: "EmailId");

            migrationBuilder.CreateIndex(
                name: "IX_InnkjopBilag_Status",
                table: "InnkjopBilag",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InnkjopBilag");

            migrationBuilder.DropColumn(
                name: "Gebyr",
                table: "Innkjopsordrer");

            migrationBuilder.DropColumn(
                name: "GebyrTekst",
                table: "Innkjopsordrer");
        }
    }
}
