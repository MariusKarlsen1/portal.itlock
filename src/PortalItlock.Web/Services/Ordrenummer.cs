using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Nummer på tilbud og ordre: én felles serie per organisasjon. Ordre fra et tilbud
// beholder tilbudets nummer (10001), neste ordre fra samme tilbud blir 10001-2.
// Tilbud og ordre fra før serien får nummer ved oppstart (GiGamleNummer).
public static class Ordrenummer
{
    public const int Start = 10001;

    // Tar neste ledige nummer. Én setning i databasen, så to samtidige aldri får det samme.
    public static int TaNeste(ApplicationDbContext db)
    {
        while (true)
        {
            var svar = db.Database.SqlQueryRaw<int>("UPDATE Nummerserier SET Neste = Neste + 1 WHERE Id = 1 RETURNING Neste - 1 AS Value").ToList();
            if (svar.Count == 0)
            {
                db.Database.ExecuteSqlRaw($"INSERT OR IGNORE INTO Nummerserier (Id, Neste) VALUES (1, {Start})");
                continue;
            }
            var n = svar[0];
            var tekst = n.ToString();
            if (!db.Tilbud.Any(t => t.Nummer == n) && !db.Arbeidsordre.Any(a => a.Nummer == tekst))
            {
                return n;
            }
        }
    }

    public static string ForOrdreFraTilbud(ApplicationDbContext db, int tilbudsnummer)
    {
        var grunn = tilbudsnummer.ToString();
        var brukt = db.Arbeidsordre.AsNoTracking().Where(a => a.Nummer == grunn || a.Nummer!.StartsWith(grunn + "-")).Select(a => a.Nummer!).ToList()
            .Concat(db.Arbeidsordre.Local.Select(a => a.Nummer).OfType<string>()).ToHashSet();
        if (!brukt.Contains(grunn))
        {
            return grunn;
        }
        var i = 2;
        while (brukt.Contains($"{grunn}-{i}"))
        {
            i++;
        }
        return $"{grunn}-{i}";
    }

    // Tilbud og ordre fra før serien: nummer i den rekkefølgen de ble laget, og
    // ordren samme nummer som tilbudet sitt. Gjør ingenting når alt har nummer.
    public static void GiGamleNummer(ApplicationDbContext db)
    {
        var tilbud = db.Tilbud.AsNoTracking().Where(t => t.Nummer == null).Select(t => new { t.Id, t.OpprettetDato }).ToList();
        var ordre = db.Arbeidsordre.AsNoTracking().Where(a => a.Nummer == null).Select(a => new { a.Id, a.OpprettetDato, a.TilbudId }).ToList();
        if (tilbud.Count + ordre.Count == 0)
        {
            return;
        }
        using var tx = db.Database.BeginTransaction();
        var egne = tilbud.Select(t => (t.OpprettetDato, Ordre: false, t.Id))
            .Concat(ordre.Where(a => a.TilbudId is null).Select(a => (a.OpprettetDato, Ordre: true, a.Id)))
            .OrderBy(x => x.OpprettetDato).ThenBy(x => x.Ordre).ThenBy(x => x.Id);
        foreach (var (_, erOrdre, id) in egne)
        {
            var n = TaNeste(db);
            if (erOrdre)
            {
                var tekst = n.ToString();
                db.Arbeidsordre.Where(a => a.Id == id).ExecuteUpdate(s => s.SetProperty(a => a.Nummer, tekst));
            }
            else
            {
                db.Tilbud.Where(t => t.Id == id).ExecuteUpdate(s => s.SetProperty(t => t.Nummer, n));
            }
        }
        foreach (var a in ordre.Where(a => a.TilbudId is not null).OrderBy(a => a.OpprettetDato).ThenBy(a => a.Id))
        {
            var n = db.Tilbud.Where(t => t.Id == a.TilbudId).Select(t => t.Nummer).FirstOrDefault();
            var tekst = n is int nr ? ForOrdreFraTilbud(db, nr) : TaNeste(db).ToString();
            db.Arbeidsordre.Where(x => x.Id == a.Id).ExecuteUpdate(s => s.SetProperty(x => x.Nummer, tekst));
        }
        tx.Commit();
    }

    public static async Task<int> NesteAsync(ApplicationDbContext db) =>
        (await db.Nummerserier.AsNoTracking().FirstOrDefaultAsync())?.Neste ?? Start;

    // Høyeste nummer som er i bruk (0 = ingen).
    public static async Task<int> HoyesteAsync(ApplicationDbContext db)
    {
        var tilbud = await db.Tilbud.MaxAsync(t => t.Nummer) ?? 0;
        var ordre = await db.Arbeidsordre.AsNoTracking().Where(a => a.Nummer != null).Select(a => a.Nummer!).ToListAsync();
        return ordre.Select(n => int.TryParse(n.Split('-')[0], out var v) ? v : 0).Append(tilbud).Max();
    }

    public static async Task<string?> SettNesteAsync(ApplicationDbContext db, int neste)
    {
        if (neste is < 1 or > 99_999_999)
        {
            return "Skriv et nummer mellom 1 og 99999999.";
        }
        var hoyeste = await HoyesteAsync(db);
        if (neste <= hoyeste)
        {
            return $"{hoyeste} er allerede brukt. Velg et høyere nummer.";
        }
        await db.Database.ExecuteSqlRawAsync("INSERT INTO Nummerserier (Id, Neste) VALUES (1, {0}) ON CONFLICT(Id) DO UPDATE SET Neste = excluded.Neste", neste);
        return null;
    }

    // Oppslag for sider som bare har ordrens id.
    public static Task<Dictionary<int, string>> OrdreAsync(ApplicationDbContext db) =>
        db.Arbeidsordre.AsNoTracking().Where(a => a.Nummer != null).ToDictionaryAsync(a => a.Id, a => a.Nummer!);

    public static string Kort(this Dictionary<int, string> nummer, int id) => nummer.GetValueOrDefault(id) ?? $"#{id}";
    public static string Fullt(this Dictionary<int, string> nummer, int id) => nummer.GetValueOrDefault(id) ?? $"AO-{id}";
}
