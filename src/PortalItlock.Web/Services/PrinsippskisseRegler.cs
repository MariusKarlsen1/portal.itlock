using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Alt tegneren (wwwroot/js/prinsippskisse.js) trenger for å tegne én dør.
public class PrinsippskisseTegning
{
    public HashSet<string> Deler { get; set; } = [];
    public HashSet<string> Elektriske { get; set; } = [];
    /// Låskasse 1–3: «sol» (solenoid) eller «mot» (motor).
    public Dictionary<string, string> Laas { get; set; } = [];
    public bool ToFloyet { get; set; }
    /// «V» eller «H», sett fra utsiden.
    public string Hengsler { get; set; } = "V";
    /// «ut» eller «inn».
    public string Slaar { get; set; } = "ut";
    /// «KS» (arm) eller «HS» (glideskinne på hengselsiden).
    public string Automatikkside { get; set; } = "KS";
    /// Panikkbeslag på passiv fløy: «pad» (exit pad, opp og ned), «bort» (over), «opp» (over og opp) eller «stang» (over, opp og ned).
    /// Null = følger beslagene.
    public string? Panikk { get; set; }
    public string Panikktype => Panikk ?? (Har("pana") ? "stang" : "pad");
    /// Panikkbeslag på aktiv fløy og på enfløyet dør: «bort», «opp» eller «stang».
    public string PanikkAktiv { get; set; } = "bort";
    /// To sett sikkerhetssensorer: ett på hver fløy når døra også har to automatikker.
    public bool SensorBegge { get; set; }
    /// Sensorene følger automatikken, så passiv fløy får bare sensor når den har automatikk.
    public bool SensorPaaBegge => ToFloyet && Har("autop") && SensorBegge;
    /// Bare høyder som er endret for hånd. Resten følger reglene fra Dørmiljø.
    public Dictionary<string, int> Hoyder { get; set; } = [];
    /// Høyden på alt utstyret på veggen, i cm over ferdig gulv til senter.
    public Dictionary<string, int> AlleHoyder => PrinsippskisseRegler.Vegg.Where(Har).ToDictionary(k => k, k => Hoyder.GetValueOrDefault(k, PrinsippskisseRegler.Standardhoyde(this, k)));
    public List<string> Funksjoner { get; set; } = [];
    public bool Merking { get; set; }
    public bool VisHoyder { get; set; } = true;
    public bool BareDora { get; set; }
    public bool SvartHvitt { get; set; }
    public IReadOnlyDictionary<string, string> Navn => PrinsippskisseRegler.Navn;

    public bool Har(string kode) => Deler.Contains(kode);
    public bool ErElektrisk(string kode) => Har(kode) && (kode == "esl" || Elektriske.Contains(kode));
    public bool ErSolenoid => ErElektrisk("laas1") && Laas.GetValueOrDefault("laas1") == "sol";
    public bool HarAutomatikk => Har("auto") || Har("autop");
    public bool HarSensor => PrinsippskisseRegler.Sensorer.Any(Har);
}

/// Det som er valgt på skissen til én dør. Lagres på døra. Null = det som følger av døra og beslagene.
public class PrinsippskisseValg
{
    public string? Hengsler { get; set; }
    public string? Slaar { get; set; }
    public string? Automatikkside { get; set; }
    public string? Panikk { get; set; }
    public string? PanikkAktiv { get; set; }
    public bool? SensorBegge { get; set; }
    /// Låskasse 1–3: «mek», «sol» eller «mot».
    public Dictionary<string, string> Laas { get; set; } = [];
    public Dictionary<string, int> Hoyder { get; set; } = [];
    public bool Merking { get; set; }
    public bool VisHoyder { get; set; } = true;
    public bool BareDora { get; set; }
    public bool SvartHvitt { get; set; }

    public string TilJson() => JsonSerializer.Serialize(this);

    public static PrinsippskisseValg Les(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<PrinsippskisseValg>(json) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}

/// Reglene for prinsippskissen: hvilken del hver komponenttype blir, og hva som hører sammen.
/// Reglene er avtalt med kunden 28.12.2026 (forslag/prinsippskisse-regler).
public static partial class PrinsippskisseRegler
{
    public sealed record Del(string Kode, string Navn, string Gruppe, params string[] Typer);

    public static readonly string[] Sensorer = ["sen", "senh", "senk"];
    private static readonly string[] Laaskasser = ["laas1", "laas2", "laas3"];
    private static readonly string[] Elsluttstykker = ["esl", "slutt2", "slutt3"];
    private static readonly string[] BareTofloyet = ["autop", "lukp", "dreip", "koor", "pana", "panp", "medb", "skaate", "karmp", "karmp2", "mk2"];

    /// Utstyr på vegg. Utvendig: kinn, nokb, port, impu og albu. Resten sitter innvendig.
    public static readonly IReadOnlyList<string> Vegg = ["kinn", "kut", "nokb", "node", "impi", "impu", "albi", "albu", "port", "sir"];

    /// Høydene fra Dørmiljø-tegningene 1.1-1.9. De avhenger av hva som ellers sitter på samme side av døra.
    public static int Standardhoyde(PrinsippskisseTegning t, string kode) => kode switch
    {
        "port" => 130,
        "node" => 110,
        "impi" or "impu" => 100,
        "albi" or "albu" => 85,
        // Kortleser: 110 alene, 100 når nøkkelbryter, porttelefon eller KAC sitter over (1.1, 1.5 og 1.7).
        "kinn" => t.Har("nokb") || t.Har("port") ? 100 : 110,
        "kut" => t.Har("node") ? 100 : 110,
        // Nøkkelbryter: 100 (1.6 og 1.8), 110 når kortleseren sitter under (1.1).
        "nokb" => t.Har("kinn") ? 110 : 100,
        "sir" => 180,
        _ => throw new ArgumentOutOfRangeException(nameof(kode), kode, "Ikke utstyr på vegg")
    };

    /// Skilt 1 med ledig/opptatt på utsiden og låsevrider på innsiden. Har alltid med seg skilt 1.
    public const string WcSkilt = "wc";

