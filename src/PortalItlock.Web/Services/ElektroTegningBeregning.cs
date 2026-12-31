using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Mengder, kabellengder og forslag for en tegning. Ren regning uten database.
public static class ElektroTegningBeregning
{
    public const int MaksUtstyr = 2000;
    private const decimal TimerDemontering = 0.5m;
    public const string Ny = "Ny", Finnes = "Finnes", Byttes = "Byttes", Fjernes = "Fjernes";

    public static TegneSymbol? Symbol(TegneOppsett o, string id) => o.Symboler.FirstOrDefault(s => s.Id == id);

    public static string? RomNavn(TegningInnhold t, TegningUtstyr u) => Rommet(t, u.X, u.Y)?.Navn;

    public static TegningRom? Rommet(TegningInnhold t, double x, double y) =>
        t.Rom.Where(r => x >= r.X && x <= r.X + r.B && y >= r.Y && y <= r.Y + r.H).OrderBy(r => r.B * r.H).FirstOrDefault();

    public static double? Areal(TegningInnhold t, TegningRom r) => r.M2 ?? (t.M > 0 ? r.B * r.H / (t.M * t.M) : null);

    /// Lengden av ett strekk: langs tegningen, og opp til taket i hver ende. Uten målestokk er den 0.
    public static decimal Strekk(TegningInnhold t, TegneOppsett o, TegningKabel k)
    {
        if (t.M <= 0 || t.Utstyr.FirstOrDefault(u => u.Id == k.A) is not { } a || t.Utstyr.FirstOrDefault(u => u.Id == k.B) is not { } b)
        {
            return 0;
        }
        var plan = (Math.Abs(a.Y - k.Y) + Math.Abs(a.X - b.X) + Math.Abs(b.Y - k.Y)) / t.M;
        var tak = (double)o.Takhoyde;
        return (decimal)(plan + Math.Max(0, tak - a.Hoyde) + Math.Max(0, tak - b.Hoyde));
    }

    /// Meter å bestille: med svinn, ekstra meter og antall kabler.
    public static decimal Meter(TegningInnhold t, TegneOppsett o, TegningKabel k) => (Strekk(t, o, k) * (1 + o.Svinn / 100) + k.Ex) * Math.Max(1, k.Ant);

    /// Eksisterende kabel mellom to ting som står der fra før, eller som fjernes, skal ikke prises.
    public static bool KabelPrises(TegningInnhold t, TegningKabel k)
    {
        var ender = t.Utstyr.Where(u => u.Id == k.A || u.Id == k.B).ToList();
        return ender.Count == 2 && ender.All(u => u.St != Fjernes) && ender.Any(u => u.St == Ny);
    }

    private static ElektroProdukt? Produkt(TegneSymbol s, TegningUtstyr u, IReadOnlyDictionary<int, ElektroProdukt> produkter)
    {
        foreach (var id in s.Produkter.Prepend(u.P ?? 0))
        {
            if (produkter.TryGetValue(id, out var p))
            {
                return p;
            }
        }
        return null;
    }

    private static ElektroLinje? Linje(TegneOppsett o, TegningUtstyr u, IReadOnlyDictionary<int, ElektroProdukt> produkter)
    {
        if (u.St == Finnes || Symbol(o, u.S) is not { } s)
        {
            return null;
        }
        if (u.St == Fjernes)
        {
            return new ElektroLinje { Navn = "Demontering av " + s.Navn.ToLowerInvariant(), Timer = TimerDemontering };
        }
        return Produkt(s, u, produkter) is { } p ? ElektroBeregning.FraProdukt(p) : new ElektroLinje { Navn = s.Navn };
    }

