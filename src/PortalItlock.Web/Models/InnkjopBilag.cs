namespace PortalItlock.Web.Models;

public enum InnkjopBilagStatus
{
    Venter = 0,
    Ferdig = 1,
    Forkastet = 2
}

// Ordrebekreftelse (PDF) sendt til innkjøpsadressen. Når alt stemmer blir den en bestilling med en
// gang, ellers venter den under Innkjøp til noen har sett over den. Raden blir stående etterpå
// (uten fil) så samme sending ikke behandles to ganger.
public class InnkjopBilag
{
    public int Id { get; set; }
    public DateTime Mottatt { get; set; } = DateTime.Now;
    public string? Avsender { get; set; }
    public bool UkjentAvsender { get; set; }
    public string? EmailId { get; set; }
    public required string Filnavn { get; set; }
    public byte[] Data { get; set; } = [];
    // DokumentTolkService.TolketDokument som JSON.
    public string? Lest { get; set; }
    public string? Feil { get; set; }
    public InnkjopBilagStatus Status { get; set; }
    public int? InnkjopsordreId { get; set; }
}
