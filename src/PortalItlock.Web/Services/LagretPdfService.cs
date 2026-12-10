using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

public enum LagretPdfEndringType { LagtTil, Fjernet, Endret }

public record LagretPdfEndring(string Navn, LagretPdfEndringType Type, int GammelAntall, int NyAntall, decimal? GammelPris, decimal? NyPris);

/// Retning: 1 = økt, -1 = redusert, 0 = ny/uten sammenligningsgrunnlag.
public record LagretPdfNokkeltallEndring(string Navn, string GammelVerdi, string NyVerdi, string DeltaTekst, int Retning);

public class LagretPdfService(ApplicationDbContext db)
{
    // Listene over lagrede PDF-er trenger bare navn/dato/nøkkeltall - selve
    // PDF-en hentes via egne adresser. Å laste alle PDF-ene her gjorde mange
    // sider trege å åpne.
    private static readonly System.Linq.Expressions.Expression<Func<LagretPdf, LagretPdf>> UtenFilinnhold = p => new LagretPdf
    {
        Id = p.Id,
        EntityType = p.EntityType,
        EntityId = p.EntityId,
        Navn = p.Navn,
        Data = Array.Empty<byte>(),
        DataJson = p.DataJson,
        NokkeltallJson = p.NokkeltallJson,
        Mottaker = p.Mottaker,
        RevisjonNr = p.RevisjonNr,
        OpprettetDato = p.OpprettetDato
    };

    // Sletter én lagret PDF (f.eks. en tilbudsversjon som ble laget ved en feil).
    public async Task<bool> SlettAsync(int id)
    {
        return await db.LagredePdfer.Where(p => p.Id == id).ExecuteDeleteAsync() > 0;
    }

    public async Task<List<LagretPdf>> HentAsync(string entityType, int entityId)
    {
        return await db.LagredePdfer
            .Where(p => p.EntityType == entityType && p.EntityId == entityId)
            .OrderByDescending(p => p.OpprettetDato)
            .Select(UtenFilinnhold)
            .ToListAsync();
    }

    // Som HentAsync, men for flere entityId-er i ÉN spørring i stedet for én
    // runde-tur per id (brukt der HentAsync tidligere ble kalt i en løkke, se
    // CODE_REVIEW.md 2026-10-08). Returnerer samme data/sortering som om
    // HentAsync var kalt for hver enkelt id.
    public async Task<Dictionary<int, List<LagretPdf>>> HentForFlereAsync(string entityType, IReadOnlyCollection<int> entityIder)
    {
        if (entityIder.Count == 0)
        {
            return [];
        }

        var alle = await db.LagredePdfer
            .Where(p => p.EntityType == entityType && entityIder.Contains(p.EntityId))
            .OrderByDescending(p => p.OpprettetDato)
            .Select(UtenFilinnhold)
            .ToListAsync();

        return alle.GroupBy(p => p.EntityId).ToDictionary(g => g.Key, g => g.ToList());
    }

    public async Task<LagretPdf> LagreAsync(string entityType, int entityId, string navn, byte[] data,
        List<LagretPdfLinje>? linjer = null, List<LagretPdfNokkeltall>? nokkeltall = null,
        string? mottaker = null, int? revisjonNr = null)
    {
        var pdf = new LagretPdf
        {
            EntityType = entityType,
            EntityId = entityId,
            Navn = navn,
            Data = data,
            DataJson = linjer is null ? null : JsonSerializer.Serialize(linjer),
            NokkeltallJson = nokkeltall is null ? null : JsonSerializer.Serialize(nokkeltall),
            Mottaker = mottaker,
            RevisjonNr = revisjonNr
        };

        db.LagredePdfer.Add(pdf);
        await db.SaveChangesAsync();
        return pdf;
    }

