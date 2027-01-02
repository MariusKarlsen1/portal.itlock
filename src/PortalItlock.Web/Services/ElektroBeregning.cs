using System.Text.Encodings.Web;
using System.Text.Json;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Priser og tilstand for tilbud i Elektro. Ren regning uten database.
public static class ElektroBeregning
{
    public const decimal Mva = 0.25m;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Skriv<T>(T verdi) => JsonSerializer.Serialize(verdi, Json);

    public static T Les<T>(string? json) where T : new()
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new T();
        }
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? new T();
        }
        catch (JsonException)
        {
            return new T();
        }
    }

    public static ElektroKundeTilbud? LesVisning(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ElektroKundeTilbud>(json, Json);

    private static decimal Rund(decimal d) => Math.Round(d, 0, MidpointRounding.AwayFromZero);

    /// Pris til kunden eks. mva for hele linjen, i hele kroner.
    public static decimal Pris(ElektroInnhold i, ElektroLinje l) =>
        Rund(l.Antall * (l.Materiell * (1 + i.Paslag / 100) + l.Timer * i.Timepris));

    public static decimal Kost(ElektroInnhold i, ElektroLinje l) => l.Antall * (l.Materiell + l.Timer * i.Timekost);

    public static IEnumerable<ElektroLinje> AlleLinjer(ElektroDel d) => d.Linjer.Concat(d.Rom.SelectMany(AlleLinjer));

    public static decimal Sum(ElektroInnhold i, ElektroDel d) => AlleLinjer(d).Sum(l => Pris(i, l));

    /// Linjene som er med i summen: alt i delene, og tilleggene kunden har valgt.
    public static IEnumerable<ElektroLinje> Medregnet(ElektroInnhold i) =>
        i.Deler.SelectMany(AlleLinjer).Concat(i.Tillegg.SelectMany(AlleLinjer).Where(l => l.Valgt));

    private static decimal MedRabatt(decimal sum, decimal rabatt) => Rund(sum * (1 - Math.Clamp(rabatt, 0, 100) / 100));

    public static decimal Total(ElektroInnhold i) => MedRabatt(Medregnet(i).Sum(l => Pris(i, l)), i.Rabatt);

    public static decimal TotalKost(ElektroInnhold i) => Medregnet(i).Sum(l => Kost(i, l));

    public static bool ErTomt(ElektroInnhold i) => !i.Deler.Concat(i.Tillegg).SelectMany(AlleLinjer).Any();

    public static bool ErUtlopt(ElektroStatus s, DateTime? gyldigTil, DateTime idag) =>
        s == ElektroStatus.Sendt && gyldigTil is { } g && g.Date < idag.Date;

    public static ElektroKundeTilbud TilKunde(ElektroTilbud t, ElektroInnhold i)
    {
        ElektroKundeDel Del(ElektroDel d) => new(d.Id, d.Navn, Sum(i, d),
            d.Linjer.Select(l => new ElektroKundeLinje(l.Id, l.Navn, l.Beskrivelse, l.Antall, Pris(i, l), l.BildeId, l.VelgAntall ? l.Materiell * (1 + i.Paslag / 100) + l.Timer * i.Timepris : null)).ToList(),
            d.Rom.Select(Del).ToList());

        return new ElektroKundeTilbud(t.Nummer, string.IsNullOrWhiteSpace(t.Navn) ? "Tilbud" : t.Navn.Trim(), t.Beskrivelse,
            t.KundeNavn, t.KundeAdresse, t.ErPrivat, t.KontaktNavn, t.KontaktEpost, t.SendtDato, t.GyldigTil,
            t.VisPriser, t.ErPrivat && t.MedAngrerett, i.Rabatt,
            t.MedForbehold ? Linjer(t.Forbehold) : [],
            i.Deler.Select(Del).ToList(),
            i.Tillegg.Where(d => AlleLinjer(d).Any()).Select(Del).ToList(), i.Vis);
    }

    public static List<string> Linjer(string? tekst) =>
        (tekst ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static IEnumerable<ElektroKundeLinje> AlleLinjer(ElektroKundeDel d) => d.Linjer.Concat(d.Rom.SelectMany(AlleLinjer));

    /// Sum eks. mva for kunden, med de valgte tilleggene.
    public static decimal KundeSum(ElektroKundeTilbud v, IReadOnlySet<string> valgte) => MedRabatt(
        v.Deler.Sum(d => d.Sum) + v.Tillegg.SelectMany(AlleLinjer).Where(l => valgte.Contains(l.Id)).Sum(l => l.Pris), v.Rabatt);

    /// Beløpet på hver linje etter rabatt. Øreavrundingen legges på den største linjen, så linjene alltid blir lik summen.
    public static Dictionary<string, decimal> KundeBelop(ElektroKundeTilbud v, IReadOnlySet<string> valgte)
    {
        var linjer = v.Deler.SelectMany(AlleLinjer).Concat(v.Tillegg.SelectMany(AlleLinjer).Where(l => valgte.Contains(l.Id))).ToList();
        var ut = new Dictionary<string, decimal>();
        foreach (var l in linjer)
        {
            ut[l.Id] = Math.Round(l.Pris * (1 - Math.Clamp(v.Rabatt, 0, 100) / 100), 2, MidpointRounding.AwayFromZero);
        }
        if (linjer.Count > 0)
        {
            ut[linjer.MaxBy(l => l.Pris)!.Id] += KundeSum(v, valgte) - ut.Values.Sum();
        }
        return ut;
    }

    /// Kopi med nye id-er, så to like deler på samme tilbud ikke blandes.
    public static ElektroDel Kopi(ElektroDel d) => new()
    {
        Navn = d.Navn,
        Linjer = d.Linjer.Select(l => new ElektroLinje { ProduktId = l.ProduktId, Navn = l.Navn, Beskrivelse = l.Beskrivelse, Antall = l.Antall, Materiell = l.Materiell, Timer = l.Timer, BildeId = l.BildeId, VelgAntall = l.VelgAntall }).ToList(),
        Rom = d.Rom.Select(Kopi).ToList()
    };

    public static ElektroLinje FraProdukt(ElektroProdukt p) => new()
    {
        ProduktId = p.Id, Navn = p.Navn, Beskrivelse = p.Beskrivelse, Timer = p.Timer, BildeId = p.BildeId,
        Materiell = Les<List<ElektroMateriell>>(p.Materiell).Sum(m => m.Kost * m.Antall)
    };
}
