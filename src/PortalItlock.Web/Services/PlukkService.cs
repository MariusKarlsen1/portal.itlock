using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Lagerstyring fase 4: plukk, montørbiler, forbruk, retur og påfyll.
//
//  - Plukk: reserverte varer flyttes fra hovedlageret til montørens bil eller
//    prosjektlageret (fortsatt bedriftens lagerverdi og fortsatt reservert
//    til jobben), eller føres rett som forbruk.
//  - Forbruk: når arbeidsordren er fakturert, eller når montøren registrerer
//    «Brukt» fra bilen sin. Fram til da står varene som reservert til ordren,
//    også når de er plukket. SynkForbrukAsync kjøres i bakgrunnen og når
//    lagersidene åpnes, så det skjer uten at noen må huske det.
//  - Påfyll: hver bil kan ha standardbeholdning per vare (VareLagerplass.Minimum).
public class PlukkService(ApplicationDbContext db, LagerService lager)
{
    private readonly ReservasjonService reservasjon = new(db, lager);

    private static readonly ArbeidsordreStatus[] FerdigeArbeidsordre = [ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert];

    // ---------- Plukk ----------

    // Plukker antall per reservasjon. tilLagerId = null betyr «rett til
    // montasje»: varene føres som forbruk med en gang.
    public async Task<int> PlukkAsync(IReadOnlyDictionary<int, int> antallPerReservasjon, int? tilLagerId, int? brukerId, string? brukerNavn)
    {
        var ider = antallPerReservasjon.Where(a => a.Value > 0).Select(a => a.Key).ToList();
        var reservasjoner = await db.LagerReservasjoner.Include(r => r.Prosjekt).Include(r => r.Arbeidsordre)
            .Where(r => ider.Contains(r.Id)).ToListAsync();
        var totalt = 0;

        foreach (var r in reservasjoner)
        {
            var antall = Math.Min(antallPerReservasjon[r.Id], r.Antall - r.Plukket);
            if (antall <= 0)
            {
                continue;
            }

            var tekst = $"Plukk til {r.Prosjekt?.Navn ?? r.Arbeidsordre?.Tittel}";
            if (tilLagerId is { } til && til != r.LagerId)
            {
                await lager.FlyttAsync(r.ComponentId, r.LagerId, til, antall, tekst, brukerId, brukerNavn, r.ProsjektId, r.ArbeidsordreId);
                r.Plukket += antall;
                r.PlukketLagerId = til;
            }
            else
            {
                await lager.RegistrerAsync(r.ComponentId, r.LagerId, -antall, LagerBevegelseType.Forbruk, tekst, brukerId, brukerNavn,
                    prosjektId: r.ProsjektId, arbeidsordreId: r.ArbeidsordreId);
                r.Antall -= antall;
            }

            r.SistEndret = DateTime.Now;
            totalt += antall;
            if (r.Antall == 0 && r.Venter == 0)
            {
                db.LagerReservasjoner.Remove(r);
            }
        }

        await db.SaveChangesAsync();
        return totalt;
    }

    // ---------- Forbruk ----------

    // Trekker antall fra reservasjonen: først fra det som er plukket (bil
    // eller prosjektlager), resten fra hovedlageret.
    private async Task ForbrukFraReservasjonAsync(LagerReservasjon r, int antall, string tekst, int? brukerId, string? brukerNavn)
    {
        antall = Math.Min(antall, r.Antall);
        if (antall <= 0)
        {
            return;
        }

        var fraPlukket = Math.Min(antall, r.Plukket);
        if (fraPlukket > 0)
        {
            await lager.RegistrerAsync(r.ComponentId, r.PlukketLagerId ?? r.LagerId, -fraPlukket, LagerBevegelseType.Forbruk, tekst,
                brukerId, brukerNavn, prosjektId: r.ProsjektId ?? r.Arbeidsordre?.ProsjektId, arbeidsordreId: r.ArbeidsordreId);
        }

        // Med flere hovedlagre (f.eks. to avdelinger) tas varen der den ligger.
        var rest = antall - fraPlukket;
        var hoved = rest == 0 ? [] : await db.Lagre.AsNoTracking().Where(l => l.Aktiv && l.Type == LagerType.Hovedlager && l.Id != r.LagerId)
            .OrderBy(l => l.Id).Select(l => l.Id).ToListAsync();
        foreach (var lagerId in hoved.Prepend(r.LagerId))
        {
            var ta = lagerId == hoved.LastOrDefault(r.LagerId) ? rest : Math.Clamp(await lager.AntallAsync(r.ComponentId, lagerId), 0, rest);
            await lager.RegistrerAsync(r.ComponentId, lagerId, -ta, LagerBevegelseType.Forbruk, tekst,
                brukerId, brukerNavn, prosjektId: r.ProsjektId ?? r.Arbeidsordre?.ProsjektId, arbeidsordreId: r.ArbeidsordreId);
            rest -= ta;
        }

        r.Plukket -= fraPlukket;
        r.Antall -= antall;
        r.SistEndret = DateTime.Now;
    }