    /// Alt som kan tegnes. Typer = andre navn på komponenttypen som gir samme del.
    public static readonly IReadOnlyList<Del> Deler =
    [
        new("laas1", "Låskasse 1", "Lås 1", "Låskasse"),
        new("solen", "Solenoidlås", "Lås 1", "Solenoidlås 1"),
        new("slutt1", "Sluttstykke 1", "Lås 1", "Sluttstykke", "Mekanisk sluttstykke"),
        new("esl", "Elektrisk sluttstykke", "Lås 1", "Elektrisk sluttstykke 1", "El sluttstykke", "Elsluttstykke"),
        new("stolpe1", "Stolpe 1", "Lås 1", "Stolpe"),
        new("syl1u", "Sylinder 1 utv", "Lås 1", "Sylinder utv", "Sylinder", "Sylinder 1"),
        new("syl1i", "Sylinder 1 innv.", "Lås 1", "Sylinder innv"),
        new("handtak", "Håndtak", "Lås 1", "Bøylehåndtak", "Dørhåndtak"),
        new("vrider", "Dørvrider", "Lås 1", "Vrider"),
        new("skilt1", "Skilt 1", "Lås 1", "Skilt", "Langskilt"),
        new(WcSkilt, "Skilt 1 med WC, ledig/opptatt", "Lås 1", "Skilt WC", "WC-skilt", "Langskilt WC"),
        new("laas2", "Låskasse 2", "Lås 2"),
        new("slutt2", "Sluttstykke 2", "Lås 2"),
        new("syl2u", "Sylinder 2 utv", "Lås 2", "Sylinder 2"),
        new("syl2i", "Sylinder 2 innv", "Lås 2"),
        new("skilt2", "Skilt 2", "Lås 2"),
        new("laas3", "Låskasse 3", "Lås 3"),
        new("slutt3", "Sluttstykke 3", "Lås 3"),
        new("auto", "Dørautomatikk", "Dørautomatikk", "Dørautomatikk 1", "Dørautomatikk aktiv fløy", "Slagdørsautomatikk", "Dørautomatikk passiv fløy", "Dørautomatikk 2"),
        new("sen", "Sikkerhetssensor", "Dørautomatikk", "Sikkerhetssensorer", "Flatscan"),
        new("senh", "Sikkerhetssensor HS", "Dørautomatikk", "Flatscan HS", "Sikkerhetssensor hengselside"),
        new("senk", "Sikkerhetssensor KS", "Dørautomatikk", "Flatscan KS", "Sikkerhetssensor karmside"),
        new("klemb", "Klemsikring bakkant", "Dørautomatikk"),
        new("klemf", "Klemsikring forkant", "Dørautomatikk"),
        new("kinn", "Kortleser inn", "Adgangskontroll", "Kortleser", "Kortleser utv"),
        new("kut", "Kortleser ut", "Adgangskontroll", "Kortleser innv"),
        new("styr", "Kortleser styreenhet", "Adgangskontroll"),
        new("impi", "Impulsbryter innv", "Adgangskontroll", "Impulsbryter", "Åpneknapp", "Åpneknapp innv"),
        new("impu", "Impulsbryter utv.", "Adgangskontroll", "Åpneknapp utv"),
        new("albi", "Albuebryter innv.", "Adgangskontroll", "Albuebryter"),
        new("albu", "Albuebryter utv.", "Adgangskontroll"),
        new("nokb", "Nøkkelbryter", "Adgangskontroll"),
        new("port", "Porttelefon", "Adgangskontroll"),
        new("luk", "Dørlukker aktiv fløy", "Dørlukker", "Dørlukker", "Dørlukker 1"),
        new("lukp", "Dørlukker passiv fløy", "Dørlukker", "Dørlukker 2"),
        new("drei", "Dreielager med glideskinne aktiv fløy", "Dørlukker", "Dreielager med glideskinne", "Dreielager", "Dørlukker dreielager"),
        new("dreip", "Dreielager med glideskinne passiv fløy", "Dørlukker", "Dreielager passiv fløy", "Dørlukker dreielager passiv fløy"),
        new("koor", "Dørkoordinator", "Dørlukker", "Koordinator", "Dørkoordinator m/dreielager", "Dørlukker koordinator"),
        new("pan", "Panikkbeslag/Skåte", "Panikkbeslag", "Panikkbeslag", "Rømningsbeslag", "Panikkbeslag passiv fløy", "Exit pad"),
        new("pana", "Panikkbeslag aktiv fløy", "Panikkbeslag", "Panikkbeslag gangfløy", "Panikkbeslag aktivfelt", "Panikkbeslag aktivt felt"),
        new("panp", "Panikkbeslag trykkpute passiv fløy", "Panikkbeslag", "Panikkbeslag trykkpute", "Panikkbeslag utstyr 5"),
        new("panu", "Panikkbeslag utvendig håndtak", "Panikkbeslag", "Panikkbeslag utv", "Panikkbeslag utvendig betjening", "Panikkbeslag utvendig vrider", "Panikkbeslag utstyr 6"),
        new("skaate", "Automatskåte", "Panikkbeslag", "Automatskåter"),
        new("medb", "Medbringer", "Panikkbeslag"),
        new("maga", "Magnetlås aktiv fløy", "Magnetlås og nødutstyr", "Magnetlås"),
        new("mag", "Magnetlås passiv fløy", "Magnetlås og nødutstyr"),
        new("nodm", "Nødutstyr mekanisk", "Magnetlås og nødutstyr"),
        new("node", "Nødutstyr elektrisk", "Magnetlås og nødutstyr", "KAC", "Nødknapp"),
        new("sir", "Sirene/døralarm", "Magnetlås og nødutstyr", "Sirene", "Døralarm"),
        new("karm", "Karmoverføring 1 aktiv fløy", "Karmoverføring", "Karmoverføring aktiv fløy", "Karmoverføring"),
        new("karm2", "Karmoverføring 2 aktiv fløy", "Karmoverføring", "Karmoverføring 2"),
        new("karmp", "Karmoverføring 1 passiv fløy", "Karmoverføring", "Karmoverføring passiv fløy"),
        new("karmp2", "Karmoverføring 2 passiv fløy", "Karmoverføring"),
        new("mk", "Magnetkontakt 1", "Annet", "Magnetkontakt", "Magnetkontakt aktiv fløy"),
        new("mk2", "Magnetkontakt 2", "Annet", "Magnetkontakt passiv fløy"),
        new("gren", "Grensesnittboks", "Annet"),
        new("kikk", "Kikkhull", "Annet", "Dørkikkert"),
    ];

