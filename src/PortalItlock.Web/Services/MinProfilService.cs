using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Den som står på tilbudet kunden får. Bildet er en data-URL, så siden ikke trenger innlogging.
public sealed record KundeKontakt(string Navn, string? Stilling, string? Telefon, string? Epost, string? Bilde);

/// <summary>Bilde, telefon og stilling på den innloggede brukeren.</summary>
public class MinProfilService(ApplicationDbContext db)
{
    public const int Side = 400;

    public async Task<Bruker?> HentAsync(int brukerId)
    {
        await using var d = db.UtenVersjon();
        return await d.Brukere.AsNoTracking().FirstOrDefaultAsync(b => b.Id == brukerId);
    }

    public async Task<byte[]?> BildeAsync(int brukerId)
    {
        await using var d = db.UtenVersjon();
        return await d.BrukerBilder.AsNoTracking().Where(x => x.BrukerId == brukerId).Select(x => x.Data).FirstOrDefaultAsync();
    }

    /// Bildet beskjæres til et kvadrat og gjøres lite. Svaret er en feilmelding.
    public async Task<string?> LagreBildeAsync(int brukerId, string navn, byte[] data)
    {
        var (fil, feil) = ElektroVedlegg.Klargjor(navn, data, bareBilder: true);
        if (fil is null)
        {
            return feil;
        }
        if (TilbudForsidebilde.Beskjaer(fil.Data, Side, Side) is not { } bilde)
        {
            return "Bildet kunne ikke leses. Bruk JPG eller PNG.";
        }
        await using var d = db.UtenVersjon();
        if (!await d.Brukere.AnyAsync(b => b.Id == brukerId))
        {
            return "Fant ikke brukeren.";
        }
        if (await d.BrukerBilder.FirstOrDefaultAsync(x => x.BrukerId == brukerId) is { } gammelt)
        {
            gammelt.Data = bilde;
        }
        else
        {
            d.BrukerBilder.Add(new BrukerBilde { BrukerId = brukerId, Data = bilde });
        }
        await d.SaveChangesAsync();
        await d.Brukere.Where(b => b.Id == brukerId).ExecuteUpdateAsync(s => s.SetProperty(b => b.BildeDato, DateTime.Now));
        return null;
    }

    public async Task FjernBildeAsync(int brukerId)
    {
        await using var d = db.UtenVersjon();
        await d.BrukerBilder.Where(x => x.BrukerId == brukerId).ExecuteDeleteAsync();
        await d.Brukere.Where(b => b.Id == brukerId).ExecuteUpdateAsync(s => s.SetProperty(b => b.BildeDato, (DateTime?)null));
    }

    public async Task LagreAsync(int brukerId, string? telefon, string? stilling)
    {
        static string? Rens(string? s, int maks) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, maks)];
        var (t, st) = (Rens(telefon, 30), Rens(stilling, 80));
        await using var d = db.UtenVersjon();
        await d.Brukere.Where(b => b.Id == brukerId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Telefon, t).SetProperty(b => b.Stilling, st));
    }

    /// Kontaktpersonen slik kunden ser den. Er brukeren borte, brukes navnet og e-posten som står på tilbudet.
    public async Task<KundeKontakt?> KontaktAsync(int? brukerId, string? navn, string? epost)
    {
        await using var d = db.UtenVersjon();
        var b = brukerId is null ? null : await d.Brukere.AsNoTracking().IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == brukerId && x.Aktiv && x.SlettetDato == null);
        if (b is null)
        {
            return string.IsNullOrWhiteSpace(navn) ? null : new(navn.Trim(), null, null, epost, null);
        }
        var bilde = b.BildeDato is null ? null : await d.BrukerBilder.AsNoTracking().Where(x => x.BrukerId == b.Id).Select(x => x.Data).FirstOrDefaultAsync();
        return new(string.IsNullOrWhiteSpace(navn) ? b.Navn : navn.Trim(), b.Stilling, b.Telefon, string.IsNullOrWhiteSpace(epost) ? b.Epost : epost, bilde is null ? null : "data:image/jpeg;base64," + Convert.ToBase64String(bilde));
    }
}
