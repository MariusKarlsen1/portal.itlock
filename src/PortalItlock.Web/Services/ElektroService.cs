using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using static PortalItlock.Web.Services.ElektroBeregning;

namespace PortalItlock.Web.Services;

/// <summary>
/// Tilbud i Elektro: lagring, lenken til kunden, meldinger og signering.
/// Hver operasjon bruker egen databasekobling, så sider som oppdaterer seg selv
/// ikke kolliderer med det brukeren gjør. Tilbudet og svarene våre
/// sendes til kunden på e-post når brukeren trykker send, og svar på e-posten havner i samtalen.
/// </summary>
public partial class ElektroService(ApplicationDbContext db, EmailService epost, ITenantContext tenantContext, ILogger<ElektroService> logger)
{
    public const int MaksMelding = 2000;
    private const int MaksSignatur = 400_000;

    private ApplicationDbContext Ny() => db.UtenVersjon();

    // ---------- Innstillinger ----------

    public async Task<ElektroOppsett> OppsettAsync()
    {
        await using var d = Ny();
        return await d.ElektroOppsett.AsNoTracking().OrderBy(o => o.Id).FirstOrDefaultAsync() ?? new ElektroOppsett();
    }

    public async Task LagreOppsettAsync(ElektroOppsett o)
    {
        await using var d = Ny();
        o.Id = await d.ElektroOppsett.OrderBy(x => x.Id).Select(x => x.Id).FirstOrDefaultAsync();
        d.Update(o);
        await d.SaveChangesAsync();
    }

    // ---------- Tilbud ----------

    public async Task<List<ElektroTilbud>> AlleAsync()
    {
        await using var d = Ny();
        // Signaturen og innholdet er store og trengs ikke i listene.
        var liste = await d.ElektroTilbud.AsNoTracking().OrderByDescending(t => t.Nummer).Select(t => new ElektroTilbud
        {
            Id = t.Id, Nummer = t.Nummer, Navn = t.Navn, KundeId = t.KundeId, KundeNavn = t.KundeNavn, KundeAdresse = t.KundeAdresse, ErPrivat = t.ErPrivat, KontaktId = t.KontaktId, KontaktNavn = t.KontaktNavn,
            Status = t.Status, Sum = t.Sum, OpprettetDato = t.OpprettetDato, EndretDato = t.EndretDato, SendtDato = t.SendtDato, GyldigTil = t.GyldigTil,
            AntallApnet = t.AntallApnet, SistApnet = t.SistApnet, UsettApning = t.UsettApning, SignertDato = t.SignertDato, SignertAv = t.SignertAv, ProsjektId = t.ProsjektId
        }).ToListAsync();
        var meldinger = (await d.ElektroMeldinger.AsNoTracking().OrderBy(m => m.Id).ToListAsync()).ToLookup(m => m.TilbudId);
        foreach (var t in liste)
        {
            t.Meldinger = meldinger[t.Id].ToList();
        }
        return liste;
    }

    public async Task<ElektroTilbud?> HentAsync(int id)
    {
        await using var d = Ny();
        var t = await d.ElektroTilbud.AsNoTracking().Include(t => t.Meldinger.OrderBy(m => m.Id)).FirstOrDefaultAsync(t => t.Id == id);
        await FyllFilerAsync(d, t);
        return t;
    }

    public async Task<Kunde?> KundeAsync(int id)
    {
        await using var d = Ny();
        return await d.Kunder.AsNoTracking().FirstOrDefaultAsync(k => k.Id == id);
    }

    /// Oppretter kunden (Id = 0), eller retter feltene som vises i Elektro. Alt annet på kunden står urørt.
    public async Task<int> LagreKundeAsync(Kunde ny)
    {
        static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        await using var d = Ny();
        var k = ny.Id == 0 ? null : await d.Kunder.FirstOrDefaultAsync(x => x.Id == ny.Id);
        if (k is null)
        {
            k = new Kunde { Navn = "" };
            d.Kunder.Add(k);
        }
        (k.Navn, k.OrgNr, k.Kontaktperson, k.Telefon, k.Epost) = (ny.Navn.Trim(), T(ny.OrgNr), T(ny.Kontaktperson), T(ny.Telefon), T(ny.Epost));
        (k.Adresse, k.Postnr, k.Sted) = (T(ny.Adresse), T(ny.Postnr), T(ny.Sted));
        // Kundetypen ligger ikke i Tripletex, så den alene utløser ingen sending.
        if (d.Entry(k).State == EntityState.Modified)
        {
            k.TripletexMaSendes = true;
        }
        k.Type = ny.Type;
        await d.SaveChangesAsync();
        return k.Id;
    }

    public async Task<int> OpprettAsync(Kunde kunde, int? kontaktId)
    {
        var o = await OppsettAsync();
        return await LeggTilAsync(kontaktId, new ElektroTilbud
        {
            KundeId = kunde.Id, KundeNavn = kunde.Navn, KundeEpost = kunde.Epost, KundeTelefon = kunde.Telefon,
            KundeAdresse = Adresse(kunde), ErPrivat = kunde.Type == KundeType.Privatperson,
            Innhold = Skriv(new ElektroInnhold { Timepris = o.Timepris, Timekost = o.Timekost, Paslag = o.Paslag, Vis = o.Moderne ? new() { Enhetspris = true, Belop = true, Mva = true, Delsum = true, Moderne = true } : null }),
            Beskrivelse = o.Beskrivelse, Melding = o.Melding, Forbehold = o.Forbehold, GyldigDager = o.GyldigDager
        });
    }