    public static readonly IReadOnlyDictionary<string, string> Navn = Deler.Select(d => (d.Kode, d.Navn))
        // Nummer to på en tofløyet dør. Kan ikke velges for seg: én automatikk sitter alltid på aktiv fløy.
        .Append(("autop", "Dørautomatikk 2")).ToDictionary(d => d.Item1, d => d.Item2);

    // Dørautomatikk der komponenttypen sier siden: hengselside har glideskinne, karmside har arm.
    private const string AutoHs = "auto-hs", AutoKs = "auto-ks";
    private static readonly Del[] Automatikksider =
    [
        new(AutoHs, "Dørautomatikk HS, glideskinne", "Dørautomatikk", "Dørautomatikk HS", "Dørautomatikk hengselside", "Dørautomatikk glideskinne"),
        new(AutoKs, "Dørautomatikk KS, arm", "Dørautomatikk", "Dørautomatikk KS", "Dørautomatikk karmside", "Dørautomatikk arm"),
    ];

    private static readonly Dictionary<string, string> KodeForType = Deler.Concat(Automatikksider)
        .SelectMany(d => d.Typer.Prepend(d.Navn).Select(t => (Type: Norm(t), d.Kode)))
        .ToDictionary(x => x.Type, x => x.Kode);

    // Flere stykk av disse betyr «nummer to»: på passiv fløy, eller karmoverføring nr. 2.
    private static readonly Dictionary<string, string> NummerTo = new()
    {
        ["auto"] = "autop", ["luk"] = "lukp", ["drei"] = "dreip", ["karm"] = "karm2", ["karmp"] = "karmp2", ["albi"] = "albu",
        ["pan"] = "pana", ["maga"] = "mag", ["mk"] = "mk2"
    };

    // Komponenttyper som bevisst ikke tegnes: tilbehør, kabel, dørstopper o.l.
    [GeneratedRegex(@"utstyr|skruer|arm/skinne|blindplugg|dørstopper|^kabel|nkl\.?\s?bryter|karmoverføring|^diverse|kabelovergang", RegexOptions.IgnoreCase)]
    private static partial Regex TegnesIkke();

    private static string Norm(string navn)
    {
        var n = Regex.Replace(navn.ToLowerInvariant().Replace('.', ' ').Replace(',', ' '), @"\s+", " ").Trim();
        return n.Replace("innvendig", "innv").Replace("utvendig", "utv");
    }

    /// Delen en komponenttype tegnes som, eller null når den ikke tegnes.
    public static string? Kode(string? komponenttype) =>
        komponenttype is null ? null : KodeForType.GetValueOrDefault(Norm(komponenttype));

    /// Verdien i ComponentType.SkisseDel for typer som ikke skal tegnes.
    public const string Ingen = "ikke";

    /// Motorlås som egen type: blir den første låskassen som er ledig på døra.
    public const string Motorlaas = "motor";

    /// Måtene et panikkbeslag kan låse på: over (bort i karmen eller den andre fløyen), opp og ned.
    public static readonly IReadOnlyList<(string Kode, string Navn)> Panikktyper =
        [("bort", "Over"), ("opp", "Over og opp"), ("stang", "Over, opp og ned"), ("pad", "Exit pad, opp og ned")];

    // Panikkbeslag der komponenttypen sier hvilken fløy det sitter på og hvordan det låser. Tegnes som «pana» og «pan».
    private sealed record Panikkvariant(string Kode, string Navn, string? Aktiv, string? Passiv);
    private static readonly Panikkvariant[] Panikkvarianter =
    [
        new("pana-opp", "Panikkbeslag aktiv fløy: over og opp", "opp", null),
        new("pana-stang", "Panikkbeslag aktiv fløy: over, opp og ned", "stang", null),
        new("pan-bort", "Panikkbeslag passiv fløy: over", null, "bort"),
        new("pan-opp", "Panikkbeslag passiv fløy: over og opp", null, "opp"),
        new("pan-stang", "Panikkbeslag passiv fløy: over, opp og ned", null, "stang"),
        new("pan-pad", "Panikkbeslag passiv fløy: exit pad, opp og ned", null, "pad"),
        new("pan-begge-opp", "Panikkbeslag begge fløyer: over på aktiv, over og opp på passiv", "bort", "opp"),
        new("pan-begge-stang", "Panikkbeslag begge fløyer: over på aktiv, over, opp og ned på passiv", "bort", "stang"),
    ];

    /// En tegning av panikkbeslag som krever at flere komponenttyper ligger på døra samtidig.
    public sealed record Regel(string Del, IReadOnlyDictionary<int, int> Typer);

    public static async Task<List<Regel>> HentReglerAsync(ApplicationDbContext db) =>
        [.. (await db.SkisseRegler.AsNoTracking().Include(r => r.Typer).Where(r => !r.Skjult).OrderBy(r => r.Id).ToListAsync())
            .Where(r => r.Typer.Sum(t => t.Antall) > 1)
            .Select(r => new Regel(r.Del, r.Typer.GroupBy(t => t.ComponentTypeId).ToDictionary(g => g.Key, g => g.Sum(t => t.Antall))))];

    // Reglene der alle typene ligger på døra. Inngår en regel i en større som også slår til, gjelder bare den største.
    private static List<Regel> Treff(IEnumerable<DorKomponent> beslag, IReadOnlyList<Regel> regler)
    {
        var paa = beslag.Where(k => k.Type is not null).GroupBy(k => k.Type!.Id).ToDictionary(g => g.Key, g => g.Sum(k => Math.Max(1, k.Antall)));
        var treff = regler.Where(r => r.Typer.All(t => paa.GetValueOrDefault(t.Key) >= t.Value)).ToList();
        return [.. treff.Where(r => !treff.Any(s => s != r && s.Typer.Values.Sum() > r.Typer.Values.Sum() && r.Typer.All(t => s.Typer.GetValueOrDefault(t.Key) >= t.Value)))];
    }

    private static bool ErPanikk(string? del) => del is "pan" or "pana" || Panikkvarianter.Any(p => p.Kode == del);