    /// Tegningen som deler i et tilbud: én del per rom, og én for kabel.
    public static List<ElektroDel> Deler(int tegningId, string tegning, TegningInnhold t, TegneOppsett o, IEnumerable<ElektroProdukt> alle)
    {
        var produkter = alle.ToDictionary(p => p.Id);
        var deler = t.Utstyr.Select(u => (Rom: RomNavn(t, u), Linje: Linje(o, u, produkter))).Where(x => x.Linje is not null)
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Rom) ? null : x.Rom).OrderBy(g => g.Key is null).ThenBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => new ElektroDel
            {
                TegningId = tegningId, Navn = g.Key ?? (t.Rom.Count == 0 ? tegning : "Utstyr utenfor rom"),
                Linjer = g.GroupBy(x => (x.Linje!.ProduktId, x.Linje.Navn)).OrderBy(l => l.Key.Navn, StringComparer.CurrentCulture).Select(l =>
                {
                    var linje = l.First().Linje!;
                    linje.Antall = l.Count();
                    return linje;
                }).ToList()
            }).ToList();
        var kabler = t.Kabler.Where(k => KabelPrises(t, k)).GroupBy(k => k.T)
            .Select(g => (Type: o.Kabler.FirstOrDefault(x => x.Id == g.Key), Meter: Math.Ceiling(g.Sum(k => Meter(t, o, k)))))
            .Where(x => x.Type is not null && x.Meter > 0)
            .Select(x => new ElektroLinje { Navn = x.Type!.Navn + ", meter", Antall = x.Meter, Materiell = x.Type.Kost, Timer = x.Type.Timer }).ToList();
        if (kabler.Count > 0)
        {
            deler.Add(new ElektroDel { TegningId = tegningId, Navn = "Kabel og føring", Linjer = kabler });
        }
        return deler;
    }

    public sealed record KabelRad(string Merking, string Fra, string Til, string Type, int Antall, decimal Meter);

    /// Kabelplanen til montøren.
    public static List<KabelRad> Kabelplan(TegningInnhold t, TegneOppsett o)
    {
        string Navn(int id) => t.Utstyr.FirstOrDefault(u => u.Id == id) is { } u
            ? $"{u.Kode} {(string.IsNullOrWhiteSpace(u.Navn) ? Symbol(o, u.S)?.Navn : u.Navn)}{(RomNavn(t, u) is { Length: > 0 } r ? ", " + r : "")}" : "";
        return t.Kabler.Where(k => KabelPrises(t, k)).Select((k, i) => new KabelRad($"K{i + 1:000}", Navn(k.A), Navn(k.B),
            o.Kabler.FirstOrDefault(x => x.Id == k.T)?.Navn ?? "", Math.Max(1, k.Ant), Math.Ceiling(Meter(t, o, k)))).ToList();
    }

    // ---- Forslag ut fra reglene ----

    public sealed class Forslag
    {
        public string Rom { get; init; } = "";
        public TegneSymbol Symbol { get; init; } = new();
        public List<(double X, double Y)> Punkter { get; init; } = [];
        public string Hvorfor { get; init; } = "";
        public bool Dor { get; init; }
        public bool Med { get; set; } = true;
    }

    public static string Forklar(TegneRegel r) => r.Per switch
    {
        "m2" => $"Én per {r.Tall:0.##} m²",
        ElektroTegningOppsett.Dor => $"{r.Tall:0} per dør",
        _ => $"{r.Tall:0} per rom"
    } + (string.IsNullOrWhiteSpace(r.Kilde) ? "" : $" ({r.Kilde.Trim()})");

    /// Det reglene krever, minus det som allerede står i rommet.
    public static List<Forslag> Foresla(TegningInnhold t, TegneOppsett o)
    {
        var ut = new List<Forslag>();
        foreach (var rom in t.Rom)
        {
            var her = t.Utstyr.Where(u => u.St != Fjernes && Rommet(t, u.X, u.Y) == rom).ToList();
            var nye = new List<(Forslag F, int Antall)>();
            foreach (var regel in o.Regler.Where(r => r.Rom == rom.Type && r.Per != ElektroTegningOppsett.Dor && r.Tall > 0))
            {
                if (Symbol(o, regel.Symbol) is not { } s)
                {
                    continue;
                }
                var krav = regel.Per == "m2" ? Areal(t, rom) is { } m2 ? (int)Math.Ceiling((decimal)m2 / regel.Tall) : 1 : (int)regel.Tall;
                var mangler = Math.Min(krav, 200) - her.Count(u => u.S == s.Id);
                if (mangler > 0)
                {
                    nye.Add((new Forslag { Rom = rom.Navn, Symbol = s, Hvorfor = Forklar(regel) }, mangler));
                }
            }
            // Hver type får sin egen rad i rommet, så ingenting havner oppå hverandre.
            for (var rad = 0; rad < nye.Count; rad++)
            {
                var (f, antall) = nye[rad];
                for (var i = 0; i < antall; i++)
                {
                    f.Punkter.Add((rom.X + rom.B * (i + 0.5) / antall, rom.Y + rom.H * (rad + 0.7) / (nye.Count + 0.4)));
                }
                ut.Add(f);
            }
        }
        var dorRegler = o.Regler.Where(r => r.Per == ElektroTegningOppsett.Dor && r.Tall > 0).Select(r => (Regel: r, Symbol: Symbol(o, r.Symbol))).Where(x => x.Symbol is not null).ToList();
        for (var d = 0; d < t.Dorer.Count && dorRegler.Count > 0; d++)
        {
            var dor = t.Dorer[d];
            var navn = string.IsNullOrWhiteSpace(dor.Navn) ? $"Dør {d + 1}" : dor.Navn;
            var avstand = 36 * t.Str;
            for (var i = 0; i < dorRegler.Count; i++)
            {
                var (regel, s) = dorRegler[i];
                if (t.Utstyr.Any(u => u.S == s!.Id && Math.Abs(u.X - dor.X) < avstand * 2.5 && Math.Abs(u.Y - dor.Y) < avstand * 1.5))
                {
                    continue;
                }
                // Dører foreslås, men er ikke huket av: bare brukeren vet hvilke som skal ha adgangskontroll.
                ut.Add(new Forslag
                {
                    Rom = navn, Symbol = s!, Hvorfor = Forklar(regel), Dor = true, Med = false,
                    Punkter = Enumerable.Range(0, (int)Math.Min(regel.Tall, 10)).Select(n => (dor.X + (i - (dorRegler.Count - 1) / 2.0) * avstand, dor.Y + n * avstand)).ToList()
                });
            }
        }
        return ut;
    }

    public static TegningUtstyr LeggTil(TegningInnhold t, TegneSymbol s, double x, double y)
    {
        var nr = t.Utstyr.Where(u => u.S == s.Id).Select(u => int.TryParse(u.Kode.Split('-')[^1], out var n) ? n : 0).DefaultIfEmpty().Max() + 1;
        var u = new TegningUtstyr { Id = t.Neste++, S = s.Id, X = Math.Clamp(x, 0, t.B), Y = Math.Clamp(y, 0, t.H), Kode = $"{s.Kode}-{nr:00}", Hoyde = s.Hoyde };
        t.Utstyr.Add(u);
        return u;
    }

    /// Kabel til nærmeste av det symbolet skal kobles til. Null når det ikke står noe slikt på tegningen.
    public static TegningKabel? Koble(TegningInnhold t, TegneOppsett o, TegningUtstyr u)
    {
        if (Symbol(o, u.S) is not { Til: { } til, Kabel: { } kabel } || t.Kabler.Any(k => k.A == u.Id || k.B == u.Id)
            || t.Utstyr.Where(x => x.S == til && x.Id != u.Id && x.St != Fjernes).MinBy(x => Math.Abs(x.X - u.X) + Math.Abs(x.Y - u.Y)) is not { } mal)
        {
            return null;
        }
        var k = new TegningKabel { Id = t.Neste++, A = u.Id, B = mal.Id, T = kabel, Y = (u.Y + mal.Y) / 2 };
        t.Kabler.Add(k);
        return k;
    }

    public static void Bruk(TegningInnhold t, TegneOppsett o, IEnumerable<Forslag> forslag)
    {
        foreach (var f in forslag.Where(f => f.Med))
        {
            foreach (var (x, y) in f.Punkter)
            {
                if (t.Utstyr.Count >= MaksUtstyr)
                {
                    return;
                }
                Koble(t, o, LeggTil(t, f.Symbol, x, y));
            }
        }
    }

    /// Fjerner det som ikke henger sammen, så en feil i nettleseren ikke ødelegger tegningen.
    public static void Rydd(TegningInnhold t, TegneOppsett o)
    {
        static bool Ok(double d) => double.IsFinite(d);
        t.Utstyr = t.Utstyr.Where(u => Ok(u.X) && Ok(u.Y) && Symbol(o, u.S) is not null).DistinctBy(u => u.Id).Take(MaksUtstyr).ToList();
        foreach (var u in t.Utstyr)
        {
            (u.Rot, u.V, u.R) = (Ok(u.Rot) ? u.Rot : 90, Ok(u.V) ? Math.Clamp(u.V, 1, 360) : 80, Ok(u.R) ? Math.Clamp(u.R, 0, 200) : 8);
        }
        var ider = t.Utstyr.Select(u => u.Id).ToHashSet();
        t.Kabler = t.Kabler.Where(k => k.A != k.B && ider.Contains(k.A) && ider.Contains(k.B) && Ok(k.Y)).DistinctBy(k => k.Id).ToList();
        foreach (var k in t.Kabler)
        {
            (k.Ex, k.Ant) = (Math.Clamp(k.Ex, 0, 10_000), Math.Clamp(k.Ant, 1, 500));
        }
        t.Vegger = (t.Vegger ?? []).Where(v => Ok(v.X1) && Ok(v.Y1) && Ok(v.X2) && Ok(v.Y2)).DistinctBy(v => v.Id).Take(1000).ToList();
        t.Rom = t.Rom.Where(r => r.B > 0 && r.H > 0).ToList();
        t.M = Ok(t.M) && t.M > 0 ? t.M : 0;
        t.Str = Math.Clamp(t.Str, 0.4, 2.5);
    }
}
