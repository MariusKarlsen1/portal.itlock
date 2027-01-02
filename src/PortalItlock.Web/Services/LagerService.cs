using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// All endring av lagerbeholdning går gjennom denne tjenesten. Beholdningen er
// summen av LagerBevegelser - ingenting skrives over. Etter hver endring
// oppdateres Component.Lagerantall (sum over alle lagre) og Snittkost, slik at
// resten av portalen (varsel om lav beholdning, komponentregisteret) ser
// riktige tall uten å kjenne til bevegelsene.
public class LagerService(ApplicationDbContext db)
{
    public sealed record Beholdning(int ComponentId, int LagerId, int Antall);

    // Sørger for at det finnes et hovedlager (første gang modulen brukes).
    public async Task<Lager> HovedlagerAsync()
    {
        var hoved = await db.Lagre.OrderBy(l => l.Id).FirstOrDefaultAsync(l => l.Type == LagerType.Hovedlager && l.Aktiv);
        if (hoved is not null)
        {
            return hoved;
        }

        hoved = new Lager { Navn = "Hovedlager", Type = LagerType.Hovedlager };
        db.Lagre.Add(hoved);
        await db.SaveChangesAsync();
        return hoved;
    }

    // Hvert hovedlager er en avdeling. Biler og prosjektlager hører til avdelingen de er satt på, ellers den første.
    public static Dictionary<int, int> Avdelinger(IEnumerable<Lager> lagre)
    {
        var aktive = lagre.Where(l => l.Aktiv).ToList();
        var hoved = aktive.Where(l => l.Type == LagerType.Hovedlager).OrderBy(l => l.Id).Select(l => l.Id).ToList();
        return hoved.Count == 0 ? [] : aktive.ToDictionary(l => l.Id,
            l => l.Type == LagerType.Hovedlager ? l.Id : l.AvdelingId is { } a && hoved.Contains(a) ? a : hoved[0]);
    }

    // Minimum og «fyll opp til» på et hovedlager. Med flere avdelinger har hver sitt eget, og
    // minimum på varen er summen, så varslene ellers i portalen fortsatt stemmer.
    public async Task SettMinimumAsync(int componentId, int lagerId, int? minimum, int? maksimum)
    {
        minimum = minimum is > 0 ? minimum : null;
        maksimum = maksimum is > 0 ? maksimum : null;
        var vare = await db.Components.FirstAsync(c => c.Id == componentId);
        var hoved = await db.Lagre.Where(l => l.Aktiv && l.Type == LagerType.Hovedlager).OrderBy(l => l.Id).Select(l => l.Id).ToListAsync();
        var plasser = await db.VareLagerplasser.Where(p => p.ComponentId == componentId && hoved.Contains(p.LagerId)).ToListAsync();
        VareLagerplass Plass(int lager)
        {
            if (plasser.FirstOrDefault(p => p.LagerId == lager) is { } finnes)
            {
                return finnes;
            }

            var ny = new VareLagerplass { ComponentId = componentId, LagerId = lager };
            db.VareLagerplasser.Add(ny);
            plasser.Add(ny);
            return ny;
        }

        // Det gamle minimumet på varen hører til den første avdelingen.
        if (hoved.Count > 1 && vare.Minimumsbeholdning is not null && plasser.All(p => p.Minimum is null))
        {
            Plass(hoved[0]).Minimum = vare.Minimumsbeholdning;
        }

        var plass = Plass(lagerId);
        plass.Maksimum = maksimum;
        plass.Minimum = hoved.Count > 1 ? minimum : null;
        vare.Minimumsbeholdning = hoved.Count <= 1 ? minimum : plasser.Any(p => p.Minimum is not null) ? plasser.Sum(p => p.Minimum ?? 0) : null;
        await db.SaveChangesAsync();
    }

    public sealed record Bruk(int Siste12, DateTime? Sist, DateTime Forst);

