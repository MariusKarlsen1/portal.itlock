namespace PortalItlock.Web.Models;

/// En melding mellom oss og kunden om et sendt tilbud (Lås og beslag). Vises under Meldinger på
/// tilbudet og på kundens side. Det kunden skriver, ligger også i Forespørsler.
public class TilbudMelding
{
    public int Id { get; set; }
    public int TilbudId { get; set; }
    public Tilbud? Tilbud { get; set; }
    /// Utsendingen meldingen hører til. Styrer hvem som får se den på kundens side.
    public int? TilbudUtsendingId { get; set; }
    /// Blir stående når forespørselen slettes.
    public int? ForesporselId { get; set; }
    public Foresporsel? Foresporsel { get; set; }

    public bool FraKunde { get; set; }
    public string? Avsender { get; set; }
    public string Tekst { get; set; } = "";
    public DateTime Tid { get; set; }
    public bool PaEpost { get; set; }
    /// Når kunden leste svaret på tilbudssiden.
    public DateTime? KundeLest { get; set; }
}

/// Bilde eller PDF vi har lagt ved en melding. Det kunden legger ved i en e-post, ligger på forespørselen.
public class TilbudMeldingFil
{
    public int Id { get; set; }
    public int TilbudMeldingId { get; set; }
    public TilbudMelding? TilbudMelding { get; set; }
    public string Navn { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
}
