namespace PortalItlock.Web.Models;

// Forsiden organisasjonen har valgt på tilbud (Oppsett og maler → Maler → Tilbudsforsider).
// Én rad per organisasjon og dokument.
public class TilbudForsideOppsett
{
    public int Id { get; set; }
    // "tilbud" eller "fdv" (Maler → FDV-forsider).
    public string Dokument { get; set; } = "tilbud";
    // Id fra TilbudForsider.Alle. Null = den opprinnelige forsiden.
    public string? Mal { get; set; }
    // Null = fargen fra organisasjonens tema.
    public string? Farge { get; set; }
    // Feltene bak: "lys", "middels", "gra" eller en egen farge.
    public string Felt { get; set; } = "lys";
}
