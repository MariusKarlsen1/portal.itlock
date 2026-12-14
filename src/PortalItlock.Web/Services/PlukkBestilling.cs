using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Plukk og bestilling på tvers av prosjektet og arbeidsordrene:
//  - Det som plukkes på en arbeidsordre (eller i montør-appen), telles også på
//    prosjektets plukkliste (PlukklisteLinje), så neste tilbud ikke plukkes eller
//    bestilles på nytt.
//  - «Bestill det som mangler» på arbeidsordren og plukklisten lager innkjøpsordre
//    (utkast) for det som ikke er plukket, ikke dekkes av lageret og ikke er bestilt
//    til prosjektet fra før.
public class PlukkBestilling(ApplicationDbContext db, InnkjopService innkjop, ReservasjonService reservasjon)
{
    // Innkjøp som ikke er mottatt ennå. Utkast teller med, så det som allerede er
    // lagt i et utkast ikke bestilles på nytt.
    private static readonly InnkjopStatus[] Apne =
        [InnkjopStatus.Utkast, InnkjopStatus.Sendt, InnkjopStatus.Bekreftet, InnkjopStatus.Avvik, InnkjopStatus.DelvisMottatt];

    public sealed record Bestilt(int Antall, string Nummer, DateTime? Dato);

    // Plukk (+) eller angret plukk (-) på arbeidsordren føres også på prosjektets plukkliste.
    public static async Task EndrePlukketAsync(ApplicationDbContext db, int? prosjektId, int? componentId, int endring)
    {
        if (prosjektId is not { } pid || componentId is not { } cid || cid == 0 || endring == 0)
        {
            return;
        }
        var linje = await db.PlukklisteLinjer.FirstOrDefaultAsync(l => l.ProsjektId == pid && l.ComponentId == cid);
        if (linje is null)
        {
            if (endring < 0)
            {
                return;
            }
            linje = new PlukklisteLinje { ProsjektId = pid, ComponentId = cid };
            db.PlukklisteLinjer.Add(linje);
        }
        linje.AntallPlukket = Math.Max(0, linje.AntallPlukket + endring);
        await db.SaveChangesAsync();
    }

    // Plukket antall på en linje: hele antallet når den er hakt av, ellers det delvise.
    public static int Plukket(bool plukket, int antall, int delvis) => plukket ? antall : delvis < antall ? Math.Max(0, delvis) : 0;

    // Bestilt til prosjektet (eller arbeidsordren) og ikke mottatt, per vare (med første ordre og dato).
    public async Task<Dictionary<int, Bestilt>> BestiltAsync(int? prosjektId, int? arbeidsordreId = null)
    {
        var linjer = await db.InnkjopsordreLinjer.AsNoTracking()
            .Where(l => ((prosjektId != null && l.Innkjopsordre!.ProsjektId == prosjektId) || (arbeidsordreId != null && l.Innkjopsordre!.ArbeidsordreId == arbeidsordreId))
                && l.Antall > l.Mottatt && Apne.Contains(l.Innkjopsordre!.Status))
            .Select(l => new { l.ComponentId, Rest = l.Antall - l.Mottatt, l.Innkjopsordre!.Nummer, Dato = l.Innkjopsordre.BekreftetDato ?? l.Innkjopsordre.OnsketLevering })
            .ToListAsync();
        return linjer.GroupBy(l => l.ComponentId).ToDictionary(g => g.Key, g =>
        {
            var forste = g.OrderBy(x => x.Dato ?? DateTime.MaxValue).First();
            return new Bestilt(g.Sum(x => x.Rest), $"IO-{forste.Nummer}", forste.Dato);
        });
    }

    // Hvor mye som må bestilles av det som gjenstår (rest per vare): det lageret
    // ikke dekker, minus det som er bestilt til prosjektet. Er varen reservert til
    // prosjektet, er det som venter på den reservasjonen det som mangler.
    public async Task<Dictionary<int, int>> ManglerAsync(int? prosjektId, int? arbeidsordreId, IReadOnlyDictionary<int, int> rest)
    {
        var ider = rest.Where(r => r.Value > 0).Select(r => r.Key).ToList();
        if (ider.Count == 0)
        {
            return [];
        }
        var venter = (await db.LagerReservasjoner.AsNoTracking()
                .Where(r => ider.Contains(r.ComponentId) && ((prosjektId != null && (r.ProsjektId == prosjektId || db.Arbeidsordre.Any(a => a.Id == r.ArbeidsordreId && a.ProsjektId == prosjektId)))
                    || (arbeidsordreId != null && r.ArbeidsordreId == arbeidsordreId)))
                .Select(r => new { r.ComponentId, r.Venter }).ToListAsync())
            .GroupBy(r => r.ComponentId).ToDictionary(g => g.Key, g => g.Sum(r => r.Venter));
        var ledig = await reservasjon.LedigAsync();
        var bestilt = await BestiltAsync(prosjektId, arbeidsordreId);
        var ut = new Dictionary<int, int>();
        foreach (var cid in ider)
        {
            var trengs = venter.TryGetValue(cid, out var v) ? Math.Min(rest[cid], v) : rest[cid] - Math.Max(0, ledig.GetValueOrDefault(cid));
            var mangler = trengs - (bestilt.TryGetValue(cid, out var b) ? b.Antall : 0);
            if (mangler > 0)
            {
                ut[cid] = mangler;
            }
        }
        return ut;
    }

    // Lager innkjøpsordre (utkast), én per leverandør, merket med prosjektet og arbeidsordren.
    public async Task<List<Innkjopsordre>> BestillAsync(int? prosjektId, int? arbeidsordreId, IReadOnlyDictionary<int, int> antall, string? bruker)
    {
        var linjer = antall.Where(a => a.Value > 0).ToList();
        var nye = new List<Innkjopsordre>();
        if (linjer.Count == 0)
        {
            return nye;
        }
        var ider = linjer.Select(l => l.Key).ToList();
        var varer = await db.Components.AsNoTracking().Where(c => ider.Contains(c.Id)).ToListAsync();
        var kilder = await innkjop.KilderAsync(varer);
        foreach (var gruppe in linjer.Where(l => kilder.ContainsKey(l.Key)).GroupBy(l => kilder[l.Key].LeverandorNavn))
        {
            var forste = kilder[gruppe.First().Key];
            var ordre = await innkjop.OpprettAsync(forste.LeverandorId, gruppe.Key, bruker, gruppe.Select(l => (l.Key, l.Value)), prosjektId);
            ordre.ArbeidsordreId = arbeidsordreId;
            nye.Add(ordre);
        }
        await db.SaveChangesAsync();
        return nye;
    }
}
