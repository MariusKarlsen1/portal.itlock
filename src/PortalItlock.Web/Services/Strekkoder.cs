using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Finner varen til en skannet strekkode eller et skrevet varenummer.
public static class Strekkoder
{
    /// Samme strekkode kan være lagret med 12, 13 eller 14 siffer (nuller foran).
    public static List<string> Varianter(string kode)
    {
        kode = kode.Trim().Replace(" ", "");
        if (kode.Length < 8 || !kode.All(char.IsAsciiDigit))
        {
            return [kode];
        }
        var kort = kode.TrimStart('0');
        return new[] { kode, kort, kort.PadLeft(8, '0'), kort.PadLeft(12, '0'), kort.PadLeft(13, '0'), kort.PadLeft(14, '0') }.Distinct().ToList();
    }

    public static bool Passer(Component? c, string kode) => c is not null
        && ((c.Gtin is { Length: > 0 } g && Varianter(kode).Contains(g.Trim().Replace(" ", "")))
            || string.Equals(c.Produktkode?.Trim(), kode.Trim(), StringComparison.OrdinalIgnoreCase));

    public static async Task<Component?> FinnAsync(ApplicationDbContext db, string kode)
    {
        var varianter = Varianter(kode);
        var skrevet = kode.Trim().ToUpper();
        var aktive = db.Components.AsNoTracking().Where(c => c.Aktiv);
        return await aktive.FirstOrDefaultAsync(c => c.Gtin != null && varianter.Contains(c.Gtin.Trim().Replace(" ", "")))
            ?? await aktive.FirstOrDefaultAsync(c => c.Produktkode != null && c.Produktkode.Trim().ToUpper() == skrevet)
            ?? await aktive.FirstOrDefaultAsync(c => db.ComponentLeverandorer.Any(l => l.ComponentId == c.Id && l.Varenummer != null && l.Varenummer.Trim().ToUpper() == skrevet));
    }

    /// Kobler en ukjent strekkode til en vare. Overskriver aldri en strekkode som står der fra før.
    public static async Task<string?> KobleAsync(ApplicationDbContext db, int componentId, string kode)
    {
        kode = kode.Trim().Replace(" ", "");
        if (kode.Length < 8 || !kode.All(char.IsAsciiDigit))
        {
            return "Dette er ikke en strekkode for varer.";
        }
        if (await FinnAsync(db, kode) is { } har)
        {
            return $"Strekkoden hører allerede til {har.Navn}.";
        }
        var endret = await db.Components.Where(c => c.Id == componentId && (c.Gtin == null || c.Gtin == ""))
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Gtin, kode));
        return endret == 1 ? null : "Varen har allerede en annen strekkode. Endre den på varekortet.";
    }
}
