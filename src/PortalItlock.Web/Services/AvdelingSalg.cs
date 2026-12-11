using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;

namespace PortalItlock.Web.Services;

// «Salg per avdeling»: fakturerte ordre per avdeling og kassasalg (salg over disk),
// eks. mva og med krediteringer trukket fra.
public static class AvdelingSalg
{
    public const string OverDisk = "Salg over disk";
    public const string Uten = "Uten avdeling";

    public sealed record Rad(string Navn, int Antall, decimal Sum, bool ErKassa);

    public static async Task<List<Rad>> HentAsync(ApplicationDbContext db, DateTime fra, DateTime til, bool medKassa)
    {
        var (fakturaer, _) = await PortalFakturaer.HentAsync(db, fra, til);
        var avdelinger = await db.Avdelinger.AsNoTracking().OrderBy(a => a.Navn).ToListAsync();
        var perOrdre = await db.Arbeidsordre.AsNoTracking().Where(a => a.AvdelingId != null).ToDictionaryAsync(a => a.Id, a => a.AvdelingId!.Value);

        Rad Lag(string navn, IEnumerable<TripletexService.TripletexFaktura> f, bool kassa)
        {
            var l = f.ToList();
            return new Rad(navn, l.Count(x => !x.ErKreditnota), l.Sum(x => x.ErKreditnota ? -x.Belop : x.Belop), kassa);
        }

        // Nummer er ordrens id, også på krediteringene.
        var ordre = fakturaer.Where(f => f.OrdreNummer == PortalFakturaer.Arbeidsordre).ToLookup(f => perOrdre.GetValueOrDefault(f.Nummer ?? 0));
        var rader = avdelinger.Where(a => !a.Fjernet || ordre[a.Id].Any()).Select(a => Lag(a.Navn, ordre[a.Id], false)).ToList();
        var kjente = avdelinger.Select(a => a.Id).ToHashSet();
        var uten = ordre.Where(g => !kjente.Contains(g.Key)).SelectMany(g => g).ToList();
        if (uten.Count > 0)
        {
            rader.Add(Lag(Uten, uten, false));
        }
        var disk = fakturaer.Where(f => f.OrdreNummer == PortalFakturaer.Kassa).ToList();
        if (medKassa || disk.Count > 0)
        {
            rader.Add(Lag(OverDisk, disk, true));
        }
        return rader;
    }
}