    /// Det en komponenttype kan kobles til på siden under Administrasjon.
    public static readonly IReadOnlyList<Del> Koblinger =
        [.. Deler.TakeWhile(d => d.Kode != "slutt1"), new(Motorlaas, "Motorlås", "Lås 1"), .. Deler.SkipWhile(d => d.Kode != "slutt1").TakeWhile(d => d.Kode != "sen"),
            .. Automatikksider, .. Deler.SkipWhile(d => d.Kode != "sen").TakeWhile(d => d.Kode != "skaate"),
            .. Panikkvarianter.Select(p => new Del(p.Kode, p.Navn, "Panikkbeslag")), .. Deler.SkipWhile(d => d.Kode != "skaate")];

    /// Listen under «Se skisser»: alt som kan tegnes, og motorlås som egen type.
    public static readonly IReadOnlyList<Del> Valgbare =
        [.. Deler.TakeWhile(d => d.Kode != "slutt1"), new(Motorlaas, "Motorlås", "Lås 1"), .. Deler.SkipWhile(d => d.Kode != "slutt1")];

    /// Delen i «Se skisser» som en kobling hører til, f.eks. automatikk HS under Dørautomatikk.
    public static string ValgbarKode(string del) => del switch
    {
        AutoHs or AutoKs => "auto",
        _ when del.StartsWith("pana-") => "pana",
        _ when del.StartsWith("pan-") => "pan",
        _ => del
    };

    /// Delen typen tegnes som: valgt for hånd, ellers etter navnet. Null når den ikke tegnes.
    public static string? DelFor(string? navn, string? valgt)
    {
        if (valgt == Ingen)
        {
            return null;
        }
        if (valgt == "autop")
        {
            return "auto";
        }
        if (valgt is not null && Koblinger.Any(d => d.Kode == valgt))
        {
            return valgt;
        }
        if (navn is null)
        {
            return null;
        }
        var n = Norm(navn);
        if (n is "motorlås" or "motorlås 1" or "motorlås 2" or "motorlås 3")
        {
            return Motorlaas;
        }
        // Sensorer heter ofte noe eget, f.eks. «Flatscan HS og KS». Ordene for siden avgjør.
        if (Kode(navn) is null && Regex.IsMatch(n, "flatscan|flatskan|sikkerhetssensor") && !TegnesIkke().IsMatch(navn))
        {
            return (Regex.IsMatch(n, @"\bhs\b|hengsel"), Regex.IsMatch(n, @"\bks\b|karmside")) switch { (true, false) => "senh", (false, true) => "senk", _ => "sen" };
        }
        return Kode(navn);
    }

    /// Typer uten del som bør kobles. Tilbehør, kabel o.l. skal ikke tegnes.
    public static bool ManglerKobling(string navn, string? valgt) =>
        valgt != Ingen && DelFor(navn, valgt) is null && !TegnesIkke().IsMatch(navn);

    /// En dør med bare denne delen, til bildet på siden under Administrasjon.
    public static PrinsippskisseTegning Eksempel(string kode)
    {
        var t = new PrinsippskisseTegning { ToFloyet = kode == "mag" || BareTofloyet.Contains(kode), VisHoyder = false };
        if (kode is "solen" or Motorlaas)
        {
            t.Elektriske.Add("laas1");
            t.Laas["laas1"] = kode == "solen" ? "sol" : "mot";
        }
        if (Panikkvarianter.FirstOrDefault(p => p.Kode == kode) is { } variant)
        {
            t.ToFloyet = true;
            SettPanikk(t, variant);
            return t;
        }
        if (kode is AutoHs or AutoKs)
        {
            t.Automatikkside = kode == AutoHs ? "HS" : "KS";
            kode = "auto";
        }
        t.Deler.Add(kode is "solen" or Motorlaas ? "laas1" : kode);
        if (kode == WcSkilt) t.Deler.Add("skilt1");
        return t;
    }

    // Siden dørautomatikken sitter på, når teksten sier det: hengselside har glideskinne, karmside har arm.
    private static string? SideFraTekst(string tekst)
    {
        var hs = Regex.IsMatch(tekst, @"\bhs\b|hengselside|skinne", RegexOptions.IgnoreCase);
        var ks = Regex.IsMatch(tekst, @"\bks\b|karmside|(?<!al|k)arm\b", RegexOptions.IgnoreCase);
        return hs == ks ? null : hs ? "HS" : "KS";
    }

    // Plasseringen på døra går først, så komponenttypen og varen, så armen eller glideskinnen som ligger på døra.
    private static string? SideFraBeslag(IEnumerable<DorKomponent> beslag)
    {
        var alle = beslag.Select(k => (K: k, Del: DelFor(k.Type?.Navn, k.Type?.SkisseDel), Type: k.Type?.Navn ?? "", Vare: k.Component?.Navn ?? "")).ToList();
        var auto = alle.Where(x => x.Del is "auto" or AutoHs or AutoKs).ToList();
        if (auto.Count == 0)
        {
            return null;
        }
        return Enig(auto.Select(x => x.K.Plassering switch { DorKomponentPlassering.Hengselside => "HS", DorKomponentPlassering.Karmside => "KS", _ => null }))
            ?? Enig(auto.Select(x => x.Del switch { AutoHs => "HS", AutoKs => "KS", _ => SideFraTekst(x.Type) ?? SideFraTekst(x.Vare) }))
            ?? Enig(alle.Where(x => x.Del is null && x.Type.Contains("automatikk", StringComparison.OrdinalIgnoreCase) && !x.Type.Contains("koordinator", StringComparison.OrdinalIgnoreCase))
                .Select(x => SideFraTekst(x.Vare) ?? SideFraTekst(x.Type)));

        static string? Enig(IEnumerable<string?> sider) => sider.OfType<string>().Distinct().ToList() is [var en] ? en : null;
    }

    private static void SettPanikk(PrinsippskisseTegning t, Panikkvariant p)
    {
        if (p.Aktiv is not null)
        {
            t.Deler.Add("pana");
            t.PanikkAktiv = p.Aktiv;
        }
        if (p.Passiv is not null)
        {
            t.Deler.Add("pan");
            t.Panikk = p.Passiv;
        }
    }

