using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Tilbud laget fra mobilen i Lås og beslag. Blir det samme tilbudet som på PC.
public static class MobilTilbud
{
    public sealed record NyKunde(string Navn, string? Epost, string? Telefon, KundeType Type);

    /// Uten prosjekt lages et serviceoppdrag, som «Nytt tilbud» på Tilbud-siden. Opsjoner krever et prosjekt.
    public static async Task<Tilbud> OpprettAsync(ApplicationDbContext db, string tittel, int? kundeId, NyKunde? nyKunde, string? adresse, int? prosjektId, bool opsjoner, int? brukerId)
    {
        static string? Tom(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var navn = Tom(tittel) ?? throw new ArgumentException("Tilbudet må ha et navn.", nameof(tittel));

        var prosjekt = prosjektId is { } pid ? await db.Prosjekter.FirstAsync(p => p.Id == pid) : null;
        if (prosjekt is null)
        {
            var kunde = nyKunde is null ? null : new Kunde { Navn = nyKunde.Navn.Trim(), Epost = Tom(nyKunde.Epost), Telefon = Tom(nyKunde.Telefon), Adresse = Tom(adresse), Type = nyKunde.Type };
            prosjekt = new Prosjekt { Navn = navn, Kunde = kunde, KundeId = kunde is null ? kundeId : null, Adresse = Tom(adresse), Status = ProsjektStatus.Serviceavtale, ErServiceoppdrag = true };
            db.Prosjekter.Add(prosjekt);
        }

        var tilbud = new Tilbud { Prosjekt = prosjekt, Tittel = navn };
        if (prosjektId is null)
        {
            tilbud.PrisType = TilbudPrisType.Veiledende;
        }
        else
        {
            // Samme prisform og timepris som hovedtilbudet på prosjektet.
            var hoved = await db.Tilbud.AsNoTracking().Where(t => t.ProsjektId == prosjektId && t.Type == TilbudType.Tilbud && t.KundeId == null).OrderBy(t => t.Id).FirstOrDefaultAsync();
            if (opsjoner)
            {
                (tilbud.Type, tilbud.OpsjonPerDor) = (TilbudType.Opsjon, true);
            }
            if (hoved is not null)
            {
                (tilbud.PrisType, tilbud.Prosentsats, tilbud.Timepris, tilbud.MontasjeInnpris) = (hoved.PrisType, hoved.Prosentsats, hoved.Timepris, hoved.MontasjeInnpris);
            }
        }
        tilbud.Hendelser.Add(new TilbudHendelse { Beskrivelse = opsjoner ? "Opsjonstilbudet ble opprettet på mobil" : "Tilbudet ble opprettet på mobil", UtfortAvBrukerId = brukerId });
        db.Tilbud.Add(tilbud);
        await db.SaveChangesAsync();
        return tilbud;
    }

    /// Uleste meldinger fra kunden per tilbud.
    public static async Task<Dictionary<int, int>> UlesteAsync(ApplicationDbContext db) =>
        await db.TilbudMeldinger.AsNoTracking().Where(m => m.FraKunde && m.Foresporsel != null && !m.Foresporsel.Lest)
            .GroupBy(m => m.TilbudId).Select(g => new { g.Key, Antall = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Antall);
}
