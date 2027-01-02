using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Lagerstyring fase 3: materialbehov og reservasjoner.
//
// Behovet hentes fra det som allerede finnes i portalen:
//  - arbeidsordre: varene på ordren og fra tilbudet, også de som er plukket.
//    De står som reservert til ordren er fakturert, og trekkes da fra lageret
//    (PlukkService.SynkForbrukAsync).
//  - prosjekt: varene på dørene (Levert av F = vi leverer) som ikke ligger på
//    noen arbeidsordre. Når varen kommer på en ordre, overtar ordren den.
// «Ledig» er beholdningen på hovedlager(ene) minus det som er reservert.
// Reservasjonen tar det som er ledig, resten blir «venter» og går inn i
// innkjøpsforslaget. Ved varemottak fylles ventende reservasjoner først.
public class ReservasjonService(ApplicationDbContext db, LagerService lager)
{
    // Prosjekter som regnes som bestilt/i arbeid (tilbud som ikke er
    // akseptert, og avsluttede prosjekter, reserverer ikke varer).
    private static readonly ProsjektStatus[] AktiveProsjekt =
        [ProsjektStatus.Aktiv, ProsjektStatus.Registrert, ProsjektStatus.UnderArbeid];

    private static readonly ArbeidsordreStatus[] AapneArbeidsordre =
        [ArbeidsordreStatus.Ny, ArbeidsordreStatus.Planlagt, ArbeidsordreStatus.Klar, ArbeidsordreStatus.Pagaende,
            ArbeidsordreStatus.Bestilt, ArbeidsordreStatus.Pakket, ArbeidsordreStatus.KlarTilHenting];

    // Ordre som holder på varene sine: alt som ikke er fakturert. Ordre som var
    // ferdigmeldt før regelen kom, er alt trukket (LagerTrukketDato).
    private static readonly Expression<Func<Arbeidsordre, bool>> Holder = a =>
        AapneArbeidsordre.Contains(a.Status) || (a.Status == ArbeidsordreStatus.Ferdig && a.LagerTrukketDato == null);

    public sealed record Kilde(int? ProsjektId, int? ArbeidsordreId)
    {
        public string Nokkel => ProsjektId is { } p ? $"p{p}" : $"a{ArbeidsordreId}";
    }

    public sealed class Behovskilde
    {
        public required Kilde Kilde { get; init; }
        public required string Navn { get; init; }
        public string? Undertekst { get; init; }
        public DateTime? Montasje { get; init; }
        public bool Aktiv { get; init; } = true;
        /// Alt bestilles til jobben, ingenting tas av lageret.
        public bool BestillAlt { get; init; }
        public Dictionary<int, int> Behov { get; init; } = [];
    }

    // ---------- Behov ----------

    public async Task<List<Behovskilde>> AlleBehovAsync()
    {
        var montasje = await MontasjedatoerAsync();

        var dorBehov = await DorBehovAsync(null);
        var aoBehov = await OrdreBehovAsync(db.Arbeidsordre.Where(Holder));

        // Kilder som har reservasjoner, men ikke lenger behov (avsluttet,
        // montert, fjernet) - de skal med så de kan frigis.
        var medReservasjon = await db.LagerReservasjoner.AsNoTracking()
            .Select(r => new { r.ProsjektId, r.ArbeidsordreId }).Distinct().ToListAsync();

        var prosjektIder = dorBehov.Keys
            .Concat(medReservasjon.Where(r => r.ProsjektId != null).Select(r => r.ProsjektId!.Value)).Distinct().ToList();
        var aoIder = aoBehov.Where(a => a.Value.Count > 0).Select(a => a.Key)
            .Concat(medReservasjon.Where(r => r.ArbeidsordreId != null).Select(r => r.ArbeidsordreId!.Value)).Distinct().ToList();

        var prosjekter = await db.Prosjekter.AsNoTracking().Include(p => p.Kunde)
            .Where(p => prosjektIder.Contains(p.Id)).ToListAsync();
        var arbeidsordre = await db.Arbeidsordre.AsNoTracking().Include(a => a.Prosjekt).Include(a => a.Kunde)
            .Where(a => aoIder.Contains(a.Id)).ToListAsync();

        var resultat = new List<Behovskilde>();
        foreach (var p in prosjekter)
        {
            resultat.Add(new Behovskilde
            {
                Kilde = new Kilde(p.Id, null),
                Navn = p.Navn,
                Undertekst = p.Kunde?.Navn,
                Montasje = montasje.TryGetValue(p.Id, out var m) ? m : null,
                Aktiv = p.Status is null || AktiveProsjekt.Contains(p.Status.Value),
                BestillAlt = p.BestillAlt,
                Behov = dorBehov.GetValueOrDefault(p.Id) ?? []
            });
        }

        foreach (var a in arbeidsordre)
        {
            resultat.Add(new Behovskilde
            {
                Kilde = new Kilde(null, a.Id),
                Navn = a.Tittel,
                Undertekst = "Arbeidsordre" + (a.Prosjekt is { } p ? $" · {p.Navn}" : a.Kunde is { } k ? $" · {k.Navn}" : ""),
                Montasje = a.PlanlagtDato,
                Aktiv = aoBehov.ContainsKey(a.Id),
                BestillAlt = a.BestillAlt ?? a.Prosjekt?.BestillAlt ?? false,
                Behov = aoBehov.GetValueOrDefault(a.Id) ?? []
            });
        }

        // Varer som ikke telles på lager (frakt o.l.) reserveres aldri.
        var ikkePaLager = await db.Components.AsNoTracking().Where(c => c.IkkePaLager).Select(c => c.Id).ToListAsync();
        foreach (var b in resultat)
        {
            foreach (var id in ikkePaLager)
            {
                b.Behov.Remove(id);
            }
        }

        return resultat;
    }

