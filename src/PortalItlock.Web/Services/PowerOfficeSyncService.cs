using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Arbeidsflyten «Transferring sales orders» hos PowerOffice:
//  1. Kunden finnes i Go (slås opp på id, ekstern referanse eller org.nr., ellers opprettes den).
//  2. Varene på linjene finnes i Go (opprettes ved behov). Inntektskonto og mva
//     settes på varen i Go, ikke på linjen.
//  3. Salgsordren sendes som utkast med ExternalImportReference = arbeidsordren,
//     så samme ordre aldri kan bli to.
// Fakturaen lages av brukeren i PowerOffice. Fakturert-status hentes tilbake.
//
// Ordrenummer, sendt-dato og feil lagres i de samme feltene som for Tripletex
// (TripletexOrdreNummer osv.), så sidene viser det likt. PowerOfficeOrdreId sier
// at ordren er sendt til PowerOffice.
public sealed class PowerOfficeSyncService(ApplicationDbContext db, PowerOfficeService po)
{
    // Linjer uten egen varekode går på denne varen i Go, med teksten fra portalen.
    public const string DiverseKode = "FK-DIV";

    public static string OrdreReferanse(int arbeidsordreId) => $"fk-ao-{arbeidsordreId}";
    public static string AkontoReferanse(int akontoId) => $"fk-akonto-{akontoId}";
    public static string KundeReferanse(int kundeId) => $"fk-kunde-{kundeId}";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Laaser = new();

    private static SemaphoreSlim Las(string nokkel) => Laaser.GetOrAdd(nokkel, _ => new SemaphoreSlim(1, 1));

    // ---------- Arbeidsordre ----------

    public async Task<(bool Ok, string? Feilmelding)> SendArbeidsordreAsync(
        int arbeidsordreId,
        TripletexOverforingsType type = TripletexOverforingsType.AlleLinjer,
        decimal? akontoBelop = null,
        string? akontoKommentar = null,
        CancellationToken ct = default,
        decimal akontoInnestaaende = 0)
    {
        if (!po.ErKonfigurert)
        {
            return (false, PowerOfficeService.IkkeSattOpp);
        }

        // Én sending om gangen per ordre, så to raske trykk ikke gir to ordre.
        var las = Las($"{db.Database.GetConnectionString()}|ao|{arbeidsordreId}");
        await las.WaitAsync(ct);
        try
        {
            return await SendArbeidsordreInternAsync(arbeidsordreId, type, akontoBelop, akontoKommentar, akontoInnestaaende, ct);
        }
        finally
        {
            las.Release();
        }
    }

    private async Task<(bool Ok, string? Feilmelding)> SendArbeidsordreInternAsync(
        int arbeidsordreId, TripletexOverforingsType type, decimal? akontoBelop, string? akontoKommentar, decimal akontoInnestaaende, CancellationToken ct)
    {
        var ordre = await db.Arbeidsordre
            .Include(a => a.Kunde)
            .Include(a => a.FullfortAvBruker)
            .Include(a => a.Prosjekt).ThenInclude(p => p!.Prosjektleder)
            .Include(a => a.Prosjekt).ThenInclude(p => p!.Kunde)
            .Include(a => a.Tilbud).ThenInclude(t => t!.Linjer).ThenInclude(l => l.Component)
            .Include(a => a.Varer).ThenInclude(v => v.Component)
            .Include(a => a.Tilbud!).ThenInclude(t => t.KodeLinjer).Include(a => a.KodeLinjer).Include(a => a.Timeregistreringer)
            .FirstOrDefaultAsync(a => a.Id == arbeidsordreId, ct);
        if (ordre is null)
        {
            return (false, "Fant ikke arbeidsordren.");
        }
        if (ordre.PowerOfficeOrdreId is not null)
        {
            return (true, null);
        }

        var kunde = ordre.Kunde ?? ordre.Prosjekt?.Kunde;
        if (kunde is null)
        {
            return await FeilAsync(ordre, "Arbeidsordren har ingen kunde satt (verken direkte eller via prosjekt).", ct);
        }

        var (kundeId, kundeFeil) = await KundeIdAsync(kunde, ct);
        if (kundeId is not { } poKundeId)
        {
            return await FeilAsync(ordre, kundeFeil ?? "Fant ikke kunden i PowerOffice.", ct);
        }

        var koder = await db.PrisKoder.AsNoTracking().ToListAsync(ct);
        var linjer = new List<PowerOfficeService.OrdreLinje>();
        var nyeVarer = new Dictionary<string, PowerOfficeService.VareInput>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(ordre.KommentarTilKunde)
            && !string.Equals(ordre.KommentarTilKunde.Trim(), ordre.Bestillingsnummer?.Trim(), StringComparison.Ordinal))
        {
            linjer.Add(new(ordre.KommentarTilKunde.Trim(), 0, 0, Tekst: true));
        }

