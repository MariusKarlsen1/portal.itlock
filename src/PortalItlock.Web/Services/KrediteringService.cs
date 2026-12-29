using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Krediterer en fakturert ordre (hele eller deler), legger varene tilbake på
// lager, og kopierer en ordre til samme eller en annen kunde.
//  - Hele: kreditnotaen lages direkte i Tripletex.
//  - Deler: Tripletex får en minusordre, og kreditnotaen lages av den der.
//  - Uten Tripletex: krediteringen registreres bare i portalen.
public class KrediteringService(ApplicationDbContext db, LagerService lager)
{
    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");
    // Én kreditering om gangen, så to åpne faner ikke krediterer det samme.
    private static readonly SemaphoreSlim Sperre = new(1, 1);

    public sealed record Linje(string Nokkel, string Navn, int? ComponentId, decimal Antall, decimal Rest, decimal Pris, bool KanLager, bool LagerForslag)
    {
        public decimal Sum(decimal antall) => Math.Round(antall * Pris, 2);
    }

    public sealed record Grunnlag(string Kunde, string? Epost, List<Linje> Linjer, bool HarKreditering,
        bool IOkonomisystem, TripletexService.OrdreFaktura? Faktura, string? FakturaFeil)
    {
        // Det hele krediteringen utgjør: fakturaens beløp når den er funnet.
        public decimal HeleSum => Faktura?.BelopEks ?? Linjer.Sum(l => l.Sum(l.Rest));
    }

    public sealed record Valg(bool Hele, Dictionary<string, decimal> Antall, HashSet<string> TilLager, int? LagerId,
        DateTime Dato, string? Epost, string? Kommentar, bool BareRegistrer, int? BrukerId, string? BrukerNavn);

    public sealed record Resultat(bool Ok, string Melding);

    private Task<Arbeidsordre?> OrdreAsync(int id) => db.Arbeidsordre.AsNoTracking()
        .Include(a => a.Kunde)
        .Include(a => a.Prosjekt).ThenInclude(p => p!.Kunde)
        .Include(a => a.Prosjekt).ThenInclude(p => p!.Prosjektleder)
        .Include(a => a.Tilbud!).ThenInclude(t => t.Linjer).ThenInclude(l => l.Component)
        .Include(a => a.Tilbud!).ThenInclude(t => t.KodeLinjer)
        .Include(a => a.EkstraTilbud).ThenInclude(x => x.Tilbud!).ThenInclude(t => t.Linjer).ThenInclude(l => l.Component)
        .Include(a => a.EkstraTilbud).ThenInclude(x => x.Tilbud!).ThenInclude(t => t.KodeLinjer)
        .Include(a => a.Varer).ThenInclude(v => v.Component)
        .Include(a => a.KodeLinjer)
        .Include(a => a.Timeregistreringer)
        .Include(a => a.Krediteringer).ThenInclude(k => k.Linjer)
        .AsSplitQuery()
        .FirstOrDefaultAsync(a => a.Id == id);

    private static string NokkelFor(int? componentId, string navn, decimal pris) =>
        $"{componentId}|{navn.Trim()}|{Math.Round(pris, 2).ToString("0.00", CultureInfo.InvariantCulture)}";