    // Første planlagte arbeidsordre (som ikke er ferdig) per prosjekt.
    private async Task<Dictionary<int, DateTime>> MontasjedatoerAsync()
    {
        var ao = await db.Arbeidsordre.AsNoTracking()
            .Where(a => a.ProsjektId != null && a.PlanlagtDato != null && AapneArbeidsordre.Contains(a.Status))
            .Select(a => new { ProsjektId = a.ProsjektId!.Value, Dato = a.PlanlagtDato!.Value })
            .ToListAsync();
        return ao.GroupBy(a => a.ProsjektId).ToDictionary(g => g.Key, g => g.Min(a => a.Dato));
    }


    // ---------- Arbeidsordre ----------

    private async Task<DateTime> FraAsync() =>
        await db.LagerInnstillinger.AsNoTracking().Select(i => i.ReservertTilFakturertFra).FirstOrDefaultAsync() ?? DateTime.MinValue;

    // Tilbudene på ordrene. Et tilbud som ligger på flere ordre, telles bare på den første.
    private async Task<Dictionary<int, List<int>>> TilbudPerOrdreAsync(IEnumerable<(int Id, int? TilbudId)> ordre)
    {
        var perOrdre = await ArbeidsordreTilbudHelper.TilbudIderAsync(db, ordre);
        var ider = perOrdre.Values.SelectMany(x => x).Distinct().ToList();
        if (ider.Count == 0)
        {
            return perOrdre;
        }

        var eier = (await db.Arbeidsordre.AsNoTracking().Where(a => a.TilbudId != null && ider.Contains(a.TilbudId.Value))
                .Select(a => new { Tilbud = a.TilbudId!.Value, a.Id }).ToListAsync())
            .Concat(await db.ArbeidsordreTilbud.AsNoTracking().Where(x => ider.Contains(x.TilbudId))
                .Select(x => new { Tilbud = x.TilbudId, Id = x.ArbeidsordreId }).ToListAsync())
            .GroupBy(x => x.Tilbud).ToDictionary(g => g.Key, g => g.Min(x => x.Id));
        return perOrdre.ToDictionary(p => p.Key, p => p.Value.Where(t => eier[t] == p.Key).ToList());
    }

