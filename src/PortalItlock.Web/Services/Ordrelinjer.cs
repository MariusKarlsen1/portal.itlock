using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Rekkefølgen på ordrelinjene: varer, gruppeoverskrifter og tekster om hverandre.
// Rekkefølge 0 er en vare som er lagt til uten plass (f.eks. av montøren): den står sist.
public static class Ordrelinjer
{
    public sealed record Rad(ArbeidsordreVare? Vare, OrdreTekstlinje? Tekst)
    {
        public bool ErGruppe => Tekst?.Type == OrdreTekstType.Gruppe;
        // Tekstlinjer har negativ id, så de kan skilles fra varene.
        public int Id => Vare?.Id ?? -Tekst!.Id;
    }

    public static IEnumerable<ArbeidsordreVare> Varer(Arbeidsordre ordre) =>
        ordre.Varer.OrderBy(v => v.Rekkefolge == 0 ? int.MaxValue : v.Rekkefolge).ThenBy(v => v.Id);

    public static List<Rad> Rader(Arbeidsordre ordre) =>
        OrdreTekstlinje.Les(ordre.TekstlinjerJson).Select(t => (t.Rekkefolge, Id: 0, Rad: new Rad(null, t)))
            .Concat(ordre.Varer.Select(v => (v.Rekkefolge, v.Id, Rad: new Rad(v, null))))
            .OrderBy(x => x.Rekkefolge == 0 ? int.MaxValue : x.Rekkefolge).ThenBy(x => x.Id)
            .Select(x => x.Rad).ToList();

    // Skriver plassene tilbake på ordren.
    public static void Lagre(Arbeidsordre ordre, List<Rad> rader)
    {
        for (var i = 0; i < rader.Count; i++)
        {
            if (rader[i].Vare is { } v) v.Rekkefolge = i + 1;
            else rader[i].Tekst!.Rekkefolge = i + 1;
        }
        ordre.TekstlinjerJson = OrdreTekstlinje.Skriv(rader.Where(r => r.Tekst is not null).Select(r => r.Tekst!).ToList());
    }

    public static OrdreTekstlinje LeggTil(Arbeidsordre ordre, OrdreTekstType type)
    {
        var rader = Rader(ordre);
        var ny = new OrdreTekstlinje { Id = rader.Select(r => r.Tekst?.Id ?? 0).DefaultIfEmpty(0).Max() + 1, Type = type };
        rader.Add(new Rad(null, ny));
        Lagre(ordre, rader);
        return ny;
    }

    // Linjene som hører til raden: en gruppe tar med seg alt fram til neste gruppe.
    private static (int Start, int Slutt) Blokk(List<Rad> rader, int i)
    {
        var slutt = i + 1;
        if (rader[i].ErGruppe)
        {
            while (slutt < rader.Count && !rader[slutt].ErGruppe) slutt++;
        }
        return (i, slutt);
    }

    // Flytter en rad til plassen til en annen. En gruppe flyttes hel, og legges
    // ikke inn midt i en annen gruppe.
    public static bool Flytt(List<Rad> rader, int id, int maalId)
    {
        var fra = rader.FindIndex(r => r.Id == id);
        var maal = rader.FindIndex(r => r.Id == maalId);
        if (fra < 0 || maal < 0) return false;
        var (start, slutt) = Blokk(rader, fra);
        if (maal >= start && maal < slutt) return false;

        var nedover = maal > fra;
        var gruppe = rader[fra].ErGruppe;
        var blokk = rader.GetRange(start, slutt - start);
        var maalRad = rader[maal];
        rader.RemoveRange(start, slutt - start);
        var til = rader.IndexOf(maalRad);
        if (gruppe)
        {
            var hode = til;
            while (hode > 0 && !rader[hode].ErGruppe) hode--;
            til = nedover ? Blokk(rader, hode).Slutt : rader[hode].ErGruppe ? hode : til;
        }
        else if (nedover)
        {
            til++;
        }
        rader.InsertRange(til, blokk);
        return true;
    }

    // Ett hakk opp eller ned (piltastene). En gruppe flyttes forbi hele gruppen over eller under.
    public static bool FlyttHakk(List<Rad> rader, int id, int retning)
    {
        var fra = rader.FindIndex(r => r.Id == id);
        if (fra < 0) return false;
        var (start, slutt) = Blokk(rader, fra);
        var maal = retning < 0 ? start - 1 : slutt;
        return maal >= 0 && maal < rader.Count && Flytt(rader, id, rader[maal].Id);
    }

