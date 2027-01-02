namespace PortalItlock.Web.Models;

// Bildet av en bruker. Egen tabell, så det ikke følger med hver gang en bruker hentes.
public class BrukerBilde
{
    public int BrukerId { get; set; }
    public Bruker? Bruker { get; set; }
    public byte[] Data { get; set; } = [];
}
