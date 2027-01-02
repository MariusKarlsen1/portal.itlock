using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Filer i samtalen og bilder på tilbudet. Bare bilder og PDF, sjekket på innholdet og
// ikke på filnavnet. Bilder gjøres mindre, så de tar lite plass og er raske på mobil.
public static class ElektroVedlegg
{
    public const int MaksFiler = 5;
    public const long MaksStorrelse = 20_000_000;
    public const string Godtar = ".jpg,.jpeg,.png,.webp,.pdf,image/jpeg,image/png,image/webp,application/pdf";
    public const string GodtarBilder = ".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp";

    public static (ElektroService.Vedlegg? Fil, string? Feil) Klargjor(string? navn, byte[] data, bool bareBilder = false)
    {
        navn = Path.GetFileName((navn ?? "").Replace('\\', '/')).Trim();
        navn = navn == "" ? "fil" : navn.Length > 120 ? navn[^120..] : navn;
        if (data.LongLength is 0 or > MaksStorrelse)
        {
            return (null, $"«{navn}» er {(data.Length == 0 ? "tom" : "for stor. Filen kan være på 20 MB")}.");
        }
        if (!bareBilder && data.AsSpan().StartsWith("%PDF-"u8))
        {
            return (new(Path.ChangeExtension(navn, ".pdf"), "application/pdf", data), null);
        }
        var ugyldig = $"«{navn}» kan ikke brukes. Velg {(bareBilder ? "et bilde" : "et bilde eller en PDF")}.";
        using (var d = SkiaSharp.SKData.CreateCopy(data))
        using (var kodek = SkiaSharp.SKCodec.Create(d))
        {
            // Et lite bilde på disk kan være enormt når det pakkes ut.
            if (kodek is null || (long)kodek.Info.Width * kodek.Info.Height > 120_000_000)
            {
                return (null, ugyldig);
            }
        }
        return TilbudForsidebilde.Forbered(data).Data is { } jpg ? (new(Path.ChangeExtension(navn, ".jpg"), "image/jpeg", jpg), null) : (null, ugyldig);
    }

    public static bool ErBilde(string navn) => navn.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || navn.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
        || navn.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || navn.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

    public static ElektroFil TilFil(ElektroService.Vedlegg v) => new() { Navn = v.Navn, ContentType = v.ContentType, Data = v.Data, Storrelse = v.Data.Length, Dato = NorskTid.Na };
}

public partial class ElektroService
{
    private static async Task FyllFilerAsync(ApplicationDbContext d, ElektroTilbud? t)
    {
        if (t is null || t.Meldinger.Count == 0)
        {
            return;
        }
        var filer = (await d.ElektroFiler.Where(f => f.MeldingId != null && d.ElektroMeldinger.Any(m => m.Id == f.MeldingId && m.TilbudId == t.Id)).OrderBy(f => f.Id)
            .Select(f => new { f.Id, f.Navn, f.MeldingId }).ToListAsync()).ToLookup(f => f.MeldingId);
        t.Meldinger.ForEach(m => m.Filer = filer[m.Id].Select(f => (f.Id, f.Navn)).ToList());
    }

    /// Kunden har åpnet samtalen på siden sin.
    public async Task KundeLestAsync(string token)
    {
        await using var d = Ny();
        await d.ElektroMeldinger.Where(m => !m.FraKunde && m.KundeLest == null && m.Tilbud!.Token == token)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.KundeLest, NorskTid.Na).SetProperty(m => m.Lest, true));
    }

    /// En fil kunden har lov til å se: vedlegg i samtalen, og bildene som ble sendt med tilbudet.
    public async Task<ElektroFil?> KundeFilAsync(ElektroTilbud t, ElektroKundeTilbud v, int id)
    {
        await using var d = Ny();
        var bilde = v.Bilder?.Contains(id) == true && !ElektroBeregning.ErUtlopt(t.Status, v.GyldigTil, NorskTid.Idag);
        var produkt = v.Deler.Concat(v.Tillegg).SelectMany(ElektroBeregning.AlleLinjer).Any(l => l.BildeId == id);
        return await d.ElektroFiler.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id
            && ((bilde && f.TilbudId == t.Id) || (produkt && f.Produktbilde) || d.ElektroMeldinger.Any(m => m.Id == f.MeldingId && m.TilbudId == t.Id)));
    }

    public async Task<List<(int Id, string Navn)>> BilderAsync(int tilbudId)
    {
        await using var d = Ny();
        return (await d.ElektroFiler.Where(f => f.TilbudId == tilbudId).OrderBy(f => f.Id).Select(f => new { f.Id, f.Navn }).ToListAsync()).Select(f => (f.Id, f.Navn)).ToList();
    }

    /// Bilde til et produkt i biblioteket. Gjøres lite, for det vises bare som en rute.
    public async Task<(int? Id, string? Feil)> LagreProduktbildeAsync(Vedlegg bilde)
    {
        if (TilbudForsidebilde.Beskjaer(bilde.Data, 320, 320) is not { } data)
        {
            return (null, "Bildet kunne ikke leses. Bruk JPG eller PNG.");
        }
        await using var d = Ny();
        var f = ElektroVedlegg.TilFil(new(bilde.Navn, "image/jpeg", data));
        f.Produktbilde = true;
        d.ElektroFiler.Add(f);
        await d.SaveChangesAsync();
        return (f.Id, null);
    }

    public const int MaksBilder = 30;

    public async Task<string?> LeggTilBildeAsync(int tilbudId, Vedlegg bilde)
    {
        await using var d = Ny();
        if (!await d.ElektroTilbud.AnyAsync(t => t.Id == tilbudId && t.Status != ElektroStatus.Signert))
        {
            return "Tilbudet er låst.";
        }
        if (await d.ElektroFiler.CountAsync(f => f.TilbudId == tilbudId) >= MaksBilder)
        {
            return $"Et tilbud kan ha {MaksBilder} bilder.";
        }
        var f = ElektroVedlegg.TilFil(bilde);
        f.TilbudId = tilbudId;
        d.ElektroFiler.Add(f);
        await d.SaveChangesAsync();
        return null;
    }

    public async Task SlettBildeAsync(int tilbudId, int id)
    {
        await using var d = Ny();
        await d.ElektroFiler.Where(f => f.Id == id && f.TilbudId == tilbudId && d.ElektroTilbud.Any(t => t.Id == tilbudId && t.Status != ElektroStatus.Signert)).ExecuteDeleteAsync();
    }
}
