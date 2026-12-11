namespace PortalItlock.Web.Models;

/// En kunde som er lagt til i Tilbud-fanen på prosjektet, før den har fått noe tilbud.
public class ProsjektTilbudKunde
{
    public int Id { get; set; }
    public int ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }
    public int KundeId { get; set; }
    public Kunde? Kunde { get; set; }
}
