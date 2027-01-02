namespace PortalItlock.Web.Models;

/// Et tilbud (Lås og beslag) slik det ble sendt til kunden: lenken, PDF-en og svaret.
/// Sendes tilbudet på nytt, lages en ny rad, og lenken i den gamle e-posten slutter å virke.
public class TilbudUtsending
{
    public int Id { get; set; }
    public int TilbudId { get; set; }
    public Tilbud? Tilbud { get; set; }

    public string Token { get; set; } = "";
    /// Bare den siste utsendingen kan godtas.
    public bool Aktiv { get; set; } = true;
    public string? TilEpost { get; set; }
    /// False = bare lenken ble laget, og brukeren sendte den selv.
    public bool PaEpost { get; set; }
    public string Tekst { get; set; } = "";
    public DateTime SendtDato { get; set; }
    public int? SendtAvBrukerId { get; set; }
    public string? SendtAvNavn { get; set; }

    public string Tittel { get; set; } = "";
    public string KundeNavn { get; set; } = "";
    public decimal Sum { get; set; }
    public DateTime? GyldigTil { get; set; }
    /// PDF-en kunden fikk (LagretPdf).
    public int PdfId { get; set; }
    /// Avtrykk av varer og priser, så vi vet om tilbudet er endret etterpå.
    public string Avtrykk { get; set; } = "";

    public int AntallApnet { get; set; }
    public DateTime? SistApnet { get; set; }
    public DateTime? SignertDato { get; set; }
    public string? SignertAv { get; set; }
    public string? Signatur { get; set; }
    public string? Oppstart { get; set; }
    /// Moderne side: det kunden ser (JSON, ElektroKundeTilbud). Null = klassisk, med PDF-en på siden.
    public string? KundeVisning { get; set; }
}
