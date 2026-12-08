namespace PortalItlock.Web.Models;

// Prosjektbilde på forsiden av tilbudet. Ligger i en egen tabell så tilbudet
// ikke henter bildet hver gang det lastes. Ett bilde per tilbud; et nytt bilde
// erstatter det gamle. Bildet er skalert ned og lagret som JPEG ved opplasting.
public class TilbudBilde
{
    public int Id { get; set; }
    public int TilbudId { get; set; }
    public Tilbud? Tilbud { get; set; }

    public required string Filnavn { get; set; }
    public required string ContentType { get; set; }
    public required byte[] Data { get; set; }

    public DateTime OpplastetDato { get; set; } = DateTime.UtcNow;
}
