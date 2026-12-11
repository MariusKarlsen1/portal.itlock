using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Fordeler prosjektets dører på tilbudene. Et tilbud kan gjelde bare noen dører
/// (Tilbud.EgendefinerteDorer). Et tilbud uten dørvalg gjelder alle dørene som ikke
/// er valgt i et annet tilbud til samme kunde. Flere kunder kan få tilbud på de samme
/// dørene, men til hver kunde ligger en dør bare ett sted. En dør ligger bare i ett tilbud om gangen; avslåtte
/// tilbud, endringsmeldinger og opsjonstilbud teller ikke.
/// Når prosjektet er delt opp (minst ett tilbud har dørvalg), kan montøren bare
/// starte på dører som ligger i et godkjent tilbud, eller som er frigitt manuelt.
/// </summary>
public static class TilbudDorFordeling
{
    public sealed record TilbudInfo(int Id, EndringsmeldingStatus Status, HashSet<int>? Dorer, int? KundeId = null, int? Nummer = null)
    {
        public string KortNr => Nummer?.ToString() ?? $"#{Id}";
    }

    public enum LaasType { Fri, VenterPaGodkjenning, IkkeTilbudt }

    public sealed record DorLaas(LaasType Type, int? TilbudId, EndringsmeldingStatus? TilbudStatus, int? TilbudNummer = null)
    {
        public bool ErLaast => Type != LaasType.Fri;

        public string Tekst => Type switch
        {
            LaasType.VenterPaGodkjenning => $"Venter på godkjenning av tilbud {TilbudNummer?.ToString() ?? $"#{TilbudId}"}",
            LaasType.IkkeTilbudt => "Ikke med i noe tilbud ennå",
            _ => ""
        };
    }

    public static readonly DorLaas Fri = new(LaasType.Fri, null, null);

    public static bool ErRelevant(TilbudType type, EndringsmeldingStatus status) =>
        type == TilbudType.Tilbud && status != EndringsmeldingStatus.Avslatt;

    public static TilbudInfo Info(Tilbud t) => new(t.Id, t.Status, TilbudPdfService.LesEgendefinerteDorer(t.EgendefinerteDorer), t.ForKundeId, t.Nummer);

    public static bool ErDeltOpp(IEnumerable<TilbudInfo> tilbud) => tilbud.Any(t => t.Dorer is not null);

    // Dørene tilbudet gjelder.
    public static HashSet<int> Effektive(TilbudInfo t, IReadOnlyCollection<TilbudInfo> alle, IReadOnlyCollection<int> alleDorer)
    {
        if (t.Dorer is { } valgt)
        {
            return valgt.Where(alleDorer.Contains).ToHashSet();
        }
        var andreValgt = alle.Where(o => o.Id != t.Id && o.KundeId == t.KundeId && o.Dorer is not null).SelectMany(o => o.Dorer!).ToHashSet();
        return alleDorer.Where(d => !andreValgt.Contains(d)).ToHashSet();
    }

    // Dører som ligger i et annet tilbud enn t (dør-id → tilbudet den ligger i).
    // To tilbud uten dørvalg (som før) regnes ikke som konflikt.
    public static Dictionary<int, TilbudInfo> Opptatt(TilbudInfo t, IReadOnlyCollection<TilbudInfo> alle, IReadOnlyCollection<int> alleDorer)
    {
        var res = new Dictionary<int, TilbudInfo>();
        foreach (var o in alle.Where(o => o.Id != t.Id && o.KundeId == t.KundeId).OrderByDescending(o => o.Status == EndringsmeldingStatus.Godkjent).ThenBy(o => o.Id))
        {
            if (o.Dorer is null && t.Dorer is null)
            {
                continue;
            }
            // Tilbudet uten dørvalg gjelder resten, men ikke dørene t selv har valgt.
            var dorer = o.Dorer is null
                ? Effektive(o, alle.Where(x => x.Id != t.Id).Append(t).ToList(), alleDorer)
                : Effektive(o, alle, alleDorer);
            foreach (var d in dorer)
            {
                res.TryAdd(d, o);
            }
        }
        return res;
    }

