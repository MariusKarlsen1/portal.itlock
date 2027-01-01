using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// «Send tilbud» i Lås og beslag: e-posten med lenken til kunden, kundens side (/t/…) og
/// signeringen, som setter tilbudet til Godkjent og lager ordrebekreftelsen. Svar på e-posten
/// havner i Forespørsler, og svarene våre derfra går til kunden på e-post.
/// </summary>
public class TilbudSendService(ApplicationDbContext db, EmailService epost, ITenantContext tenantContext, LagretPdfService lagretPdf, OrdrebekreftelsePdfService ordrebekreftelse, ILogger<TilbudSendService> logger)
{
    public const string PdfType = "TilbudSendt";
    public const int MaksTekst = 4000;
    private const int MaksMelding = 2000;
    private const int MaksHenvendelser = 50;
    private const string IkkeSendt = "E-posten ble ikke sendt. Prøv igjen, eller lag en lenke og send den selv.";

    public sealed record Utkast(string? TilEpost, string Tekst, DateTime? GyldigTil, decimal Sum, bool MedPdf, int? BrukerId, string? BrukerNavn);

    public async Task<TilbudUtsending?> SisteAsync(int tilbudId) =>
        await db.TilbudUtsendinger.AsNoTracking().Where(u => u.TilbudId == tilbudId && u.Aktiv).OrderByDescending(u => u.Id).FirstOrDefaultAsync();

    /// Gjør tilbudet klart og sender e-posten (medEpost). Svaret er en feilmelding, og da er ingenting endret.
    public async Task<string?> SendAsync(int tilbudId, Utkast u, byte[] pdf, bool medEpost, string baseUrl)
    {
        if (db.LaastVersjon is not null)
        {
            return "Du ser på en låst versjon. Åpne den nyeste versjonen for å sende tilbudet.";
        }
        var t = await db.Tilbud.AsNoTracking().Include(x => x.Linjer).Include(x => x.KodeLinjer).Include(x => x.Kunde).Include(x => x.Prosjekt!.Kunde).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == tilbudId);
        if (t is null || tenantContext.Current is not { } org)
        {
            return "Fant ikke tilbudet.";
        }
        if (t.Status == EndringsmeldingStatus.Godkjent)
        {
            return "Tilbudet er godkjent og kan ikke sendes på nytt.";
        }
        if (medEpost && !ElektroEpost.Gyldig(u.TilEpost))
        {
            return string.IsNullOrWhiteSpace(u.TilEpost) ? "Fyll inn e-postadressen til kunden." : $"«{u.TilEpost}» er ikke en gyldig e-postadresse.";
        }
        if (u.GyldigTil is { } g && g.Date < NorskTid.Idag)
        {
            return "Datoen tilbudet gjelder til, har passert. Velg en ny dato.";
        }
        var ny = new TilbudUtsending
        {
            TilbudId = tilbudId, Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(), TilEpost = u.TilEpost?.Trim(), PaEpost = medEpost,
            Tekst = u.Tekst.Trim(), SendtDato = NorskTid.Na, SendtAvBrukerId = u.BrukerId, SendtAvNavn = u.BrukerNavn, Tittel = t.Tittel, KundeNavn = t.ForKunde?.Navn ?? "",
            Sum = u.Sum, GyldigTil = u.GyldigTil?.Date, Avtrykk = Avtrykk(t)
        };
        // Lenken må virke idet kunden får e-posten, så den lagres først. Går ikke e-posten, fjernes den igjen.
        var lagret = await lagretPdf.LagreAsync(PdfType, tilbudId, $"Tilbud {t.Nr}.pdf", pdf, mottaker: ny.KundeNavn);
        ny.PdfId = lagret.Id;
        db.TilbudUtsendinger.Add(ny);
        await db.SaveChangesAsync();
        db.Entry(lagret).State = EntityState.Detached;
        db.Entry(ny).State = EntityState.Detached;

        if (medEpost && !await EpostAsync(org, ny, t.Nr, ny.Tekst, false, KundeUrl(baseUrl, org.Id, ny.Token), u.MedPdf ? pdf : null, ny.TilEpost!, u.BrukerNavn))
        {
            await db.TilbudUtsendinger.Where(x => x.Id == ny.Id).ExecuteDeleteAsync();
            await lagretPdf.SlettAsync(lagret.Id);
            return IkkeSendt;
        }