    // Det ordrene trenger fra hovedlageret, per ordre og vare: varer på ordren og
    // fra tilbudet, minus det som alt er trukket. Ikke med: varer tatt fra en bil
    // (trekkes fra bilen med en gang), varer montøren har kjøpt selv, og varer som
    // ble plukket før «reservert til fakturert» ble tatt i bruk.
    public async Task<Dictionary<int, Dictionary<int, int>>> OrdreBehovAsync(IQueryable<Arbeidsordre> utvalg)
    {
        var ordre = await utvalg.AsNoTracking().Select(a => new { a.Id, a.TilbudId }).ToListAsync();
        if (ordre.Count == 0)
        {
            return [];
        }

        var fra = await FraAsync();
        var ider = ordre.Select(o => o.Id).ToList();
        var hoved = await db.Lagre.AsNoTracking().Where(l => l.Type == LagerType.Hovedlager).Select(l => l.Id).ToListAsync();
        var varer = await db.ArbeidsordreVarer.AsNoTracking()
            .Where(v => ider.Contains(v.ArbeidsordreId) && v.ComponentId != null && v.Antall > 0)
            .Where(v => !db.MontorKjop.Any(k => k.ArbeidsordreVareId == v.Id))
            .Select(v => new { v.ArbeidsordreId, ComponentId = v.ComponentId!.Value, v.Antall, v.FraLagerId, v.LagtTilDato, v.Plukket, v.PlukketDato })
            .ToListAsync();
        var perOrdre = await TilbudPerOrdreAsync(ordre.Select(o => (o.Id, o.TilbudId)));
        var tilbudIder = perOrdre.Values.SelectMany(x => x).Distinct().ToList();
        var linjer = tilbudIder.Count == 0 ? [] : await db.TilbudLinjer.AsNoTracking()
            .Where(l => tilbudIder.Contains(l.TilbudId) && l.ComponentId != null && !l.ErGruppering && l.Antall > 0 && l.LevertAv == LevertAv.F)
            .Select(l => new { l.TilbudId, ComponentId = l.ComponentId!.Value, l.Antall, l.Plukket, l.PlukketDato })
            .ToListAsync();
        var forbruk = await db.LagerBevegelser.AsNoTracking()
            .Where(b => b.Type == LagerBevegelseType.Forbruk && b.ArbeidsordreId != null && ider.Contains(b.ArbeidsordreId.Value) && b.Tidspunkt >= fra)
            .Select(b => new { ArbeidsordreId = b.ArbeidsordreId!.Value, b.ComponentId, b.Antall }).ToListAsync();
        var ikkePaLager = (await db.Components.AsNoTracking().Where(c => c.IkkePaLager).Select(c => c.Id).ToListAsync()).ToHashSet();

        bool Gammel(bool plukket, DateTime? dato) => fra > DateTime.MinValue && plukket && !(dato >= fra);
        bool FraBil(int? lagerId, DateTime? lagtTil) => lagerId is { } l && (!hoved.Contains(l) || (fra > DateTime.MinValue && !(lagtTil >= fra)));

        var trenger = varer.Where(v => !FraBil(v.FraLagerId, v.LagtTilDato) && !Gammel(v.Plukket, v.PlukketDato))
            .Select(v => (v.ArbeidsordreId, v.ComponentId, v.Antall))
            .Concat(perOrdre.SelectMany(o => linjer.Where(l => o.Value.Contains(l.TilbudId) && !Gammel(l.Plukket, l.PlukketDato))
                .Select(l => (o.Key, l.ComponentId, l.Antall))))
            .GroupBy(x => (Ordre: x.Item1, Vare: x.Item2)).ToDictionary(g => g.Key, g => g.Sum(x => x.Item3));
        var bil = varer.Where(v => FraBil(v.FraLagerId, v.LagtTilDato) && v.LagtTilDato >= fra)
            .GroupBy(v => (v.ArbeidsordreId, v.ComponentId)).ToDictionary(g => g.Key, g => g.Sum(v => v.Antall));
        var trukket = forbruk.GroupBy(b => (b.ArbeidsordreId, b.ComponentId)).ToDictionary(g => g.Key, g => -g.Sum(b => b.Antall));

        return ordre.ToDictionary(o => o.Id, o => trenger.Where(t => t.Key.Ordre == o.Id && !ikkePaLager.Contains(t.Key.Vare))
            .Select(t => (t.Key.Vare, Antall: t.Value - Math.Max(0, trukket.GetValueOrDefault((o.Id, t.Key.Vare)) - bil.GetValueOrDefault((o.Id, t.Key.Vare)))))
            .Where(t => t.Antall > 0).ToDictionary(t => t.Vare, t => t.Antall));
    }

    // Det dørene på prosjektene trenger utover det som ligger på arbeidsordrene.
    private async Task<Dictionary<int, Dictionary<int, int>>> DorBehovAsync(int? prosjektId)
    {
        var fra = await FraAsync();
        var rader = await db.DorKomponenter.AsNoTracking()
            .Where(k => prosjektId == null || k.Dor!.ProsjektId == prosjektId)
            .Where(k => k.LevertAv == LevertAv.F && !k.ErOpsjon && k.ComponentId != 0 && k.Antall > 0)
            .Where(k => k.Dor!.Prosjekt!.Status == null || AktiveProsjekt.Contains(k.Dor!.Prosjekt!.Status!.Value))
            .Select(k => new { k.Dor!.ProsjektId, k.ComponentId, k.Antall, k.Montert, k.MontertDato, DorMontert = k.Dor.Status == MontasjeStatus.FerdigMontert, DorDato = k.Dor.MontertDato })
            .ToListAsync();
        var paOrdre = await PaOrdreAsync(rader.Select(r => r.ProsjektId).Distinct().ToList());
        return rader.GroupBy(r => r.ProsjektId).Select(p => (p.Key, Behov: p.GroupBy(r => r.ComponentId)
                .Select(g => (Vare: g.Key, Antall: g.Sum(r => r.Antall) - Math.Max(paOrdre.GetValueOrDefault((p.Key, g.Key)),
                    // Montert før regelen kom: alt trukket fra lageret.
                    fra == DateTime.MinValue ? 0 : g.Where(r => (r.Montert && !(r.MontertDato >= fra)) || (r.DorMontert && !(r.DorDato >= fra))).Sum(r => r.Antall))))
                .Where(x => x.Antall > 0).ToDictionary(x => x.Vare, x => x.Antall)))
            .Where(p => p.Behov.Count > 0).ToDictionary(p => p.Key, p => p.Behov);
    }

