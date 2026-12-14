namespace PortalItlock.Web.Models;

// Hentehylle for én vare på en arbeidsordre, når den ligger et annet sted enn
// hylla på ordren (Arbeidsordre.Hentehylle). Varer uten rad her ligger på den.
public class ArbeidsordreHylle
{
    public int Id { get; set; }
    public int ArbeidsordreId { get; set; }
    public Arbeidsordre? Arbeidsordre { get; set; }
    public int ComponentId { get; set; }
    public required string Hylle { get; set; }
}