    // Hvor mye av hver vare som er brukt eller tatt ut per lager de siste 12 månedene, når sist, og når varen først kom inn.
    public async Task<Dictionary<(int Vare, int Lager), Bruk>> BrukAsync()
    {
        var fra = DateTime.Today.AddYears(-1);
        return (await db.LagerBevegelser.AsNoTracking()
            .Select(b => new { b.ComponentId, b.LagerId, b.Tidspunkt, b.Antall, Brukt = b.Type == LagerBevegelseType.Forbruk || b.Type == LagerBevegelseType.Uttak })
            .GroupBy(b => new { b.ComponentId, b.LagerId })
            .Select(g => new { g.Key, Antall = g.Sum(b => b.Brukt && b.Tidspunkt >= fra ? -b.Antall : 0), Sist = g.Max(b => b.Brukt && b.Antall < 0 ? (DateTime?)b.Tidspunkt : null), Forst = g.Min(b => b.Tidspunkt) }).ToListAsync())
            .ToDictionary(x => (x.Key.ComponentId, x.Key.LagerId), x => new Bruk(x.Antall, x.Sist, x.Forst));
    }

    // Beholdning per vare og lager, regnet ut fra bevegelsene.
    public async Task<List<Beholdning>> BeholdningAsync(int? componentId = null, int? lagerId = null)
    {
        var q = db.LagerBevegelser.AsNoTracking().AsQueryable();
        if (componentId is not null)
        {
            q = q.Where(b => b.ComponentId == componentId);
        }

        if (lagerId is not null)
        {
            q = q.Where(b => b.LagerId == lagerId);
        }

        return await q
            .GroupBy(b => new { b.ComponentId, b.LagerId })
            .Select(g => new Beholdning(g.Key.ComponentId, g.Key.LagerId, g.Sum(b => b.Antall)))
            .ToListAsync();
    }

    public async Task<int> AntallAsync(int componentId, int lagerId) =>
        await db.LagerBevegelser.Where(b => b.ComponentId == componentId && b.LagerId == lagerId).SumAsync(b => (int?)b.Antall) ?? 0;

    // Setter hylla for flere varer på ett lager. Tom tekst fjerner hylla.
    // Gir tilbake det som sto der før, så endringen kan angres.
    public async Task<(List<VareLagerplass> Plasser, Dictionary<int, string?> Gamle)> SettHyllerAsync(int lagerId, IReadOnlyDictionary<int, string?> hyller)
    {
        var ider = hyller.Keys.ToList();
        var plasser = await db.VareLagerplasser.Where(p => p.LagerId == lagerId && ider.Contains(p.ComponentId)).ToListAsync();
        var gamle = new Dictionary<int, string?>();
        foreach (var (vare, tekst) in hyller)
        {
            var hylle = string.IsNullOrWhiteSpace(tekst) ? null : tekst.Trim().ToUpperInvariant();
            var plass = plasser.FirstOrDefault(p => p.ComponentId == vare);
            gamle[vare] = plass?.Hylle;
            if (plass is null)
            {
                if (hylle is null)
                {
                    continue;
                }
                plass = new VareLagerplass { ComponentId = vare, LagerId = lagerId };
                db.VareLagerplasser.Add(plass);
                plasser.Add(plass);
            }
            plass.Hylle = hylle;
        }
        await db.SaveChangesAsync();
        return (plasser, gamle);
    }

    public static decimal KostFor(Component c) => c.Snittkost ?? c.PrisNetto ?? 0m;

    // Legger til eller trekker fra på ett lager. Positivt antall = inn.
    // kostPerStk brukes ved tilgang (oppdaterer snittkost); ved uttak brukes
    // varens snittkost.
    public async Task RegistrerAsync(int componentId, int lagerId, int antall, LagerBevegelseType type,
        string? notat, int? brukerId, string? brukerNavn, decimal? kostPerStk = null, int? varetellingId = null, int? innkjopsordreId = null,
        int? prosjektId = null, int? arbeidsordreId = null)
    {
        if (antall == 0)
        {
            return;
        }

        var vare = await db.Components.FirstAsync(c => c.Id == componentId);
        if (vare.IkkePaLager)
        {
            return;
        }
        var kost = KostFor(vare);

        if (antall > 0 && kostPerStk is { } nyKost && nyKost > 0)
        {
            // Veid snittkost: (gammel beholdning × snittkost + nye × innpris) / ny beholdning.
            var totalFor = await db.LagerBevegelser.Where(b => b.ComponentId == componentId).SumAsync(b => (int?)b.Antall) ?? 0;
            var grunnlag = Math.Max(0, totalFor);
            vare.Snittkost = grunnlag + antall > 0
                ? Math.Round((grunnlag * kost + antall * nyKost) / (grunnlag + antall), 2)
                : nyKost;
            kost = nyKost;
        }

        db.LagerBevegelser.Add(new LagerBevegelse
        {
            ComponentId = componentId,
            LagerId = lagerId,
            Antall = antall,
            Type = type,
            KostPerStk = kost,
            Notat = string.IsNullOrWhiteSpace(notat) ? null : notat.Trim(),
            BrukerId = brukerId,
            BrukerNavn = brukerNavn,
            VaretellingId = varetellingId,
            InnkjopsordreId = innkjopsordreId,
            ProsjektId = prosjektId,
            ArbeidsordreId = arbeidsordreId
        });

        await db.SaveChangesAsync();
        await OppdaterLagerantallAsync(componentId);
    }