    // Hvor mye av hver vare som ligger på prosjektets arbeidsordre, uansett status.
    public async Task<Dictionary<(int ProsjektId, int ComponentId), int>> PaOrdreAsync(IReadOnlyCollection<int> prosjektIder)
    {
        var ordre = await db.Arbeidsordre.AsNoTracking().Where(a => a.ProsjektId != null && prosjektIder.Contains(a.ProsjektId.Value))
            .Select(a => new { a.Id, a.TilbudId, ProsjektId = a.ProsjektId!.Value }).ToListAsync();
        if (ordre.Count == 0)
        {
            return [];
        }

        var ider = ordre.Select(o => o.Id).ToList();
        var varer = await db.ArbeidsordreVarer.AsNoTracking().Where(v => ider.Contains(v.ArbeidsordreId) && v.ComponentId != null && v.Antall > 0)
            .Select(v => new { v.ArbeidsordreId, ComponentId = v.ComponentId!.Value, v.Antall }).ToListAsync();
        var perOrdre = await TilbudPerOrdreAsync(ordre.Select(o => (o.Id, o.TilbudId)));
        var tilbudIder = perOrdre.Values.SelectMany(x => x).ToList();
        var linjer = await db.TilbudLinjer.AsNoTracking()
            .Where(l => tilbudIder.Contains(l.TilbudId) && l.ComponentId != null && !l.ErGruppering && l.Antall > 0 && l.LevertAv == LevertAv.F)
            .Select(l => new { l.TilbudId, ComponentId = l.ComponentId!.Value, l.Antall }).ToListAsync();
        return ordre.SelectMany(o => varer.Where(v => v.ArbeidsordreId == o.Id).Select(v => (o.ProsjektId, v.ComponentId, v.Antall))
                .Concat(linjer.Where(l => perOrdre[o.Id].Contains(l.TilbudId)).Select(l => (o.ProsjektId, l.ComponentId, l.Antall))))
            .GroupBy(x => (x.Item1, x.Item2)).ToDictionary(g => g.Key, g => g.Sum(x => x.Item3));
    }

    // Det arbeidsordren trenger fra lageret. Tom når ordren ikke holder på varer lenger.
    public async Task<Dictionary<int, int>> ArbeidsordreBehovAsync(int arbeidsordreId) =>
        (await OrdreBehovAsync(db.Arbeidsordre.Where(Holder).Where(a => a.Id == arbeidsordreId))).GetValueOrDefault(arbeidsordreId) ?? [];

    private Task<bool> HolderAsync(int arbeidsordreId) => db.Arbeidsordre.Where(Holder).AnyAsync(a => a.Id == arbeidsordreId);

    // Setter av varer til en ordre. Det prosjektet har reservert av de samme varene
    // til dørene, går over til ordren, så ingenting settes av to ganger.
    public async Task<Resultat> ReserverTilOrdreAsync(int arbeidsordreId, IReadOnlyDictionary<int, int> behov, string? brukerNavn)
    {
        var prosjektId = await db.Arbeidsordre.AsNoTracking().Where(a => a.Id == arbeidsordreId).Select(a => a.ProsjektId).FirstOrDefaultAsync();
        var overtatt = new Dictionary<int, int>();
        if (prosjektId is { } p && await db.LagerReservasjoner.Where(r => r.ProsjektId == p).ToListAsync() is { Count: > 0 } prosjektets)
        {
            var dorer = (await DorBehovAsync(p)).GetValueOrDefault(p) ?? [];
            foreach (var r in prosjektets.Where(r => behov.ContainsKey(r.ComponentId)))
            {
                var over = r.Antall + r.Venter - dorer.GetValueOrDefault(r.ComponentId);
                if (over <= 0)
                {
                    continue;
                }

                var fraAntall = Math.Min(over, r.Antall);
                overtatt[r.ComponentId] = overtatt.GetValueOrDefault(r.ComponentId) + fraAntall;
                r.Antall -= fraAntall;
                r.Venter -= over - fraAntall;
                r.Plukket = Math.Min(r.Plukket, r.Antall);
                r.SistEndret = DateTime.Now;
                if (r.Antall == 0 && r.Venter == 0)
                {
                    db.LagerReservasjoner.Remove(r);
                }
            }

            await db.SaveChangesAsync();
        }

        return await ReserverAsync(new Kilde(null, arbeidsordreId), behov, brukerNavn, overtatt);
    }