    /// Skissen for en dør, ut fra komponenttypene til beslagene på den.
    public static (PrinsippskisseTegning Tegning, List<string> Merknader) FraDor(Dor dor, PrinsippskisseValg valg, IReadOnlyList<Regel>? regler = null)
    {
        var t = new PrinsippskisseTegning
        {
            ToFloyet = dor.ToFloyet, Merking = valg.Merking, VisHoyder = valg.VisHoyder, BareDora = valg.BareDora,
            SvartHvitt = valg.SvartHvitt, Hoyder = new(valg.Hoyder)
        };
        var merknader = new List<string>();
        SettSlag(t, dor.Slagretning, valg);

        var beslag = dor.Komponenter.Where(k => !k.ErOpsjon).ToList();
        var antall = new Dictionary<string, int>();
        var ukjente = new List<string>();
        var motorlaaser = 0;
        regler ??= [];
        var treff = Treff(beslag, regler);
        var brukt = treff.SelectMany(r => r.Typer.Keys).ToHashSet();
        // Bare en regel som gir selve panikkbeslaget, erstatter panikkbeslaget typen gir alene.
        var bruktTilPanikk = treff.Where(r => ErPanikk(r.Del)).SelectMany(r => r.Typer.Keys).ToHashSet();
        foreach (var r in treff)
        {
            if (Panikkvarianter.FirstOrDefault(p => p.Kode == r.Del) is { } samlet)
            {
                SettPanikk(t, samlet);
            }
            else
            {
                t.Deler.Add(r.Del);
                if (r.Del == "pana") t.PanikkAktiv = "bort";
            }
        }
        foreach (var k in beslag)
        {
            var type = k.Type?.Navn;
            var vare = (k.Component?.Navn ?? "").ToLowerInvariant();
            var del = DelFor(type, k.Type?.SkisseDel);
            // Typen er med i en regel som slo til. Da gjelder regelen i stedet for det typen gir alene.
            if (k.Type is not null && (del is null && brukt.Contains(k.Type.Id) || ErPanikk(del) && bruktTilPanikk.Contains(k.Type.Id)))
            {
                continue;
            }
            if (del == Motorlaas)
            {
                motorlaaser++;
                continue;
            }
            var kode = vare.Contains("koordinator") && k.Type?.SkisseDel is null ? "koor" : del;
            if (kode is null)
            {
                if (type is null)
                {
                    ukjente.Add($"{k.Component?.Navn ?? "Ukjent vare"} (mangler komponenttype)");
                }
                else if (regler.Any(r => r.Typer.ContainsKey(k.Type!.Id)))
                {
                    merknader.Add($"«{type}» tegnes bare sammen med andre typer, og de ligger ikke på døra.");
                }
                else if (ManglerKobling(type, k.Type?.SkisseDel))
                {
                    ukjente.Add(type);
                }
                continue;
            }

            if (Panikkvarianter.FirstOrDefault(p => p.Kode == kode) is { } variant)
            {
                SettPanikk(t, variant);
                // To like beslag for passiv fløy betyr ett på hver fløy.
                if (variant.Aktiv is null) antall["pan"] = antall.GetValueOrDefault("pan") + Math.Max(1, k.Antall);
                continue;
            }

            // En motorlås er motorlås også når den er valgt som låskasse 2 eller 3. Det ser vi av den vanlige typen på varen, eller av varenavnet.
            var vanlig = DelFor(k.Component?.Type?.Navn, k.Component?.Type?.SkisseDel);
            var motor = vanlig == Motorlaas || vare.Contains("motorlås");
            if (Laaskasser.Contains(kode) && (motor || kode == "laas1" && (vanlig == "solen" || vare.Contains("solenoid"))))
            {
                t.Elektriske.Add(kode);
                t.Laas[kode] = motor ? "mot" : "sol";
            }
            else if (kode is "slutt1" or "slutt2" or "slutt3" && ErElsluttstykke(vare))
            {
                if (kode == "slutt1") kode = "esl";
                else t.Elektriske.Add(kode);
            }
            else if (kode is "impi" or "impu" && vare.Contains("albue"))
            {
                kode = kode == "impi" ? "albi" : "albu";
            }
            else if (kode == "sen")
            {
                kode = k.Plassering switch { DorKomponentPlassering.Hengselside => "senh", DorKomponentPlassering.Karmside => "senk", _ => "sen" };
            }
            if (kode is "pan" && Regex.IsMatch(vare, @"\bpad\b|exitpad"))
            {
                t.Panikk = "pad";
            }
            if (kode is AutoHs or AutoKs)
            {
                kode = "auto";
            }
            if (kode == "skilt1" && Regex.IsMatch(vare, @"\bwc\b"))
            {
                kode = WcSkilt;
            }

            t.Deler.Add(kode);
            antall[kode] = antall.GetValueOrDefault(kode) + Math.Max(1, k.Antall);
        }

        foreach (var (en, to) in NummerTo)
        {
            if (antall.GetValueOrDefault(en) > 1 && (dor.ToFloyet || to != "mag" && !BareTofloyet.Contains(to)))
            {
                t.Deler.Add(to);
            }
        }
        // Motorlås som egen type er låskasse 1, eller låskasse 2 når døra har en låskasse 1 fra før.
        foreach (var l in Laaskasser.Where(l => !t.Har(l) && !(l == "laas1" && t.Har("solen"))).Take(motorlaaser).ToList())
        {
            t.Deler.Add(l);
            t.Elektriske.Add(l);
            t.Laas[l] = "mot";
        }
        if (t.Deler.Remove("solen"))
        {
            t.Deler.Add("laas1");
            t.Elektriske.Add("laas1");
            t.Laas["laas1"] = "sol";
        }
        foreach (var (l, type) in valg.Laas.Where(x => t.Har(x.Key)))
        {
            if (type is "sol" or "mot")
            {
                t.Elektriske.Add(l);
                t.Laas[l] = type;
            }
            else
            {
                t.Elektriske.Remove(l);
                t.Laas.Remove(l);
            }
        }
        t.Automatikkside = valg.Automatikkside is "KS" or "HS" ? valg.Automatikkside : SideFraBeslag(beslag) ?? "KS";
        if (!dor.ToFloyet && antall.GetValueOrDefault("auto") > 1)
        {
            merknader.Add("Enfløyet dør med flere dørautomatikker. Skissen viser én.");
        }
        // På enfløyet dør er det bare ett panikkbeslag, uansett hvilken fløy komponenttypen er laget for.
        if (!dor.ToFloyet)
        {
            if (t.Deler.Remove("pana"))
            {
                t.Deler.Add("pan");
            }
            else if (t.Panikk is "opp" or "stang")
            {
                t.PanikkAktiv = t.Panikk;
            }
        }
        if (Panikktyper.Any(p => p.Kode == valg.Panikk))
        {
            t.Panikk = valg.Panikk;
        }
        if (valg.PanikkAktiv is "bort" or "opp" or "stang")
        {
            t.PanikkAktiv = valg.PanikkAktiv;
        }

        // Ting som sitter på samme sted: bare én av dem tegnes.
        if (t.Har(WcSkilt))
        {
            t.Deler.Add("skilt1");
            if (t.Har("syl1u") || t.Har("syl1i"))
            {
                merknader.Add("Døra har både WC-skilt og sylinder 1. Skissen viser ledig/opptatt i skiltet, ikke sylinderen.");
            }
        }
        if (t.Har("handtak") && t.Deler.Remove("vrider"))
        {
            merknader.Add("Døra har både håndtak og dørvrider. Skissen viser håndtaket.");
        }
        if (t.Har("panu") && (t.Har("handtak") || t.Har("vrider")))
        {
            merknader.Add("Panikkbeslaget har eget håndtak på utsiden. Dørvrider eller håndtak er ikke tegnet der.");
        }
        if (t.ErSolenoid && t.Deler.Remove("esl"))
        {
            t.Deler.Add("slutt1");
            merknader.Add("Solenoidlås går mot vanlig sluttstykke 1, men døra har elektrisk sluttstykke. Skissen viser et vanlig sluttstykke.");
        }
        else if (t.Har("esl"))
        {
            t.Deler.Remove("slutt1");
        }
        if (t.ErSolenoid && t.Deler.Add("slutt1"))
        {
            merknader.Add("Solenoidlås skal ha sluttstykke 1. Det er tegnet, men ligger ikke blant beslagene på døra.");
        }
        t.SensorBegge = valg.SensorBegge ?? Sensorer.Any(s => antall.GetValueOrDefault(s) > 1);
        if (Sensorer.Count(t.Har) > 1)
        {
            t.Deler.ExceptWith(Sensorer);
            t.Deler.Add("sen");
        }

        // Karmoverføring som kreves, tegnes selv om den ikke er lagt på døra ennå.
        if (Laaskasser.Any(t.ErElektrisk) && !t.Har("karm") && !t.Har("karm2"))
        {
            t.Deler.Add("karm");
            merknader.Add($"{(t.ErSolenoid ? "Solenoidlås" : "Motorlås")} må ha karmoverføring på aktiv fløy. Den er tegnet, men ligger ikke blant beslagene på døra.");
        }
        if (LeggPassivKarm(t))
        {
            merknader.Add("Elektrisk sluttstykke på tofløyet dør må ha karmoverføring på passiv fløy. Den er tegnet, men ligger ikke blant beslagene på døra.");
        }

        var luk = (t.Har("luk"), t.Har("lukp"));
        if (RettDorlukkere(t))
        {
            if (t.Har("luk") && !luk.Item1 || t.Har("lukp") && !luk.Item2)
            {
                merknader.Add("Dørkoordinator skal ha dørlukker på begge fløyene. Den som mangler er tegnet, men ligger ikke blant beslagene på døra.");
            }
            if (luk.Item1 && !t.Har("luk") || luk.Item2 && !t.Har("lukp"))
            {
                merknader.Add(t.ToFloyet && t.Har("koor")
                    ? "Fløyen med dørautomatikk har dreielager i koordinatorskinnen. Dørlukkeren på den fløyen er ikke tegnet."
                    : "En fløy med dørautomatikk eller dreielager kan ikke ha dørlukker. Dørlukkeren er ikke tegnet der.");
            }
        }

        if (dor.Brann is not null && Regex.IsMatch(dor.Brann, @"\d{2}"))
        {
            t.Funksjoner.Add("Brann");
        }
        if (dor.Funksjoner.Any(f => Regex.IsMatch(f.Navn, "rømning|nødutgang|panikk", RegexOptions.IgnoreCase)))
        {
            t.Funksjoner.Add("Rømning");
        }

        merknader.AddRange(Varsler(t));
        if (ukjente.Count > 0)
        {
            merknader.Add($"Ikke tegnet, fordi komponenttypen ikke har en regel: {string.Join(", ", ukjente.Distinct())}. En administrator kan koble typen til en del under Prinsippskisser.");
        }
        return (t, merknader);
    }

