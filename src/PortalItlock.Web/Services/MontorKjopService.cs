using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// «Kjøpt selv»: montøren registrerer en vare han eller hun har kjøpt selv,
// med bilde av kvitteringen. Kontoret godkjenner, og da føres varen på
// arbeidsordren (og fakturagrunnlaget). Lagerbeholdningen røres ikke - varen
// gikk rett fra butikken til jobben.
public class MontorKjopService(ApplicationDbContext db)
{
    private static readonly ArbeidsordreStatus[] Ferdige = [ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert];

    public async Task<MontorKjop> RegistrerAsync(int arbeidsordreId, int? componentId, string navn, int antall, decimal pris,
        string? butikk, int? kvitteringMediaId, int? brukerId, string? brukerNavn)
    {
        if (antall <= 0)
        {
            throw new ArgumentException("Antall må være minst 1.", nameof(antall));
        }

        if (componentId is { } cid && await db.Components.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) is { } c && string.IsNullOrWhiteSpace(navn))
        {
            navn = c.Navn;
        }

        var kjop = new MontorKjop
        {
            ArbeidsordreId = arbeidsordreId,
            ComponentId = componentId,
            Navn = string.IsNullOrWhiteSpace(navn) ? "Vare" : navn.Trim(),
            Antall = antall,
            Pris = Math.Max(0, pris),
            Butikk = string.IsNullOrWhiteSpace(butikk) ? null : butikk.Trim(),
            KvitteringMediaId = kvitteringMediaId,
            BrukerId = brukerId,
            BrukerNavn = brukerNavn
        };
        db.MontorKjop.Add(kjop);
        await db.SaveChangesAsync();
        return kjop;
    }

    // Fører kjøpet på arbeidsordren. Returnerer 1 når det er godkjent, ellers 0.
    public async Task<int> GodkjennAsync(int id, string? behandletAv)
    {
        var kjop = await db.MontorKjop.Include(k => k.Arbeidsordre).Include(k => k.Component).FirstOrDefaultAsync(k => k.Id == id);
        if (kjop is not { Status: MontorKjopStatus.Venter, Arbeidsordre: { } ao } || Ferdige.Contains(ao.Status))
        {
            return 0;
        }

        var utpris = kjop.Component is { } c ? c.PrisVeiledende ?? c.PrisNetto ?? kjop.Pris : kjop.Pris;
        var vare = new ArbeidsordreVare
        {
            ArbeidsordreId = ao.Id,
            ComponentId = kjop.ComponentId,
            Navn = kjop.Navn + (kjop.Butikk is { } b ? $" (kjøpt hos {b})" : " (kjøpt selv)"),
            Antall = kjop.Antall,
            Kostpris = kjop.Pris,
            Utpris = utpris,
            LagtTilAvBrukerId = kjop.BrukerId,
            LagtTilDato = kjop.Registrert,
            Plukket = true,
            AntallPlukket = kjop.Antall,
            PlukketDato = kjop.Registrert,
            PlukketAvBrukerId = kjop.BrukerId
        };
        db.ArbeidsordreVarer.Add(vare);
        await db.SaveChangesAsync();

        kjop.Status = MontorKjopStatus.Godkjent;
        kjop.BehandletAv = behandletAv;
        kjop.Behandlet = DateTime.Now;
        kjop.ArbeidsordreVareId = vare.Id;
        await db.SaveChangesAsync();
        return 1;
    }

    public async Task AvvisAsync(int id, string? behandletAv)
    {
        var kjop = await db.MontorKjop.FirstOrDefaultAsync(k => k.Id == id);
        if (kjop is not { Status: MontorKjopStatus.Venter })
        {
            return;
        }

        kjop.Status = MontorKjopStatus.Avvist;
        kjop.BehandletAv = behandletAv;
        kjop.Behandlet = DateTime.Now;
        await db.SaveChangesAsync();
    }
}