        if (type == TripletexOverforingsType.Akonto)
        {
            if (akontoBelop is null or <= 0 || akontoBelop.Value - akontoInnestaaende <= 0)
            {
                return await FeilAsync(ordre, "Akonto krever et beløp større enn 0.", ct);
            }
            linjer.Add(new(OverforingBeregner.AkontoTekst(akontoKommentar, akontoBelop.Value, akontoInnestaaende), 1,
                akontoBelop.Value - akontoInnestaaende, DiverseKode));
        }
        else if (type == TripletexOverforingsType.KunSum)
        {
            var sum = ArbeidsordreOkonomiBeregner.BeregnLinjer(ordre, koder).Sum(l => l.Belop);
            linjer.Add(new(OverforingBeregner.SumTekst(ordre), 1, sum, DiverseKode));
        }
        else if (type == TripletexOverforingsType.Sluttfaktura)
        {
            var tidligere = await OverforingBeregner.TidligereAkontoerAsync(db, ordre, ct);
            var (tlinjer, tfeil) = TripletexSyncService.ByggOrdrelinjer(ordre, koder, type, null, null, 0, tidligere);
            if (tfeil is not null)
            {
                return await FeilAsync(ordre, tfeil, ct);
            }
            linjer.AddRange(tlinjer.Select(l => new PowerOfficeService.OrdreLinje(l.Beskrivelse, l.Antall, l.EnhetsprisEksMva, DiverseKode)));
        }
        else
        {
            foreach (var l in ArbeidsordreOkonomiBeregner.BeregnLinjer(ordre, koder))
            {
                if (l.Varenummer is { Length: > 0 } kode)
                {
                    // Priskodene (arbeid, kjøring, tillegg) er tjenester i Go.
                    var pris = l.Antall == 0 ? 0 : l.Belop / l.Antall;
                    var pk = koder.FirstOrDefault(k => string.Equals(k.Kode, kode, StringComparison.OrdinalIgnoreCase));
                    nyeVarer.TryAdd(kode.Trim(), new(kode.Trim(), pk?.Navn ?? l.Navn, pk?.Salgspris ?? pris, pk?.Kostpris, Tjeneste: true));
                    linjer.Add(new(l.Navn, l.Antall, pris, kode.Trim()));
                    continue;
                }

                var t = ArbeidsordreOkonomiBeregner.TripletexLinje(l);
                if (!string.IsNullOrWhiteSpace(l.Produktkode))
                {
                    var produktkode = l.Produktkode.Trim();
                    var navn = ArbeidsordreOkonomiBeregner.NavnUtenKode(l);
                    nyeVarer.TryAdd(produktkode, new(produktkode, navn, l.Listepris ?? t.Enhetspris, t.Innpris));
                    linjer.Add(new(navn, l.Antall, t.Enhetspris, produktkode, t.Innpris, t.RabattProsent));
                }
                else
                {
                    linjer.Add(new(t.Beskrivelse, l.Antall, t.Enhetspris, DiverseKode, t.Innpris, t.RabattProsent));
                }
            }
        }

        if (!linjer.Any(l => !l.Tekst))
        {
            return await FeilAsync(ordre, "Ingen ordrelinjer å sende - ordren har ingen varer eller timer.", ct);
        }

        var vareFeil = await SikreVarerAsync(linjer, nyeVarer, ct);
        if (vareFeil is not null)
        {
            return await FeilAsync(ordre, vareFeil, ct);
        }

        var (opprettet, ordreFeil) = await po.OpprettOrdreAsync(new PowerOfficeService.Ordre(
            poKundeId,
            OrdreReferanse(ordre.Id),
            string.IsNullOrWhiteSpace(ordre.Referanse) ? ArbeidsordreOkonomiBeregner.TripletexReferanse(ordre) : ordre.Referanse.Trim(),
            string.IsNullOrWhiteSpace(ordre.Bestillingsnummer)
                ? $"Arbeidsordre {ordre.Id}{(string.IsNullOrWhiteSpace(ordre.Tittel) ? "" : $" - {ordre.Tittel}")}"
                : ordre.Bestillingsnummer.Trim(),
            linjer), ct);
        if (opprettet is null)
        {
            return await FeilAsync(ordre, ordreFeil ?? "Ukjent feil fra PowerOffice.", ct);
        }

