using System.Text.Json;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Lover og forskrifter for elektro og ekom, skjemaer fra Nkom, og sjekken av en tegning mot dem.
/// Lovtekstene ligger i Regelverk/regelverk.json og er hentet fra Lovdatas åpne data (NLOD 2.0).
/// NEK- og NS-normer er opphavsrettslig vernet og skal ikke legges inn her, bare lenkes til.
/// </summary>
public static class ElektroRegelverk
{
    public const string Hentet = "31.12.2026";

    /// T = overskrift, K = kapittel, L = avsnitt.
    public sealed record Del(string T, string K, string[] L);
    public sealed record Dokument(string Id, string Datokode, string Tittel, string Endret, string Url, Del[] Deler)
    {
        public string Nokkel => Id[(Id.IndexOf('/') + 1)..];
        public (string Navn, string Bruk) Kort => Navn.GetValueOrDefault(Nokkel, (Tittel, ""));
    }

    private static readonly Dictionary<string, (string, string)> Navn = new()
    {
        ["1998-11-06-1060"] = ("Forskrift om elektriske lavspenningsanlegg (FEL), med veiledning", "Sikkerhetskrav, kontroll, samsvarserklæring og dokumentasjon"),
        ["2006-04-28-458"] = ("Forskrift om sikkerhet ved arbeid i elektriske anlegg (FSE)", "Risikovurdering, opplæring og sikker jobb"),
        ["2013-06-19-739"] = ("Forskrift om elektroforetak (FEK)", "Registrering, faglig ansvar og hvem som kan utføre arbeidet"),
        ["1929-05-24-4"] = ("El-tilsynsloven", "Loven bak forskriftene om elsikkerhet"),
        ["2017-10-10-1598"] = ("Forskrift om elektrisk utstyr", "Krav til utstyr som selges og monteres"),
        ["2011-12-07-1206"] = ("Autorisasjonsforskriften for ekomnett", "Hvem som kan installere ekomnett, utførelse og dokumentasjon"),
        ["2024-12-20-3410"] = ("Ekomforskriften", "Krav til ekomnett og ekomtjenester"),
        ["2024-12-13-76"] = ("Ekomloven", "Loven om elektronisk kommunikasjon"),
        ["2005-09-27-1094"] = ("Forskrift om elsikkerhet i ekomnett", "Jording, nærføring og elsikkerhet i ekomnett"),
        ["2017-06-19-840"] = ("Byggteknisk forskrift (TEK17)", "Brannalarm, røykvarslere, rømning, energi og lading"),
        ["2015-12-17-1710"] = ("Forskrift om brannforebygging", "Røykvarslere og slokkeutstyr i bolig, kontroll og vedlikehold"),
        ["1996-12-06-1127"] = ("Internkontrollforskriften", "System for helse, miljø og sikkerhet")
    };

    private static readonly Lazy<Dokument[]> _alle = new(() =>
    {
        using var s = typeof(ElektroRegelverk).Assembly.GetManifestResourceStream("regelverk.json")!;
        var alle = JsonSerializer.Deserialize<Dokument[]>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var rekke = Navn.Keys.ToList();
        return alle.OrderBy(d => rekke.IndexOf(d.Nokkel) is >= 0 and var i ? i : 99).ToArray();
    });

    public static IReadOnlyList<Dokument> Alle => _alle.Value;
    public static Dokument? Finn(string? nokkel) => Alle.FirstOrDefault(d => d.Nokkel == nokkel);

    public sealed record Treff(Dokument D, int Nr, string Utdrag);

