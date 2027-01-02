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

    public sealed record Utkast(string? TilEpost, string Tekst, DateTime? GyldigTil, decimal Sum, bool MedPdf, int? BrukerId, string? BrukerNavn, ElektroKundeTilbud? Visning = null);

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
            Sum = u.Sum, GyldigTil = u.GyldigTil?.Date, Avtrykk = Avtrykk(t),
            KundeVisning = u.Visning is null ? null : ElektroBeregning.Skriv(u.Visning with { KundeNavn = t.ForKunde?.Navn ?? "", Dato = NorskTid.Idag, GyldigTil = u.GyldigTil?.Date, Kontakt = u.BrukerNavn })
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
            return epost.Feil(IkkeSendt);
        }

        // Gamle lenker stenges. PDF-ene beholdes, så dere ser hva kunden har fått før.
        await db.TilbudUtsendinger.Where(x => x.TilbudId == tilbudId && x.Id != ny.Id && x.Aktiv && x.SignertDato == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.Aktiv, false));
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
            return await epost.SendAsync(til.Trim(), $"{(svar ? "Re: " : "")}Tilbud {nr}: {u.Tittel}", EpostHtml(org, nr, u.Tittel, u.GyldigTil, u.SendtAvNavn, tekst, svar ? $"{url}&chat=1" : url, svar, svar ? "Se svaret" : null),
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

    /// En erstattet lenke gir ikke ut det gamle tilbudet.
    public async Task<byte[]?> PdfAsync(TilbudUtsending u) =>
        !u.Aktiv ? null : await db.LagredePdfer.AsNoTracking().Where(p => p.Id == u.PdfId && p.EntityType == PdfType).Select(p => p.Data).FirstOrDefaultAsync();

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

    public sealed record Signering(string? Navn, string? Signatur, string? Oppstart = null);

    /// Siste valg av side (moderne eller klassisk) brukes neste gang.
    public async Task<bool> SistModerneAsync() => await db.TilbudUtsendinger.AsNoTracking().OrderByDescending(x => x.Id).Select(x => x.KundeVisning != null).FirstOrDefaultAsync();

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
        var oppstart = (s.Oppstart ?? "").Trim();
        if (u.KundeVisning is not null && oppstart.Length is 0 or > 300)
        {
            return "Velg når jobben skal gjøres.";
        }
        // Ett kall med vilkår, så to samtidige signeringer ikke begge lykkes.
        if (await db.TilbudUtsendinger.Where(x => x.Id == u.Id && x.Aktiv && x.SignertDato == null && x.Tilbud!.Status == EndringsmeldingStatus.SendtTilKunde).ExecuteUpdateAsync(x => x
            .SetProperty(y => y.SignertDato, na).SetProperty(y => y.SignertAv, navn).SetProperty(y => y.Signatur, s.Signatur).SetProperty(y => y.Oppstart, oppstart == "" ? null : oppstart)) != 1)
        {
            return ugyldig;
        }

        var t = await db.Tilbud.FirstAsync(x => x.Id == u.TilbudId);
        var endret = await ErEndretAsync(u);
        (t.Status, t.GodkjentDato, t.AvslattDato, t.IkkeValgt, t.SendtSum) = (EndringsmeldingStatus.Godkjent, na.Date, null, false, u.Sum);
        db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Tidspunkt = na, Beskrivelse = $"Status endret fra \"{EndringsmeldingStatus.SendtTilKunde.Visningsnavn()}\" til \"{EndringsmeldingStatus.Godkjent.Visningsnavn()}\". Signert av {navn} på tilbudssiden." });
        if (oppstart != "")
        {
            db.TilbudHendelser.Add(new TilbudHendelse { TilbudId = t.Id, Tidspunkt = na, Beskrivelse = $"Kunden ønsker oppstart: {oppstart}" });
        }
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
            var epost = f.Kanal == ForesporselKanal.Epost;
            d.TilbudMeldinger.Add(new TilbudMelding
            {
                TilbudId = u.TilbudId, TilbudUtsendingId = u.Id, Foresporsel = f, FraKunde = true, PaEpost = epost, Tid = NorskTid.Na,
                Avsender = string.IsNullOrWhiteSpace(f.FraNavn) ? f.FraEpost : f.FraNavn, Tekst = epost ? ElektroEpost.Rens(f.Innhold, f.InnholdHtml) : f.Innhold
            });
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
        if (!await EpostAsync(org, siste, u.Tilbud.Nr, tekst, true, KundeUrl(baseUrl, org.Id, siste.Token), null, f.FraEpost, avsender))
        {
            return "E-posten ble ikke sendt. Prøv igjen.";
        }
        await using var d = db.UtenVersjon();
        d.TilbudMeldinger.Add(new TilbudMelding { TilbudId = u.TilbudId, TilbudUtsendingId = siste.Id, ForesporselId = f.Id, Avsender = avsender, Tekst = tekst.Trim(), Tid = NorskTid.Na, PaEpost = true });
        await d.SaveChangesAsync();
        return null;
    }

    // ---------- Meldinger på tilbudet ----------

    public sealed record Fil(string Url, string Navn, bool Bilde);
    /// Mottaker er adressen svaret går til. Null når kunden ikke har noen e-postadresse her.
    /// Filer er vedleggene per melding.
    public sealed record Samtale(List<TilbudMelding> Meldinger, ILookup<int, Fil> Filer, string? Mottaker, bool Sendt, int Ulest, string Kunde, string? Telefon, int AntallApnet);

    /// Alt som er skrevet om tilbudet, eldste først. Har egen kobling, så den kan hentes mens siden er i bruk.
    public async Task<Samtale> SamtaleAsync(int tilbudId, bool merkLest = false)
    {
        await using var d = db.UtenVersjon();
        var meldinger = await d.TilbudMeldinger.AsNoTracking().Where(m => m.TilbudId == tilbudId).OrderBy(m => m.Tid).ThenBy(m => m.Id).ToListAsync();
        var ider = meldinger.Where(m => m.FraKunde && m.ForesporselId != null).Select(m => m.ForesporselId!.Value).Distinct().ToList();
        if (merkLest)
        {
            await d.Foresporsler.Where(f => ider.Contains(f.Id) && !f.Lest).ExecuteUpdateAsync(s => s.SetProperty(f => f.Lest, true));
        }
        var ulest = merkLest ? 0 : await d.Foresporsler.CountAsync(f => ider.Contains(f.Id) && !f.Lest);
        var fraKunden = (await d.ForesporselMedia.AsNoTracking().Where(x => ider.Contains(x.ForesporselId) && !x.ErInline && x.NotatId == null).Select(x => new { x.ForesporselId, x.Id, x.Filnavn }).ToListAsync()).ToLookup(x => x.ForesporselId);
        var vare = await d.TilbudMeldingFiler.AsNoTracking().Where(x => x.TilbudMelding!.TilbudId == tilbudId).OrderBy(x => x.Id).Select(x => new { x.TilbudMeldingId, x.Id, x.Navn }).ToListAsync();
        var filer = vare.Select(x => (x.TilbudMeldingId, Fil: new Fil($"/tilbud/meldingfil/{x.Id}", x.Navn, ElektroVedlegg.ErBilde(x.Navn))))
            .Concat(meldinger.Where(m => m is { FraKunde: true, ForesporselId: not null }).SelectMany(m => fraKunden[m.ForesporselId!.Value].Select(x => (TilbudMeldingId: m.Id, Fil: new Fil($"/foresporselmedia/{x.Id}/fil", x.Filnavn, ElektroVedlegg.ErBilde(x.Filnavn))))))
            .ToLookup(x => x.TilbudMeldingId, x => x.Fil);
        var kunde = (await d.Tilbud.AsNoTracking().Include(t => t.Kunde).Include(t => t.Prosjekt!.Kunde).FirstOrDefaultAsync(t => t.Id == tilbudId))?.ForKunde;
        var u = await d.TilbudUtsendinger.AsNoTracking().Where(x => x.TilbudId == tilbudId && x.Aktiv).OrderByDescending(x => x.Id).FirstOrDefaultAsync();
        return new(meldinger, filer, u is null ? null : await MottakerAsync(d, u), u is not null, ulest, kunde?.Navn ?? u?.KundeNavn ?? "", kunde?.Telefon, u?.AntallApnet ?? 0);
    }

    // Den som sist skrev på det tilbudet som gjelder nå, ellers den tilbudet ble sendt til.
    private static async Task<string?> MottakerAsync(ApplicationDbContext d, TilbudUtsending u)
    {
        var sist = await d.Foresporsler.AsNoTracking().Where(f => f.TilbudUtsendingId == u.Id).OrderByDescending(f => f.Id).Select(f => f.FraEpost).FirstOrDefaultAsync();
        return ElektroEpost.Gyldig(sist) ? sist!.Trim() : ElektroEpost.Gyldig(u.TilEpost) ? u.TilEpost!.Trim() : null;
    }

    /// Vi skriver til kunden fra tilbudet. Med Feil er ingenting sendt eller lagret.
    public async Task<(string? Feil, string? Info)> SkrivAsync(int tilbudId, string tekst, string baseUrl, int? brukerId, string? avsender, IReadOnlyList<ElektroService.Vedlegg>? filer = null)
    {
        (tekst, filer) = (tekst.Trim(), filer ?? []);
        if (tekst.Length > MaksTekst || (tekst.Length == 0 && filer.Count == 0))
        {
            return (tekst.Length == 0 ? "Skriv en melding først." : $"Meldingen er for lang. Den kan ha {MaksTekst} tegn.", null);
        }
        await using var d = db.UtenVersjon();
        var u = await d.TilbudUtsendinger.AsNoTracking().Include(x => x.Tilbud).Where(x => x.TilbudId == tilbudId && x.Aktiv).OrderByDescending(x => x.Id).FirstOrDefaultAsync();
        if (u?.Tilbud is null || tenantContext.Current is not { } org)
        {
            return ("Send tilbudet til kunden først.", null);
        }
        var til = await MottakerAsync(d, u);
        // Filene ligger på tilbudssiden. E-posten sier at de er der.
        var epostTekst = filer.Count == 0 ? tekst : $"{tekst}\n\n{(filer.Count == 1 ? "Vi har lagt ved en fil" : $"Vi har lagt ved {filer.Count} filer")}: {string.Join(", ", filer.Select(x => x.Navn))}".Trim();
        if (til is not null && !await EpostAsync(org, u, u.Tilbud.Nr, epostTekst, true, KundeUrl(baseUrl, org.Id, u.Token), null, til, avsender))
        {
            return ("E-posten ble ikke sendt. Prøv igjen.", null);
        }
        tekst = tekst.Length > 0 ? tekst : filer.Count == 1 ? "Sendte en fil" : $"Sendte {filer.Count} filer";
        // Svaret står også på den siste forespørselen fra kunden, så den ikke ser ubesvart ut.
        var f = await d.Foresporsler.Where(x => x.TilbudUtsendingId == u.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync();
        if (f is not null)
        {
            f.Lest = true;
            d.ForesporselNotater.Add(new ForesporselNotat { ForesporselId = f.Id, Tekst = $"{(til is null ? "Svar lagt på tilbudssiden" : "Svar sendt på e-post")}: {tekst}", ErSystem = true, OpprettetAvBrukerId = brukerId });
            if (f.Status == ForesporselStatus.Ny)
            {
                f.Status = ForesporselStatus.UnderBehandling;
                d.ForesporselNotater.Add(new ForesporselNotat { ForesporselId = f.Id, Tekst = "Status endret fra Ny til Under behandling.", ErSystem = true, OpprettetAvBrukerId = brukerId });
            }
        }
        var melding = new TilbudMelding { TilbudId = tilbudId, TilbudUtsendingId = u.Id, ForesporselId = f?.Id, Avsender = avsender, Tekst = tekst, Tid = NorskTid.Na, PaEpost = til is not null };
        d.TilbudMeldinger.Add(melding);
        foreach (var v in filer)
        {
            d.TilbudMeldingFiler.Add(new TilbudMeldingFil { TilbudMelding = melding, Navn = v.Navn, ContentType = v.ContentType, Data = v.Data });
        }
        await d.SaveChangesAsync();
        return (null, til is null ? "Kunden har ingen e-postadresse her. Meldingen ligger på tilbudssiden, så gi beskjed til kunden selv." : null);
    }

    // Er tilbudet sendt på nytt til en annen kunde, får den nye ikke se samtalen med den forrige. En gammel lenke viser bare sitt eget.
    private static IQueryable<TilbudMelding> ForKunden(ApplicationDbContext d, TilbudUtsending u) => d.TilbudMeldinger.Where(m => m.TilbudId == u.TilbudId
        && (m.TilbudUtsendingId == u.Id || (u.Aktiv && d.TilbudUtsendinger.Any(x => x.Id == m.TilbudUtsendingId && x.KundeNavn == u.KundeNavn))));

    /// Samtalen slik kunden ser den.
    public async Task<object> KundeMeldingerAsync(TilbudUtsending u)
    {
        var meldinger = await ForKunden(db, u).AsNoTracking().OrderBy(m => m.Tid).ThenBy(m => m.Id).ToListAsync();
        var ider = meldinger.Select(m => m.Id).ToList();
        var filer = (await db.TilbudMeldingFiler.AsNoTracking().Where(f => ider.Contains(f.TilbudMeldingId)).OrderBy(f => f.Id).Select(f => new { f.TilbudMeldingId, f.Id, f.Navn }).ToListAsync()).ToLookup(f => f.TilbudMeldingId);
        return meldinger.Select(m => new { kunde = m.FraKunde, tekst = m.Tekst.Length > 0 ? m.Tekst : "(vedlegg)", tid = m.Tid.ToString("dd.MM.yyyy HH:mm"), fra = m.FraKunde ? null : m.Avsender, ny = !m.FraKunde && m.KundeLest == null,
            filer = filer[m.Id].Select(f => new { id = f.Id, navn = f.Navn, bilde = ElektroVedlegg.ErBilde(f.Navn) }) }).ToList();
    }

    /// En fil kunden har lov til å se: bare vedlegg i den samtalen kunden selv ser.
    public async Task<TilbudMeldingFil?> KundeFilAsync(TilbudUtsending u, int id) =>
        await db.TilbudMeldingFiler.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && ForKunden(db, u).Any(m => m.Id == f.TilbudMeldingId));

    public async Task<TilbudMeldingFil?> FilAsync(int id)
    {
        await using var d = db.UtenVersjon();
        return await d.TilbudMeldingFiler.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
    }

    public async Task KundeLestAsync(TilbudUtsending u) =>
        await ForKunden(db, u).Where(m => !m.FraKunde && m.KundeLest == null).ExecuteUpdateAsync(s => s.SetProperty(m => m.KundeLest, NorskTid.Na));
}
