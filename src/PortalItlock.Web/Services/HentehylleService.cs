using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Hentehylle per vare på en arbeidsordre. Hylla på ordren er standard, og en vare
// kan ha sin egen hylle når den ligger et annet sted.
public static class Hentehyller
{
    public static async Task<Dictionary<int, string>> HentAsync(ApplicationDbContext db, int ordreId) =>
        (await db.ArbeidsordreHyller.AsNoTracking().Where(h => h.ArbeidsordreId == ordreId).ToListAsync())
            .GroupBy(h => h.ComponentId).ToDictionary(g => g.Key, g => g.First().Hylle);

    // Lagrer hylla for en vare. Tom eller lik standarden = varen følger ordren igjen.
    public static async Task LagreAsync(ApplicationDbContext db, int ordreId, int componentId, string? hylle, string? standard)
    {
        hylle = string.IsNullOrWhiteSpace(hylle) ? null : hylle.Trim();
        var rader = await db.ArbeidsordreHyller.Where(h => h.ArbeidsordreId == ordreId && h.ComponentId == componentId).ToListAsync();
        db.ArbeidsordreHyller.RemoveRange(rader);
        if (hylle is not null && !string.Equals(hylle, standard?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            db.ArbeidsordreHyller.Add(new ArbeidsordreHylle { ArbeidsordreId = ordreId, ComponentId = componentId, Hylle = hylle });
        }
        await db.SaveChangesAsync();
    }

    // Hylla varen ligger på: egen hylle, ellers ordrens.
    public static string? For(IReadOnlyDictionary<int, string> egne, int? componentId, string? standard) =>
        componentId is { } c && egne.TryGetValue(c, out var h) ? h : string.IsNullOrWhiteSpace(standard) ? null : standard.Trim();
}