    // Alle ordre som ikke er fakturert får satt av varene sine, uten at noen må åpne
    // ordren. Kjøres i bakgrunnen og når lageret åpnes. Den som starter først, får først.
    public async Task<int> SikreAlleAsync(string? brukerNavn)
    {
        if (!await ReserverAutomatiskAsync())
        {
            return 0;
        }

        var ledig = await LedigAsync();
        var har = (await db.LagerReservasjoner.AsNoTracking().Where(r => r.ArbeidsordreId != null)
            .Select(r => new { Ordre = r.ArbeidsordreId!.Value, r.ComponentId, r.Antall, r.Venter }).ToListAsync()).ToLookup(r => r.Ordre);
        var endret = 0;
        var behov = await OrdreBehovAsync(db.Arbeidsordre.Where(Holder));
        var bestillAlt = (await db.Arbeidsordre.AsNoTracking().Where(a => a.BestillAlt ?? (a.Prosjekt != null && a.Prosjekt.BestillAlt)).Select(a => a.Id).ToListAsync()).ToHashSet();
        var start = await db.Arbeidsordre.AsNoTracking().Where(a => behov.Keys.Contains(a.Id)).Select(a => new { a.Id, a.PlanlagtDato }).ToListAsync();
        foreach (var id in start.OrderBy(a => a.PlanlagtDato ?? DateTime.MaxValue).ThenBy(a => a.Id).Select(a => a.Id))
        {
            var res = har[id].ToDictionary(r => r.ComponentId);
            if (behov[id].Keys.Union(res.Keys).All(v => behov[id].GetValueOrDefault(v) == (res.TryGetValue(v, out var r) ? r.Antall + r.Venter : 0))
                && !res.Values.Any(r => r.Venter > 0 && !bestillAlt.Contains(id) && ledig.GetValueOrDefault(r.ComponentId) > 0))
            {
                continue;
            }

            await ReserverTilOrdreAsync(id, behov[id], brukerNavn);
            endret++;
        }

        return endret;
    }

    // Setter av det arbeidsordren trenger: det som er ledig på hovedlageret
    // reserveres, resten venter (og kommer med i innkjøpsforslaget). Frigir
    // det som ikke trengs lenger (tilbudet koblet fra, vare fjernet).
    // Ingenting bestilles herfra. Når ordren er fakturert, fører
    // PlukkService.SynkForbrukAsync det som er satt av, som forbruk.
    // Med automatisk reservasjon av (LagerInnstillinger) settes ingenting nytt
    // av herfra - bare det som ikke trengs lenger, frigis.
    public async Task<Resultat?> SikreArbeidsordreAsync(int arbeidsordreId, string? brukerNavn)
    {
        if (!await HolderAsync(arbeidsordreId))
        {
            return null;
        }

        var behov = await ArbeidsordreBehovAsync(arbeidsordreId);
        if (!await ReserverAutomatiskAsync())
        {
            var har = await Reservasjoner(new Kilde(null, arbeidsordreId)).AsNoTracking()
                .GroupBy(r => r.ComponentId).Select(g => new { g.Key, Antall = g.Sum(r => r.Antall + r.Venter) }).ToDictionaryAsync(x => x.Key, x => x.Antall);
            behov = har.ToDictionary(h => h.Key, h => Math.Min(h.Value, behov.GetValueOrDefault(h.Key)));
        }

        return await ReserverTilOrdreAsync(arbeidsordreId, behov, brukerNavn);
    }

    public async Task<bool> ReserverAutomatiskAsync() =>
        await db.LagerInnstillinger.AsNoTracking().Select(i => (bool?)i.ReserverAutomatisk).FirstOrDefaultAsync() ?? true;

    public async Task SettReserverAutomatiskAsync(bool verdi)
    {
        var inn = await db.LagerInnstillinger.FirstOrDefaultAsync();
        if (inn is null)
        {
            inn = new LagerInnstillinger();
            db.LagerInnstillinger.Add(inn);
        }

        inn.ReserverAutomatisk = verdi;
        await db.SaveChangesAsync();
    }

    // «Reserver»-knappen: setter av det arbeidsordren trenger av én vare
    // (componentId) eller alle (null). Andre varer beholder det de har.
    public async Task<Resultat?> ReserverArbeidsordreAsync(int arbeidsordreId, int? componentId, string? brukerNavn)
    {
        if (!await HolderAsync(arbeidsordreId))
        {
            return null;
        }

        var behov = await ArbeidsordreBehovAsync(arbeidsordreId);
        var har = await Reservasjoner(new Kilde(null, arbeidsordreId)).AsNoTracking()
            .GroupBy(r => r.ComponentId).Select(g => new { g.Key, Antall = g.Sum(r => r.Antall + r.Venter) }).ToDictionaryAsync(x => x.Key, x => x.Antall);
        var maal = behov.Keys.Union(har.Keys).ToDictionary(k => k,
            k => componentId is null || k == componentId ? behov.GetValueOrDefault(k) : Math.Min(har.GetValueOrDefault(k), behov.GetValueOrDefault(k)));
        return await ReserverTilOrdreAsync(arbeidsordreId, maal, brukerNavn);
    }