    private async Task<int> LeggTilAsync(int? kontaktId, ElektroTilbud t)
    {
        await using var d = Ny();
        if (kontaktId is { } k && await d.Brukere.AsNoTracking().FirstOrDefaultAsync(b => b.Id == k) is { } bruker)
        {
            (t.KontaktId, t.KontaktNavn, t.KontaktEpost) = (bruker.Id, bruker.Navn, bruker.Epost);
        }
        t.OpprettetDato = t.EndretDato = NorskTid.Na;
        d.ElektroTilbud.Add(t);
        for (var forsok = 0; ; forsok++)
        {
            t.Nummer = (await d.ElektroTilbud.MaxAsync(x => (int?)x.Nummer) ?? 1000) + 1;
            try
            {
                await d.SaveChangesAsync();
                return t.Id;
            }
            catch (DbUpdateException) when (forsok < 3)
            {
                // To laget tilbud samtidig og fikk samme nummer: ta neste.
            }
        }
    }

    private static string? Adresse(Kunde k)
    {
        var sted = $"{k.Postnr} {k.Sted}".Trim();
        var a = string.Join(", ", new[] { k.Adresse?.Trim(), sted }.Where(s => !string.IsNullOrEmpty(s)));
        return a.Length == 0 ? null : a;
    }

    public async Task<int?> KopierAsync(int id, int? kontaktId)
    {
        if (await HentAsync(id) is not { } t)
        {
            return null;
        }
        var i = Les<ElektroInnhold>(t.Innhold);
        foreach (var l in i.Tillegg.SelectMany(AlleLinjer))
        {
            l.Valgt = false;
        }
        return await LeggTilAsync(kontaktId, new ElektroTilbud
        {
            Navn = t.Navn, KundeId = t.KundeId, KundeNavn = t.KundeNavn, KundeEpost = t.KundeEpost, KundeTelefon = t.KundeTelefon, KundeAdresse = t.KundeAdresse, ErPrivat = t.ErPrivat,
            Innhold = Skriv(i), Sum = Total(i), Beskrivelse = t.Beskrivelse, Melding = t.Melding, Forbehold = t.Forbehold, GyldigDager = t.GyldigDager,
            VisPriser = t.VisPriser, MedForbehold = t.MedForbehold, MedAngrerett = t.MedAngrerett
        });
    }