        // Gamle lenker stenges, og PDF-ene deres slettes så de ikke tar plass.
        var gamle = await db.TilbudUtsendinger.AsNoTracking().Where(x => x.TilbudId == tilbudId && x.Id != ny.Id && x.Aktiv && x.SignertDato == null).Select(x => new { x.Id, x.PdfId }).ToListAsync();
        foreach (var x in gamle)
        {
            await db.TilbudUtsendinger.Where(y => y.Id == x.Id).ExecuteUpdateAsync(s => s.SetProperty(y => y.Aktiv, false));
            await lagretPdf.SlettAsync(x.PdfId);
        }
        return null;
    }

    public static string Sti(int tenantId, string token) => $"/t/{tenantId}-{token}";

    /// Lenken kunden får. Med merket telles åpningen alltid, også i en nettleser der noen er logget inn i portalen.
    public static string KundeUrl(string baseUrl, int tenantId, string token) => baseUrl.TrimEnd('/') + Sti(tenantId, token) + ElektroService.KundeMerke;

    /// E-posten slik kunden får den. Brukes også til forhåndsvisningen.
    public static string EpostHtml(Tenant org, string nr, string tittel, DateTime? gyldigTil, string? kontakt, string tekst, string url, bool svar, string? knapp = null)
    {
        var firma = org.PortalVisningsnavn ?? org.Navn;
        List<(string, string)> fakta = [("Tilbud", EpostMal.E($"{nr} · {tittel}"))];
        if (!svar && gyldigTil is { } g)
        {
            fakta.Add(("Gyldig til", $"{g:dd.MM.yyyy}"));
        }
        if (!string.IsNullOrWhiteSpace(kontakt))
        {
            fakta.Add(("Kontakt", EpostMal.E(kontakt)));
        }
        return EpostMal.Lag(org, new EpostMal.Innhold
        {
            Farge = EpostMal.Bla, Merke = svar ? "Svar" : "Tilbud", Tittel = svar ? $"Svar fra {firma}" : tittel, IntroHtml = EpostMal.E(tekst.Trim()).Replace("\n", "<br>"), Fakta = fakta,
            KnappTekst = knapp ?? "Åpne tilbudet", KnappUrl = url, Tips = "Lurer du på noe? Svar på denne e-posten, så får vi svaret ditt.",
            Grunn = $"Du får denne e-posten fordi {firma} har laget et tilbud til deg."
        });
    }

    private async Task<bool> EpostAsync(Tenant org, TilbudUtsending u, string nr, string tekst, bool svar, string url, byte[]? pdf, string til, string? avsender)
    {
        try
        {
            return await epost.SendAsync(til.Trim(), $"{(svar ? "Re: " : "")}Tilbud {nr}: {u.Tittel}", EpostHtml(org, nr, u.Tittel, u.GyldigTil, u.SendtAvNavn, tekst, url, svar),
                pdf is null ? null : [($"Tilbud {nr}.pdf", pdf)], ElektroEpost.LasSvarAdresse(org.Id, u.Token), org.Id, avsender);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "E-post om tilbud {Id} feilet.", u.TilbudId);
            return false;
        }
    }

    /// Endres når varer, antall eller priser endres.
    public static string Avtrykk(Tilbud t)
    {
        var s = new StringBuilder();
        foreach (var l in t.Linjer.OrderBy(l => l.Rekkefolge).ThenBy(l => l.Id))
        {
            s.Append(FormattableString.Invariant($"{l.Navn}|{l.Antall}|{l.Utpris:0.00}|{l.LevertAv}|{l.ErGruppering}\n"));
        }
        foreach (var l in t.KodeLinjer.OrderBy(l => l.Rekkefolge).ThenBy(l => l.Id))
        {
            s.Append(FormattableString.Invariant($"{l.Kode}|{l.Navn}|{l.Antall:0.00}|{l.Salgspris:0.00}\n"));
        }
        s.Append(FormattableString.Invariant($"{TilbudBeregningHelper.BeregnTotaltUtenMva(t):0.00}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToString())))[..32];
    }

    public async Task<bool> ErEndretAsync(TilbudUtsending u) =>
        await db.Tilbud.AsNoTracking().Include(x => x.Linjer).Include(x => x.KodeLinjer).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == u.TilbudId) is { } t && Avtrykk(t) != u.Avtrykk;

    // ---------- Kundens side ----------

    public sealed record Side(TilbudUtsending Utsending, string Nr, EndringsmeldingStatus Status, string? KontaktEpost)
    {
        public bool Utlopt => Utsending.SignertDato is null && Utsending.GyldigTil is { } g && g.Date < NorskTid.Idag;
        public bool KanSigneres => Utsending.Aktiv && Utsending.SignertDato is null && !Utlopt && Status == EndringsmeldingStatus.SendtTilKunde;
    }

    public async Task<Side?> FinnAsync(string token)
    {
        if (await db.TilbudUtsendinger.AsNoTracking().Include(x => x.Tilbud).FirstOrDefaultAsync(x => x.Token == token) is not { Tilbud: { } t } u)
        {
            return null;
        }
        var epostAdresse = await db.Brukere.AsNoTracking().Where(x => x.Id == u.SendtAvBrukerId).Select(x => x.Epost).FirstOrDefaultAsync();
        return new Side(u, t.Nr, t.Status, epostAdresse);
    }

    public async Task<byte[]?> PdfAsync(TilbudUtsending u) =>
        await db.LagredePdfer.AsNoTracking().Where(p => p.Id == u.PdfId && p.EntityType == PdfType).Select(p => p.Data).FirstOrDefaultAsync();

    public async Task ApnetAsync(string token)
    {
        var na = NorskTid.Na;
        if (await db.TilbudUtsendinger.Where(x => x.Token == token && x.Aktiv && x.SignertDato == null).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.AntallApnet, x => x.AntallApnet + 1).SetProperty(x => x.SistApnet, na)) == 1
            && await db.TilbudUtsendinger.Where(x => x.Token == token && x.AntallApnet == 1).Select(x => (int?)x.TilbudId).FirstOrDefaultAsync() is { } tilbudId)
        {
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = tilbudId, Beskrivelse = "Kunden åpnet tilbudet for første gang." });
            await db.SaveChangesAsync();
        }
    }

    public sealed record Signering(string? Navn, string? Signatur);

    public async Task<string?> SignerAsync(string token, Signering s, string baseUrl)
    {
        const string ugyldig = "Tilbudet kan ikke godtas lenger. Ta kontakt med den som sendte det.";
        if (await FinnAsync(token) is not { } side || !side.KanSigneres)
        {
            return ugyldig;
        }
        var navn = (s.Navn ?? "").Trim();
        if (navn.Length is < 3 or > 120)
        {
            return "Skriv inn fullt navn.";
        }
        if (!ElektroService.ErSignatur(s.Signatur))
        {
            return "Signaturen mangler. Skriv under i feltet.";
        }
        var (u, na) = (side.Utsending, NorskTid.Na);
        // Ett kall med vilkår, så to samtidige signeringer ikke begge lykkes.
        if (await db.TilbudUtsendinger.Where(x => x.Id == u.Id && x.Aktiv && x.SignertDato == null && x.Tilbud!.Status == EndringsmeldingStatus.SendtTilKunde).ExecuteUpdateAsync(x => x
            .SetProperty(y => y.SignertDato, na).SetProperty(y => y.SignertAv, navn).SetProperty(y => y.Signatur, s.Signatur)) != 1)
        {
            return ugyldig;
        }

        var t = await db.Tilbud.FirstAsync(x => x.Id == u.TilbudId);
        var endret = await ErEndretAsync(u);
        (t.Status, t.GodkjentDato, t.AvslattDato, t.IkkeValgt, t.SendtSum) = (EndringsmeldingStatus.Godkjent, na.Date, null, false, u.Sum);
        db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Tidspunkt = na, Beskrivelse = $"Status endret fra \"{EndringsmeldingStatus.SendtTilKunde.Visningsnavn()}\" til \"{EndringsmeldingStatus.Godkjent.Visningsnavn()}\". Signert av {navn} på tilbudssiden." });
        if (endret)
        {
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Tidspunkt = na, Beskrivelse = $"Tilbudet ble endret etter at det ble sendt. Kunden godtok det som ble sendt ({ElektroService.Kr(u.Sum)} eks. mva). Ordrebekreftelsen er derfor ikke laget." });
        }
        await db.SaveChangesAsync();

        // Kunden har signert. Det som følger, skal ikke gi kunden en feilmelding.
        try
        {
            await TilbudKunder.GodkjentAsync(db, t, null);
            if (!endret && await ordrebekreftelse.LagAsync(t.Id, u.SendtAvBrukerId) is { } ob)
            {
                await lagretPdf.LagreAsync(OrdrebekreftelsePdfService.EntityType, t.Id, $"Ordrebekreftelse {ob.Ordrenummer} - {t.Tittel}.pdf", ob.Pdf, mottaker: u.KundeNavn, revisjonNr: await new ProsjektRevisjonService(db).AapenNrAsync(t.ProsjektId));
                db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Beskrivelse = $"Ordrebekreftelse {ob.Ordrenummer} laget" });
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Etterarbeidet feilet da tilbud {Id} ble signert.", t.Id);
        }
        await VarsleAsync(u, side.Nr, navn, endret, $"{baseUrl.TrimEnd('/')}/tilbud/{t.Id}");
        return null;
    }

    // Den som sendte tilbudet får beskjed, ellers administratorene.
    private async Task VarsleAsync(TilbudUtsending u, string nr, string navn, bool endret, string url)
    {
        if (tenantContext.Current is not { } org)
        {
            return;
        }
        try
        {
            var aktive = await db.Brukere.AsNoTracking().Where(b => b.Aktiv && b.SlettetDato == null && b.Epost != "").ToListAsync();
            var til = aktive.Where(b => b.Id == u.SendtAvBrukerId).ToList();
            var html = EpostMal.Lag(org, new EpostMal.Innhold
            {
                Farge = EpostMal.Gronn, Merke = "Tilbud godkjent", Tittel = $"{navn} har signert «{u.Tittel}»",
                IntroHtml = $"Sum {ElektroService.Kr(u.Sum)} eks. mva." + (endret ? "<br><b>Tilbudet er endret i portalen etter at det ble sendt.</b> Kunden godtok det som ble sendt, så ordrebekreftelsen er ikke laget." : ""),
                Fakta = [("Tilbud", EpostMal.E($"{nr} · {u.Tittel}")), ("Kunde", EpostMal.E(u.KundeNavn))],
                KnappTekst = "Åpne tilbudet", KnappUrl = url, Grunn = "Du får denne e-posten fordi du sendte tilbudet, eller er administrator."
            });
            foreach (var b in til.Count > 0 ? til : aktive.Where(b => b.Rolle == BrukerRolle.Admin && !b.ErSkjult).ToList())
            {
                await epost.SendAsync(b.Epost, $"Tilbud godkjent: {u.Tittel}", html, fraOrganisasjonId: org.Id);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Varsel om signert tilbud {Id} feilet.", u.TilbudId);
        }
    }

    // ---------- Forespørsler ----------

    /// Kunden har skrevet fra tilbudssiden. Havner i Forespørsler, som svar på e-posten gjør.
    public async Task<string?> KundeMeldingAsync(string token, string? tekst)
    {
        tekst = (tekst ?? "").Trim();
        if (tekst.Length is 0 or > MaksMelding)
        {
            return tekst.Length == 0 ? "Skriv en melding først." : $"Meldingen er for lang. Den kan ha {MaksMelding} tegn.";
        }
        if (await FinnAsync(token) is not { } side)
        {
            return "Lenken er ikke lenger i bruk.";
        }
        if (await db.Foresporsler.CountAsync(f => f.TilbudUtsendingId == side.Utsending.Id) >= MaksHenvendelser)
        {
            return "Det er sendt veldig mange meldinger her. Ta kontakt på telefon eller e-post.";
        }
        var f = new Foresporsel { FraEpost = side.Utsending.TilEpost ?? "", FraNavn = side.Utsending.KundeNavn is { Length: > 0 } k ? k : null, Emne = $"Tilbud {side.Nr}: {side.Utsending.Tittel}", Innhold = tekst, Kanal = ForesporselKanal.Skjema, MottattDato = NorskTid.Na };
        await KnyttAsync(f, token);
        db.Foresporsler.Add(f);
        await db.SaveChangesAsync();
        return null;
    }

    /// Kobler en innkommende henvendelse til tilbudet og kunden.
    public Task KnyttAsync(Foresporsel f, string token) => KnyttAsync(db, f, token);

    public static async Task KnyttAsync(ApplicationDbContext d, Foresporsel f, string token)
    {
        if (await d.TilbudUtsendinger.AsNoTracking().Where(x => x.Token == token).Select(x => new { x.Id, x.TilbudId, KundeId = x.Tilbud!.KundeId ?? x.Tilbud.Prosjekt!.KundeId }).FirstOrDefaultAsync() is { } u)
        {
            (f.TilbudUtsendingId, f.TilbudId) = (u.Id, u.TilbudId);
            f.KundeId ??= u.KundeId;
        }
    }

    /// Svar fra Forespørsler til kunden. Går til den som skrev. Svaret er en feilmelding når e-posten ikke ble sendt.
    public async Task<string?> SvarAsync(Foresporsel f, string tekst, string baseUrl, string? avsender = null)
    {
        var u = await db.TilbudUtsendinger.AsNoTracking().Include(x => x.Tilbud).FirstOrDefaultAsync(x => x.Id == f.TilbudUtsendingId);
        if (u?.Tilbud is null || tenantContext.Current is not { } org)
        {
            return "Tilbudet finnes ikke lenger, så svaret ble ikke sendt.";
        }
        if (!ElektroEpost.Gyldig(f.FraEpost))
        {
            return "Kunden mangler e-postadresse, så svaret ble ikke sendt.";
        }
        // Er tilbudet sendt på nytt, får kunden den nyeste lenken.
        var siste = await SisteAsync(u.TilbudId) ?? u;
        return await EpostAsync(org, siste, u.Tilbud.Nr, tekst, true, KundeUrl(baseUrl, org.Id, siste.Token), null, f.FraEpost, avsender) ? null : "E-posten ble ikke sendt. Prøv igjen.";
    }
}
