namespace PortalItlock.Web.Models;

// Innstillinger per organisasjon som plattformeier setter opp i
// adminportalen (/plattform/organisasjoner/{id}). Lagres i PlatformDbContext,
// som TenantLisens og TenantModul, så de finnes også når organisasjonens egen
// database ikke er åpen (bakgrunnsjobber, innkommende e-post).
public class TenantInnstillinger
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    // Organisasjonens e-postadresse er {EpostNavn}@full-kontroll.no, og
    // brukes både som avsender og som innboks. Unik på tvers av alle.
    public string? EpostNavn { get; set; }

    // Navnet kundene ser som avsender, f.eks. «Sørlandet Lås AS».
    public string? AvsenderNavn { get; set; }

    // Når en kunde svarer på en e-post: true = svaret kommer inn i portalen
    // (Forespørsler), false = svaret går til SvarTilEpost.
    public bool SvarTilPortal { get; set; } = true;
    public string? SvarTilEpost { get; set; }

    // Skrudd av i adminportalen, f.eks. i en testperiode: portalen sender ingen
    // e-post for organisasjonen, bortsett fra lenken når noen har glemt passordet.
    public bool EpostAv { get; set; }

    // Økonomisystemet organisasjonen fakturerer i (Plattform → organisasjon →
    // Økonomisystem). Null = som før: Tripletex hvis nøkkel er lagt inn, ellers
    // ingen. «Ingen» betyr at fakturaen lages for hånd i eget system, og
    // OkonomisystemNavn er navnet på det (f.eks. «Fiken») til tekstene i portalen.
    public OkonomisystemType? Okonomisystem { get; set; }
    public string? OkonomisystemNavn { get; set; }

    // Organisasjonens egen Tripletex: ansattnøkkelen (employee token) fra
    // firmaet, kryptert, én for produksjon og én for Tripletex sitt testmiljø.
    // TripletexBrukTest velger hvilken som brukes. Consumer-tokenet for
    // miljøet er plattformens (PlattformInnstillinger).
    public string? TripletexEmployeeTokenKryptert { get; set; }
    public string? TripletexTestEmployeeTokenKryptert { get; set; }
    public bool TripletexBrukTest { get; set; }
    public string? TripletexFirma { get; set; }
    public DateTime? TripletexTestet { get; set; }

    // Organisasjonens PowerOffice Go: klientnøkkelen fra tilkoblingen (eller limt
    // inn), kryptert, én for testmiljøet og én for produksjon. PowerOfficeBrukTest
    // velger hvilken som brukes.
    public string? PowerOfficeKlientnokkelKryptert { get; set; }
    public string? PowerOfficeTestKlientnokkelKryptert { get; set; }
    public bool PowerOfficeBrukTest { get; set; } = true;
    public string? PowerOfficeFirma { get; set; }
    public DateTime? PowerOfficeTestet { get; set; }
    // Når kunder sist ble hentet fra PowerOffice (endringer etter dette hentes neste gang).
    public DateTime? PowerOfficeKunderHentetUtc { get; set; }
    // Av = kundene i PowerOffice hentes ikke inn i portalen (for eksempel når
    // en ekte organisasjon testes mot PowerOffice sitt testmiljø).
    public bool PowerOfficeHentKunder { get; set; } = true;

    // Når den ukentlige påminnelsen om prosjektøkonomi sist ble sendt.
    public DateTime? SistOkonomiVarsel { get; set; }

    // Nettskjema for kunder (full-kontroll.no/skjema/{EpostNavn}). Innsendte
    // skjema blir forespørsler. SkjemaValg er valgene under «Hva gjelder det?»,
    // ett per linje (tomt = standardvalgene).
    public bool SkjemaPa { get; set; }
    public bool SkjemaBilder { get; set; } = true;
    public string? SkjemaValg { get; set; }

    public DateTime SistEndret { get; set; } = DateTime.Now;
}

// Hvem i organisasjonen som får hvilke påminnelser på e-post.
public class TenantVarselMottaker
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Epost { get; set; }
    // Fritekst som «Daglig leder» eller «Serviceavdelingen».
    public string? Beskrivelse { get; set; }

    public bool Service { get; set; } = true;
    public bool Lisens { get; set; } = true;
    public bool Ticket { get; set; } = true;
    public bool Prosjektokonomi { get; set; } = true;
}

public enum VarselType
{
    Service,
    Lisens,
    Ticket,
    Prosjektokonomi
}

public static class VarselTypeExtensions
{
    public static string Visningsnavn(this VarselType type) => type switch
    {
        VarselType.Service => "Serviceavtaler",
        VarselType.Lisens => "Lisenser",
        VarselType.Ticket => "Ticket-frister",
        VarselType.Prosjektokonomi => "Prosjektøkonomi",
        _ => type.ToString()
    };

    public static string Forklaring(this VarselType type) => type switch
    {
        VarselType.Service => "Serviceavtaler som forfaller innen 14 dager",
        VarselType.Lisens => "Kundelisenser som går ut snart",
        VarselType.Ticket => "Tickets uten eier som har passert fristen",
        VarselType.Prosjektokonomi => "Ukentlig: prosjekter over budsjett og etterkalkyler som venter",
        _ => ""
    };

    public static bool Gjelder(this TenantVarselMottaker m, VarselType type) => type switch
    {
        VarselType.Service => m.Service,
        VarselType.Lisens => m.Lisens,
        VarselType.Ticket => m.Ticket,
        VarselType.Prosjektokonomi => m.Prosjektokonomi,
        _ => false
    };
}

public enum OkonomisystemType
{
    Ingen = 0,
    Tripletex = 1,
    PowerOffice = 2,
    Visma = 3
}