    // Linjene som kan krediteres, med det som gjenstår. På akonto og sluttfaktura
    // er beløpet et annet enn summen av linjene: da er beløpet én linje, og
    // varene følger med uten pris, bare for å legges tilbake på lager.
    public static List<Linje> LinjerFor(Arbeidsordre ordre, IReadOnlyList<PrisKode> koder, bool harLager, IReadOnlyDictionary<int, int> forbrukt)
    {
        var alle = ArbeidsordreOkonomiBeregner.BeregnLinjer(ordre, koder).Where(l => l.Antall != 0).ToList();
        var sum = alle.Sum(l => l.Belop);
        var egetBelop = ordre.OverfortBelop is { } ob && Math.Abs(ob - sum) > 1;
        var lagervarer = ordre.Varer.Select(v => v.Component).Concat(ordre.Tilbud?.Linjer.Select(l => l.Component) ?? [])
            .Where(c => c is { ILagerstyring: true }).Select(c => c!.Id).ToHashSet();

        var linjer = new List<(string Nokkel, string Navn, int? Vare, decimal Antall, decimal Pris)>();
        if (egetBelop)
        {
            var navn = ordre.OverfortSomAkonto ? "Akonto" : "Fakturert beløp";
            linjer.Add((NokkelFor(null, navn, ordre.OverfortBelop!.Value), navn, null, 1, ordre.OverfortBelop.Value));
        }
        linjer.AddRange(alle
            .Where(l => !egetBelop || (l.ComponentId is { } c && harLager && lagervarer.Contains(c) && l.Antall > 0))
            .Select(l => (l.Navn, l.ComponentId, l.Antall, Pris: egetBelop ? 0m : l.Belop / l.Antall))
            .GroupBy(l => NokkelFor(l.ComponentId, l.Navn, l.Pris))
            .Select(g => (g.Key, g.First().Navn, g.First().ComponentId, g.Sum(x => x.Antall), g.First().Pris)));

        var kreditert = ordre.Krediteringer.SelectMany(k => k.Linjer)
            .GroupBy(l => l.Nokkel).ToDictionary(g => g.Key, g => g.Sum(l => l.Antall));
        var helt = ordre.Krediteringer.Any(k => k.ErHelt);
        return linjer.Where(l => l.Antall != 0).Select(l =>
        {
            var rest = helt ? 0 : l.Antall - kreditert.GetValueOrDefault(l.Nokkel);
            if (l.Antall > 0 ? rest < 0 : rest > 0)
            {
                rest = 0;
            }
            var kanLager = harLager && l.Vare is { } v && lagervarer.Contains(v) && l.Antall > 0 && l.Antall == Math.Truncate(l.Antall);
            return new Linje(l.Nokkel, l.Navn, l.Vare, l.Antall, rest, l.Pris, kanLager,
                kanLager && forbrukt.GetValueOrDefault(l.Vare!.Value) > 0);
        }).ToList();
    }

    public async Task<Grunnlag?> HentAsync(int ordreId, bool harLager, TripletexService? tripletex, CancellationToken ct = default)
    {
        if (harLager)
        {
            // Varene må være trukket fra lageret før de kan legges tilbake.
            await new PlukkService(db, lager).SynkForbrukAsync(ordreId);
        }
        var ordre = await OrdreAsync(ordreId);
        return ordre is null ? null : await ByggAsync(ordre, harLager, tripletex, ct);
    }

    private async Task<Grunnlag> ByggAsync(Arbeidsordre ordre, bool harLager, TripletexService? tripletex, CancellationToken ct)
    {
        var koder = await db.PrisKoder.AsNoTracking().ToListAsync(ct);
        // Det som er trukket fra lager på ordren, og ikke lagt tilbake.
        var forbrukt = (await db.LagerBevegelser.AsNoTracking()
                .Where(b => b.ArbeidsordreId == ordre.Id && (b.Type == LagerBevegelseType.Forbruk || b.Type == LagerBevegelseType.Retur))
                .Select(b => new { b.ComponentId, b.Antall }).ToListAsync(ct))
            .GroupBy(b => b.ComponentId).ToDictionary(g => g.Key, g => -g.Sum(b => b.Antall));

        TripletexService.OrdreFaktura? faktura = null;
        string? feil = null;
        var iSystem = tripletex is not null && ordre.TripletexOrdreId is not null;
        if (iSystem)
        {
            var fra = (ordre.TripletexOrdreSendtDato ?? ordre.FakturertDato ?? DateTime.Today).Date;
            if (ordre.FakturertDato is { } f && f.Date < fra)
            {
                fra = f.Date;
            }
            (faktura, feil) = await tripletex!.HentFakturaForOrdreAsync(ordre.TripletexOrdreId!.Value, fra.AddDays(-30), ct);
        }

        var kunde = ordre.Kunde ?? ordre.Prosjekt?.Kunde;
        return new Grunnlag(kunde?.Navn ?? "Ingen kunde", kunde?.Epost, LinjerFor(ordre, koder, harLager, forbrukt),
            ordre.Krediteringer.Count > 0, iSystem, faktura, feil);
    }