        ordre.PowerOfficeOrdreId = opprettet.Id;
        ordre.TripletexOrdreNummer = opprettet.Nummer?.ToString();
        ordre.TripletexOrdreSendtDato = DateTime.Now;
        ordre.TripletexOrdreFeil = null;
        TripletexSyncService.MerkOverfort(ordre, type,
            linjer.Where(l => !l.Tekst).Sum(l => l.Antall * l.Enhetspris * (1 - l.RabattProsent / 100m)), akontoInnestaaende);
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    private async Task<(bool, string?)> FeilAsync(Arbeidsordre ordre, string feil, CancellationToken ct)
    {
        ordre.TripletexOrdreFeil = feil;
        await db.SaveChangesAsync(ct);
        return (false, feil);
    }

    // ---------- Akonto ----------

    public async Task<(bool Ok, string? Feilmelding)> SendAkontoAsync(int akontoId, decimal belop, decimal innestaaende = 0, CancellationToken ct = default)
    {
        if (!po.ErKonfigurert)
        {
            return (false, PowerOfficeService.IkkeSattOpp);
        }

        var las = Las($"{db.Database.GetConnectionString()}|akonto|{akontoId}");
        await las.WaitAsync(ct);
        try
        {
            var akonto = await db.ProsjektAkontoer.Include(a => a.Prosjekt).ThenInclude(p => p!.Kunde)
                .FirstOrDefaultAsync(a => a.Id == akontoId, ct);
            if (akonto is null)
            {
                return (false, "Fant ikke akontoen.");
            }
            if (akonto.PowerOfficeOrdreId is not null)
            {
                return (true, null);
            }
            if (belop <= 0)
            {
                return (false, "Akontoen har ikke noe beløp.");
            }
            if (akonto.Prosjekt?.Kunde is not { } kunde)
            {
                akonto.TripletexFeil = "Prosjektet har ingen kunde. Velg kunde på prosjektet først.";
                await db.SaveChangesAsync(ct);
                return (false, akonto.TripletexFeil);
            }

            var (kundeId, kundeFeil) = await KundeIdAsync(kunde, ct);
            if (kundeId is null)
            {
                akonto.TripletexFeil = kundeFeil;
                await db.SaveChangesAsync(ct);
                return (false, kundeFeil);
            }

            var tekst = $"{akonto.Prosjekt.Navn} - Akonto {akonto.Nr} - {akonto.Milepael}";
            if (innestaaende > 0)
            {
                tekst += $" ({belop + innestaaende:N0} kr minus {innestaaende:N0} kr i innestående)";
            }
            List<PowerOfficeService.OrdreLinje> linjer = [new(tekst, 1, belop, DiverseKode)];
            var vareFeil = await SikreVarerAsync(linjer, [], ct);
            if (vareFeil is not null)
            {
                akonto.TripletexFeil = vareFeil;
                await db.SaveChangesAsync(ct);
                return (false, vareFeil);
            }

            var referanse = Tom(akonto.Prosjekt.Kontaktperson) ?? Tom(kunde.Kontaktperson);
            var (opprettet, feil) = await po.OpprettOrdreAsync(new PowerOfficeService.Ordre(
                kundeId.Value, AkontoReferanse(akonto.Id), referanse, $"Akonto {akonto.Nr} - {akonto.Prosjekt.Navn}", linjer), ct);
            if (opprettet is null)
            {
                akonto.TripletexFeil = feil;
                await db.SaveChangesAsync(ct);
                return (false, feil);
            }

            akonto.PowerOfficeOrdreId = opprettet.Id;
            akonto.TripletexOrdreNummer = opprettet.Nummer?.ToString();
            akonto.TripletexFeil = null;
            akonto.Status = AkontoStatus.Sendt;
            akonto.SendtDato = DateTime.Now;
            akonto.SendtBelop = belop;
            akonto.SendtInnestaaende = innestaaende > 0 ? innestaaende : null;
            await db.SaveChangesAsync(ct);
            return (true, null);
        }
        finally
        {
            las.Release();
        }
    }

    // ---------- Varer ----------

