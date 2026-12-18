namespace PortalItlock.Web.Models;

// «Kjøpt selv»: en montør har kjøpt en vare selv (f.eks. hos en grossist på vei
// til jobb) og registrert den med bilde av kvitteringen. Kjøpet venter til
// kontoret godkjenner det - da føres varen på arbeidsordren og kommer med på
// fakturagrunnlaget. Varen går rett til jobben og påvirker ikke lagerbeholdningen.
public enum MontorKjopStatus
{
    Venter = 0,
    Godkjent = 1,
    Avvist = 2
}

public class MontorKjop
{
    public int Id { get; set; }

    public int ArbeidsordreId { get; set; }
    public Arbeidsordre? Arbeidsordre { get; set; }

    // Varen i vareregisteret, hvis montøren fant den. Ellers bare navnet.
    public int? ComponentId { get; set; }
    public Component? Component { get; set; }
    public required string Navn { get; set; }

    public int Antall { get; set; } = 1;

    // Pris per stk eks. mva, slik den står på kvitteringen.
    public decimal Pris { get; set; }
    public string? Butikk { get; set; }

    // Bildet av kvitteringen ligger som vedlegg på arbeidsordren.
    public int? KvitteringMediaId { get; set; }

    public int? BrukerId { get; set; }
    public string? BrukerNavn { get; set; }
    public DateTime Registrert { get; set; } = DateTime.Now;

    public MontorKjopStatus Status { get; set; }
    public string? BehandletAv { get; set; }
    public DateTime? Behandlet { get; set; }

    // Varelinjen på arbeidsordren når kjøpet er godkjent.
    public int? ArbeidsordreVareId { get; set; }
}