    public async Task<Resultat> KrediterAsync(int ordreId, Valg valg, bool harLager, TripletexService? tripletex, CancellationToken ct = default)
    {
        await Sperre.WaitAsync(ct);
        try
        {
            return await UtforAsync(ordreId, valg, harLager, tripletex, ct);
        }
        finally
        {
            Sperre.Release();
        }
    }

    private async Task<Resultat> UtforAsync(int ordreId, Valg valg, bool harLager, TripletexService? tripletex, CancellationToken ct)
    {
        var ordre = await OrdreAsync(ordreId);
        if (ordre is null)
        {
            return new(false, "Fant ikke ordren.");
        }
        if (ordre.Status != ArbeidsordreStatus.Fakturert)
        {
            return new(false, "Bare fakturerte ordrer kan krediteres.");
        }
        if (ordre.Krediteringer.Any(k => k.ErHelt))
        {
            return new(false, "Hele ordren er allerede kreditert.");
        }
        if (valg.Hele && ordre.Krediteringer.Count > 0)
        {
            return new(false, "Deler av ordren er allerede kreditert. Velg «Deler av den» for resten.");
        }

        var g = await ByggAsync(ordre, harLager, valg.BareRegistrer ? null : tripletex, ct);
        var linjer = g.Linjer
            .Select(l => (Linje: l, Antall: valg.Hele ? l.Rest : Begrens(valg.Antall.GetValueOrDefault(l.Nokkel), l.Rest)))
            .Where(x => x.Antall != 0)
            .ToList();
        if (linjer.Count == 0)
        {
            return new(false, "Velg minst én linje som skal krediteres.");
        }
        var belop = valg.Hele ? g.HeleSum : linjer.Sum(x => x.Linje.Sum(x.Antall));
        if (belop <= 0)
        {
            return new(false, "Beløpet må være større enn 0.");
        }
        var tilLager = linjer.Where(x => x.Linje.KanLager && x.Antall > 0 && valg.TilLager.Contains(x.Linje.Nokkel)).ToList();
        if (tilLager.Any(x => x.Antall != Math.Truncate(x.Antall)))
        {
            return new(false, "Varer som legges på lager, må ha et helt antall.");
        }
        if (tilLager.Count > 0 && (valg.LagerId is not { } lid || !await db.Set<Lager>().AnyAsync(l => l.Id == lid && l.Aktiv, ct)))
        {
            return new(false, "Velg hvilket lager varene skal tilbake på.");
        }

        var k = new OrdreKreditering
        {
            ArbeidsordreId = ordreId,
            Dato = valg.Dato.Date,
            OpprettetAvNavn = valg.BrukerNavn,
            Belop = Math.Round(belop, 2),
            ErHelt = valg.Hele || g.Linjer.All(l => l.Pris == 0 || linjer.Where(x => x.Linje.Nokkel == l.Nokkel).Sum(x => x.Antall) == l.Rest),
            FakturaNummer = g.Faktura?.Nummer?.ToString(CultureInfo.InvariantCulture),
            Kommentar = Tom(valg.Kommentar),
            VarerTilLager = (int)tilLager.Sum(x => x.Antall),
            Linjer = linjer.Select(x => new OrdreKrediteringLinje
            {
                Nokkel = x.Linje.Nokkel, Navn = x.Linje.Navn, ComponentId = x.Linje.ComponentId, Antall = x.Antall, Pris = x.Linje.Pris
            }).ToList()
        };

        // Økonomisystemet først: feiler det der, skal ingenting endres her.
        var melding = "Krediteringen er registrert.";
        if (g.IOkonomisystem && valg.Hele)
        {
            if (g.Faktura is null)
            {
                return new(false, g.FakturaFeil ?? "Fant ikke fakturaen i Tripletex. Sjekk at ordren er fakturert der.");
            }
            if (g.Faktura.ErKreditert)
            {
                melding = $"Faktura {g.Faktura.Nummer} var allerede kreditert i Tripletex. Den er nå registrert her også.";
            }
            else
            {
                var epost = Tom(valg.Epost);
                var (nummer, feil) = await tripletex!.OpprettKreditnotaAsync(g.Faktura.Id, valg.Dato, k.Kommentar, epost, ct);
                if (feil is not null)
                {
                    return new(false, feil);
                }
                k.KreditnotaNummer = nummer?.ToString(CultureInfo.InvariantCulture);
                k.SendtTil = epost;
                melding = $"Kreditnota {k.KreditnotaNummer} er laget i Tripletex{(epost is null ? "" : $" og sendt til {epost}")}.";
            }
        }
        else if (g.IOkonomisystem)
        {
            var (nummer, feil) = await new TripletexSyncService(db, tripletex!).SendMinusordreAsync(ordre,
                linjer.Where(x => x.Linje.Pris != 0)
                    .Select(x => new TripletexService.OrdreLinjeInput(x.Linje.Navn, -x.Antall, x.Linje.Pris, Varenummer(ordre, x.Linje))).ToList(),
                k.FakturaNummer, k.Kommentar, ct);
            if (feil is not null)
            {
                return new(false, feil);
            }
            k.MinusordreNummer = nummer;
            melding = $"Minusordre {nummer} er sendt til Tripletex. Fakturer den der"
                + (k.FakturaNummer is null ? "." : $", og velg faktura {k.FakturaNummer}.");
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(CancellationToken.None);
            db.OrdreKrediteringer.Add(k);
            await db.SaveChangesAsync(CancellationToken.None);
            foreach (var x in tilLager)
            {
                await lager.RegistrerAsync(x.Linje.ComponentId!.Value, valg.LagerId!.Value, (int)x.Antall, LagerBevegelseType.Retur,
                    $"Kreditert: {ordre.Tittel}", valg.BrukerId, valg.BrukerNavn, prosjektId: ordre.ProsjektId, arbeidsordreId: ordre.Id);
            }
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Siden deler databasekoblingen: ta bort bare det som ikke ble lagret.
            db.Arbeidsordre.Local.FirstOrDefault(a => a.Id == ordreId)?.Krediteringer.Remove(k);
            foreach (var e in db.ChangeTracker.Entries()
                .Where(e => e.Entity is OrdreKreditering or OrdreKrediteringLinje or LagerBevegelse && (e.State == EntityState.Added || e.Entity == k || k.Linjer.Contains(e.Entity)))
                .ToList())
            {
                e.State = EntityState.Detached;
            }
            return new(false, g.IOkonomisystem
                ? $"{melding} Men det ble ikke lagret i portalen ({ex.Message}). Huk av «Er allerede kreditert i Tripletex» og prøv igjen."
                : $"Krediteringen ble ikke lagret: {ex.Message}");
        }

        return new(true, melding + (k.VarerTilLager > 0 ? $" {k.VarerTilLager} stk er lagt tilbake på lager." : ""));
    }