    // Telling og retting av antall i mobilappen (av når ingen har slått det på).
    public Task<bool> RegistrerIAppAsync() => db.LagerInnstillinger.AsNoTracking().AnyAsync(i => i.RegistrerIApp);

    public async Task SettRegistrerIAppAsync(bool verdi)
    {
        var inn = await db.LagerInnstillinger.FirstOrDefaultAsync();
        if (inn is null)
        {
            db.LagerInnstillinger.Add(inn = new LagerInnstillinger());
        }

        inn.RegistrerIApp = verdi;
        await db.SaveChangesAsync();
    }

    // ---------- Beholdning ----------

    private async Task<List<int>> HovedlagerIderAsync()
    {
        var ider = await db.Lagre.Where(l => l.Aktiv && l.Type == LagerType.Hovedlager).OrderBy(l => l.Id).Select(l => l.Id).ToListAsync();
        if (ider.Count == 0)
        {
            ider.Add((await lager.HovedlagerAsync()).Id);
        }

        return ider;
    }

    // Ledig = på hovedlager minus det som er reservert og ikke plukket ut ennå.
    public async Task<Dictionary<int, int>> LedigAsync()
    {
        var hoved = await HovedlagerIderAsync();
        var paLager = await db.LagerBevegelser.AsNoTracking().Where(b => hoved.Contains(b.LagerId))
            .GroupBy(b => b.ComponentId).Select(g => new { g.Key, Antall = g.Sum(b => b.Antall) }).ToListAsync();
        var reservert = (await db.LagerReservasjoner.AsNoTracking().Select(r => new { r.ComponentId, Rest = r.Antall - r.Plukket }).ToListAsync())
            .GroupBy(r => r.ComponentId).ToDictionary(g => g.Key, g => g.Sum(r => r.Rest));
        var ider = paLager.Select(p => p.Key).Union(reservert.Keys);
        return ider.ToDictionary(id => id, id => (paLager.FirstOrDefault(p => p.Key == id)?.Antall ?? 0) - reservert.GetValueOrDefault(id));
    }

    // Hvor mye av det som ligger på hvert hovedlager som er reservert. Er det for lite på
    // lageret reservasjonen står på, regnes resten fra de andre hovedlagrene.
    public async Task<Dictionary<(int ComponentId, int LagerId), int>> ReservertPerLagerAsync()
    {
        var ut = new Dictionary<(int, int), int>();
        var res = await db.LagerReservasjoner.AsNoTracking().Where(r => r.Antall > r.Plukket)
            .Select(r => new { r.ComponentId, r.LagerId, Antall = r.Antall - r.Plukket }).ToListAsync();
        if (res.Count == 0)
        {
            return ut;
        }

        var hoved = await HovedlagerIderAsync();
        var paLager = (await lager.BeholdningAsync()).ToDictionary(b => (b.ComponentId, b.LagerId), b => b.Antall);
        foreach (var r in res)
        {
            var rest = r.Antall;
            foreach (var l in hoved.OrderByDescending(h => h == r.LagerId))
            {
                var ta = Math.Clamp(paLager.GetValueOrDefault((r.ComponentId, l)) - ut.GetValueOrDefault((r.ComponentId, l)), 0, rest);
                if (ta > 0)
                {
                    ut[(r.ComponentId, l)] = ut.GetValueOrDefault((r.ComponentId, l)) + ta;
                    rest -= ta;
                }
            }

            if (rest > 0)
            {
                ut[(r.ComponentId, r.LagerId)] = ut.GetValueOrDefault((r.ComponentId, r.LagerId)) + rest;
            }
        }

        return ut;
    }

    public async Task<Dictionary<int, int>> ReservertAsync() =>
        (await db.LagerReservasjoner.AsNoTracking().Select(r => new { r.ComponentId, r.Antall }).ToListAsync())
            .GroupBy(r => r.ComponentId).ToDictionary(g => g.Key, g => g.Sum(r => r.Antall));

    public async Task<Dictionary<int, int>> VenterAsync() =>
        (await db.LagerReservasjoner.AsNoTracking().Where(r => r.Venter > 0).Select(r => new { r.ComponentId, r.Venter }).ToListAsync())
            .GroupBy(r => r.ComponentId).ToDictionary(g => g.Key, g => g.Sum(r => r.Venter));

    // ---------- Reservere og frigi ----------

    public sealed record Resultat(int Reservert, int Venter, int Frigitt);

