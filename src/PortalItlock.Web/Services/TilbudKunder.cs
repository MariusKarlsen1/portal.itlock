using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Flere kunder kan få tilbud på samme prosjekt (f.eks. entreprenører som regner på
/// samme jobb). Tilbud.KundeId er kunden tilbudet er til; null = prosjektets kunde.
/// Når en kunde godkjenner, blir den kunden på prosjektet, og tilbudene til de
/// andre settes til «Ikke valgt». Før det telles jobben bare én gang i summene.
/// </summary>
public static class TilbudKunder
{
    public sealed record Rad(int Id, int ProsjektId, int? KundeId, int? ProsjektKundeId, EndringsmeldingStatus Status, bool IkkeValgt);

    public static Rad Lag(Tilbud t, Prosjekt? p) => new(t.Id, t.ProsjektId, t.KundeId ?? p?.KundeId, p?.KundeId, t.Status, t.IkkeValgt);

    // Tilbudene som ikke skal telle med i summer og vinnerrate, fordi samme jobb
    // også er tilbudt en annen kunde. Godkjente tilbud teller alltid.
    public static HashSet<int> IkkeTellende(IEnumerable<Rad> rader)
    {
        var res = new HashSet<int>();
        foreach (var p in rader.GroupBy(r => r.ProsjektId))
        {
            res.UnionWith(p.Where(r => r.IkkeValgt && r.Status == EndringsmeldingStatus.Avslatt).Select(r => r.Id));
            var kunder = p.Where(r => !res.Contains(r.Id)).GroupBy(r => r.KundeId).ToList();
            if (kunder.Count < 2)
            {
                continue;
            }
            var teller = kunder
                .OrderByDescending(k => k.Any(r => r.Status == EndringsmeldingStatus.Godkjent))
                .ThenByDescending(k => k.Any(r => r.Status == EndringsmeldingStatus.SendtTilKunde))
                .ThenByDescending(k => k.Any(r => r.Status == EndringsmeldingStatus.Utkast))
                .ThenByDescending(k => k.Key == k.First().ProsjektKundeId)
                .ThenBy(k => k.Min(r => r.Id))
                .First();
            res.UnionWith(kunder.Where(k => k.Key != teller.Key).SelectMany(k => k)
                .Where(r => r.Status != EndringsmeldingStatus.Godkjent).Select(r => r.Id));
        }
        return res;
    }

    public static async Task<HashSet<int>> IkkeTellendeAsync(ApplicationDbContext db)
    {
        var rader = await db.Tilbud.AsNoTracking()
            .Where(t => db.Tilbud.Any(x => x.ProsjektId == t.ProsjektId && x.KundeId != null))
            .Select(t => new { t.Id, t.ProsjektId, t.KundeId, ProsjektKundeId = t.Prosjekt!.KundeId, t.Status, t.IkkeValgt })
            .ToListAsync();
        return IkkeTellende(rader.Select(t => new Rad(t.Id, t.ProsjektId, t.KundeId ?? t.ProsjektKundeId, t.ProsjektKundeId, t.Status, t.IkkeValgt)));
    }

    // Andre kunders tilbud som blir «Ikke valgt» hvis dette godkjennes.
    public static async Task<List<Tilbud>> AndreAsync(ApplicationDbContext db, Tilbud tilbud)
    {
        if (tilbud.Type != TilbudType.Tilbud)
        {
            return [];
        }
        var prosjektKunde = await db.Prosjekter.Where(p => p.Id == tilbud.ProsjektId).Select(p => p.KundeId).FirstOrDefaultAsync();
        var kunde = tilbud.KundeId ?? prosjektKunde;
        var alle = await db.Tilbud.Where(t => t.ProsjektId == tilbud.ProsjektId && t.Id != tilbud.Id).ToListAsync();
        var andre = alle.Where(t => (t.KundeId ?? prosjektKunde) != kunde).ToList();
        // En annen kunde har allerede godkjent: da er det ikke samme jobb, og ingenting endres.
        return andre.Any(t => t.Type == TilbudType.Tilbud && t.Status == EndringsmeldingStatus.Godkjent)
            ? [] : andre.Where(t => t.Status is EndringsmeldingStatus.Utkast or EndringsmeldingStatus.SendtTilKunde).ToList();
    }

    // Tilbudet er godkjent: kunden blir prosjektets kunde, de andre blir «Ikke valgt».
    public static async Task GodkjentAsync(ApplicationDbContext db, Tilbud tilbud, int? brukerId)
    {
        if (tilbud.Type != TilbudType.Tilbud || await db.Prosjekter.Include(p => p.Kunde).FirstOrDefaultAsync(p => p.Id == tilbud.ProsjektId) is not { } prosjekt)
        {
            return;
        }
        var kunde = tilbud.KundeId ?? prosjekt.KundeId;
        var alle = await db.Tilbud.Where(t => t.ProsjektId == prosjekt.Id).ToListAsync();
        var andreHarGodkjent = alle.Any(t => t.Id != tilbud.Id && t.Type == TilbudType.Tilbud && t.Status == EndringsmeldingStatus.Godkjent
            && (t.KundeId ?? prosjekt.KundeId) != kunde);
        var andre = await AndreAsync(db, tilbud);

        if (kunde is not null && kunde != prosjekt.KundeId && !andreHarGodkjent)
        {
            // Tilbudene som fulgte prosjektets kunde, skal fortsatt høre til den.
            if (prosjekt.KundeId is int forrige)
            {
                foreach (var t in alle.Where(t => t.KundeId is null))
                {
                    t.KundeId = forrige;
                }
            }
            prosjekt.KundeId = kunde;
            prosjekt.Kunde = await db.Kunder.FirstOrDefaultAsync(k => k.Id == kunde);
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = tilbud.Id, Beskrivelse = $"{prosjekt.Kunde?.Navn} er nå kunden på prosjektet", UtfortAvBrukerId = brukerId });
        }

        foreach (var t in andre)
        {
            t.Status = EndringsmeldingStatus.Avslatt;
            t.IkkeValgt = true;
            t.AvslattDato = DateTime.UtcNow;
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Beskrivelse = "Ikke valgt: en annen kunde godkjente sitt tilbud", UtfortAvBrukerId = brukerId });
        }
        await db.SaveChangesAsync();
    }

    // Godkjenningen er tatt tilbake: tilbudene til de andre kundene åpnes igjen.
    public static async Task GjenapneAsync(ApplicationDbContext db, Tilbud tilbud, int? brukerId)
    {
        if (tilbud.Type != TilbudType.Tilbud || await db.Tilbud.AnyAsync(t => t.ProsjektId == tilbud.ProsjektId && t.Id != tilbud.Id
            && t.Type == TilbudType.Tilbud && t.Status == EndringsmeldingStatus.Godkjent))
        {
            return;
        }
        foreach (var t in await db.Tilbud.Where(t => t.ProsjektId == tilbud.ProsjektId && t.Id != tilbud.Id && t.IkkeValgt).ToListAsync())
        {
            t.Status = t.SendtDato is null ? EndringsmeldingStatus.Utkast : EndringsmeldingStatus.SendtTilKunde;
            t.IkkeValgt = false;
            t.AvslattDato = null;
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Beskrivelse = "Åpnet igjen: godkjenningen av det andre tilbudet ble tatt tilbake", UtfortAvBrukerId = brukerId });
        }
        await db.SaveChangesAsync();
    }
}