    // Låsestatus for montasje per dør. Er prosjektet ikke delt opp, er alle dørene frie (som før).
    public static Dictionary<int, DorLaas> Laaser(IReadOnlyCollection<TilbudInfo> alle, IReadOnlyCollection<(int Id, bool Frigitt)> dorer)
    {
        var alleIder = dorer.Select(d => d.Id).ToList();
        if (!ErDeltOpp(alle))
        {
            return alleIder.ToDictionary(d => d, _ => Fri);
        }
        var eff = alle.Select(t => (T: t, D: Effektive(t, alle, alleIder))).ToList();
        var res = new Dictionary<int, DorLaas>();
        foreach (var (id, frigitt) in dorer)
        {
            var mine = eff.Where(e => e.D.Contains(id)).Select(e => e.T).ToList();
            if (frigitt || mine.Any(t => t.Status == EndringsmeldingStatus.Godkjent))
            {
                res[id] = Fri;
            }
            else if (mine.Count > 0)
            {
                res[id] = new DorLaas(LaasType.VenterPaGodkjenning, mine[0].Id, mine[0].Status, mine[0].Nummer);
            }
            else
            {
                res[id] = new DorLaas(LaasType.IkkeTilbudt, null, null);
            }
        }
        return res;
    }

    public static async Task<List<TilbudInfo>> HentTilbudAsync(ApplicationDbContext db, int prosjektId) =>
        (await db.Tilbud.AsNoTracking()
            .Where(t => t.ProsjektId == prosjektId && t.Type == TilbudType.Tilbud && t.Status != EndringsmeldingStatus.Avslatt)
            .Select(t => new { t.Id, t.Status, t.Nummer, t.EgendefinerteDorer, KundeId = t.KundeId ?? t.Prosjekt!.KundeId })
            .ToListAsync())
        .Select(t => new TilbudInfo(t.Id, t.Status, TilbudPdfService.LesEgendefinerteDorer(t.EgendefinerteDorer), t.KundeId, t.Nummer))
        .ToList();

    public static async Task<Dictionary<int, DorLaas>> LaaserAsync(ApplicationDbContext db, int prosjektId)
    {
        var tilbud = await HentTilbudAsync(db, prosjektId);
        var dorer = await db.Dorer.AsNoTracking().Where(d => d.ProsjektId == prosjektId)
            .Select(d => new { d.Id, Frigitt = d.FrigittForMontasjeDato != null }).ToListAsync();
        return Laaser(tilbud, dorer.Select(d => (d.Id, d.Frigitt)).ToList());
    }

    // Låsene for flere prosjekter på én gang (Hjem-telleren i montørappen).
    public static async Task<Dictionary<int, DorLaas>> LaaserAsync(ApplicationDbContext db, IReadOnlyCollection<int> prosjektIder)
    {
        var tilbud = (await db.Tilbud.AsNoTracking()
            .Where(t => prosjektIder.Contains(t.ProsjektId) && t.Type == TilbudType.Tilbud && t.Status != EndringsmeldingStatus.Avslatt)
            .Select(t => new { t.ProsjektId, t.Id, t.Status, t.Nummer, t.EgendefinerteDorer, KundeId = t.KundeId ?? t.Prosjekt!.KundeId }).ToListAsync())
            .GroupBy(t => t.ProsjektId)
            .ToDictionary(g => g.Key, g => g.Select(t => new TilbudInfo(t.Id, t.Status, TilbudPdfService.LesEgendefinerteDorer(t.EgendefinerteDorer), t.KundeId, t.Nummer)).ToList());
        var dorer = await db.Dorer.AsNoTracking().Where(d => prosjektIder.Contains(d.ProsjektId))
            .Select(d => new { d.ProsjektId, d.Id, Frigitt = d.FrigittForMontasjeDato != null }).ToListAsync();
        var res = new Dictionary<int, DorLaas>();
        foreach (var g in dorer.GroupBy(d => d.ProsjektId))
        {
            foreach (var kv in Laaser(tilbud.GetValueOrDefault(g.Key) ?? [], g.Select(d => (d.Id, d.Frigitt)).ToList()))
            {
                res[kv.Key] = kv.Value;
            }
        }
        return res;
    }
}