    // Kreditert antall holdes mellom 0 og det som gjenstår (fradragslinjer er negative).
    public static decimal Begrens(decimal antall, decimal rest) =>
        rest >= 0 ? Math.Clamp(antall, 0, rest) : Math.Clamp(antall, rest, 0);

    private static string? Varenummer(Arbeidsordre ordre, Linje l) => l.ComponentId is not { } id ? null
        : Tom(ordre.Varer.Select(v => v.Component).Concat(ordre.Tilbud?.Linjer.Select(x => x.Component) ?? [])
            .FirstOrDefault(c => c?.Id == id)?.Produktkode);

    private static string? Tom(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------- Kopier ordre ----------

    // Ny ordre med samme varer, arbeid og priser. Alt legges rett på ordren, så
    // den kan gå til en annen kunde enn tilbudet var til. Timer, bilder,
    // sjekkliste og sluttrapport blir ikke med.
    public async Task<(int? Id, string? Feil)> KopierAsync(int ordreId, int kundeId)
    {
        var o = await OrdreAsync(ordreId);
        var kunde = await db.Kunder.FirstOrDefaultAsync(k => k.Id == kundeId);
        if (o is null || kunde is null)
        {
            return (null, o is null ? "Fant ikke ordren." : "Velg en kunde.");
        }
        var samme = (o.KundeId ?? o.Prosjekt?.KundeId) == kundeId;
        var koder = await db.PrisKoder.AsNoTracking().ToListAsync();

        var ny = new Arbeidsordre
        {
            Tittel = o.Tittel,
            Beskrivelse = o.Beskrivelse,
            KundeId = kundeId,
            ProsjektId = samme ? o.ProsjektId : null,
            Type = o.Type,
            Prioritet = o.Prioritet,
            EstimerteTimer = o.EstimerteTimer,
            Timepris = o.Timepris,
            KostprisTime = o.KostprisTime,
            ErDirekte = true,
            ErDirektesalg = o.ErDirektesalg,
            UtenSjekkliste = o.UtenSjekkliste,
            UtenSluttrapport = o.UtenSluttrapport,
            KopiertFraId = o.Id,
            Adresse = samme ? o.Adresse : Tom(kunde.Adresse),
            Postnr = samme ? o.Postnr : Tom(kunde.Postnr),
            Sted = samme ? o.Sted : Tom(kunde.Sted),
            Kontaktperson = samme ? o.Kontaktperson : null,
            Bestillingsnummer = samme ? o.Bestillingsnummer : null,
            Referanse = samme ? o.Referanse : null,
            KommentarTilKunde = samme ? o.KommentarTilKunde : null
        };

        ny.TekstlinjerJson = o.TekstlinjerJson;
        foreach (var v in o.Varer.OrderBy(v => v.Id))
        {
            ny.Varer.Add(new ArbeidsordreVare
            {
                ComponentId = v.ComponentId, Navn = v.Navn, Antall = v.Antall, Kostpris = v.Kostpris,
                Utpris = v.Utpris, Listepris = v.Listepris, RabattProsent = v.RabattProsent, LagtTilDato = DateTime.Now, Rekkefolge = v.Rekkefolge
            });
        }

        // Det som ikke er varer på ordren: tilbudene og arbeidet.
        o.Varer = [];
        var linjer = ArbeidsordreOkonomiBeregner.BeregnLinjer(o, koder)
            .Concat(o.EkstraTilbud.Where(x => x.Tilbud is not null && x.TilbudId != o.TilbudId)
                .SelectMany(x => ArbeidsordreOkonomiBeregner.BeregnLinjer(new Arbeidsordre { Tittel = "", Tilbud = x.Tilbud }, koder)));
        foreach (var l in linjer.Where(l => l.Antall != 0))
        {
            // Antall på en vare er et helt tall. Timer (2,5) blir én linje med summen.
            var pris = Math.Round(l.Belop / l.Antall, 2);
            var hele = l.Antall == Math.Truncate(l.Antall) && pris * l.Antall == l.Belop;
            ny.Varer.Add(new ArbeidsordreVare
            {
                ComponentId = l.ComponentId,
                Navn = hele ? l.Navn : $"{l.Navn} ({l.Antall.ToString("0.##", Kultur)})",
                Antall = hele ? (int)l.Antall : 1,
                Utpris = hele ? pris : l.Belop,
                Kostpris = hele ? l.Innpris ?? 0 : Math.Round((l.Innpris ?? 0) * l.Antall, 2),
                LagtTilDato = DateTime.Now
            });
        }

        db.Arbeidsordre.Add(ny);
        await db.SaveChangesAsync();
        return (ny.Id, null);
    }
}
