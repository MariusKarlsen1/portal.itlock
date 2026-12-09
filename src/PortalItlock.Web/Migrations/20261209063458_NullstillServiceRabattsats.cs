using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class NullstillServiceRabattsats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Servicetilbud med «Rabatt på veiledende» brukte bare kunderabatten, og
            // satsen under Info ble ikke brukt. Nå brukes den, så gammel sats nullstilles.
            migrationBuilder.Sql("UPDATE Tilbud SET Prosentsats = 0 WHERE PrisType = 3 AND ProsjektId IN (SELECT Id FROM Prosjekter WHERE Status = 5);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