    // «Kontroller lager og reserver»: tilpasser reservasjonene til behovet.
    // Mer behov → ta fra ledig, resten venter. Mindre behov → frigi
    // (først det som venter, så det som er satt av). Står jobben på «Bestill alt»,
    // tas ingenting av lageret - bare det ordren overtar fra prosjektet (overtatt).
    public async Task<Resultat> ReserverAsync(Kilde kilde, IReadOnlyDictionary<int, int> behov, string? brukerNavn, Dictionary<int, int>? overtatt = null)
    {
        var hoved = (await HovedlagerIderAsync())[0];
        var ledig = await BestillAltAsync(kilde) ? overtatt ?? [] : await LedigAsync();
        var eksisterende = await Reservasjoner(kilde).ToListAsync();
        int nyReservert = 0, nyVenter = 0, frigitt = 0;

        foreach (var componentId in behov.Keys.Union(eksisterende.Select(r => r.ComponentId)).ToList())
        {
            var maal = Math.Max(0, behov.GetValueOrDefault(componentId));
            var res = eksisterende.FirstOrDefault(r => r.ComponentId == componentId);
            if (res is null)
            {
                if (maal == 0)
                {
                    continue;
                }

                res = new LagerReservasjon { ComponentId = componentId, LagerId = hoved, ProsjektId = kilde.ProsjektId, ArbeidsordreId = kilde.ArbeidsordreId, OpprettetAv = brukerNavn };
                db.LagerReservasjoner.Add(res);
            }

            var dekket = res.Antall + res.Venter;
            if (maal > dekket)
            {
                var mangler = maal - dekket;
                var ta = Math.Min(mangler, Math.Max(0, ledig.GetValueOrDefault(componentId)));
                res.Antall += ta;
                res.Venter += mangler - ta;
                ledig[componentId] = ledig.GetValueOrDefault(componentId) - ta;
                nyReservert += ta;
                nyVenter += mangler - ta;
            }
            else if (maal < dekket)
            {
                var overskudd = dekket - maal;
                var fraVenter = Math.Min(overskudd, res.Venter);
                res.Venter -= fraVenter;
                res.Antall -= overskudd - fraVenter;
                frigitt += overskudd;
                res.Plukket = Math.Min(res.Plukket, res.Antall);
            }

            // Har vi fått ledige varer siden sist, flyttes ventende over.
            if (res.Venter > 0 && ledig.GetValueOrDefault(componentId) > 0)
            {
                var flytt = Math.Min(res.Venter, ledig[componentId]);
                res.Venter -= flytt;
                res.Antall += flytt;
                ledig[componentId] -= flytt;
                nyReservert += flytt;
            }

            res.SistEndret = DateTime.Now;
            if (res.Antall == 0 && res.Venter == 0)
            {
                db.LagerReservasjoner.Remove(res);
            }
        }

        await db.SaveChangesAsync();
        return new Resultat(nyReservert, nyVenter, frigitt);
    }

    // ---------- «Bestill alt» ----------

    public async Task<bool> BestillAltAsync(Kilde k) => k.ProsjektId is { } p
        ? await db.Prosjekter.AsNoTracking().Where(x => x.Id == p).Select(x => x.BestillAlt).FirstOrDefaultAsync()
        : await db.Arbeidsordre.AsNoTracking().Where(a => a.Id == k.ArbeidsordreId).Select(a => a.BestillAlt ?? (a.Prosjekt != null && a.Prosjekt.BestillAlt)).FirstOrDefaultAsync();

    // Bytter mellom å bruke lageret og å bestille alt til jobben. Ved «Bestill alt» går
    // det som er satt av, tilbake til lageret - ikke det som er plukket eller mottatt til jobben.
    public async Task<Resultat> SettBestillAltAsync(Kilde k, bool verdi, IReadOnlyDictionary<int, int> behov, string? brukerNavn)
    {
        if (k.ProsjektId is { } p)
        {
            // Ordrene som alt finnes, beholder valget de har i dag.
            var forrige = await BestillAltAsync(k);
            await db.Arbeidsordre.Where(a => a.ProsjektId == p && a.BestillAlt == null).ExecuteUpdateAsync(u => u.SetProperty(a => a.BestillAlt, (bool?)forrige));
            await db.Prosjekter.Where(x => x.Id == p).ExecuteUpdateAsync(u => u.SetProperty(x => x.BestillAlt, verdi));
        }
        else
        {
            await db.Arbeidsordre.Where(a => a.Id == k.ArbeidsordreId).ExecuteUpdateAsync(u => u.SetProperty(a => a.BestillAlt, (bool?)verdi));
        }

        if (verdi)
        {
            var mottatt = (await TilJobben(k).Where(l => l.Mottatt > 0).Select(l => new { l.ComponentId, l.Mottatt }).ToListAsync())
                .GroupBy(l => l.ComponentId).ToDictionary(g => g.Key, g => g.Sum(l => l.Mottatt));
            foreach (var r in await Reservasjoner(k).ToListAsync())
            {
                var tilbake = Math.Max(0, r.Antall - Math.Max(r.Plukket, mottatt.GetValueOrDefault(r.ComponentId)));
                r.Antall -= tilbake;
                r.Venter += tilbake;
            }

            await db.SaveChangesAsync();
        }

        return await ReserverAsync(k, behov, brukerNavn);
    }

