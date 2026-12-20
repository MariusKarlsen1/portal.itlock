using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Holder tilbudets varelinje for en sylinder i synk når komponenten legges til på en dør,
/// slik at "Låsplan"-krysset (Component.ErSylinder) automatisk følger med til tilbudet
/// uten at man må trykke "Synk varer" manuelt.
/// </summary>
public class TilbudSyncService(ApplicationDbContext db)
{
    public async Task SyncSylinderAsync(int prosjektId, int componentId)
    {
        var component = await db.Components.FindAsync(componentId);
        if (component is null || !component.ErSylinder)
        {
            return;
        }

        var tilbudListe = await db.Tilbud.Include(t => t.Linjer).Include(t => t.Prosjekt).Where(t => t.ProsjektId == prosjektId && t.Type != TilbudType.Opsjon).ToListAsync();
        if (tilbudListe.Count == 0)
        {
            return;
        }

        var dorKomponenter = await db.DorKomponenter
            .Where(dk => dk.Dor!.ProsjektId == prosjektId && dk.ComponentId == componentId)
            .ToListAsync();

        if (dorKomponenter.Count == 0)
        {
            return;
        }

        // Bare det vi leverer (F) kommer på tilbudet; Ld/Le står bare på døren.
        // Er prosjektet delt opp på flere tilbud, telles bare dørene i hvert tilbud.
        var fordeling = await TilbudDorFordeling.HentTilbudAsync(db, prosjektId);
        var deltOpp = TilbudDorFordeling.ErDeltOpp(fordeling);
        var dorIder = deltOpp ? await db.Dorer.Where(d => d.ProsjektId == prosjektId).Select(d => d.Id).ToListAsync() : [];
        int AntallFor(Tilbud t)
        {
            HashSet<int>? filter = null;
            if (t.Type == TilbudType.Endringsmelding)
            {
                filter = TilbudPdfService.LesEgendefinerteDorer(t.EgendefinerteDorer);
            }
            else if (deltOpp)
            {
                var info = TilbudDorFordeling.Info(t);
                filter = TilbudDorFordeling.Effektive(info, fordeling.Where(x => x.Id != t.Id).Append(info).ToList(), dorIder);
            }
            return dorKomponenter.Where(dk => dk.LevertAv == LevertAv.F && !dk.ErOpsjon && (filter is null || filter.Contains(dk.DorId))).Sum(dk => dk.Antall);
        }
        var levertAv = LevertAv.F;
        var innpris = component.PrisNetto ?? 0;

        foreach (var tilbud in tilbudListe)
        {
            var antall = AntallFor(tilbud);
            var linje = tilbud.Linjer.FirstOrDefault(l => l.ComponentId == componentId);
            if (antall == 0)
            {
                if (linje is not null)
                {
                    db.TilbudLinjer.Remove(linje);
                }
            }
            else if (linje is not null)
            {
                // Linjen finnes allerede på dette tilbudet (f.eks. fra "Synk varer") - hold antallet oppdatert.
                linje.Antall = antall;
            }
            else if (tilbudListe.Count == 1)
            {
                // Kun trygt å opprette en ny linje automatisk når det ikke er tvetydig hvilket tilbud den hører til.
                db.TilbudLinjer.Add(new TilbudLinje
                {
                    TilbudId = tilbud.Id,
                    ComponentId = componentId,
                    Navn = component.Navn,
                    Innpris = innpris,
                    PrisVeiledende = component.PrisVeiledende,
                    Antall = antall,
                    Enhet = component.Enhet,
                    MontasjeMinutter = component.MontasjeMinutterProsjekt,
                    // Varer merket «ingen rabatt» selges alltid til veiledende pris.
                    Utpris = component.IngenRabattTilgjengelig && component.PrisVeiledende is > 0
                        ? component.PrisVeiledende.Value
                        : BeregnUtpris(innpris, tilbud.PrisType, tilbud.Prosentsats),
                    LevertAv = levertAv,
                    Rekkefolge = tilbud.Linjer.Count,
                    FraDorer = true
                });
            }
        }

        await db.SaveChangesAsync();
    }

    private static decimal BeregnUtpris(decimal innpris, TilbudPrisType prisType, decimal prosentsats) => prisType switch
    {
        TilbudPrisType.Paslag => Math.Round(innpris * (1 + prosentsats / 100m), 2),
        _ => prosentsats >= 100 ? innpris : Math.Round(innpris / (1 - prosentsats / 100m), 2)
    };
}
