namespace PortalItlock.Web.Models;

// En kreditering av en fakturert arbeidsordre eller salgsordre, hele eller deler.
// Selve kreditnotaen ligger i økonomisystemet. Her huskes hva som er trukket
// tilbake, så rapporter, lager og ordren viser riktig.
public class OrdreKreditering
{
    public int Id { get; set; }
    public int ArbeidsordreId { get; set; }
    public Arbeidsordre? Arbeidsordre { get; set; }

    public DateTime Dato { get; set; }
    public DateTime Opprettet { get; set; } = DateTime.Now;
    public string? OpprettetAvNavn { get; set; }

    // Kreditert beløp eks. mva, som positivt tall.
    public decimal Belop { get; set; }
    // Ingenting igjen å kreditere etter denne.
    public bool ErHelt { get; set; }

    public string? FakturaNummer { get; set; }
    public string? KreditnotaNummer { get; set; }
    // Minusordren i Tripletex når deler av fakturaen krediteres.
    public string? MinusordreNummer { get; set; }
    public string? SendtTil { get; set; }
    public string? Kommentar { get; set; }
    public int VarerTilLager { get; set; }

    public List<OrdreKrediteringLinje> Linjer { get; set; } = [];
}

public class OrdreKrediteringLinje
{
    public int Id { get; set; }
    public int OrdreKrediteringId { get; set; }
    public OrdreKreditering? OrdreKreditering { get; set; }

    // Kjenner igjen linjen på ordren (vare, navn og pris).
    public required string Nokkel { get; set; }
    public required string Navn { get; set; }
    public int? ComponentId { get; set; }
    public decimal Antall { get; set; }
    public decimal Pris { get; set; }
}
