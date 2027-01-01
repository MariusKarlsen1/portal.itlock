using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Svar på meldinger fra kunder og driftsportalen. Gjelder meldingen et tilbud vi har sendt, brukes TilbudSendService.
public partial class MeldingSvarService(ApplicationDbContext db, EmailService epost, ITenantContext tenantContext, ILogger<MeldingSvarService> logger)
{
    [GeneratedRegex(@"^(\s*(re|sv|svar|aw)\s*:)+\s*", RegexOptions.IgnoreCase)]
    private static partial Regex SvarPrefiks();

    /// Hvilken samtale hver melding hører til (id → id på den første i samtalen). Svar fra kunden
    /// på et tilbud samles på tilbudet. «Re:» og «SV:» legges til forrige e-post fra samme avsender med samme emne.
    public static Dictionary<int, int> Samtaler(IEnumerable<Foresporsel> meldinger)
    {
        var ut = new Dictionary<int, int>();
        var siste = new Dictionary<string, int>();
        foreach (var f in meldinger.OrderBy(f => f.MottattDato).ThenBy(f => f.Id))
        {
            var svar = SvarPrefiks().Match(f.Emne ?? "");
            var tilbud = f.TilbudUtsendingId is not null && f.TilbudId is not null;
            var nokkel = tilbud ? $"t{f.TilbudId}"
                : f.Kanal == ForesporselKanal.Driftsportal ? $"d{f.Id}"
                : $"e{f.FraEpost.Trim().ToLowerInvariant()}|{(f.Emne ?? "")[svar.Length..].Trim().ToLowerInvariant()}";
            var rot = (tilbud || svar.Success) && siste.TryGetValue(nokkel, out var r) ? r : f.Id;
            ut[f.Id] = siste[nokkel] = rot;
        }
        return ut;
    }

    /// Sender svaret på e-post og lagrer det på meldingen. På driftsmeldinger ser vaktmesteren det også i driftsportalen.
    /// Feil betyr at ingenting er lagret eller sendt.
    public async Task<string?> SendAsync(int foresporselId, string tekst, string baseUrl, int? brukerId, string? avsender, IReadOnlyList<ElektroService.Vedlegg> filer)
    {
        tekst = tekst.Trim();
        if (tekst.Length > TilbudSendService.MaksTekst || (tekst.Length == 0 && filer.Count == 0))
        {
            return tekst.Length == 0 ? "Skriv en melding først." : $"Meldingen kan ha {TilbudSendService.MaksTekst} tegn.";
        }
        await using var d = db.UtenVersjon();
        var f = await d.Foresporsler.AsNoTracking().FirstOrDefaultAsync(x => x.Id == foresporselId);
        if (f is null || tenantContext.Current is not { } org)
        {
            return "Meldingen finnes ikke lenger.";
        }
        var drift = f.DriftsmeldingId is not null;
        var harEpost = ElektroEpost.Gyldig(f.FraEpost);
        if (!harEpost && !drift)
        {
            return "Meldingen har ingen e-postadresse, så svaret kan ikke sendes.";
        }
        if (harEpost && !await EpostAsync(org, f, tekst, baseUrl, avsender, filer))
        {
            return epost.Feil("E-posten ble ikke sendt. Prøv igjen.");
        }

        var notat = new ForesporselNotat
        {
            ForesporselId = f.Id, ErSystem = true, ErSvar = true, OpprettetAvBrukerId = brukerId, OpprettetDato = NorskTid.Na,
            Tekst = tekst.Length > 0 ? tekst : filer.Count == 1 ? "Sendte en fil" : $"Sendte {filer.Count} filer"
        };
        d.ForesporselNotater.Add(notat);
        foreach (var v in filer)
        {
            d.ForesporselMedia.Add(new ForesporselMedia { ForesporselId = f.Id, Notat = notat, Filnavn = v.Navn, ContentType = v.ContentType, Data = v.Data });
        }
        await d.SaveChangesAsync();
        return null;
    }

    private async Task<bool> EpostAsync(Tenant org, Foresporsel f, string tekst, string baseUrl, string? avsender, IReadOnlyList<ElektroService.Vedlegg> filer)
    {
        var firma = org.PortalVisningsnavn ?? org.Navn;
        var emne = SvarPrefiks().Replace(f.Emne, "");
        var html = EpostMal.Lag(org, new EpostMal.Innhold
        {
            Farge = EpostMal.Bla, Merke = "Svar", Tittel = $"Svar fra {firma}", IntroHtml = EpostMal.E(tekst).Replace("\n", "<br>"),
            Fakta = [("Gjelder", EpostMal.E(emne))],
            KnappTekst = f.DriftsmeldingId is null ? "" : "Åpne i driftsportalen", KnappUrl = f.DriftsmeldingId is { } id ? $"{baseUrl.TrimEnd('/')}/drift/melding/{id}" : "",
            Grunn = $"Du får denne e-posten fordi du har skrevet til {firma}."
        });
        try
        {
            return await epost.SendAsync(f.FraEpost.Trim(), $"Re: {emne}", html, filer.Count == 0 ? null : filer.Select(v => (v.Navn, v.Data)), fraOrganisasjonId: org.Id, fraPerson: avsender);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "Svar på melding {Id} feilet.", f.Id);
            return false;
        }
    }
}