    /// Avsnitt der alle ordene finnes. Treff i overskriften kommer først.
    public static List<Treff> Sok(string sok, string? dokument = null, int maks = 60)
    {
        var ord = sok.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8).ToArray();
        if (ord.Length == 0 || ord.All(o => o.Length < 2 && o != "§"))
        {
            return [];
        }
        bool Har(string s, string o) => s.Contains(o, StringComparison.OrdinalIgnoreCase);
        var ut = new List<(int Poeng, Treff T)>();
        foreach (var d in Alle.Where(d => dokument is null || d.Nokkel == dokument))
        {
            for (var i = 0; i < d.Deler.Length; i++)
            {
                var del = d.Deler[i];
                if (!ord.All(o => Har(del.T, o) || del.L.Any(l => Har(l, o))))
                {
                    continue;
                }
                var linje = del.L.MaxBy(l => ord.Count(o => Har(l, o)))!;
                ut.Add((ord.Count(o => Har(del.T, o)), new Treff(d, i, Utdrag(linje, ord))));
            }
        }
        return ut.OrderByDescending(x => x.Poeng).Take(maks).Select(x => x.T).ToList();
    }

    private static string Utdrag(string linje, string[] ord)
    {
        const int lengde = 220;
        if (linje.Length <= lengde)
        {
            return linje;
        }
        var i = ord.Select(o => linje.IndexOf(o, StringComparison.OrdinalIgnoreCase)).Where(x => x >= 0).DefaultIfEmpty(0).Min();
        var fra = Math.Clamp(i - 70, 0, linje.Length - lengde);
        return (fra > 0 ? "… " : "") + linje.Substring(fra, lengde).Trim() + (fra + lengde < linje.Length ? " …" : "");
    }

    /// Adressen til et avsnitt i portalen, for eksempel Til("1998-11-06-1060", "§ 12.").
    public static string Til(string nokkel, string overskrift)
    {
        var i = Array.FindIndex(Finn(nokkel)?.Deler ?? [], d => d.T.StartsWith(overskrift, StringComparison.Ordinal));
        return $"/elektro/regler?dok={nokkel}" + (i < 0 ? "" : $"&p={i}");
    }

    public sealed record Fil(string Navn, string Url, string Bruk);

    public static readonly Fil[] Skjemaer =
    [
        new("Samsvarserklæring for ekomnett (Word)", "/regelverk/nkom-samsvarserklaering-av-ekomnett.docx", "Fylles ut og leveres til netteier når nettet er ferdig"),
        new("Risikovurdering av ekomnett (Word)", "/regelverk/nkom-skjema-for-risikovurdering-av-ekomnett.docx", "Fylles ut før arbeidet starter"),
        new("Veileder til risikovurderingen", "/regelverk/nkom-skjema-for-risikovurdering-av-ekomnett-veileder.pdf", "Slik fylles skjemaet ut"),
        new("Sluttkontroll av ekomnett (Word)", "/regelverk/nkom-skjema-for-sluttkontroll-av-ekomnett.docx", "Kontroll og måling før levering"),
        new("Veileder til sluttkontrollen", "/regelverk/nkom-skjema-for-sluttkontroll-av-ekomnett-veileder.pdf", "Slik fylles skjemaet ut"),
        new("Arbeid som krever ekomnettautorisasjon", "/regelverk/nkom-arbeid-som-krever-ekomnettautorisasjon.pdf", "Hva som krever autorisasjon, og hva som ikke gjør det"),
        new("Autorisasjonsplikt", "/regelverk/nkom-autorisasjonsplikt.pdf", "Hvem som må ha autorisasjon"),
        new("Elektroskap og ekominstallasjoner", "/regelverk/nkom-elektroskap-og-ekominstallasjoner.pdf", "Ekom og sterkstrøm i samme skap"),
        new("Brannklasser for kabler", "/regelverk/nkom-brannklassifiseringskrav-til-kabler-versjon-1-2.pdf", "Hvilken brannklasse kablene skal ha"),
        new("Netteiers plikter og ansvar", "/regelverk/nkom-netteier-plikter-og-ansvar.pdf", "Kan sendes til kunden"),
        new("Hva er et ekomnett?", "/regelverk/nkom-hva-er-et-elektronisk-kommunikasjonsnett.pdf", "Hva som regnes som ekomnett"),
        new("Bruk av standarder", "/regelverk/nkom-bruk-av-standarder.pdf", "Hvilke standarder som gjelder for ekomnett"),
        new("Om NEK 700", "/regelverk/nkom-nek-700.pdf", "Nkoms omtale av normen for kabling")
    ];

    public static readonly Fil[] Nettsider =
    [
        new("DSB: Veileder for lading av elbil", "https://www.dsb.no/elsikkerhet/elektriske-anlegg-og-utstyr/veileder-for-lading-av-elbil/", "Kurs, vern og type ladeuttak"),
        new("DSB: Veiledning til FSE", "https://www.dsb.no/elsikkerhet/hms-og-elulykker/veiledning-til-forskrift-om-sikkerhet-ved-arbeid-i-og-drift-av-elektriske-anlegg/", "Opplæring og sikkerhet på jobben"),
        new("DSB: Komfyrvakt", "https://www.dsb.no/en/Safe-everyday-life/fire/What-you-should-know-about-stove-guard/", "Når det kreves komfyrvakt (engelsk side)"),
        new("DiBK: TEK17 § 11-12 med veiledning", "https://www.dibk.no/regelverk/byggteknisk-forskrift-tek17/11/iv/11-12", "Brannalarm og røykvarslere"),
        new("Datatilsynet: Kameraovervåking", "https://www.datatilsynet.no/personvern-pa-ulike-omrader/overvaking-og-sporing/kameraovervaking/", "Når det er lov, skilting og sletting"),
        new("Nkom: Tekniske krav til ekomnett", "https://nkom.no/fysiske-nett-og-infrastruktur/tekniske-krav-til-ekomnett", "Nyeste utgave av skjemaene")
    ];

    public static readonly Fil[] Normer =
    [
        new("NEK 400:2026 Elektriske lavspenningsinstallasjoner", "https://online.standard.no/nb/nek-400-2026", "Normen som viser hvordan kravene i FEL kan oppfylles"),
        new("NEK 399:2026 Tilknytningspunkt for el og ekom", "https://www.nek.no/wp-content/uploads/2026/05/Preview_NEK3992026no.pdf", "Forhåndsvisning hos NEK"),
        new("NEK 701 Kabling for ekom", "https://online.standard.no/nb/nek-701-2020", "Velg nyeste utgave i nettbutikken"),
        new("NS 3960 Brannalarmanlegg", "https://online.standard.no/en/ns-3960-2019", "Prosjektering, installasjon og kontroll")
    ];

    /// Regler for utstyr som står rett i en forskrift, så de kan brukes uten å kjøpe en norm.
    public static List<TegneRegel> Regler()
    {
        const string kilde = "Forskrift om brannforebygging § 7, bolig";
        return [new() { Rom = "kjokken", Symbol = "royk", Kilde = kilde }, new() { Rom = "stue", Symbol = "royk", Kilde = kilde }, new() { Rom = "gang", Symbol = "royk", Kilde = kilde }];
    }

    /// Legger til regler som mangler. Svaret er hvor mange.
    public static int LeggTil(TegneOppsett o, IEnumerable<TegneRegel> regler)
    {
        var nye = regler.Where(r => o.Symboler.Any(s => s.Id == r.Symbol) && !o.Regler.Any(x => x.Rom == r.Rom && x.Symbol == r.Symbol)).ToList();
        o.Regler.AddRange(nye);
        return nye.Count;
    }

    public sealed record Krav(string Tittel, string Tekst, string Kilde, string Lenke, bool Mangler = false);

    /// Det regelverket krever ut fra det som er tegnet. Mangler = noe på tegningen bør rettes.
    public static List<Krav> Kontroll(TegningInnhold t, TegneOppsett o)
    {
        const string fel = "1998-11-06-1060", ekomf = "2011-12-07-1206", tek = "2017-06-19-840", brann = "2015-12-17-1710";
        var utstyr = t.Utstyr.Where(u => u.St != ElektroTegningBeregning.Fjernes).Select(u => (U: u, S: ElektroTegningBeregning.Symbol(o, u.S))).Where(x => x.S is not null).ToList();
        var nytt = utstyr.Where(x => x.U.St != ElektroTegningBeregning.Finnes).ToList();
        bool Kat(params string[] k) => nytt.Any(x => k.Contains(x.S!.Kat));
        bool Sym(params string[] s) => nytt.Any(x => s.Contains(x.U.S));
        var bolig = t.Rom.Any(r => r.Type is "sove" or "stue");
        var ut = new List<Krav>();

        if (bolig)
        {
            var uten = t.Rom.Where(r => r.Type is "stue" or "kjokken" or "gang" && !utstyr.Any(x => x.U.S == "royk" && ElektroTegningBeregning.Rommet(t, x.U.X, x.U.Y) == r)).Select(r => r.Navn).ToList();
            if (uten.Count > 0)
            {
                ut.Add(new("Røykvarsler kan mangle", $"Ingen røykdetektor i: {Liste(uten)}. I bolig skal kjøkken, stue og sonen utenfor soverom og tekniske rom være dekket, og det skal være minst én i hver etasje.", "Forskrift om brannforebygging § 7", Til(brann, "§ 7."), true));
            }
        }
        var utenKurs = nytt.Where(x => x.S!.Kat == "elk" && x.U.S != "sskap" && string.IsNullOrWhiteSpace(x.U.Kurs)).Select(x => x.U.Kode).ToList();
        if (utenKurs.Count > 0)
        {
            ut.Add(new("Kurs er ikke fylt ut", $"Gjelder {Liste(utenKurs)}. Trykk på symbolet og skriv sikringsskap og kurs, så stemmer dokumentasjonen til eieren.", "FEL § 12", Til(fel, "§ 12."), true));
        }
        if (Kat("elk"))
        {
            ut.Add(new("Vurder risikoen før arbeidet starter", "Anlegget skal planlegges ut fra en vurdering av risikoen, og vurderingen hører med i dokumentasjonen.", "FEL § 16", Til(fel, "§ 16.")));
            ut.Add(new("Kontroll og samsvarserklæring", "Anlegget skal kontrolleres og prøves før det tas i bruk. Eieren skal ha samsvarserklæring og dokumentasjon. Ta vare på kopi av erklæringen i minst fem år.", "FEL §§ 12 og 13", Til(fel, "§ 12.")));
            ut.Add(new("Arbeidet må gjøres av et registrert elektroforetak", "Foretaket skal stå i Elvirksomhetsregisteret og bruke kvalifisert personell.", "FEK §§ 3 og 5", Til("2013-06-19-739", "§ 3.")));
        }
        if (Kat("net", "adg", "kam", "por"))
        {
            ut.Add(new("Ekomnett krever autorisasjon", "Den som er ansvarlig for å installere kabelnett for ekom, skal ha autorisasjon fra Nkom. Unntaket er utstyr som er laget for at hvem som helst kan montere det.", "Autorisasjonsforskriften § 3", Til(ekomf, "§ 3.")));
            ut.Add(new("Merk kablene og lever dokumentasjon", "Dokumentasjonen skal vise blant annet merking, uttak, jording og hvilke standarder som er brukt. Netteier skal ha samsvarserklæring. Ta vare på kopi i minst fem år. Nett i bolig for én husstand er unntatt.", "Autorisasjonsforskriften § 8", Til(ekomf, "§ 8.")));
            ut.Add(new("Velg kabel med riktig brannklasse", "Kravet avhenger av bygget og hvor kabelen ligger.", "Informasjonsblad fra Nkom", "/regelverk/nkom-brannklassifiseringskrav-til-kabler-versjon-1-2.pdf"));
        }
        if (Kat("kam"))
        {
            ut.Add(new("Kamera: skilt, formål og sletting", "Kunden må ha en lovlig grunn til å filme, sette opp skilt og slette opptakene. Datatilsynets tommelfingerregel er sletting etter sju dager.", "Datatilsynet", Nettsider[4].Url));
        }
        if (Sym("elsl", "motor", "dauto"))
        {
            ut.Add(new("Dører i rømningsvei må kunne åpnes uten nøkkel", "Kontroller låsing og adgangskontroll mot brannkonseptet før du bestiller.", "TEK17 § 11-14", Til(tek, "§ 11-14.")));
        }
        if (Kat("bra"))
        {
            ut.Add(new(bolig ? "Røykvarslere i ny bolig" : "Brannalarm", bolig
                ? "Røykvarslere skal ha fast strøm og batteri i reserve. Trengs det flere i samme bolig, skal de være koblet sammen."
                : "Bygg i risikoklasse 2 til 6 skal ha brannalarmanlegg. Små og oversiktlige bygg kan i noen tilfeller ha røykvarslere.", "TEK17 § 11-12", Til(tek, "§ 11-12.")));
        }
        if (bolig && nytt.Count > 0 && t.Rom.Any(r => r.Type == "kjokken"))
        {
            ut.Add(new("Komfyrvakt", "Kreves i nye boliger og når det legges ny kurs til komfyr.", "DSB", Nettsider[2].Url));
        }
        if (Sym("lader"))
        {
            ut.Add(new("Elbillader", "Følg DSBs veileder for kurs, jordfeilvern og type ladeuttak.", "DSB", Nettsider[0].Url));
            ut.Add(new("Klargjøring for lading", "Der kommunen krever parkering ved nybygg, skal plassene ha føringsvei og plass til ladeanlegg.", "TEK17 § 8-8", Til(tek, "§ 8-8.")));
        }
        return ut;
    }

    private static string Liste(List<string> l) => string.Join(", ", l.Take(8)) + (l.Count > 8 ? $" og {l.Count - 8} til" : "");
}