    private static bool ErElsluttstykke(string vare) =>
        Regex.IsMatch(vare, @"elektrisk\s+sluttstykke|\bel\.?\s?-?sluttstykke");

    // Slagretningen på døra er H eller V sett fra siden døra slår mot. Skissen trenger den sett fra utsiden.
    private static void SettSlag(PrinsippskisseTegning t, string? slagretning, PrinsippskisseValg valg)
    {
        var s = (slagretning ?? "").Trim().ToLowerInvariant();
        t.Slaar = valg.Slaar is "ut" or "inn" ? valg.Slaar : Regex.IsMatch(s, @"\binn") ? "inn" : "ut";
        var hoyre = Regex.IsMatch(s, @"\b(h|r)\b|høyre");
        t.Hengsler = valg.Hengsler is "V" or "H" ? valg.Hengsler : hoyre != (t.Slaar == "inn") ? "H" : "V";
        if (s.Length == 0 && valg.Hengsler is null)
        {
            t.Hengsler = "V";
        }
    }

    /// Motorlås og solenoidlås har alltid karmoverføring på aktiv fløy.
    public static bool MaaHaKarm(PrinsippskisseTegning t) => Laaskasser.Any(t.ErElektrisk);

    /// Tofløyet dør med elektrisk sluttstykke må ha karmoverføring på passiv fløy.
    public static bool LeggPassivKarm(PrinsippskisseTegning t) =>
        t.ToFloyet && Elsluttstykker.Any(t.ErElektrisk) && !t.Har("karmp") && !t.Har("karmp2") && t.Deler.Add("karmp");