    public static decimal Delsum(List<Rad> rader, int gruppeId)
    {
        var i = rader.FindIndex(r => r.Id == gruppeId);
        if (i < 0) return 0;
        var (start, slutt) = Blokk(rader, i);
        return rader.GetRange(start, slutt - start).Sum(r => r.Vare is { } v ? v.Utpris * v.Antall : 0);
    }
}

public static class MonteringBeregner
{
    public static bool ErFastpris(Arbeidsordre o) => o.Type == ArbeidsordreType.Fastpris;

    public static MonteringPlan? Plan(Arbeidsordre o) =>
        o.ErDirekte && !o.ErDirektesalg && o.TilbudId is null && o.Tilbud is null ? MonteringPlan.Les(o.MonteringJson) : null;

    // Timer fra varenes montasjetid, avrundet til nærmeste halvtime.
    public static int? MinutterFor(MonteringPlan plan, ArbeidsordreVare v) =>
        plan.Minutter.TryGetValue(v.Id, out var m) ? m
            : plan.Kilde == "p" ? v.Component?.MontasjeMinutterProsjekt : v.Component?.MontasjeMinutterArbeidsordre;

    public static decimal TimerFraVarene(MonteringPlan plan, IEnumerable<ArbeidsordreVare> varer) =>
        Math.Round(varer.Where(v => v.Antall > 0).Sum(v => (MinutterFor(plan, v) ?? 0) * (decimal)v.Antall) / 30m, MidpointRounding.AwayFromZero) / 2;

    public static PrisKode? Kode(IReadOnlyList<PrisKode> koder, string hva) => hva switch
    {
        "montering" => ArbeidsordreOkonomiBeregner.Montasjekode(koder),
        "kjoring" => koder.FirstOrDefault(k => k.Aktiv && k.Type == PrisKodeType.Kjoring && k.Enhet == PrisKodeEnhet.Stk),
        "pl" => koder.FirstOrDefault(k => k.Aktiv && k.Type == PrisKodeType.Arbeid && k.Enhet == PrisKodeEnhet.Time
            && k.Navn.Trim().Equals("Prosjektledelse", StringComparison.OrdinalIgnoreCase)),
        "rigg" => koder.FirstOrDefault(k => k.Aktiv && k.Navn.Contains("rigg", StringComparison.OrdinalIgnoreCase)),
        _ => koder.FirstOrDefault(k => k.Aktiv && k.Navn.Contains("festemateriell", StringComparison.OrdinalIgnoreCase)),
    };

    public static List<ArbeidsordreOkonomiBeregner.ArbeidLinje> Linjer(Arbeidsordre ordre, IReadOnlyList<PrisKode> koder)
    {
        if (Plan(ordre) is not { } p) return [];

        var linjer = new List<ArbeidsordreOkonomiBeregner.ArbeidLinje>();
        void Ny(string hva, string navn, decimal antall, string enhet, decimal kost, decimal pris)
        {
            if (antall == 0 || (kost == 0 && pris == 0)) return;
            linjer.Add(new(Kode(koder, hva)?.Kode ?? "", navn, 0, antall, Math.Round(kost, 2), Math.Round(pris, 2), 0, false, false, hva, enhet));
        }

        var timer = p.Montering ? p.Timer : 0;
        var timepris = ordre.Timepris ?? p.Timepris;
        var varer = ordre.Varer.Where(v => v.Antall != 0).ToList();
        Ny("montering", "Montering", timer, "t", p.Timekost, timepris);
        if (p.Rigg) Ny("rigg", "Rigg/drift", 1, "stk", p.RiggFast ? 0 : timer * p.Timekost * p.RiggProsent / 100m, p.RiggFast ? p.RiggSum : timer * timepris * p.RiggProsent / 100m);
        if (p.Kjoring) Ny("kjoring", "Kjøring", p.KjoringAntall, "tur", p.KjoringKost, p.KjoringPris);
        if (p.Feste) Ny("feste", "Festemateriell", 1, "stk", p.FesteFast ? 0 : varer.Sum(v => v.Kostpris * v.Antall) * p.FesteProsent / 100m, p.FesteFast ? p.FesteSum : varer.Sum(v => v.Utpris * v.Antall) * p.FesteProsent / 100m);
        if (p.Pl) Ny("pl", "Prosjektledelse", p.PlTimer, "t", p.PlKost, p.PlPris);
        return linjer;
    }
}