    // Trekker varene på fakturerte ordre fra lageret, én gang per ordre
    // (LagerTrukketDato). Det som er reservert trekkes, og det som mangler
    // reservasjon tas fra det som er ledig. Finnes ikke varen på lageret, trekkes
    // den ikke, så antallet blir aldri mindre enn 0. Returnerer antall stk ført.
    public async Task<int> SynkForbrukAsync(int? arbeidsordreId = null)
    {
        // Åpnet igjen etter fakturering: varene som kommer til, trekkes neste gang.
        await db.Arbeidsordre
            .Where(a => a.LagerTrukketDato != null && a.Status != ArbeidsordreStatus.Ferdig && a.Status != ArbeidsordreStatus.Fakturert)
            .Where(a => arbeidsordreId == null || a.Id == arbeidsordreId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.LagerTrukketDato, (DateTime?)null));

        var totalt = 0;
        var fakturerte = await db.Arbeidsordre.AsNoTracking()
            .Where(a => a.Status == ArbeidsordreStatus.Fakturert && a.LagerTrukketDato == null)
            .Where(a => arbeidsordreId == null || a.Id == arbeidsordreId)
            .Select(a => new { a.Id, a.Tittel }).ToListAsync();
        foreach (var ao in fakturerte)
        {
            await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
            // Den som setter datoen først, trekker varene. Da skjer det ikke to ganger
            // når siden og bakgrunnsjobben kjører samtidig.
            var min = await db.Arbeidsordre.Where(a => a.Id == ao.Id && a.LagerTrukketDato == null)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.LagerTrukketDato, (DateTime?)DateTime.Now));
            if (min == 1)
            {
                var behov = (await reservasjon.OrdreBehovAsync(db.Arbeidsordre.Where(a => a.Id == ao.Id)))[ao.Id];
                await reservasjon.ReserverTilOrdreAsync(ao.Id, behov, null);
                totalt += await TrekkReservasjonerAsync(ao.Id, $"Fakturert: {ao.Tittel}");
            }

            if (tx is not null)
            {
                await tx.CommitAsync();
            }
        }

        // Ordre som var ferdigmeldt før regelen kom, men ikke rakk å bli trukket.
        var gamle = await db.LagerReservasjoner.AsNoTracking()
            .Where(r => r.ArbeidsordreId != null && r.Arbeidsordre!.LagerTrukketDato != null && FerdigeArbeidsordre.Contains(r.Arbeidsordre.Status))
            .Where(r => arbeidsordreId == null || r.ArbeidsordreId == arbeidsordreId)
            .Select(r => new { Id = r.ArbeidsordreId!.Value, r.Arbeidsordre!.Tittel }).Distinct().ToListAsync();
        foreach (var ao in gamle)
        {
            totalt += await TrekkReservasjonerAsync(ao.Id, $"Brukt på {ao.Tittel} (ferdigmeldt)");
        }

        if (arbeidsordreId is null)
        {
            totalt += await AvsluttedeProsjekterAsync();
        }

        return totalt;
    }

    private async Task<int> TrekkReservasjonerAsync(int arbeidsordreId, string tekst)
    {
        var antall = 0;
        foreach (var r in await db.LagerReservasjoner.Include(r => r.Arbeidsordre).Where(r => r.ArbeidsordreId == arbeidsordreId).ToListAsync())
        {
            antall += r.Antall;
            await ForbrukFraReservasjonAsync(r, r.Antall, tekst, null, null);
            db.LagerReservasjoner.Remove(r);
        }

        await db.SaveChangesAsync();
        return antall;
    }

    // Avsluttet prosjekt: varer som er montert uten å ligge på noen ordre, trekkes.
    // Resten av det som er reservert til dørene, blir ledig igjen.
    private async Task<int> AvsluttedeProsjekterAsync()
    {
        var reservasjoner = await db.LagerReservasjoner.Include(r => r.Prosjekt)
            .Where(r => r.ProsjektId != null && r.Prosjekt!.Status == ProsjektStatus.Avsluttet).ToListAsync();
        if (reservasjoner.Count == 0)
        {
            return 0;
        }

        var paOrdre = await reservasjon.PaOrdreAsync(reservasjoner.Select(r => r.ProsjektId!.Value).Distinct().ToList());
        var totalt = 0;
        foreach (var r in reservasjoner)
        {
            var montert = await db.DorKomponenter.AsNoTracking()
                .Where(k => k.Dor!.ProsjektId == r.ProsjektId && k.ComponentId == r.ComponentId && k.LevertAv == LevertAv.F && !k.ErOpsjon)
                .Where(k => (k.Montert && k.MontertDato >= r.Opprettet) || (k.Dor!.Status == MontasjeStatus.FerdigMontert && k.Dor!.MontertDato >= r.Opprettet))
                .SumAsync(k => (int?)k.Antall) ?? 0;
            var antall = Math.Clamp(montert - paOrdre.GetValueOrDefault((r.ProsjektId!.Value, r.ComponentId)), 0, r.Antall);
            await ForbrukFraReservasjonAsync(r, antall, $"Montert på {r.Prosjekt!.Navn} (avsluttet)", null, null);
            totalt += antall;
            db.LagerReservasjoner.Remove(r);
        }

        await db.SaveChangesAsync();
        return totalt;
    }

    // Tatt fra hovedlageret til en ordre som ikke er fakturert: varen blir
    // reservert til ordren, og trekkes ikke fra lageret før den er fakturert.
    private async Task<bool> ReserveresAsync(int lagerId) =>
        await db.Lagre.AsNoTracking().AnyAsync(l => l.Id == lagerId && l.Type == LagerType.Hovedlager);

    // Montøren registrerer at varer fra bilen er brukt. Er det valgt en
    // arbeidsordre som ikke er ferdig, legges varen også på arbeidsordren
    // (så den blir fakturert).
    public async Task<ArbeidsordreVare?> BruktAsync(int componentId, int bilLagerId, int antall, int? prosjektId, int? arbeidsordreId,
        string? notat, int? brukerId, string? brukerNavn)
    {
        if (antall <= 0)
        {
            return null;
        }

        var vare = await db.Components.FirstAsync(c => c.Id == componentId);
        Arbeidsordre? ao = arbeidsordreId is { } aoId ? await db.Arbeidsordre.FirstOrDefaultAsync(a => a.Id == aoId) : null;
        prosjektId ??= ao?.ProsjektId;

        // Varer som er plukket til denne jobben, trekkes fra reservasjonen.
        var res = await db.LagerReservasjoner
            .Where(r => r.ComponentId == componentId && r.PlukketLagerId == bilLagerId && r.Plukket > 0)
            .Where(r => (arbeidsordreId != null && r.ArbeidsordreId == arbeidsordreId) || (prosjektId != null && r.ProsjektId == prosjektId))
            .FirstOrDefaultAsync();
        var tekst = "Brukt" + (ao is not null ? $" på {ao.Tittel}" : "") + (string.IsNullOrWhiteSpace(notat) ? "" : $" · {notat.Trim()}");

        if (res is not null)
        {
            var fraRes = Math.Min(antall, res.Plukket);
            res.Plukket -= fraRes;
            res.Antall -= fraRes;
            res.SistEndret = DateTime.Now;
            if (res.Antall == 0 && res.Venter == 0)
            {
                db.LagerReservasjoner.Remove(res);
            }
        }

        if (ao is null || FerdigeArbeidsordre.Contains(ao.Status) || !await ReserveresAsync(bilLagerId))
        {
            await lager.RegistrerAsync(componentId, bilLagerId, -antall, LagerBevegelseType.Forbruk, tekst, brukerId, brukerNavn,
                prosjektId: prosjektId, arbeidsordreId: arbeidsordreId);
        }

        ArbeidsordreVare? aoVare = null;
        if (ao is not null && !FerdigeArbeidsordre.Contains(ao.Status))
        {
            aoVare = new ArbeidsordreVare
            {
                ArbeidsordreId = ao.Id,
                ComponentId = componentId,
                Navn = vare.Navn,
                Antall = antall,
                Kostpris = LagerService.KostFor(vare),
                Utpris = vare.PrisVeiledende ?? vare.PrisNetto ?? 0m,
                LagtTilAvBrukerId = brukerId,
                LagtTilDato = DateTime.Now,
                Plukket = true,
                PlukketDato = DateTime.Now,
                PlukketAvBrukerId = brukerId,
                FraLagerId = bilLagerId
            };
            db.ArbeidsordreVarer.Add(aoVare);
        }

        await db.SaveChangesAsync();
        return aoVare;
    }

    // Antallet på en vare som er tatt fra bilen, er endret på arbeidsordren
    // (eller varen er fjernet: tilAntall = 0). Forskjellen føres som forbruk
    // på samme lager og prosjekt, så bilen og prosjektets varekost stemmer.
    public async Task EndreBruktAsync(int arbeidsordreVareId, int fraAntall, int tilAntall, int? brukerId, string? brukerNavn)
    {
        var endring = tilAntall - fraAntall;
        if (endring == 0)
        {
            return;
        }

        var v = await db.ArbeidsordreVarer.Include(x => x.Arbeidsordre).FirstOrDefaultAsync(x => x.Id == arbeidsordreVareId);
        if (v is not { FraLagerId: { } lagerId, ComponentId: { } componentId })
        {
            return;
        }

        var fra = await db.LagerInnstillinger.AsNoTracking().Select(i => i.ReservertTilFakturertFra).FirstOrDefaultAsync();
        if (await ReserveresAsync(lagerId) && (fra is null || v.LagtTilDato >= fra))
        {
            return; // reservasjonen følger antallet på ordren
        }

        var lagerNavn = (await db.Lagre.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lagerId))?.Navn ?? "lageret";
        var tekst = endring > 0
            ? $"Brukt {endring} til på {v.Arbeidsordre?.Tittel}"
            : $"Lagt tilbake i {lagerNavn} fra {v.Arbeidsordre?.Tittel}";
        await lager.RegistrerAsync(componentId, lagerId, -endring, LagerBevegelseType.Forbruk, tekst, brukerId, brukerNavn,
            prosjektId: v.Arbeidsordre?.ProsjektId, arbeidsordreId: v.ArbeidsordreId);
    }

    // Retur fra bil/prosjektlager til et annet lager (normalt hovedlageret).
    // Er varen plukket til en jobb, regnes returen fra den - varen er da
    // fortsatt reservert, men ligger på lageret igjen.
    public async Task ReturAsync(int componentId, int fraLagerId, int tilLagerId, int antall, string? notat, int? brukerId, string? brukerNavn)
    {
        if (antall <= 0 || fraLagerId == tilLagerId)
        {
            return;
        }

        var tekst = "Retur" + (string.IsNullOrWhiteSpace(notat) ? "" : $" · {notat.Trim()}");
        await lager.FlyttAsync(componentId, fraLagerId, tilLagerId, antall, tekst, brukerId, brukerNavn);

        var rest = antall;
        foreach (var r in await db.LagerReservasjoner.Where(r => r.ComponentId == componentId && r.PlukketLagerId == fraLagerId && r.Plukket > 0).ToListAsync())
        {
            if (rest == 0)
            {
                break;
            }

            var n = Math.Min(rest, r.Plukket);
            r.Plukket -= n;
            if (r.LagerId != tilLagerId)
            {
                // Tilbake til et annet lager enn reservasjonens - da er den ikke
                // lenger satt av fysisk, og må reserveres på nytt.
                r.Antall -= n;
                r.Venter += n;
            }

            r.SistEndret = DateTime.Now;
            rest -= n;
        }

        await db.SaveChangesAsync();
    }

    // ---------- Påfyll av bil ----------

    public sealed record Pafyll(Component Vare, int IBil, int TilJobber, int Minimum, int Antall, int LedigHovedlager);

    // Varer der bilens frie beholdning (utenom det som er plukket til jobber)
    // er under standardbeholdningen.
    public async Task<List<Pafyll>> PafyllAsync(int bilLagerId, IReadOnlyDictionary<int, int> ledig)
    {
        var plasser = await db.VareLagerplasser.AsNoTracking().Include(p => p.Component)
            .Where(p => p.LagerId == bilLagerId && p.Minimum != null && p.Minimum > 0).ToListAsync();
        if (plasser.Count == 0)
        {
            return [];
        }

        var beholdning = (await lager.BeholdningAsync(lagerId: bilLagerId)).ToDictionary(b => b.ComponentId, b => b.Antall);
        var tilJobber = (await db.LagerReservasjoner.AsNoTracking().Where(r => r.PlukketLagerId == bilLagerId)
                .Select(r => new { r.ComponentId, r.Plukket }).ToListAsync())
            .GroupBy(r => r.ComponentId).ToDictionary(g => g.Key, g => g.Sum(r => r.Plukket));

        var resultat = new List<Pafyll>();
        foreach (var p in plasser.Where(p => p.Component is { Aktiv: true }))
        {
            var iBil = beholdning.GetValueOrDefault(p.ComponentId);
            var jobb = tilJobber.GetValueOrDefault(p.ComponentId);
            var fri = iBil - jobb;
            if (fri < p.Minimum!.Value)
            {
                resultat.Add(new Pafyll(p.Component!, iBil, jobb, p.Minimum.Value, p.Minimum.Value - fri, ledig.GetValueOrDefault(p.ComponentId)));
            }
        }

        return resultat.OrderBy(r => r.Vare.Navn).ToList();
    }
}
