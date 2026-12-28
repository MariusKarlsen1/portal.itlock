using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalItlock.Web.Migrations
{
    /// <inheritdoc />
    public partial class Prinsippskisse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrinsippskisseValg",
                table: "Dorer",
                type: "TEXT",
                nullable: true);

            // Karmoverføringene får nummer, fordi det kan være to på samme fløy. Bare når navnet er uendret.
            foreach (var floy in new[] { "aktiv", "passiv" })
            {
                migrationBuilder.Sql($"UPDATE ComponentTypes SET Navn = 'Karmoverføring 1 {floy} fløy' WHERE Navn = 'Karmoverføring {floy} fløy' AND NOT EXISTS (SELECT 1 FROM ComponentTypes WHERE Navn = 'Karmoverføring 1 {floy} fløy')");
            }

            // Magnetkontakt 1 er aktiv fløy, 2 er passiv fløy.
            migrationBuilder.Sql("UPDATE ComponentTypes SET Navn = 'Magnetkontakt 1' WHERE Navn = 'Magnetkontakt' AND NOT EXISTS (SELECT 1 FROM ComponentTypes WHERE Navn = 'Magnetkontakt 1')");

            // Komponenttyper prinsippskissen tegner, men som ikke fantes. Ikke HasData: organisasjonene har
            // egne typer med egne id-er. Finnes navnet fra før, røres det ikke. Sorteres rett etter typen de ligner på.
            foreach (var (navn, etter) in new[]
            {
                ("Låskasse 3", "Sluttstykke 2"),
                ("Sluttstykke 3", "Sluttstykke 2"),
                ("Solenoidlås", "Låskasse 1"),
                ("Elektrisk sluttstykke", "Sluttstykke 1"),
                ("Sikkerhetssensor", "Dørautomatikk"),
                ("Sikkerhetssensor HS", "Dørautomatikk"),
                ("Sikkerhetssensor KS", "Dørautomatikk"),
                ("Albuebryter innv.", "Impulsbryter innv"),
                ("Albuebryter utv.", "Impulsbryter utv."),
                ("Porttelefon", "Kortleser ut"),
                ("Automatskåte", "Panikkbeslag/Skåte"),
                ("Medbringer", "Panikkbeslag/Skåte"),
                ("Magnetlås aktiv fløy", "Magnetlås passiv fløy"),
                ("Sirene/døralarm", "Nødutstyr elektrisk"),
                ("Karmoverføring 2 aktiv fløy", "Karmoverføring 1 aktiv fløy"),
                ("Karmoverføring 2 passiv fløy", "Karmoverføring 1 passiv fløy"),
                ("Dørkoordinator", "Dørlukker passiv fløy"),
                ("Panikkbeslag aktiv fløy", "Panikkbeslag/Skåte"),
                ("Magnetkontakt 2", "Magnetkontakt 1"),
                ("Kikkhull", "Dørvrider")
            })
            {
                migrationBuilder.Sql($"INSERT INTO ComponentTypes (Navn, Sortering, CeKategori) SELECT '{navn}', COALESCE((SELECT Sortering FROM ComponentTypes WHERE Navn = '{etter}' LIMIT 1), 0), 0 WHERE NOT EXISTS (SELECT 1 FROM ComponentTypes WHERE LOWER(TRIM(Navn)) = LOWER('{navn}'))");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrinsippskisseValg",
                table: "Dorer");
        }
    }
}