    // Innkjøpslinjer som er merket med jobben.
    private IQueryable<InnkjopsordreLinje> TilJobben(Kilde k) => db.InnkjopsordreLinjer.AsNoTracking().Where(l => l.Innkjopsordre!.Status != InnkjopStatus.Kansellert)
        .Where(l => k.ProsjektId != null
            ? l.Innkjopsordre!.ProsjektId == k.ProsjektId && l.Innkjopsordre.ArbeidsordreId == null
            : l.Innkjopsordre!.ArbeidsordreId == k.ArbeidsordreId
                || (l.Innkjopsordre.ArbeidsordreId == null && l.Innkjopsordre.ProsjektId != null && db.Arbeidsordre.Any(a => a.Id == k.ArbeidsordreId && a.ProsjektId == l.Innkjopsordre.ProsjektId)));

    // Det jobbene på «Bestill alt» venter på og som ikke er bestilt til dem ennå (utkast teller som bestilt).
    public async Task<Dictionary<(Kilde Kilde, int ComponentId), int>> IkkeBestiltAsync()
    {
        var venter = await db.LagerReservasjoner.AsNoTracking()
            .Where(r => r.Venter > 0 && (r.Prosjekt != null ? r.Prosjekt.BestillAlt : r.Arbeidsordre!.BestillAlt ?? (r.Arbeidsordre.Prosjekt != null && r.Arbeidsordre.Prosjekt.BestillAlt)))
            .Select(r => new { r.ProsjektId, r.ArbeidsordreId, r.ComponentId, r.Venter }).ToListAsync();
        var ut = new Dictionary<(Kilde, int), int>();
        foreach (var jobb in venter.GroupBy(r => new Kilde(r.ProsjektId, r.ArbeidsordreId)))
        {
            var paVei = (await TilJobben(jobb.Key).Where(l => l.Antall > l.Mottatt).Select(l => new { l.ComponentId, Rest = l.Antall - l.Mottatt }).ToListAsync())
                .GroupBy(l => l.ComponentId).ToDictionary(g => g.Key, g => g.Sum(l => l.Rest));
            foreach (var r in jobb.Where(r => r.Venter > paVei.GetValueOrDefault(r.ComponentId)))
            {
                ut[(jobb.Key, r.ComponentId)] = r.Venter - paVei.GetValueOrDefault(r.ComponentId);
            }
        }

        return ut;
    }

    public async Task<int> FrigiAsync(Kilde kilde)
    {
        var rader = await Reservasjoner(kilde).ToListAsync();
        var antall = rader.Sum(r => r.Antall + r.Venter);
        db.LagerReservasjoner.RemoveRange(rader);
        await db.SaveChangesAsync();
        return antall;
    }

    public IQueryable<LagerReservasjon> Reservasjoner(Kilde kilde) => kilde.ProsjektId is { } p
        ? db.LagerReservasjoner.Where(r => r.ProsjektId == p)
        : db.LagerReservasjoner.Where(r => r.ArbeidsordreId == kilde.ArbeidsordreId);

    // Varemottak: mottatte varer går først til reservasjoner som venter -
    // arbeidsordren eller prosjektet innkjøpet er merket med først, deretter den med tidligst
    // montasje, deretter eldste reservasjon. Returnerer hvem som fikk.
    public async Task<List<(LagerReservasjon Reservasjon, int Antall)>> FordelMottakAsync(int componentId, int antall, int? prosjektId, int? arbeidsordreId = null)
    {
        var fordelt = new List<(LagerReservasjon, int)>();
        if (antall <= 0)
        {
            return fordelt;
        }

        var ventende = await db.LagerReservasjoner.Include(r => r.Prosjekt).Include(r => r.Arbeidsordre)
            .Where(r => r.ComponentId == componentId && r.Venter > 0).ToListAsync();
        if (ventende.Count == 0)
        {
            return fordelt;
        }

        var montasje = await MontasjedatoerAsync();
        DateTime Dato(LagerReservasjon r) =>
            (r.ProsjektId is { } p ? montasje.GetValueOrDefault(p) : r.Arbeidsordre?.PlanlagtDato) is { } d && d != default ? d : DateTime.MaxValue;

        foreach (var r in ventende
            .OrderByDescending(r => arbeidsordreId is not null && r.ArbeidsordreId == arbeidsordreId)
            .ThenByDescending(r => prosjektId is not null && (r.ProsjektId ?? r.Arbeidsordre?.ProsjektId) == prosjektId)
            .ThenBy(Dato).ThenBy(r => r.Opprettet))
        {
            if (antall == 0)
            {
                break;
            }

            var ta = Math.Min(antall, r.Venter);
            r.Venter -= ta;
            r.Antall += ta;
            r.SistEndret = DateTime.Now;
            antall -= ta;
            fordelt.Add((r, ta));
        }

        await db.SaveChangesAsync();
        return fordelt;
    }
}
