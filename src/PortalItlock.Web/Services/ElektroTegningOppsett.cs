using System.Text.Encodings.Web;
using System.Text.Json;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Standardsymboler, kabler, romtyper og ikoner for utstyr på tegning.
public static class ElektroTegningOppsett
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Skriv<T>(T verdi) => JsonSerializer.Serialize(verdi, Json);

    public static T Les<T>(string? json) where T : new()
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? new T() : JsonSerializer.Deserialize<T>(json, Json) ?? new T();
        }
        catch (JsonException)
        {
            return new T();
        }
    }

    public sealed record Kategori(string Id, string Navn, string Farge);

    public static readonly Kategori[] Kategorier =
    [
        new("adg", "Adgangskontroll", "#1F6B41"), new("kam", "Kamera", "#B4560F"), new("ala", "Innbruddsalarm", "#A33A1E"), new("bra", "Brannalarm", "#B3202A"),
        new("net", "Nettverk", "#194783"), new("por", "Porttelefon", "#6B4794"), new("lyd", "Lyd og bilde", "#0F6B78"), new("elk", "Elkraft", "#3D4A63"), new("ann", "Annet", "#5C667C")
    ];

    public static Kategori Kat(string id) => Kategorier.FirstOrDefault(k => k.Id == id) ?? Kategorier[^1];

    public static readonly (string Id, string Navn)[] Romtyper =
    [
        ("kontor", "Kontor"), ("mote", "Møterom"), ("gang", "Gang"), ("inngang", "Inngang"), ("kjokken", "Kjøkken"), ("stue", "Stue"), ("sove", "Soverom"),
        ("bad", "Bad og WC"), ("lager", "Lager"), ("teknisk", "Teknisk rom"), ("undervisning", "Undervisning"), ("annet", "Annet rom")
    ];

    public const string Dor = "dor";

    /// Hva slags rom det er, gjettet fra navnet på tegningen.
    public static string RomType(string? navn)
    {
        var n = (navn ?? "").Trim().ToLowerInvariant();
        bool Har(params string[] ord) => ord.Any(n.Contains);
        return n.Length == 0 ? "annet"
            : Har("møte", "konferanse", "stillerom", "grupperom") ? "mote"
            : Har("vindfang", "inngang", "entré", "entre", "resepsjon", "foaje", "lobby") ? "inngang"
            : Har("gang", "korridor", "trapp", "kommunikasjon") ? "gang"
            : Har("soverom", "sov") ? "sove"
            : Har("bad", "wc", "toalett", "dusj", "garderobe", "vask") ? "bad"
            : Har("kjøkken", "kantine", "spise", "pauserom") ? "kjokken"
            : Har("lager", "bod", "arkiv", "garasje", "bøtte") ? "lager"
            : Har("teknisk", "el-", "tavle", "server", "ventilasjon", "ikt", "data") ? "teknisk"
            : Har("klasse", "undervisning", "auditorium") ? "undervisning"
            : Har("stue", "opphold") ? "stue"
            : Har("kontor", "landskap", "arbeidsplass") ? "kontor" : "annet";
    }

    // 24 x 24, tegnes med strek.
    public static readonly Dictionary<string, string> Ikoner = new()
    {
        ["leser"] = "<rect x=\"7\" y=\"3\" width=\"10\" height=\"18\" rx=\"2\"/><path d=\"M10 8h4M10 11h4\"/>",
        ["sentral"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M7 9h3M7 13h3M14 9h3M14 13h3\"/>",
        ["las"] = "<rect x=\"5\" y=\"11\" width=\"14\" height=\"9\" rx=\"2\"/><path d=\"M8 11V8a4 4 0 0 1 8 0v3\"/>",
        ["magnet"] = "<rect x=\"4\" y=\"6\" width=\"6\" height=\"12\" rx=\"1\"/><rect x=\"14\" y=\"6\" width=\"6\" height=\"12\" rx=\"1\"/>",
        ["knapp"] = "<rect x=\"4\" y=\"4\" width=\"16\" height=\"16\" rx=\"2\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>",
        ["dor"] = "<path d=\"M6 21V4h12v17M3 21h18M14 12h1\"/>",
        ["kamera"] = "<path d=\"M3 8h11v8H3zM14 11l6-3v8l-6-3\"/>",
        ["opptaker"] = "<rect x=\"3\" y=\"7\" width=\"18\" height=\"10\" rx=\"2\"/><circle cx=\"8\" cy=\"12\" r=\"1.5\"/><path d=\"M13 12h5\"/>",
        ["bevegelse"] = "<circle cx=\"12\" cy=\"12\" r=\"2\"/><path d=\"M7 7a7 7 0 0 0 0 10M17 7a7 7 0 0 1 0 10\"/>",
        ["sirene"] = "<path d=\"M6 17v-5a6 6 0 0 1 12 0v5M4 20h16v-3H4zM12 4V2\"/>",
        ["panel"] = "<rect x=\"5\" y=\"3\" width=\"14\" height=\"18\" rx=\"2\"/><path d=\"M9 7h6M9 12h1M14 12h1M9 16h1M14 16h1\"/>",
        ["royk"] = "<circle cx=\"12\" cy=\"12\" r=\"8\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>",
        ["melder"] = "<rect x=\"4\" y=\"4\" width=\"16\" height=\"16\" rx=\"1\"/><path d=\"M12 8v5M12 16v1\"/>",
        ["klokke"] = "<path d=\"M6 16V11a6 6 0 0 1 12 0v5l2 2H4zM10 21h4\"/>",
        ["nett"] = "<rect x=\"4\" y=\"5\" width=\"16\" height=\"14\" rx=\"2\"/><path d=\"M8 19v-5h8v5\"/>",
        ["wifi"] = "<path d=\"M4 9a12 12 0 0 1 16 0M7 13a7 7 0 0 1 10 0M12 17v1\"/>",
        ["skap"] = "<rect x=\"5\" y=\"2\" width=\"14\" height=\"20\" rx=\"1\"/><path d=\"M5 8h14M5 14h14M9 5h1M9 11h1M9 17h1\"/>",
        ["porttelefon"] = "<rect x=\"6\" y=\"3\" width=\"12\" height=\"18\" rx=\"2\"/><circle cx=\"12\" cy=\"8\" r=\"2\"/><path d=\"M10 15h4\"/>",
        ["hoyttaler"] = "<path d=\"M4 9h4l5-4v14l-5-4H4zM16 9a4 4 0 0 1 0 6M18 6a8 8 0 0 1 0 12\"/>",
        ["skjerm"] = "<rect x=\"3\" y=\"4\" width=\"18\" height=\"12\" rx=\"1\"/><path d=\"M8 20h8M12 16v4\"/>",
        ["stikk"] = "<circle cx=\"12\" cy=\"12\" r=\"8\"/><path d=\"M9 11v2M15 11v2\"/>",
        ["bryter"] = "<circle cx=\"7\" cy=\"17\" r=\"3\"/><path d=\"M9 15 17 5l3 3\"/>",
        ["lys"] = "<circle cx=\"12\" cy=\"12\" r=\"7\"/><path d=\"m7 7 10 10M17 7 7 17\"/>",
        ["lader"] = "<rect x=\"5\" y=\"3\" width=\"10\" height=\"18\" rx=\"2\"/><path d=\"M15 9h3v7a2 2 0 0 0 2 2M10 8l-2 4h4l-2 4\"/>",
        ["strom"] = "<path d=\"M13 2 5 13h6l-1 9 8-12h-6z\"/>",
        ["punkt"] = "<circle cx=\"12\" cy=\"12\" r=\"5\"/>"
    };

    private static TegneSymbol S(string id, string kat, string navn, string kode, string ikon, double hoyde, string? kabel, string? til, bool dekning = false) =>
        new() { Id = id, Kat = kat, Navn = navn, Kode = kode, Ikon = ikon, Hoyde = hoyde, Kabel = kabel, Til = til, Dekning = dekning };

    /// Det en ny organisasjon starter med. Ingen priser: de kommer fra egne produkter.
    public static TegneOppsett Standard() => new()
    {
        Symboler =
        [
            S("leser", "adg", "Kortleser", "KL", "leser", 1.1, "adg", "usent"), S("usent", "adg", "Undersentral", "US", "sentral", 2.2, "data", "skap"),
            S("elsl", "adg", "Elektrisk sluttstykke", "ES", "las", 1.05, "adg", "usent"), S("motor", "adg", "Motorlås", "ML", "las", 1.05, "adg", "usent"),
            S("magk", "adg", "Magnetkontakt", "MK", "magnet", 2.1, "signal", "usent"), S("apne", "adg", "Åpneknapp", "ÅK", "knapp", 1.1, "signal", "usent"),
            S("dauto", "adg", "Dørautomatikk", "DA", "dor", 2.2, "adg", "usent"),
            S("kuppel", "kam", "Kuppelkamera", "KA", "kamera", 2.6, "data", "opptak", true), S("ute", "kam", "Utekamera", "KU", "kamera", 3, "data", "opptak", true),
            S("opptak", "kam", "Opptaker", "OP", "opptaker", 1.6, "data", "skap"),
            S("bev", "ala", "Bevegelsesdetektor", "BD", "bevegelse", 2.3, "signal", "asent", true), S("sirene", "ala", "Sirene", "SI", "sirene", 2.4, "signal", "asent"),
            S("panel", "ala", "Betjeningspanel", "BP", "panel", 1.3, "signal", "asent"), S("asent", "ala", "Alarmsentral", "AS", "sentral", 1.8, "data", "skap"),
            S("royk", "bra", "Røykdetektor", "RD", "royk", 2.7, "brann", "bsent"), S("mman", "bra", "Manuell melder", "MM", "melder", 1.4, "brann", "bsent"),
            S("bklokke", "bra", "Alarmklokke", "AK", "klokke", 2.4, "brann", "bsent"), S("bsent", "bra", "Brannsentral", "BS", "sentral", 1.6, "data", "skap"),
            S("nett", "net", "Nettuttak", "NU", "nett", 0.3, "data", "skap"), S("wifi", "net", "Trådløst punkt", "TP", "wifi", 2.7, "data", "skap"), S("skap", "net", "Nettverksskap", "NS", "skap", 1.5, "data", null),
            S("dorst", "por", "Dørstasjon", "DS", "porttelefon", 1.4, "data", "skap"), S("svar", "por", "Svarapparat", "SA", "porttelefon", 1.4, "data", "skap"),
            S("hoyt", "lyd", "Høyttaler", "HT", "hoyttaler", 2.6, "signal", "skap"), S("skjerm", "lyd", "Skjerm", "SK", "skjerm", 1.6, "data", "skap"),
            S("stikk", "elk", "Stikkontakt", "ST", "stikk", 0.3, "k25", "sskap"), S("bryter", "elk", "Lysbryter", "LB", "bryter", 1.1, "k15", "sskap"),
            S("lys", "elk", "Lyspunkt", "LY", "lys", 2.7, "k15", "sskap"), S("lader", "elk", "Elbillader", "EL", "lader", 1.2, "k6", "sskap"), S("sskap", "elk", "Sikringsskap", "SS", "strom", 1.6, "k6", null)
        ],
        Kabler =
        [
            new() { Id = "data", Navn = "Datakabel Cat6A", Farge = "#194783" }, new() { Id = "adg", Navn = "Adgangskabel 8-leder", Farge = "#1F6B41" }, new() { Id = "signal", Navn = "Signalkabel 6-leder", Farge = "#A33A1E" },
            new() { Id = "brann", Navn = "Brannkabel", Farge = "#B3202A" }, new() { Id = "k15", Navn = "Kabel 3G1,5", Farge = "#7A8398" }, new() { Id = "k25", Navn = "Kabel 3G2,5", Farge = "#3D4A63" }, new() { Id = "k6", Navn = "Kabel 5G6", Farge = "#14213D" }
        ],
        Regler = ElektroRegelverk.Regler()
    };

    // Eksempler, bare når brukeren ber om det. Navn, kostpris og timer per stykk.
    public static readonly (string Symbol, string Navn, decimal Kost, decimal Timer)[] EksempelProdukter =
    [
        ("leser", "Kortleser med kode", 1890, 1), ("usent", "Undersentral for 2 dører", 4200, 3), ("elsl", "Elektrisk sluttstykke 24 V", 1450, 1.5m), ("motor", "Motorlås med styring", 4900, 3), ("magk", "Magnetkontakt, innfelt", 190, 0.5m),
        ("apne", "Åpneknapp", 240, 0.5m), ("dauto", "Dørautomatikk", 11500, 6), ("kuppel", "Kuppelkamera 4 MP", 2100, 1.5m), ("ute", "Utekamera 4 MP", 2600, 2), ("opptak", "Opptaker for 16 kameraer", 6900, 3), ("bev", "Bevegelsesdetektor", 520, 0.7m),
        ("sirene", "Sirene, inne", 460, 0.7m), ("panel", "Betjeningspanel", 1650, 1), ("asent", "Alarmsentral", 4800, 4), ("royk", "Røykdetektor, optisk", 480, 0.6m), ("mman", "Manuell melder", 390, 0.7m), ("bklokke", "Alarmklokke", 420, 0.7m),
        ("bsent", "Brannsentral med 2 sløyfer", 14500, 8), ("nett", "Nettuttak, dobbelt", 310, 0.8m), ("wifi", "Trådløst punkt", 1750, 1), ("skap", "Nettverksskap med svitsj", 7900, 6), ("dorst", "Dørstasjon med video", 4300, 2), ("svar", "Svarapparat", 2300, 1),
        ("hoyt", "Høyttaler, innfelt", 690, 0.8m), ("skjerm", "Skjerm med feste", 6200, 2), ("stikk", "Stikkontakt, dobbel", 107, 0.8m), ("bryter", "Lysbryter", 80, 0.6m), ("lys", "Lyspunkt", 265, 0.5m), ("lader", "Elbillader", 6550, 4.5m), ("sskap", "Sikringsskap", 4880, 9)
    ];

    public static readonly (string Id, decimal Kost, decimal Timer)[] EksempelKabler =
        [("data", 9, 0.03m), ("adg", 14, 0.03m), ("signal", 6, 0.025m), ("brann", 11, 0.035m), ("k15", 7, 0.03m), ("k25", 9, 0.03m), ("k6", 62, 0.05m)];

    // Tallene er eksempler å starte med, ikke krav.
    public static List<TegneRegel> EksempelRegler()
    {
        List<TegneRegel> l =
        [
            new() { Rom = "kontor", Symbol = "nett", Per = "m2", Tall = 10 }, new() { Rom = "kontor", Symbol = "stikk", Per = "m2", Tall = 6 }, new() { Rom = "kontor", Symbol = "royk" },
            new() { Rom = "mote", Symbol = "nett", Tall = 2 }, new() { Rom = "mote", Symbol = "stikk", Tall = 4 }, new() { Rom = "mote", Symbol = "royk" },
            new() { Rom = "kjokken", Symbol = "stikk", Tall = 4 }, new() { Rom = "stue", Symbol = "stikk", Tall = 4 }, new() { Rom = "sove", Symbol = "stikk", Tall = 3 },
            new() { Rom = "lager", Symbol = "royk" }, new() { Rom = "lager", Symbol = "bev" }, new() { Rom = "inngang", Symbol = "bev" }, new() { Rom = "inngang", Symbol = "kuppel" },
            new() { Rom = Dor, Symbol = "leser", Per = Dor }, new() { Rom = Dor, Symbol = "magk", Per = Dor }, new() { Rom = Dor, Symbol = "elsl", Per = Dor }
        ];
        l.ForEach(r => r.Kilde = r.Symbol is "stikk" ? "Eksempel. Sett inn tallet fra NEK 400" : "Eksempel");
        return [.. ElektroRegelverk.Regler(), .. l];
    }
}