    /// En fløy med dørautomatikk eller dreielager har aldri dørlukker.
    /// Dørkoordinator: dørlukker på begge fløyene, men dreielager der fløyen har automatikk.
    /// Koordinatoren og dreielageret tegnes alltid på motsatt side av automatikken.
    /// Sant når noe ble endret.
    public static bool RettDorlukkere(PrinsippskisseTegning t)
    {
        var endret = false;
        foreach (var (auto, luk, drei) in new[] { ("auto", "luk", "drei"), ("autop", "lukp", "dreip") })
        {
            if (t.Har(auto) || t.Har(drei))
            {
                endret |= t.Deler.Remove(luk);
            }
            else if (t.ToFloyet && t.Har("koor"))
            {
                endret |= t.Deler.Add(luk);
            }
        }
        return endret;
    }

    /// Huker av eller fjerner en del på siden under Administrasjon, og retter det som hører sammen.
    public static void Veksle(PrinsippskisseTegning t, string kode, bool paa)
    {
        if (kode == "solen")
        {
            if (paa) SettLaas(t, "laas1", "sol");
            else { FjernLaastype(t, "laas1"); t.Deler.Remove("laas1"); }
            return;
        }
        if (kode == Motorlaas)
        {
            // Samme som på dørene: den første låskassen som er ledig.
            if (paa && Laaskasser.FirstOrDefault(l => !t.Har(l)) is { } ledig) SettLaas(t, ledig, "mot");
            if (!paa)
            {
                foreach (var l in Laaskasser.Where(l => t.Laas.GetValueOrDefault(l) == "mot").ToList())
                {
                    FjernLaastype(t, l);
                    t.Deler.Remove(l);
                }
            }
            return;
        }
        if (kode == "laas1" && paa && t.ErSolenoid)
        {
            FjernLaastype(t, "laas1");
            return;
        }
        if (!paa)
        {
            t.Deler.Remove(kode);
            if (kode == "auto") t.Deler.Remove("autop");
            if (kode == "skilt1") t.Deler.Remove(WcSkilt);
            if (Laaskasser.Contains(kode)) FjernLaastype(t, kode);
            if (kode is "auto" or "autop" or "drei" or "dreip") RettDorlukkere(t);
            if (kode is "karm" or "karm2" && MaaHaKarm(t) && !t.Har("karm") && !t.Har("karm2")) t.Deler.Add("karm");
            return;
        }

        t.Deler.Add(kode);
        if (kode == "autop") t.Deler.Add("auto");
        if (kode == WcSkilt) t.Deler.Add("skilt1");
        switch (kode)
        {
            case "handtak": t.Deler.Remove("vrider"); break;
            case "vrider": t.Deler.Remove("handtak"); break;
            case "slutt1": t.Deler.Remove("esl"); break;
            case "esl":
                t.Deler.Remove("slutt1");
                if (t.ErSolenoid) FjernLaastype(t, "laas1");
                break;
            // Det som ble huket av sist, gjelder.
            case "luk": t.Deler.ExceptWith(["auto", "autop", "drei"]); RettDorlukkere(t); break;
            case "lukp": t.Deler.ExceptWith(["autop", "dreip"]); break;
            case "koor" or "auto" or "autop" or "drei" or "dreip": RettDorlukkere(t); break;
            case "sen": t.Deler.ExceptWith(["senh", "senk"]); break;
            case "senh" or "senk": t.Deler.Remove("sen"); break;
        }
        LeggPassivKarm(t);
    }

    /// Egen høyde for utstyr på vegg, i cm over ferdig gulv. Tomt eller standardhøyden fjerner den.
    public static void SettHoyde(PrinsippskisseTegning t, Dictionary<string, int> hoyder, string kode, string? verdi)
    {
        if (int.TryParse(verdi, out var cm) && Math.Clamp(cm, 20, 230) is var h && h != Standardhoyde(t, kode))
        {
            hoyder[kode] = h;
        }
        else
        {
            hoyder.Remove(kode);
        }
    }

    /// type: «mek», «sol» eller «mot».
    public static void SettLaas(PrinsippskisseTegning t, string kode, string type)
    {
        if (type is not ("sol" or "mot"))
        {
            FjernLaastype(t, kode);
            return;
        }
        t.Deler.Add(kode);
        t.Elektriske.Add(kode);
        t.Laas[kode] = type;
        if (!t.Har("karm2")) t.Deler.Add("karm");
        if (type == "sol")
        {
            t.Deler.Remove("esl");
            t.Deler.Add("slutt1");
            if (!Elsluttstykker.Any(t.ErElektrisk)) t.Deler.ExceptWith(["karmp", "karmp2"]);
        }
    }

    // Uten elektrisk lås trengs ikke karmoverføringen på aktiv fløy.
    private static void FjernLaastype(PrinsippskisseTegning t, string kode)
    {
        var varElektrisk = t.Elektriske.Remove(kode);
        t.Laas.Remove(kode);
        if (varElektrisk && !Laaskasser.Any(t.ErElektrisk)) t.Deler.ExceptWith(["karm", "karm2"]);
    }

