namespace PortalItlock.Web.Models;

// AI per organisasjon: av eller på, og hvor mye den kan bruke i måneden.
// Settes i adminportalen. Mangler raden, gjelder AiKall.Standard.
public class TenantAi
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public bool Pa { get; set; }
    public int MaksKroner { get; set; }
}

// Forbruket, samlet per organisasjon, måned (2027-01 = 202701) og formål.
public class AiForbruk
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public int Maaned { get; set; }
    public required string Formaal { get; set; }
    public int Antall { get; set; }
    public long TokensInn { get; set; }
    public long TokensUt { get; set; }
    // Beregnet av prisene i AiPris. Anthropic fakturerer i dollar.
    public double Kroner { get; set; }
}
