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

    public Task<bool> HarPagaendeTellingAsync(IReadOnlyCollection<int> lagerIder) =>
        db.Varetellinger.AnyAsync(t => t.Status == VaretellingStatus.Pagar && lagerIder.Contains(t.LagerId));

    // Setter alle varene på lagrene til 0. Føres som korrigeringer, så historikken
    // beholdes. Returnerer det som lå der, slik at det kan angres. Alt lagres samlet.
    public async Task<List<Beholdning>> NullstillAsync(IReadOnlyCollection<int> lagerIder, int? brukerId, string? brukerNavn)
    {
        // En telling husker antallet fra da den startet, og ville ført feil avvik etterpå.
        if (await HarPagaendeTellingAsync(lagerIder))
        {
            throw new InvalidOperationException("Lageret har en pågående varetelling.");
        }

        var for0 = (await BeholdningAsync()).Where(b => b.Antall != 0 && lagerIder.Contains(b.LagerId)).ToList();
        await KorrigerSamletAsync(for0.Select(b => b with { Antall = -b.Antall }).ToList(), "Alle varer satt til 0", brukerId, brukerNavn);
        return for0;
    }

    public Task AngreNullstillingAsync(List<Beholdning> fjernet, int? brukerId, string? brukerNavn) =>
        KorrigerSamletAsync(fjernet, "Angret: alle varer satt til 0", brukerId, brukerNavn);

    private async Task KorrigerSamletAsync(List<Beholdning> endringer, string notat, int? brukerId, string? brukerNavn)
    {
        if (endringer.Count == 0)
        {
            return;
        }

        var ider = endringer.Select(e => e.ComponentId).ToHashSet();
        var varer = await db.Components.Where(c => db.LagerBevegelser.Any(b => b.ComponentId == c.Id)).ToDictionaryAsync(c => c.Id);
        var totalt = (await BeholdningAsync()).GroupBy(b => b.ComponentId).ToDictionary(g => g.Key, g => g.Sum(b => b.Antall));
        var tid = DateTime.Now;
        foreach (var e in endringer)
        {
            db.LagerBevegelser.Add(new LagerBevegelse
            {
                ComponentId = e.ComponentId, LagerId = e.LagerId, Antall = e.Antall, Type = LagerBevegelseType.Korrigering,
                KostPerStk = KostFor(varer[e.ComponentId]), Tidspunkt = tid, Notat = notat, BrukerId = brukerId, BrukerNavn = brukerNavn
            });
        }

        foreach (var g in endringer.GroupBy(e => e.ComponentId))
        {
            varer[g.Key].Lagerantall = totalt.GetValueOrDefault(g.Key) + g.Sum(e => e.Antall);
        }

        await db.SaveChangesAsync();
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