    /// Ting som bør sjekkes på døra.
    public static List<string> Varsler(PrinsippskisseTegning t)
    {
        var v = new List<string>();
        var elLaas = Laaskasser.Any(t.ErElektrisk);
        var karm = t.Har("karm") || t.Har("karm2");
        if (elLaas && !karm) v.Add("Solenoidlås og motorlås må ha karmoverføring på aktiv fløy.");
        if (karm && !elLaas)
        {
            v.Add(Laaskasser.Any(t.Har)
                ? "Karmoverføring på aktiv fløy, men låsen er mekanisk. Sjekk om låskassen skal være solenoidlås eller motorlås."
                : "Karmoverføring på aktiv fløy, men ingen låskasse å føre kabelen til.");
        }
        if (t.ToFloyet && Elsluttstykker.Any(t.ErElektrisk) && !t.Har("karmp") && !t.Har("karmp2"))
            v.Add("Elektrisk sluttstykke i passiv fløy, men ingen karmoverføring på passiv fløy.");
        if (t.ToFloyet && t.Deler.Count > 0 && !t.Har("pan") && !t.Har("skaate"))
            v.Add("Tofløyet dør uten skåte eller stangbeslag på passiv fløy.");
        if (t.Har("drei") && !t.Har("auto") || t.ToFloyet && t.Har("dreip") && !t.Har("autop"))
            v.Add("Dreielager på en fløy uten dørautomatikk. Sjekk om fløyen skal ha dørlukker.");
        if (t.ToFloyet && t.Har("koor") && (!t.Har("luk") && !t.Har("auto") && !t.Har("drei") || !t.Har("lukp") && !t.Har("autop") && !t.Har("dreip")))
            v.Add("Dørkoordinator må ha dørlukker eller dreielager på begge fløyene.");
        if (t.ToFloyet && t.Har("pana") && !t.Har("pan"))
            v.Add("Panikkbeslag bare på aktiv fløy. Sjekk hvordan passiv fløy åpnes ved rømning.");
        if (t.ToFloyet && t.HarSensor && t.Har("autop") && !t.SensorBegge)
            v.Add("To dørautomatikker, men bare ett sett sikkerhetssensorer. Passiv fløy er tegnet uten sensor.");
        if (t.HarSensor && !t.HarAutomatikk) v.Add("Døra har sikkerhetssensor, men ingen dørautomatikk.");
        if (t.Funksjoner.Contains("Brann") && t.Deler.Count > 0 && !t.Har("luk") && !t.Har("auto"))
            v.Add("Branndør uten dørlukker eller automatikk.");
        if (t.Funksjoner.Contains("Rømning") && (t.Har("mag") || t.Har("maga")) && !t.Har("node"))
            v.Add("Magnetlås i rømningsvei uten elektrisk nødutstyr. Sjekk hvordan den åpnes.");
        if (!t.ToFloyet && BareTofloyet.Where(k => k != "autop" && t.Har(k)).Select(k => Navn[k]).ToList() is { Count: > 0 } to)
            v.Add($"Tegnes bare på tofløyet dør: {string.Join(", ", to)}.");
        return v;
    }

    public sealed record Mal(string Navn, bool ToFloyet, string Deler, string Laas = "", string Funksjoner = "", string? Passiv = null);

    /// Eksempeldører på siden under Administrasjon. Laas: «laas2:mot». «slutt2» alene = elektrisk.
    public static readonly IReadOnlyList<Mal> Maler =
    [
        new("Enkel dør med lås", false, "laas1 slutt1 vrider syl1u syl1i"),
        new("Kortleser og elektrisk sluttstykke", false, "laas1 esl vrider syl1u syl1i luk kinn impi", "", "Brann Rømning"),
        new("Egen nattlås med elektrisk sluttstykke", false, "laas1 slutt1 vrider skilt1 laas2 slutt2 skilt2 syl2u syl2i luk kinn impi", "slutt2"),
        new("Kode utvendig, knapp innvendig", false, "laas1 esl vrider syl1u syl1i kikk kinn impi styr"),
        new("Nødutgang, nattlås og vrider", false, "laas1 slutt1 vrider nodm laas2 slutt2 luk karm sir styr", "laas2:mot", "Rømning"),
        new("Nødutgang, to nattlåser og bøylehåndtak", false, "handtak laas2 slutt2 laas3 slutt3 karm node sir luk styr", "laas2:mot laas3:mot", "Rømning"),
        new("Panikkbeslag", false, "laas1 slutt1 syl1u syl1i vrider pan luk", "", "Brann Rømning"),
        new("Dørautomatikk og kortleser", false, "laas1 esl vrider syl1u auto klemb sen kinn albi albu"),
        new("Tofløyet nødutgang, tre låser", true, "laas1 slutt1 vrider syl1i laas2 slutt2 laas3 slutt3 skaate karm node sir", "laas2:mot laas3:mot", "Rømning"),
        new("Tofløyet nødutgang, stangbeslag på passiv fløy", true, "handtak laas2 slutt2 laas3 slutt3 pan luk karm node sir", "laas2:mot laas3:mot", "Rømning"),
        new("Tofløyet, magnetlås og rømningsbeslag", true, "laas1 slutt1 syl1u syl1i skilt1 handtak laas2 syl2u syl2i skilt2 pan mag luk karm nokb node kut kinn", "laas1:sol", "Rømning"),
        new("Tofløyet branndør, magnet på begge fløyer", true, "laas1 slutt1 vrider skilt1 pan mag maga medb koor luk lukp kut kinn node", "", "Brann Rømning"),
        new("Tofløyet branndør, rømningsbeslag og el. sluttstykke", true, "laas1 esl vrider syl1u syl1i pan mag medb koor luk lukp karmp nokb impi kinn", "", "Brann Rømning"),
        new("Tofløyet med automatikk og automatskåter", true, "laas1 esl vrider syl1u syl1i skaate mag medb auto autop karmp kinn impi node", "", "Brann Rømning"),
        new("Panikkbeslag, magnetlås og motorlås", false, "pan vrider laas2 slutt2 karm maga luk kinn kut node", "laas2:mot", "Brann Rømning"),
        new("Tofløyet, panikkbeslag på begge fløyer", true, "pan pana vrider mag maga medb koor luk lukp kinn kut node", "", "Brann Rømning"),
        new("Tofløyet, koordinator og automatikk på aktiv fløy", true, "laas1 esl vrider syl1u pan mag maga medb koor auto lukp karmp kinn albi albu node", "", "Brann Rømning"),
        new("Tofløyet, panikkbeslag: over på aktiv, over og opp på passiv", true, "pan pana vrider medb koor luk lukp", "", "Brann Rømning", "opp"),
    ];

    public static void BrukMal(PrinsippskisseTegning t, Mal mal)
    {
        static string[] Ord(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        t.ToFloyet = mal.ToFloyet;
        t.Deler = [.. Ord(mal.Deler)];
        t.Funksjoner = [.. Ord(mal.Funksjoner)];
        t.Slaar = "ut";
        t.Automatikkside = "KS";
        t.SensorBegge = false;
        t.Panikk = mal.Passiv;
        t.PanikkAktiv = "bort";
        t.Elektriske = [];
        t.Laas = [];
        foreach (var l in Ord(mal.Laas).Select(l => l.Split(':')))
        {
            t.Elektriske.Add(l[0]);
            if (l.Length > 1) t.Laas[l[0]] = l[1];
        }
    }
}