    public static List<LagretPdfEndring> Sammenlign(LagretPdf gammel, LagretPdf ny)
    {
        var gammelLinjer = string.IsNullOrEmpty(gammel.DataJson)
            ? []
            : JsonSerializer.Deserialize<List<LagretPdfLinje>>(gammel.DataJson) ?? [];
        var nyLinjer = string.IsNullOrEmpty(ny.DataJson)
            ? []
            : JsonSerializer.Deserialize<List<LagretPdfLinje>>(ny.DataJson) ?? [];

        var gammelPerNavn = gammelLinjer.ToDictionary(l => l.Navn);
        var nyPerNavn = nyLinjer.ToDictionary(l => l.Navn);

        var endringer = new List<LagretPdfEndring>();

        foreach (var navn in gammelPerNavn.Keys.Union(nyPerNavn.Keys).OrderBy(n => n))
        {
            var harGammel = gammelPerNavn.TryGetValue(navn, out var g);
            var harNy = nyPerNavn.TryGetValue(navn, out var n);

            if (harGammel && !harNy)
            {
                endringer.Add(new LagretPdfEndring(navn, LagretPdfEndringType.Fjernet, g!.Antall, 0, g.Pris, null));
            }
            else if (!harGammel && harNy)
            {
                endringer.Add(new LagretPdfEndring(navn, LagretPdfEndringType.LagtTil, 0, n!.Antall, null, n.Pris));
            }
            else if (g!.Antall != n!.Antall || g.Pris != n.Pris)
            {
                endringer.Add(new LagretPdfEndring(navn, LagretPdfEndringType.Endret, g.Antall, n.Antall, g.Pris, n.Pris));
            }
        }

        return endringer;
    }

    public static List<LagretPdfNokkeltallEndring> SammenlignNokkeltall(LagretPdf gammel, LagretPdf ny)
    {
        var gammelNokkeltall = string.IsNullOrEmpty(gammel.NokkeltallJson)
            ? []
            : JsonSerializer.Deserialize<List<LagretPdfNokkeltall>>(gammel.NokkeltallJson) ?? [];
        var nyNokkeltall = string.IsNullOrEmpty(ny.NokkeltallJson)
            ? []
            : JsonSerializer.Deserialize<List<LagretPdfNokkeltall>>(ny.NokkeltallJson) ?? [];

        var gammelPerNavn = gammelNokkeltall.ToDictionary(n => n.Navn);

        var endringer = new List<LagretPdfNokkeltallEndring>();

        foreach (var n in nyNokkeltall)
        {
            var harGammel = gammelPerNavn.TryGetValue(n.Navn, out var g);
            var gammelVerdi = harGammel ? g!.Verdi : "-";

            if (!harGammel)
            {
                endringer.Add(new LagretPdfNokkeltallEndring(n.Navn, gammelVerdi, n.Verdi, "ny", 0));
                continue;
            }

            // Viser ALLE nøkkeltall, ikke bare de som endret seg - gir full oversikt i
            // sammenligningen fremfor å skjule det som står stille.
            if (g!.Verdi == n.Verdi)
            {
                endringer.Add(new LagretPdfNokkeltallEndring(n.Navn, gammelVerdi, n.Verdi, "uendret", 0));
                continue;
            }

            var harTallgrunnlag = n.Tall != 0 || g.Tall != 0 || !string.IsNullOrEmpty(n.Enhet) || !string.IsNullOrEmpty(g.Enhet);
            if (!harTallgrunnlag)
            {
                // Eldre lagrede versjoner (før tall/enhet ble sporet) - vi vet verdien endret seg, men ikke retning/størrelse.
                endringer.Add(new LagretPdfNokkeltallEndring(n.Navn, gammelVerdi, n.Verdi, "endret", 0));
                continue;
            }

            var delta = n.Tall - g!.Tall;
            var retning = delta > 0 ? 1 : delta < 0 ? -1 : 0;
            endringer.Add(new LagretPdfNokkeltallEndring(n.Navn, gammelVerdi, n.Verdi, FormatDelta(delta, n.Enhet), retning));
        }

        return endringer;
    }

    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");

    private static string FormatDelta(decimal delta, string enhet)
    {
        if (delta == 0)
        {
            return "uendret";
        }

        var fortegn = delta > 0 ? "+" : "−";
        var format = enhet == "kr" ? "N0" : "N1";
        var tall = Math.Abs(delta).ToString(format, Kultur);
        return string.IsNullOrEmpty(enhet) ? $"{fortegn}{tall}" : $"{fortegn}{tall} {enhet}";
    }
}
