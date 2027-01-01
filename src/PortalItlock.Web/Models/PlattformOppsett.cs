namespace PortalItlock.Web.Models;

// Innstillingene for hele plattformen, satt i adminportalen under
// Innstillinger. Én rad. Nøkler lagres kryptert (se HemmelighetService), og
// vises aldri i klartekst etter at de er lagret.
public class PlattformInnstillinger
{
    public int Id { get; set; }

    // Leverandøren (deg), brukt på tilbud, vilkår, prisliste og fakturagrunnlag.
    public string Firmanavn { get; set; } = "itlock AS";
    public string? OrgNr { get; set; }
    public string? Adresse { get; set; }
    public string? Postnr { get; set; }
    public string? Sted { get; set; }
    public string? Telefon { get; set; }
    public string? Epost { get; set; }
    public string? Nettside { get; set; }
    public string? Kontonummer { get; set; }
    public string? Kontaktperson { get; set; }
    public string PortalAdresse { get; set; } = "https://full-kontroll.no";

    // Tripletex for Full Kontroll: consumer-tokenet (som alle kunder bruker) og
    // din egen ansattnøkkel, ett sett for produksjon og ett for testmiljøet.
    // TripletexTest = fakturaene til kundene lages i testmiljøet.
    public string? TripletexConsumerTokenKryptert { get; set; }
    public string? TripletexEmployeeTokenKryptert { get; set; }
    public bool TripletexTest { get; set; }
    public string? TripletexTestConsumerTokenKryptert { get; set; }
    public string? TripletexTestEmployeeTokenKryptert { get; set; }
    public string? TripletexFirma { get; set; }
    public DateTime? TripletexTestet { get; set; }

    // PowerOffice Go for Full Kontroll: applikasjonsnøkkelen og abonnementsnøkkelen
    // (Ocp-Apim-Subscription-Key), ett sett for testmiljøet (Demo) og ett for
    // produksjon. Hver organisasjon har sin egen klientnøkkel (TenantInnstillinger).
    public string? PowerOfficeAppKeyKryptert { get; set; }
    public string? PowerOfficeAbonnementKryptert { get; set; }
    public string? PowerOfficeTestAppKeyKryptert { get; set; }
    public string? PowerOfficeTestAbonnementKryptert { get; set; }

    // Kjørerute (km tur/retur) via OpenRouteService. Én nøkkel for hele plattformen.
    public string? RuteNokkelKryptert { get; set; }

    // Kroner per dollar når AI-forbruket regnes om (Anthropic fakturerer i dollar).
    public decimal AiDollarkurs { get; set; } = 11;

    // E-post via Resend.
    public string? ResendApiKeyKryptert { get; set; }
    public string? StandardAvsender { get; set; }
    // Ikke i bruk lenger: organisasjoner med egen adresse sender alltid fra
    // den (full-kontroll.no er godkjent hos Resend). Beholdt i databasen.
    public bool EpostPerOrganisasjon { get; set; }

    // Volumrabatt på lisenser, og rabatt ved årlig forskudd.
    public int Rabatt1FraAntall { get; set; } = 25;
    public int Rabatt1Prosent { get; set; } = 10;
    public int Rabatt2FraAntall { get; set; } = 50;
    public int Rabatt2Prosent { get; set; } = 15;
    public int ArligGratisManeder { get; set; } = 2;
    // Av = ingen volumrabatt / ingen gratis måneder, uten å miste tallene.
    public bool VolumrabattAktiv { get; set; } = true;
    public bool ArligRabattAktiv { get; set; } = true;

    // Gratis måneder som faktisk gis ved årlig forskudd.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int GratisManeder => ArligRabattAktiv ? Math.Max(0, ArligGratisManeder) : 0;

    // Vilkår og databehandleravtale, egne tekster med versjon.
    public string VilkarVersjon { get; set; } = "1.0";
    public DateTime VilkarGjelderFra { get; set; } = new(2026, 11, 1);
    public string? VilkarTekst { get; set; }
    public string? DatabehandlerTekst { get; set; }
    public string? TilbudIntro { get; set; }

    // Priser som ikke faktureres fra abonnementet, men står i prislisten og
    // prisdokumentet (for eksempel CE per dør og QR-etiketter). JSON-liste med
    // AnnenPris, redigeres under Prisliste og moduler.
    public string? AndrePriserJson { get; set; }

    public DateTime SistEndret { get; set; } = DateTime.Now;
}

// En linje under «Andre priser» i prislisten.
public sealed class AnnenPris
{
    public string Navn { get; set; } = "";
    public string? Beskrivelse { get; set; }
    public decimal Kr { get; set; }
    public string Enhet { get; set; } = "per stk";

    public static readonly AnnenPris[] Standard =
    [
        new() { Navn = "CE-sertifisering", Beskrivelse = "Per dør eller port, med risikovurdering og samsvarserklæring", Kr = 149, Enhet = "per dør" },
        new() { Navn = "CE ny sertifisering", Beskrivelse = "Når CE fornyes på en dør som er sertifisert før", Kr = 79, Enhet = "per dør" },
        new() { Navn = "CE QR-etikett", Beskrivelse = "Minst 100 stk", Kr = 9, Enhet = "per stk" },
    ];

    public static List<AnnenPris> Les(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Standard.Select(a => new AnnenPris { Navn = a.Navn, Beskrivelse = a.Beskrivelse, Kr = a.Kr, Enhet = a.Enhet }).ToList();
        }
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<AnnenPris>>(json) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public static string Skriv(IEnumerable<AnnenPris> priser) =>
        System.Text.Json.JsonSerializer.Serialize(priser.Where(p => !string.IsNullOrWhiteSpace(p.Navn)).ToList());
}

// Pakker (Basis, Pro, Total). Lisensprisen per rolle kan avhenge av pakken.
public class PrisPakke
{
    public int Id { get; set; }
    public required string Nokkel { get; set; }
    public required string Navn { get; set; }
    public string? Beskrivelse { get; set; }
    // Hva som er med, én linje per punkt.
    public string? Innhold { get; set; }
    public int Rekkefolge { get; set; }
}

public class PakkePris
{
    public int Id { get; set; }
    public required string PakkeNokkel { get; set; }
    public required string ProduktNokkel { get; set; }
    public decimal Kr { get; set; }
}