    // Setter riktig antall på ett lager: forskjellen føres som en korrigering.
    public async Task SettAntallAsync(int componentId, int lagerId, int nyttAntall, int? brukerId, string? brukerNavn)
    {
        var naa = await AntallAsync(componentId, lagerId);
        await RegistrerAsync(componentId, lagerId, nyttAntall - naa, LagerBevegelseType.Korrigering, "Rettet antall", brukerId, brukerNavn);
    }

    // Flytter mellom to lagre som to bevegelser med samme FlyttId.
    public async Task FlyttAsync(int componentId, int fraLagerId, int tilLagerId, int antall, string? notat, int? brukerId, string? brukerNavn,
        int? prosjektId = null, int? arbeidsordreId = null)
    {
        if (antall <= 0 || fraLagerId == tilLagerId)
        {
            return;
        }

        var vare = await db.Components.FirstAsync(c => c.Id == componentId);
        if (vare.IkkePaLager)
        {
            return;
        }
        var kost = KostFor(vare);
        var flyttId = Guid.NewGuid();
        var tid = DateTime.Now;
        var tekst = string.IsNullOrWhiteSpace(notat) ? null : notat.Trim();

        db.LagerBevegelser.Add(new LagerBevegelse { ComponentId = componentId, LagerId = fraLagerId, Antall = -antall, Type = LagerBevegelseType.FlyttUt, KostPerStk = kost, FlyttId = flyttId, Tidspunkt = tid, Notat = tekst, BrukerId = brukerId, BrukerNavn = brukerNavn, ProsjektId = prosjektId, ArbeidsordreId = arbeidsordreId });
        db.LagerBevegelser.Add(new LagerBevegelse { ComponentId = componentId, LagerId = tilLagerId, Antall = antall, Type = LagerBevegelseType.FlyttInn, KostPerStk = kost, FlyttId = flyttId, Tidspunkt = tid, Notat = tekst, BrukerId = brukerId, BrukerNavn = brukerNavn, ProsjektId = prosjektId, ArbeidsordreId = arbeidsordreId });
        await db.SaveChangesAsync();
        await OppdaterLagerantallAsync(componentId);
    }

    // Godkjenner en varetelling: avviket (Talt - Registrert) føres som én
    // Telling-bevegelse per vare.
    public async Task GodkjennTellingAsync(int varetellingId, int? brukerId, string? brukerNavn)
    {
        var telling = await db.Varetellinger.Include(t => t.Linjer).FirstAsync(t => t.Id == varetellingId);
        if (telling.Status != VaretellingStatus.Pagar)
        {
            return;
        }

        foreach (var linje in telling.Linjer.Where(l => l.Talt is not null && l.Talt != l.Registrert))
        {
            await RegistrerAsync(linje.ComponentId, telling.LagerId, linje.Talt!.Value - linje.Registrert,
                LagerBevegelseType.Telling, $"Varetelling #{telling.Id}", brukerId, brukerNavn, varetellingId: telling.Id);
        }

        telling.Status = VaretellingStatus.Godkjent;
        telling.Godkjent = DateTime.Now;
        telling.GodkjentAv = brukerNavn;
        await db.SaveChangesAsync();
    }

    // Holder den gamle Lagerantall-kolonnen i takt med bevegelsene.
    private async Task OppdaterLagerantallAsync(int componentId)
    {
        var sum = await db.LagerBevegelser.Where(b => b.ComponentId == componentId).SumAsync(b => (int?)b.Antall) ?? 0;
        var vare = await db.Components.FirstAsync(c => c.Id == componentId);
        vare.Lagerantall = sum;
        if (!vare.ILagerstyring)
        {
            vare.ILagerstyring = true;
        }

        await db.SaveChangesAsync();
    }
}