    // Sørger for at alle varekodene på linjene finnes i Go. Diverse-varen lages
    // første gang den trengs.
    private async Task<string?> SikreVarerAsync(List<PowerOfficeService.OrdreLinje> linjer,
        Dictionary<string, PowerOfficeService.VareInput> nye, CancellationToken ct)
    {
        var koder = linjer.Where(l => !l.Tekst && !string.IsNullOrWhiteSpace(l.Varekode)).Select(l => l.Varekode!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (koder.Count == 0)
        {
            return null;
        }

        var (finnes, feil) = await po.HentVarerAsync(koder, ct);
        if (feil is not null)
        {
            return feil;
        }

        var har = finnes.Select(v => v.Kode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var kode in koder.Where(k => !har.Contains(k)))
        {
            var input = nye.TryGetValue(kode, out var v)
                ? v
                : new PowerOfficeService.VareInput(kode, kode == DiverseKode ? "Diverse fra Full Kontroll" : kode, null, null, kode == DiverseKode);
            var (_, opprettFeil) = await po.OpprettVareAsync(input, ct);
            if (opprettFeil is not null)
            {
                return opprettFeil;
            }
        }
        return null;
    }

    // ---------- Kunder ----------

    // PowerOffice sin id for kunden. Gjenbruker koblingen når den virker, ellers
    // finnes kunden på ekstern referanse eller org.nr., eller den opprettes.
    private async Task<(long? Id, string? Feil)> KundeIdAsync(Kunde kunde, CancellationToken ct)
    {
        if (kunde.PowerOfficeKundeId is { } lagret)
        {
            var (k, feil) = await po.HentKundeAsync(lagret, ct);
            if (k is not null)
            {
                return (k.Id, null);
            }
            if (feil is not null)
            {
                return (null, feil);
            }
            // Finnes ikke lenger (for eksempel byttet fra testmiljøet til produksjon).
        }

        var referanse = KundeReferanse(kunde.Id);
        var (treff, sokFeil) = await po.FinnKunderAsync(ekstern: referanse, ct: ct);
        if (sokFeil is not null)
        {
            return (null, sokFeil);
        }
        var funnet = treff.FirstOrDefault(t => !t.Arkivert) ?? treff.FirstOrDefault();

        var org = new string((kunde.OrgNr ?? "").Where(char.IsDigit).ToArray());
        if (funnet is null && org.Length == 9)
        {
            (treff, sokFeil) = await po.FinnKunderAsync(orgNr: org, ct: ct);
            if (sokFeil is not null)
            {
                return (null, sokFeil);
            }
            funnet = treff.FirstOrDefault(t => !t.Arkivert) ?? treff.FirstOrDefault();
        }

        if (funnet is null)
        {
            var (ny, opprettFeil) = await po.OpprettKundeAsync(new PowerOfficeService.KundeInput(
                kunde.Navn, kunde.OrgNr, kunde.Epost, kunde.Telefon, kunde.Adresse, kunde.Postnr, kunde.Sted, referanse), ct);
            if (ny is null)
            {
                return (null, $"Fikk ikke opprettet kunden «{kunde.Navn}» i PowerOffice: {opprettFeil}");
            }
            funnet = ny;
        }

        kunde.PowerOfficeKundeId = funnet.Id;
        kunde.PowerOfficeKundenummer = funnet.Nummer;
        await db.SaveChangesAsync(ct);
        return (funnet.Id, null);
    }

    public sealed record KundeHentResultat(int Nye, int Oppdatert, string? Feil);

    // Henter kunder som er nye eller endret i PowerOffice siden sist, og legger
    // dem inn eller oppdaterer dem i portalen. Tomme felt i Go visker ikke ut
    // det som står i portalen. Kunder som venter på å bli sendt til Tripletex
    // (gammel kobling) røres ikke.
    public async Task<KundeHentResultat> HentKunderAsync(DateTime? sidenUtc, CancellationToken ct = default)
    {
        var (kunder, feil) = await po.HentEndredeKunderAsync(sidenUtc, ct);
        if (feil is not null)
        {
            return new(0, 0, feil);
        }

        var portal = await db.Kunder.ToListAsync(ct);
        var perId = portal.Where(k => k.PowerOfficeKundeId != null).GroupBy(k => k.PowerOfficeKundeId!.Value).ToDictionary(g => g.Key, g => g.First());
        var perOrg = portal.Where(k => k.PowerOfficeKundeId == null && !string.IsNullOrWhiteSpace(k.OrgNr))
            .GroupBy(k => new string(k.OrgNr!.Where(char.IsDigit).ToArray())).ToDictionary(g => g.Key, g => g.First());

        int nye = 0, oppdatert = 0;
        foreach (var pk in kunder.Where(k => !string.IsNullOrWhiteSpace(k.Navn)))
        {
            var org = new string((pk.OrgNr ?? "").Where(char.IsDigit).ToArray());
            if (!perId.TryGetValue(pk.Id, out var k) && !(org.Length == 9 && perOrg.TryGetValue(org, out k)))
            {
                // Ekstern referanse fra oss: kunden ble laget herfra.
                k = null;
            }

            if (k is null)
            {
                if (pk.Arkivert)
                {
                    continue;
                }
                k = new Kunde
                {
                    Navn = pk.Navn,
                    OrgNr = org.Length == 9 ? org : null,
                    Epost = pk.Epost,
                    Telefon = pk.Telefon,
                    Adresse = pk.Adresse,
                    Postnr = pk.Postnr,
                    Sted = pk.Sted,
                    PowerOfficeKundeId = pk.Id,
                    PowerOfficeKundenummer = pk.Nummer
                };
                db.Kunder.Add(k);
                perId[pk.Id] = k;
                nye++;
                continue;
            }

            k.PowerOfficeKundeId = pk.Id;
            k.PowerOfficeKundenummer = pk.Nummer;
            k.Navn = pk.Navn;
            k.OrgNr = org.Length == 9 ? org : k.OrgNr;
            k.Epost = Tom(pk.Epost) ?? k.Epost;
            k.Telefon = Tom(pk.Telefon) ?? k.Telefon;
            k.Adresse = Tom(pk.Adresse) ?? k.Adresse;
            k.Postnr = Tom(pk.Postnr) ?? k.Postnr;
            k.Sted = Tom(pk.Sted) ?? k.Sted;
            oppdatert++;
        }

        await db.SaveChangesAsync(ct);
        return new(nye, oppdatert, null);
    }

    // ---------- Fakturert-status ----------

    public sealed record FakturertResultat(int ArbeidsordreFakturert, int AkontoerBetalt, string? Feil);

    // Leser tilbake fra PowerOffice hvilke salgsordre som er fakturert. Da settes
    // arbeidsordren til Fakturert, og akontoen til Betalt når fakturaen er betalt.
    public async Task<FakturertResultat> OppdaterFakturertStatusAsync(CancellationToken ct = default)
    {
        var ordre = await db.Arbeidsordre
            .Where(a => a.PowerOfficeOrdreId != null && a.Status == ArbeidsordreStatus.Ferdig && a.TripletexOrdreNummer != null)
            .ToListAsync(ct);
        var akontoer = await db.ProsjektAkontoer
            .Where(a => a.PowerOfficeOrdreId != null && a.Status == AkontoStatus.Sendt && a.TripletexOrdreNummer != null)
            .ToListAsync(ct);
        if (ordre.Count == 0 && akontoer.Count == 0)
        {
            return new(0, 0, null);
        }

        var numre = ordre.Select(a => a.TripletexOrdreNummer).Concat(akontoer.Select(a => a.TripletexOrdreNummer))
            .Select(n => long.TryParse(n, out var v) ? v : 0).Where(v => v > 0).ToList();
        var (fakturaer, feil) = await po.HentFakturaerForOrdreAsync(numre, ct);
        if (feil is not null)
        {
            return new(0, 0, feil);
        }

        var perOrdre = fakturaer.Where(f => !f.ErKreditnota && f.OrdreNummer is not null)
            .GroupBy(f => f.OrdreNummer!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.Dato).First());

        var antallAo = 0;
        foreach (var a in ordre)
        {
            if (long.TryParse(a.TripletexOrdreNummer, out var nr) && perOrdre.TryGetValue(nr, out var f))
            {
                a.Status = ArbeidsordreStatus.Fakturert;
                a.FakturertDato = f.Dato ?? DateTime.Now;
                a.FakturertAvNavn = f.Nummer is { } fnr ? $"PowerOffice, faktura {fnr}" : "PowerOffice";
                antallAo++;
            }
        }

        var antallBetalt = 0;
        foreach (var a in akontoer)
        {
            if (long.TryParse(a.TripletexOrdreNummer, out var nr) && perOrdre.TryGetValue(nr, out var f) && f.Saldo == 0)
            {
                a.Status = AkontoStatus.Betalt;
                a.BetaltDato = DateTime.Today;
                antallBetalt++;
            }
        }

        if (antallAo + antallBetalt > 0)
        {
            await db.SaveChangesAsync(ct);
        }
        return new(antallAo, antallBetalt, null);
    }

    private static string? Tom(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
