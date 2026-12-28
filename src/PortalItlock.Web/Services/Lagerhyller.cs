using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Hylleplassene på lagrene. Har firmaet flere lagre (f.eks. Kristiansand og Mandal), har varen én hylle på hvert.
public static class Lagerhyller
{
    public static Task<List<Lager>> LagreAsync(ApplicationDbContext db) =>
        db.Lagre.AsNoTracking().Where(l => l.Aktiv && l.Type == LagerType.Hovedlager).OrderBy(l => l.Id).ToListAsync();

    /// Teksten som vises på plukkliste og i appen: «A-03», eller «Kristiansand A-03 · Mandal B-12» med flere lagre.
    public static async Task<Dictionary<int, string>> TekstAsync(ApplicationDbContext db, IReadOnlyCollection<int> componentIder)
    {
        if (componentIder.Count == 0)
        {
            return [];
        }

        var lagre = await LagreAsync(db);
        var lagerIder = lagre.Select(l => l.Id).ToList();
        var plasser = await db.VareLagerplasser.AsNoTracking()
            .Where(p => componentIder.Contains(p.ComponentId) && lagerIder.Contains(p.LagerId) && p.Hylle != null && p.Hylle != "")
            .Select(p => new { p.ComponentId, p.LagerId, p.Hylle }).ToListAsync();
        return plasser.GroupBy(p => p.ComponentId).ToDictionary(g => g.Key, g => lagre.Count == 1
            ? g.First().Hylle!
            : string.Join(" · ", lagre.SelectMany(l => g.Where(p => p.LagerId == l.Id).Select(p => $"{l.Navn} {p.Hylle}"))));
    }

    /// Setter hylla på ett lager. Tom tekst fjerner den. Lagres av den som kaller.
    public static async Task SettAsync(ApplicationDbContext db, int componentId, int lagerId, string? hylle)
    {
        hylle = string.IsNullOrWhiteSpace(hylle) ? null : hylle.Trim().ToUpperInvariant();
        var plass = await db.VareLagerplasser.FirstOrDefaultAsync(p => p.ComponentId == componentId && p.LagerId == lagerId);
        if (plass is not null)
        {
            plass.Hylle = hylle;
        }
        else if (hylle is not null)
        {
            db.VareLagerplasser.Add(new VareLagerplass { ComponentId = componentId, LagerId = lagerId, Hylle = hylle });
        }
    }
}