    /// Lagrer innhold og oppsett. Er tilbudet signert i mellomtiden, lagres ingenting og svaret er false.
    public async Task<bool> LagreAsync(ElektroTilbud t, ElektroInnhold i)
    {
        t.Innhold = Skriv(i);
        t.Sum = Total(i);
        t.EndretDato = NorskTid.Na;
        await using var d = Ny();
        return await d.ElektroTilbud.Where(x => x.Id == t.Id && x.Status != ElektroStatus.Signert).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Navn, t.Navn).SetProperty(x => x.Innhold, t.Innhold).SetProperty(x => x.Sum, t.Sum).SetProperty(x => x.EndretDato, t.EndretDato)
            .SetProperty(x => x.Beskrivelse, t.Beskrivelse).SetProperty(x => x.Melding, t.Melding).SetProperty(x => x.Forbehold, t.Forbehold)
            .SetProperty(x => x.GyldigDager, t.GyldigDager).SetProperty(x => x.VisPriser, t.VisPriser).SetProperty(x => x.MedForbehold, t.MedForbehold)
            .SetProperty(x => x.MedAngrerett, t.MedAngrerett).SetProperty(x => x.KundeEpost, t.KundeEpost).SetProperty(x => x.KundeTelefon, t.KundeTelefon)
            .SetProperty(x => x.ErPrivat, t.ErPrivat)) == 1;
    }

    /// Bare kladder kan slettes. Det som er sendt, ligger der for historikken.
    public async Task<bool> SlettKladdAsync(int id)
    {
        await using var d = Ny();
        return await d.ElektroTilbud.Where(t => t.Id == id && t.Status == ElektroStatus.Kladd && t.SendtDato == null).ExecuteDeleteAsync() == 1;
    }

    public static string? KanIkkeSendes(ElektroTilbud t, ElektroInnhold i) =>
        t.Status == ElektroStatus.Signert ? "Tilbudet er signert og kan ikke sendes på nytt."
        : string.IsNullOrWhiteSpace(t.Navn) ? "Gi tilbudet et navn først."
        : ErTomt(i) ? "Tilbudet er tomt. Legg til en pakke eller et produkt først."
        : i.Timepris <= 0 && i.Deler.Concat(i.Tillegg).SelectMany(AlleLinjer).Any(l => l.Timer > 0) ? "Timeprisen er 0 kr. Fyll den inn under Priser på tilbudet."
        : null;

    /// Gjør tilbudet klart for kunden. Lenken er den samme når det sendes på nytt.
    /// utenHilsen: e-posten som følger, blir første melding i samtalen.
    public async Task<string?> SendAsync(int id, bool utenHilsen = false)
    {
        await using var d = Ny();
        var t = await d.ElektroTilbud.Include(x => x.Meldinger).FirstOrDefaultAsync(x => x.Id == id);
        if (t is null)
        {
            return "Fant ikke tilbudet.";
        }
        var i = Les<ElektroInnhold>(t.Innhold);
        if (KanIkkeSendes(t, i) is { } feil)
        {
            return feil;
        }
        var na = NorskTid.Na;
        t.Status = ElektroStatus.Sendt;
        t.SendtDato = na;
        t.GyldigTil = na.Date.AddDays(Math.Clamp(t.GyldigDager, 1, 365));
        t.Token ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        t.SendtInnhold = t.Innhold;
        t.KundeVisning = Skriv(TilKunde(t, i) with
        {
            Bilder = i.Vis?.Bilder == false ? [] : await d.ElektroFiler.Where(f => f.TilbudId == id).OrderBy(f => f.Id).Select(f => f.Id).ToListAsync()
        });
        var hilsen = (await d.ElektroOppsett.AsNoTracking().FirstOrDefaultAsync() ?? new ElektroOppsett()).ForsteMelding;
        if (!utenHilsen && t.Meldinger.Count == 0 && !string.IsNullOrWhiteSpace(hilsen))
        {
            t.Meldinger.Add(new ElektroMelding { Tekst = hilsen.Trim(), Avsender = t.KontaktNavn, Tid = na, Lest = true });
        }
        await d.SaveChangesAsync();
        return null;
    }

    /// Sender en e-post med lenken til kunden. Svarer kunden på den, kommer svaret inn i samtalen.
    /// Svaret er en feilmelding når e-posten ikke ble sendt.
    public async Task<string?> EpostAsync(int id, string tekst, string? avsender, string baseUrl, byte[]? pdf = null)
    {
        if (await EpostUtAsync(id, tekst, baseUrl, pdf, false, avsender) is { } feil)
        {
            return feil;
        }
        await LeggTilSvarAsync(id, tekst, avsender, true);
        return null;
    }

    /// E-posten slik kunden får den. Brukes også til forhåndsvisningen.
    public static string EpostHtml(Tenant org, ElektroTilbud t, string tekst, string url, bool svar) => TilbudSendService.EpostHtml(org, t.Nummer.ToString(), string.IsNullOrWhiteSpace(t.Navn) ? $"Tilbud {t.Nummer}" : t.Navn,
        t.Status == ElektroStatus.Sendt ? t.GyldigTil : t.Status == ElektroStatus.Kladd ? NorskTid.Idag.AddDays(t.GyldigDager) : null, t.KontaktNavn, tekst, svar ? url + "&chat=1" : url, svar, svar ? "Se svaret" : null);

    private async Task<string?> EpostUtAsync(int id, string tekst, string baseUrl, byte[]? pdf, bool svar, string? avsender)
    {
        await using var d = Ny();
        var t = await d.ElektroTilbud.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (t?.Token is null || tenantContext.Current is not { } org || Lenke(t, baseUrl) is not { } url)
        {
            return "Tilbudet er ikke gjort klart for kunden.";
        }
        if (!ElektroEpost.Gyldig(t.KundeEpost))
        {
            return string.IsNullOrWhiteSpace(t.KundeEpost) ? "Kunden mangler e-postadresse." : $"«{t.KundeEpost}» er ikke en gyldig e-postadresse.";
        }
        try
        {
            var ok = await epost.SendAsync(t.KundeEpost!.Trim(), $"{(svar ? "Re: " : "")}Tilbud {t.Nummer}{(string.IsNullOrWhiteSpace(t.Navn) ? "" : $": {t.Navn}")}", EpostHtml(org, t, tekst, url, svar), pdf is null ? null : [($"Tilbud {t.Nummer}.pdf", pdf)], ElektroEpost.SvarAdresse(org.Id, t.Token), org.Id, avsender);
            return ok ? null : epost.Feil("E-posten ble ikke sendt. Prøv igjen, eller send lenken selv.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "E-post om elektrotilbud {Id} feilet.", id);
            return "E-posten ble ikke sendt. Prøv igjen, eller send lenken selv.";
        }
    }

    public sealed record Vedlegg(string Navn, string ContentType, byte[] Data);

    /// Kunden har svart på e-posten. False = ikke lagret, så e-posten må legges i den vanlige innboksen.
    public async Task<bool> EpostSvarAsync(string token, string? epostId, string? fraNavn, string fraEpost, string tekst, IReadOnlyList<Vedlegg> vedlegg, string baseUrl)
    {
        if (await FinnAsync(token) is not { } t || t.Meldinger.Count(m => m.FraKunde) >= 200)
        {
            return false;
        }
        if (epostId is not null && t.Meldinger.Any(m => m.EpostId == epostId))
        {
            return true;
        }
        var filer = vedlegg.Where(v => v.Data.Length is > 0 and <= 20_000_000).Take(10).ToList();
        if (tekst.Length == 0)
        {
            tekst = filer.Count > 0 ? "Sendte vedlegg" : "Tom e-post";
        }
        if (filer.Count < vedlegg.Count)
        {
            tekst += "\n\n(Et vedlegg var for stort og er ikke lagret her.)";
        }
        var avsender = string.Equals(fraEpost, t.KundeEpost?.Trim(), StringComparison.OrdinalIgnoreCase) ? t.KundeNavn : string.IsNullOrWhiteSpace(fraNavn) ? fraEpost : $"{fraNavn} ({fraEpost})";
        await using var d = Ny();
        var m = new ElektroMelding { TilbudId = t.Id, FraKunde = true, Tekst = tekst, Avsender = avsender, Tid = NorskTid.Na, PaEpost = true, EpostId = epostId };
        await LagreMeldingAsync(d, m, filer);
        if (!t.Meldinger.Any(x => x.FraKunde && !x.Lest))
        {
            await VarsleAsync(t, "Ny melding", $"{t.KundeNavn} har svart på e-post", EpostMal.Bla, tekst, $"{baseUrl.TrimEnd('/')}/elektro/meldinger/{t.Id}", "Svar i portalen");
        }
        return true;
    }

    public async Task ForlengAsync(int id, int dager = 30)
    {
        await using var d = Ny();
        if (await d.ElektroTilbud.FirstOrDefaultAsync(x => x.Id == id && x.Status == ElektroStatus.Sendt) is { } t && LesVisning(t.KundeVisning) is { } v)
        {
            t.GyldigTil = NorskTid.Idag.AddDays(dager);
            t.KundeVisning = Skriv(v with { GyldigTil = t.GyldigTil });
            await d.SaveChangesAsync();
        }
    }

    /// Lenken slutter å virke, og tilbudet blir en kladd igjen.
    public async Task TrekkTilbakeAsync(int id)
    {
        await using var d = Ny();
        await d.ElektroTilbud.Where(x => x.Id == id && x.Status == ElektroStatus.Sendt).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Status, ElektroStatus.Kladd).SetProperty(x => x.Token, (string?)null).SetProperty(x => x.GyldigTil, (DateTime?)null)
            .SetProperty(x => x.KundeVisning, (string?)null).SetProperty(x => x.SendtInnhold, (string?)null));
    }

    // ---------- Lenken ----------

    /// Skiller kundens lenke fra når vi selv ser på siden, så åpninger telles riktig.
    public const string KundeMerke = "?k=1";

    public string? Lenke(ElektroTilbud t, string baseUrl) =>
        t.Token is null || tenantContext.Current is not { } org ? null : $"{baseUrl.TrimEnd('/')}/e/{org.Id}-{t.Token}{KundeMerke}";

    /// «7-ab12…» → organisasjon 7 og token. Organisasjonen ligger i lenken, så den virker på alle adresser.
    public static (int TenantId, string Token)? LesNokkel(string? nokkel)
    {
        var deler = (nokkel ?? "").Split('-', 2);
        return deler.Length == 2 && int.TryParse(deler[0], out var id) && deler[1].Length == 48 && deler[1].All(char.IsAsciiHexDigitLower) ? (id, deler[1]) : null;
    }

    // ---------- Kundens side ----------

    public async Task<ElektroTilbud?> FinnAsync(string token)
    {
        await using var d = Ny();
        var t = await d.ElektroTilbud.AsNoTracking().Include(t => t.Meldinger.OrderBy(m => m.Id))
            .FirstOrDefaultAsync(t => t.Token == token && t.Status != ElektroStatus.Kladd);
        await FyllFilerAsync(d, t);
        return t;
    }

    public async Task ApnetAsync(string token)
    {
        await using var d = Ny();
        await d.ElektroTilbud.Where(t => t.Token == token && t.Status == ElektroStatus.Sendt).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.UsettApning, t => t.UsettApning || t.SistApnet == null || t.SistApnet < t.SendtDato)
            .SetProperty(t => t.AntallApnet, t => t.AntallApnet + 1).SetProperty(t => t.SistApnet, NorskTid.Na));
    }

    public async Task<string?> KundeMeldingAsync(string token, string? tekst, string baseUrl, IReadOnlyList<Vedlegg>? filer = null)
    {
        tekst = (tekst ?? "").Trim();
        filer ??= [];
        if (tekst.Length == 0 && filer.Count > 0)
        {
            tekst = filer.Count == 1 ? "Sendte en fil" : $"Sendte {filer.Count} filer";
        }
        if (tekst.Length is 0 or > MaksMelding)
        {
            return tekst.Length == 0 ? "Skriv en melding først." : $"Meldingen er for lang. Den kan ha {MaksMelding} tegn.";
        }
        if (await FinnAsync(token) is not { } t)
        {
            return "Lenken er ikke lenger i bruk.";
        }
        if (t.Meldinger.Count(m => m.FraKunde) >= 200)
        {
            return "Det er sendt veldig mange meldinger her. Ta kontakt på telefon eller e-post.";
        }
        if (t.Meldinger.Where(m => m.FraKunde).Sum(m => m.Filer.Count) + filer.Count > 60)
        {
            return "Det er sendt veldig mange filer her. Send resten på e-post.";
        }
        await using var d = Ny();
        await LagreMeldingAsync(d, new ElektroMelding { TilbudId = t.Id, FraKunde = true, Tekst = tekst, Avsender = t.KundeNavn, Tid = NorskTid.Na }, filer);
        // Bare én e-post til meldingene er lest.
        if (!t.Meldinger.Any(m => m.FraKunde && !m.Lest))
        {
            await VarsleAsync(t, "Ny melding", $"{t.KundeNavn} har skrevet til deg", EpostMal.Bla, tekst, $"{baseUrl.TrimEnd('/')}/elektro/meldinger/{t.Id}", "Svar i portalen");
        }
        return null;
    }

    public const int MaksAntall = 999;

    public sealed record Signering(string? Navn, string? Oppstart, string? Signatur, bool StartForFrist, List<string>? Tillegg, string? Versjon, Dictionary<string, int>? Antall = null);

    /// Hvilken utsending kunden ser på. Sendes tilbudet på nytt, må siden lastes på nytt før det kan signeres.
    public static string Versjon(ElektroTilbud t) => (t.SendtDato?.Ticks ?? 0).ToString();

    public async Task<string?> SignerAsync(string token, Signering s, string baseUrl)
    {
        const string ugyldig = "Tilbudet kan ikke signeres lenger. Ta kontakt med den som sendte det.";
        if (await FinnAsync(token) is not { } t || t.Status != ElektroStatus.Sendt || ErUtlopt(t.Status, t.GyldigTil, NorskTid.Idag) || LesVisning(t.KundeVisning) is not { } v)
        {
            return ugyldig;
        }
        if (s.Versjon != Versjon(t))
        {
            return "Tilbudet er oppdatert siden du åpnet det. Last siden på nytt og se over det før du signerer.";
        }
        var navn = (s.Navn ?? "").Trim();
        var oppstart = (s.Oppstart ?? "").Trim();
        if (navn.Length is < 3 or > 120)
        {
            return "Skriv inn fullt navn.";
        }
        if (oppstart.Length is 0 or > 300)
        {
            return "Velg når jobben skal gjøres.";
        }
        if (!ErSignatur(s.Signatur))
        {
            return "Signaturen mangler. Skriv under i feltet.";
        }

        // Kunden godtar det som ble sendt, ikke eventuelle endringer etterpå.
        var gyldige = v.Tillegg.SelectMany(AlleLinjer).Select(l => l.Id).ToHashSet();
        var valgte = (s.Tillegg ?? []).Where(gyldige.Contains).ToHashSet();
        var i = Les<ElektroInnhold>(t.SendtInnhold);
        foreach (var l in i.Tillegg.SelectMany(AlleLinjer))
        {
            l.Valgt = valgte.Contains(l.Id);
            if (l.Valgt && l.VelgAntall && s.Antall?.TryGetValue(l.Id, out var n) == true && n is >= 1 and <= MaksAntall)
            {
                l.Antall = n;
            }
        }
        // Antallet kunden valgte, står også på PDF-en og på siden etterpå.
        var nye = i.Tillegg.SelectMany(AlleLinjer).Where(l => l.VelgAntall).ToDictionary(l => l.Id);
        ElektroKundeDel MedAntall(ElektroKundeDel del) => del with
        {
            Linjer = del.Linjer.Select(l => nye.TryGetValue(l.Id, out var ny) ? l with { Antall = ny.Antall, Pris = Pris(i, ny) } : l).ToList(),
            Rom = del.Rom.Select(MedAntall).ToList()
        };
        v = v with { Tillegg = v.Tillegg.Select(MedAntall).ToList() };
        var visning = Skriv(v);
        var (innhold, sum, na) = (Skriv(i), KundeSum(v, valgte), NorskTid.Na);

        await using var d = Ny();
        // Ett kall med vilkår: to samtidige signeringer kan ikke begge lykkes, og kunden kan ikke signere en annen versjon enn den som vises.
        var antall = await d.ElektroTilbud.Where(x => x.Id == t.Id && x.Status == ElektroStatus.Sendt && x.Token == token && x.KundeVisning == t.KundeVisning).ExecuteUpdateAsync(u => u
            .SetProperty(x => x.Status, ElektroStatus.Signert).SetProperty(x => x.SignertDato, na).SetProperty(x => x.SignertAv, navn)
            .SetProperty(x => x.Signatur, s.Signatur).SetProperty(x => x.Oppstart, oppstart).SetProperty(x => x.StartForFrist, v.Angrerett && s.StartForFrist)
            .SetProperty(x => x.Innhold, innhold).SetProperty(x => x.KundeVisning, visning).SetProperty(x => x.Navn, v.Navn).SetProperty(x => x.Sum, sum).SetProperty(x => x.EndretDato, na));
        if (antall != 1)
        {
            return ugyldig;
        }
        d.ElektroMeldinger.Add(new ElektroMelding { TilbudId = t.Id, Tekst = "Takk! Tilbudet er signert. Du kan laste ned det signerte tilbudet som PDF på denne siden.", Avsender = t.KontaktNavn, Tid = na, Lest = true });
        await d.SaveChangesAsync();

        await VarsleAsync(t, "Tilbud signert", $"{navn} har signert «{v.Navn}»", EpostMal.Gronn, $"Sum {Kr(sum)} eks. mva. Ønsket oppstart: {oppstart}", $"{baseUrl.TrimEnd('/')}/elektro/tilbud/{t.Id}", "Åpne tilbudet");
        return null;
    }

    internal static bool ErSignatur(string? s)
    {
        const string start = "data:image/png;base64,";
        if (s is null || s.Length > MaksSignatur || !s.StartsWith(start, StringComparison.Ordinal))
        {
            return false;
        }
        var data = new byte[s.Length];
        return Convert.TryFromBase64String(s[start.Length..], data, out var n) && n > 100
            && data.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    }

    public static string Kr(decimal d) => d.ToString("#,##0", NbKr) + " kr";
    private static readonly System.Globalization.NumberFormatInfo NbKr = new() { NumberGroupSeparator = "\u00a0", NegativeSign = "−" };

    // Den som står på tilbudet får beskjed, ellers administratorene. Skal aldri stoppe det kunden gjør.
    private async Task VarsleAsync(ElektroTilbud t, string merke, string tittel, EpostMal.Farge farge, string tekst, string url, string knapp)
    {
        if (tenantContext.Current is not { } org)
        {
            return;
        }
        try
        {
            await using var d = Ny();
            var aktive = await d.Brukere.AsNoTracking().Where(b => b.Aktiv && b.SlettetDato == null && b.Epost != "").ToListAsync();
            var til = aktive.Where(b => b.Id == t.KontaktId).ToList();
            foreach (var b in til.Count > 0 ? til : aktive.Where(b => b.Rolle == BrukerRolle.Admin && !b.ErSkjult).ToList())
            {
                await epost.SendAsync(b.Epost, $"{merke}: {t.Navn}", EpostMal.Lag(org, new EpostMal.Innhold
                {
                    Farge = farge, Merke = merke, Tittel = tittel, IntroHtml = EpostMal.E(tekst).Replace("\n", "<br>"),
                    Fakta = [("Tilbud", EpostMal.E($"{t.Nummer} · {t.Navn}")), ("Kunde", EpostMal.E(t.KundeNavn))],
                    KnappTekst = knapp, KnappUrl = url, Grunn = "Du får denne e-posten fordi du står som kontaktperson på tilbudet, eller er administrator."
                }), fraOrganisasjonId: org.Id);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Varsel om elektrotilbud {Id} feilet.", t.Id);
        }
    }

    // ---------- Meldinger hos oss ----------

    /// Lagrer svaret i samtalen og sender det til kunden på e-post. Svaret er en feilmelding når e-posten ikke ble sendt.
    public async Task<string?> SvarAsync(int tilbudId, string tekst, string? avsender, string baseUrl, IReadOnlyList<Vedlegg>? filer = null)
    {
        (tekst, filer) = (tekst.Trim(), filer ?? []);
        if (tekst.Length == 0 && filer.Count == 0)
        {
            return null;
        }
        var epost = filer.Count == 0 ? tekst : $"{tekst}\n\n{(filer.Count == 1 ? "Vi har lagt ved en fil" : $"Vi har lagt ved {filer.Count} filer")}: {string.Join(", ", filer.Select(f => f.Navn))}".Trim();
        var feil = await EpostUtAsync(tilbudId, epost, baseUrl, null, true, avsender);
        await LeggTilSvarAsync(tilbudId, tekst.Length == 0 ? (filer.Count == 1 ? "Sendte en fil" : $"Sendte {filer.Count} filer") : tekst, avsender, feil is null, filer, false);
        return feil;
    }

    // lest: false gir kunden et merke på samtalen til svaret er sett.
    private async Task LeggTilSvarAsync(int tilbudId, string tekst, string? avsender, bool paEpost, IReadOnlyList<Vedlegg>? filer = null, bool lest = true)
    {
        tekst = tekst.Trim();
        await using var d = Ny();
        await LagreMeldingAsync(d, new ElektroMelding { TilbudId = tilbudId, Tekst = tekst[..Math.Min(tekst.Length, MaksMelding)], Avsender = avsender, Tid = NorskTid.Na, Lest = lest, PaEpost = paEpost }, filer ?? []);
    }

    private static async Task LagreMeldingAsync(ApplicationDbContext d, ElektroMelding m, IReadOnlyList<Vedlegg> filer)
    {
        await using var alt = await d.Database.BeginTransactionAsync();
        d.ElektroMeldinger.Add(m);
        await d.SaveChangesAsync();
        foreach (var v in filer)
        {
            var f = ElektroVedlegg.TilFil(v);
            f.MeldingId = m.Id;
            d.ElektroFiler.Add(f);
        }
        await d.SaveChangesAsync();
        await alt.CommitAsync();
    }

    public async Task MarkerLestAsync(int tilbudId)
    {
        await using var d = Ny();
        await d.ElektroMeldinger.Where(m => m.TilbudId == tilbudId && m.FraKunde && !m.Lest).ExecuteUpdateAsync(s => s.SetProperty(m => m.Lest, true));
        await d.ElektroTilbud.Where(t => t.Id == tilbudId && t.UsettApning).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsettApning, false));
    }

    public async Task<int> AntallUlesteAsync()
    {
        await using var d = Ny();
        return await d.ElektroTilbud.CountAsync(t => (t.UsettApning && t.Status != ElektroStatus.Kladd) || t.Meldinger.Any(m => m.FraKunde && !m.Lest));
    }

    // ---------- Prosjekt ----------

    public async Task<int?> OpprettProsjektAsync(int id)
    {
        await using var d = Ny();
        var t = await d.ElektroTilbud.Include(x => x.Kunde).FirstOrDefaultAsync(x => x.Id == id);
        if (t is null || t.Status != ElektroStatus.Signert)
        {
            return null;
        }
        if (t.ProsjektId is { } finnes)
        {
            return finnes;
        }
        var i = Les<ElektroInnhold>(t.Innhold);
        var tekst = new StringBuilder($"Elektro, tilbud {t.Nummer}. Signert av {t.SignertAv} {t.SignertDato:dd.MM.yyyy}. Sum {Kr(t.Sum)} eks. mva.\nØnsket oppstart: {t.Oppstart}\n");
        void Del(ElektroDel del, string foran, Func<ElektroLinje, bool> med)
        {
            var linjer = del.Linjer.Where(med).ToList();
            if (linjer.Count > 0)
            {
                tekst.Append($"\n{foran}{del.Navn}\n");
                linjer.ForEach(l => tekst.Append($"- {l.Antall:0.##} × {l.Navn}\n"));
            }
            del.Rom.ForEach(r => Del(r, $"{foran}{del.Navn} · ", med));
        }
        i.Deler.ForEach(x => Del(x, "", _ => true));
        i.Tillegg.ForEach(x => Del(x, "Tillegg: ", l => l.Valgt));
        var p = new Prosjekt
        {
            Navn = t.Navn, KundeId = t.KundeId, Adresse = t.Kunde?.Adresse ?? t.KundeAdresse, Postnr = t.Kunde?.Postnr, Sted = t.Kunde?.Sted,
            Kontaktperson = t.Kunde?.Kontaktperson ?? t.KundeNavn, Telefon = t.KundeTelefon, Epost = t.KundeEpost,
            Status = ProsjektStatus.Aktiv, ProsjektlederId = t.KontaktId, Notater = tekst.ToString().Trim()
        };
        t.Prosjekt = p;
        await d.SaveChangesAsync();
        return p.Id;
    }

    // ---------- Bibliotek ----------

    public async Task<List<ElektroProdukt>> ProdukterAsync()
    {
        await using var d = Ny();
        return await d.ElektroProdukter.AsNoTracking().OrderBy(p => p.Navn).ToListAsync();
    }

    public async Task<List<ElektroPakke>> PakkerAsync()
    {
        await using var d = Ny();
        return await d.ElektroPakker.AsNoTracking().OrderBy(p => p.Navn).ToListAsync();
    }

    public async Task LagreProduktAsync(ElektroProdukt p)
    {
        await using var d = Ny();
        d.Update(p);
        await d.SaveChangesAsync();
    }

    public async Task SlettProduktAsync(int id)
    {
        await using var d = Ny();
        await d.ElektroProdukter.Where(p => p.Id == id).ExecuteDeleteAsync();
    }

    public async Task LagrePakkeAsync(string navn, ElektroInnhold i, int id = 0)
    {
        await using var d = Ny();
        d.Update(new ElektroPakke { Id = id, Navn = navn.Trim(), Innhold = Skriv(new ElektroInnhold { Deler = i.Deler.Select(Kopi).ToList(), Tillegg = i.Tillegg.Select(Kopi).ToList() }) });
        await d.SaveChangesAsync();
    }

    public async Task SlettPakkeAsync(int id)
    {
        await using var d = Ny();
        await d.ElektroPakker.Where(p => p.Id == id).ExecuteDeleteAsync();
    }

    /// Pakkens deler med dagens priser fra biblioteket. Produkter som er slettet, beholder prisen de hadde.
    public static ElektroInnhold MedDagensPriser(ElektroPakke p, IEnumerable<ElektroProdukt> produkter)
    {
        var i = Les<ElektroInnhold>(p.Innhold);
        var nye = new ElektroInnhold { Deler = i.Deler.Select(Kopi).ToList(), Tillegg = i.Tillegg.Select(Kopi).ToList() };
        var oppslag = produkter.ToDictionary(x => x.Id, FraProdukt);
        foreach (var l in nye.Deler.Concat(nye.Tillegg).SelectMany(AlleLinjer))
        {
            if (l.ProduktId is { } id && oppslag.TryGetValue(id, out var v))
            {
                (l.Navn, l.Beskrivelse, l.Materiell, l.Timer, l.BildeId) = (v.Navn, v.Beskrivelse, v.Materiell, v.Timer, v.BildeId);
            }
        }
        return nye;
    }

    /// Varer fra portalens komponentregister, til materiellet på et produkt.
    public async Task<List<ElektroMateriell>> SokVarerAsync(string sok)
    {
        var ord = sok.Trim().ToLower().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (ord.Length == 0)
        {
            return [];
        }
        await using var d = Ny();
        var q = d.Components.AsNoTracking().Where(c => c.Aktiv && !c.ErPlassholder);
        foreach (var o in ord)
        {
            q = q.Where(c => c.Navn.ToLower().Contains(o) || (c.Produktkode != null && c.Produktkode.ToLower().Contains(o)) || c.Gtin == o);
        }
        return await q.OrderBy(c => c.Navn).Take(20).Select(c => new ElektroMateriell { Navn = c.Navn, Varenr = c.Produktkode, Kost = c.PrisNetto ?? 0 }).ToListAsync();
    }

    /// Eksempler å starte med. Bare når biblioteket er tomt, og bare når brukeren ber om det.
    public async Task<bool> LeggInnEksemplerAsync()
    {
        await using var d = Ny();
        if (await d.ElektroProdukter.AnyAsync() || await d.ElektroPakker.AnyAsync())
        {
            return false;
        }
        static ElektroProdukt P(string navn, decimal timer, params (string Navn, decimal Kost, decimal Antall)[] m) => new()
        {
            Navn = navn, Timer = timer, Materiell = Skriv(m.Select(x => new ElektroMateriell { Navn = x.Navn, Kost = x.Kost, Antall = x.Antall }).ToList())
        };
        ElektroProdukt stikk = P("Stikkontakt, dobbel innfelt", 0.8m, ("Stikkontakt 2-veis", 89, 1), ("Veggboks", 18, 1), ("Kabel 2,5 mm²", 9, 6)),
            bryter = P("Lysbryter, enkel", 0.6m, ("Bryter", 62, 1), ("Veggboks", 18, 1)), dimmer = P("Dimmer, innfelt", 1.2m, ("Dimmer LED", 420, 1), ("Veggboks", 18, 1)),
            downlight = P("Downlight", 0.5m, ("Downlight LED", 265, 1), ("Kabel 1,5 mm²", 7, 4)), varme = P("Varmekabel med termostat", 3.5m, ("Varmekabel 1300 W", 2900, 1), ("Termostat", 990, 1)),
            vifte = P("Vifte med fuktstyring", 2, ("Baderomsvifte", 1650, 1)), lader22 = P("Elbillader 22 kW", 5, ("Ladeboks", 7900, 1), ("Jordfeilautomat", 1150, 1), ("Kabel 5G6", 62, 12)),
            lader7 = P("Elbillader 7 kW", 4.5m, ("Ladeboks", 5400, 1), ("Jordfeilautomat", 1150, 1), ("Kabel 3G6", 44, 12)), vern = P("Overspenningsvern", 1.5m, ("Overspenningsvern", 1290, 1)),
            skap = P("Nytt sikringsskap", 9, ("Skap 36 moduler", 2400, 1), ("Automat", 310, 8));
        d.ElektroProdukter.AddRange(stikk, bryter, dimmer, downlight, varme, vifte, lader22, lader7, vern, skap);
        await d.SaveChangesAsync();

        static ElektroDel D(string navn, params (ElektroProdukt P, int Antall)[] l) => new()
        {
            Navn = navn, Linjer = l.Select(x => { var linje = FraProdukt(x.P); linje.Antall = x.Antall; return linje; }).ToList()
        };
        static ElektroDel E(string navn, params ElektroDel[] rom) => new() { Navn = navn, Rom = [.. rom] };
        void Pakke(string navn, ElektroDel[] deler, params ElektroDel[] tillegg) => d.ElektroPakker.Add(new ElektroPakke { Navn = navn, Innhold = Skriv(new ElektroInnhold { Deler = [.. deler], Tillegg = [.. tillegg] }) });
        Pakke("Enebolig",
            [E("1. etasje", D("Gang", (stikk, 2), (bryter, 1), (downlight, 4)), D("Bad", (vifte, 1), (varme, 1), (downlight, 6)), D("Kjøkken", (stikk, 5), (dimmer, 1), (downlight, 6))),
             E("2. etasje", D("Bad", (varme, 1), (vifte, 1), (downlight, 4)), D("Soverom", (stikk, 3), (bryter, 1)))],
            D("Elbillader", (lader22, 1), (lader7, 1)), D("Flere downlights", (downlight, 4)));
        Pakke("Bad", [D("Bad", (vifte, 1), (varme, 1), (downlight, 6), (stikk, 1))]);
        Pakke("Garasje", [D("Garasje", (stikk, 3), (bryter, 1), (downlight, 4))], D("Elbillader", (lader22, 1), (lader7, 1)));
        Pakke("Sikringsskap", [D("Sikringsskap", (skap, 1), (vern, 1))]);
        await d.SaveChangesAsync();
        return true;
    }
}
