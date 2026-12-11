using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// En akonto som allerede er fakturert på prosjektet. Fakturert er beløpet
// kunden fikk (etter innestående), Innestaaende det som ble holdt tilbake.
public sealed record TidligereAkonto(string Tekst, decimal Fakturert, decimal Innestaaende, DateTime? Dato);

// Felles regler for overføring av en arbeidsordre til økonomisystemet, brukt
// både når ordren sendes (Tripletex/PowerOffice) og når den lastes ned som
// importfil, så linjene blir like uansett vei.
public static class OverforingBeregner
{
    public static decimal Innestaaende(decimal brutto, decimal prosent) =>
        prosent <= 0 || brutto <= 0 ? 0 : Math.Round(brutto * prosent / 100m, 0);

    public static string AkontoTekst(string? kommentar, decimal brutto, decimal innestaaende)
    {
        var navn = string.IsNullOrWhiteSpace(kommentar) ? "Akonto" : $"Akonto - {kommentar.Trim()}";
        return innestaaende > 0 ? $"{navn} ({brutto:N0} kr minus {innestaaende:N0} kr i innestående)" : navn;
    }

    public static string SumTekst(Arbeidsordre ordre) =>
        ordre.Tilbud is { } tb ? $"Iht. tilbud {tb.KortNr} - {tb.Tittel}" : ordre.Prosjekt?.Navn ?? ordre.Tittel;

    public static string FratrekkTekst(TidligereAkonto a) =>
        a.Innestaaende > 0
            ? $"Fratrekk {a.Tekst} (innestående {a.Innestaaende:N0} kr frigis)"
            : $"Fratrekk {a.Tekst}";

    // Sluttfaktura: summen av ordren minus det som er fakturert på akonto.
    // Innestående blir dermed med i sluttfakturaen.
    public static List<(string Tekst, decimal Belop)> SluttfakturaLinjer(Arbeidsordre ordre, decimal sum, IReadOnlyList<TidligereAkonto> tidligere) =>
        [(SumTekst(ordre), sum), .. tidligere.Select(a => (FratrekkTekst(a), -a.Fakturert))];

    // Akontoer som er sendt på prosjektet: fra faktureringsplanen, og andre
    // arbeidsordre på prosjektet som er overført som akonto.
    public static async Task<List<TidligereAkonto>> TidligereAkontoerAsync(ApplicationDbContext db, Arbeidsordre ordre, CancellationToken ct = default)
    {
        if (ordre.ProsjektId is not int pid)
        {
            return [];
        }

        var plan = await db.ProsjektAkontoer.AsNoTracking()
            .Where(a => a.ProsjektId == pid && a.Status != AkontoStatus.Planlagt && a.SendtBelop != null)
            .OrderBy(a => a.Nr)
            .ToListAsync(ct);
        var ao = await db.Arbeidsordre.AsNoTracking()
            .Include(a => a.Krediteringer)
            .Where(a => a.ProsjektId == pid && a.Id != ordre.Id && a.OverfortSomAkonto && a.OverfortBelop != null)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        return
        [
            .. plan.Select(a => new TidligereAkonto($"akonto {a.Nr} - {a.Milepael}", a.SendtBelop!.Value, a.SendtInnestaaende ?? 0, a.SendtDato)),
            // Kreditert akonto er ikke fakturert lenger.
            .. ao.Where(a => !a.Krediteringer.Any(k => k.ErHelt))
                .Select(a => new TidligereAkonto($"akonto {a.Tittel}", a.OverfortBelop!.Value - a.Krediteringer.Sum(k => k.Belop), a.OverfortInnestaaende ?? 0,
                a.TripletexOrdreSendtDato ?? a.OrdreimportDato)),
        ];
    }

    // Innestående-prosenten fra prosjektets faktureringsplan (siste akonto som har en).
    public static async Task<decimal> InnestaaendeProsentAsync(ApplicationDbContext db, int? prosjektId, CancellationToken ct = default)
    {
        if (prosjektId is not int pid)
        {
            return 0;
        }

        return await db.ProsjektAkontoer.AsNoTracking()
            .Where(a => a.ProsjektId == pid && a.InnestaaendeProsent != null)
            .OrderByDescending(a => a.Nr)
            .Select(a => a.InnestaaendeProsent!.Value)
            .FirstOrDefaultAsync(ct);
    }

    // Det som mest sannsynlig er riktig: sluttfaktura når akonto er sendt før,
    // ellers iht. tilbud når ordren har et tilbud, ellers alle linjer.
    public static TripletexOverforingsType Anbefalt(bool harTilbud, bool harTidligereAkonto) =>
        harTidligereAkonto ? TripletexOverforingsType.Sluttfaktura
        : harTilbud ? TripletexOverforingsType.KunSum
        : TripletexOverforingsType.AlleLinjer;
}
