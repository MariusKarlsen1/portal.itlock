using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Ordrebekreftelser som videresendes til innkjøpsadressen (innkjop-navn@full-kontroll.no): PDF-en
/// leses, og det blir en bestilling under Innkjøp med alt fylt inn og PDF-en vedlagt. Er varene alt
/// bestilt i portalen, blir bestillingen bekreftet i stedet. Ingenting legges på lager før mottak.
/// </summary>
public class InnkjopBilagService(ApplicationDbContext db, InnkjopService innkjop, LagerService lager, DokumentTolkService tolk, ITenantContext tenant, ILogger<InnkjopBilagService> logg)
{
    public const string Prefiks = "innkjop-";

    public static string Adresse(string epostNavn) => OrganisasjonOppsett.Adresse(Prefiks + epostNavn);

    /// Organisasjonens adressenavn når e-posten er sendt til innkjøpsadressen.
    public static string? FinnNavn(IEnumerable<string> mottakere)
    {
        var slutt = "@" + OrganisasjonOppsett.EpostDomene;
        return mottakere.Select(m => m.Trim().ToLowerInvariant()).Where(m => m.StartsWith(Prefiks) && m.EndsWith(slutt))
            .Select(m => m[Prefiks.Length..^slutt.Length]).FirstOrDefault(n => n.Length > 0);
    }

    public static string UtenPrefiks(string navn) => navn.StartsWith(Prefiks, StringComparison.OrdinalIgnoreCase) ? navn[Prefiks.Length..] : navn;

    public static bool ErPdf(byte[] data) => data.AsSpan(0, Math.Min(1024, data.Length)).IndexOf("%PDF-"u8) >= 0;

    // ---------- Inn ----------

    /// Falsk når e-posten ikke har noen PDF. Da hører den hjemme i Meldinger.
    public async Task<bool> TaImotAsync(string? emailId, string? avsenderEpost, string? avsenderNavn, IEnumerable<(string Filnavn, byte[] Data)> vedlegg)
    {
        if (!string.IsNullOrEmpty(emailId) && await db.InnkjopBilag.AnyAsync(b => b.EmailId == emailId))
        {
            return true;
        }
        var pdfer = vedlegg.Where(v => ErPdf(v.Data)).ToList();
        if (pdfer.Count == 0)
        {
            return false;
        }

        var kjent = await KjentAsync(avsenderEpost);
        var nye = pdfer.Select(v => new InnkjopBilag
        {
            EmailId = emailId, Filnavn = v.Filnavn, Data = v.Data, UkjentAvsender = !kjent,
            Avsender = string.IsNullOrWhiteSpace(avsenderNavn) ? avsenderEpost : avsenderNavn
        }).ToList();
        // Lagres før lesingen, så ingenting går tapt om lesingen stopper.
        db.InnkjopBilag.AddRange(nye);
        await db.SaveChangesAsync();
        if (!kjent)
        {
            return true;
        }

        foreach (var b in nye)
        {
            await LesAsync(b);
        }
        // Salgsbetingelser og lignende som fulgte med en bekreftelse som ble lest.
        if (nye.Any(b => b.Lest is not null))
        {
            foreach (var b in nye.Where(b => b.Lest is null))
            {
                Avslutt(b, InnkjopBilagStatus.Forkastet, null);
            }
            await db.SaveChangesAsync();
        }
        return true;
    }

    /// Lastet opp i portalen, og ikke på noen bestilling fra før.
    public async Task<InnkjopBilag> FraOpplastingAsync(string filnavn, byte[] data, DokumentTolkService.TolketDokument lest, string? bruker)
    {
        var b = new InnkjopBilag { Filnavn = filnavn, Data = data, Avsender = bruker, Lest = JsonSerializer.Serialize(lest) };
        db.InnkjopBilag.Add(b);
        await db.SaveChangesAsync();
        await ProvAsync(b, lest);
        return b;
    }

    // Brukere i organisasjonen, kolleger på samme firmadomene og registrerte leverandører.
    private async Task<bool> KjentAsync(string? epost)
    {
        var e = epost?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(e) || !e.Contains('@'))
        {
            return false;
        }
        var adresser = (await db.Brukere.AsNoTracking().Where(b => b.Aktiv && b.Rolle != BrukerRolle.Kunde && b.Rolle != BrukerRolle.Driftslisens).Select(b => b.Epost).ToListAsync())
            .Concat(await db.Leverandorer.AsNoTracking().Select(l => l.Epost).ToListAsync())
            .Append(RapportProfil.Fra(tenant.Current).Epost)
            .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim().ToLowerInvariant()).ToHashSet();
        var domene = e[(e.LastIndexOf('@') + 1)..];
        return adresser.Contains(e) || (!ForesporselInn.ErFellesDomene(domene) && adresser.Any(a => a.EndsWith("@" + domene)));
    }

    // ---------- Lesing ----------

    public async Task LesAsync(InnkjopBilag b)
    {
        try
        {
            b.Feil = null;
            b.UkjentAvsender = false;
            var d = await tolk.TolkAsync(b.Data, "application/pdf", b.Filnavn, DokumentTolkService.Ordrebekreftelse, await ApneAsync(), new Dictionary<int, Component>(), simuler: false);
            if (d.Linjer.Count == 0)
            {
                b.Feil = d.Feil ?? "Fant ingen varelinjer i PDF-en.";
                await db.SaveChangesAsync();
                return;
            }
            b.Lest = JsonSerializer.Serialize(d);
            await db.SaveChangesAsync();
            await ProvAsync(b, d);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logg.LogError(ex, "Kunne ikke lese ordrebekreftelse {Id}", b.Id);
            b.Feil = "PDF-en kunne ikke leses. Prøv igjen, eller legg inn bestillingen for hånd.";
            await db.SaveChangesAsync();
        }
    }

    public static DokumentTolkService.TolketDokument? Innhold(InnkjopBilag b) =>
        b.Lest is null ? null : JsonSerializer.Deserialize<DokumentTolkService.TolketDokument>(b.Lest);

    private Task<List<Innkjopsordre>> ApneAsync() =>
        db.Innkjopsordrer.Include(o => o.Linjer).Where(o => InnkjopService.Apne.Contains(o.Status)).OrderByDescending(o => o.Nummer).Take(40).ToListAsync();

    private async Task ProvAsync(InnkjopBilag b, DokumentTolkService.TolketDokument d)
    {
        var lev = await LeverandorAsync(b, d);
        if (await FinnBestillingAsync(d, lev) is { } ordre)
        {
            await BekreftAsync(b, d, ordre);
            return;
        }
        var treff = await VarerAsync(d, lev.Id);
        if (treff.All(t => t is not null))
        {
            await OpprettAsync(b, treff.Select(t => t!.Value).ToList());
        }
    }

    // ---------- Leverandør, varer og bestilling ----------

    private static string Norm(string? s) => string.IsNullOrWhiteSpace(s) ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    // «iLOQ Oy» og «iLOQ Norge AS» er samme leverandør som «iLOQ».
    private static string Kjerne(string? navn)
    {
        var ord = (navn ?? "").Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).ToList();
        while (ord.Count > 1 && ord[^1].ToUpperInvariant() is "AS" or "A/S" or "ASA" or "OY" or "OYJ" or "AB" or "APS" or "GMBH" or "AG" or "LTD" or "LIMITED" or "BV" or "INC" or "NORGE" or "NORWAY" or "NORDIC" or "SCANDINAVIA" or "GROUP")
        {
            ord.RemoveAt(ord.Count - 1);
        }
        return Norm(string.Concat(ord));
    }

    public async Task<(int? Id, string Navn)> LeverandorAsync(InnkjopBilag b, DokumentTolkService.TolketDokument d)
    {
        var alle = await db.Leverandorer.AsNoTracking().Select(l => new { l.Id, l.Navn }).ToListAsync();
        var eget = Kjerne(tenant.Current?.Navn);
        // Ikke vi selv, og ikke den varene sendes til.
        var mottaker = Norm(d.Leveringssted);
        var firmaer = new[] { d.LeverandorNavn }.Concat(d.Firmaer ?? []).Where(f => !string.IsNullOrWhiteSpace(f) && Kjerne(f) != eget && !mottaker.Contains(Norm(f))).Select(f => f!.Trim()).ToList();
        foreach (var f in firmaer.AsEnumerable().Reverse())
        {
            if (alle.FirstOrDefault(l => Kjerne(l.Navn) == Kjerne(f)) is { } treff)
            {
                return (treff.Id, treff.Navn);
            }
        }

        // Navnet står ikke i teksten (bare som logo): leverandøren de fleste varene kjøpes fra.
        var varer = (await VarerAsync(d, null)).Where(v => v is not null).Select(v => v!.Value).ToList();
        if (varer.Count > 0)
        {
            var kilder = await innkjop.KilderAsync(await db.Components.AsNoTracking().Where(c => varer.Contains(c.Id)).ToListAsync());
            if (kilder.Values.Where(k => k.LeverandorId is not null).GroupBy(k => (k.LeverandorId, k.LeverandorNavn)).MaxBy(g => g.Count()) is { } vanligst)
            {
                return (vanligst.Key.LeverandorId, vanligst.Key.LeverandorNavn);
            }
        }
        return (null, firmaer.GroupBy(f => f).MaxBy(g => g.Count())?.Key ?? "Ukjent leverandør");
    }

    /// Varen i registeret for hver linje, eller null når den må velges. Ser på varenummer, EAN,
    /// leverandørens varenummer og det som er valgt for samme varenummer før.
    public async Task<List<int?>> VarerAsync(DokumentTolkService.TolketDokument d, int? leverandorId)
    {
        var koder = (await db.Components.AsNoTracking().Where(c => c.Aktiv && (c.Produktkode != null || c.Gtin != null)).Select(c => new { c.Id, c.Produktkode, c.Gtin }).ToListAsync())
            .SelectMany(c => new[] { (Kode: Norm(c.Produktkode), c.Id), (Kode: Norm(c.Gtin), c.Id) }).Where(x => x.Kode.Length > 0).ToLookup(x => x.Kode, x => x.Id);
        var hos = (await db.ComponentLeverandorer.AsNoTracking().Where(l => l.Varenummer != null && l.Component!.Aktiv).Select(l => new { l.ComponentId, l.LeverandorId, l.Varenummer }).ToListAsync())
            .ToLookup(l => Norm(l.Varenummer));
        var tidligere = leverandorId is null ? null : (await db.InnkjopsordreLinjer.AsNoTracking()
                .Where(l => l.Varenummer != null && l.Innkjopsordre!.LeverandorId == leverandorId && l.Component!.Aktiv).OrderByDescending(l => l.Id).Select(l => new { l.ComponentId, l.Varenummer }).ToListAsync())
            .ToLookup(l => Norm(l.Varenummer));
        return d.Linjer.Select(l =>
        {
            var nr = Norm(l.Varenummer);
            if (nr.Length == 0)
            {
                return (int?)null;
            }
            var egne = hos[nr].Where(x => x.LeverandorId == leverandorId).Select(x => x.ComponentId).Distinct().ToList();
            if (egne.Count == 1)
            {
                return egne[0];
            }
            if (tidligere?[nr].FirstOrDefault() is { } valgtFor)
            {
                return valgtFor.ComponentId;
            }
            // Korte numre kan bety ulike ting hos ulike leverandører.
            var alle = koder[nr].Concat(hos[nr].Select(x => x.ComponentId)).Distinct().ToList();
            return alle.Count == 1 && nr.Length >= 4 ? alle[0] : null;
        }).ToList();
    }

    private async Task<Innkjopsordre?> FinnBestillingAsync(DokumentTolkService.TolketDokument d, (int? Id, string Navn) lev)
    {
        var fra = DateTime.Today.AddYears(-1);
        var ordrer = await db.Innkjopsordrer.Include(o => o.Linjer)
            .Where(o => o.Status != InnkjopStatus.Kansellert && o.Opprettet >= fra).OrderByDescending(o => o.Nummer).ToListAsync();
        bool Samme(Innkjopsordre o) => lev.Id is { } id && o.LeverandorId == id || Kjerne(o.LeverandorNavn) == Kjerne(lev.Navn);
        if (Norm(d.LeverandorOrdrenr) is { Length: > 0 } nr && ordrer.FirstOrDefault(o => Samme(o) && Norm(o.LeverandorOrdrenr) == nr) is { } kjent)
        {
            return kjent;
        }
        if (Norm(d.VarOrdrenummer) is { Length: > 2 } io && ordrer.FirstOrDefault(o => Norm(o.Visningsnummer) == io && Samme(o)) is { } direkte)
        {
            return direkte;
        }
        // Uten nummer må alle varer og antall være like, og bare én bestilling kan passe.
        var varer = await VarerAsync(d, lev.Id);
        if (varer.Any(v => v is null))
        {
            return null;
        }
        static string Nokkel(IEnumerable<(int Id, int Antall)> l) => string.Join(";", l.GroupBy(x => x.Id).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Sum(x => x.Antall)}"));
        var min = Nokkel(varer.Zip(d.Linjer, (v, l) => (v!.Value, l.Antall ?? 0)));
        var like = ordrer.Where(o => o.Status == InnkjopStatus.Sendt && string.IsNullOrWhiteSpace(o.LeverandorOrdrenr) && Samme(o) && Nokkel(o.Linjer.Select(l => (l.ComponentId, l.Antall))) == min).ToList();
        return like.Count == 1 ? like[0] : null;
    }

    // ---------- Bestillingen ----------

    // Fyller bekreftet antall, pris og levering fra dokumentet inn på bestillingen.
    public static int FyllInn(Innkjopsordre o, DokumentTolkService.TolketDokument d, List<DokumentTolkService.Kobling> koblinger)
    {
        o.LeverandorOrdrenr = d.LeverandorOrdrenr ?? o.LeverandorOrdrenr;
        o.Gebyr = d.Gebyr ?? o.Gebyr;
        o.GebyrTekst = d.GebyrTekst ?? o.GebyrTekst;
        var fylt = 0;
        foreach (var k in koblinger.Where(k => k.Linje is not null))
        {
            var l = k.Linje!;
            l.BekreftetAntall = k.Dokument.Antall ?? l.Antall;
            l.BekreftetPris = k.Dokument.Enhetspris ?? l.Pris;
            l.BekreftetLevering = k.Dokument.Leveringsdato ?? d.Leveringsdato ?? l.BekreftetLevering;
            fylt++;
        }
        return fylt;
    }

    private async Task BekreftAsync(InnkjopBilag b, DokumentTolkService.TolketDokument d, Innkjopsordre o)
    {
        LeggVed(b, o);
        if (o.Status is InnkjopStatus.Utkast)
        {
            InnkjopService.MarkerSendt(o, null);
        }
        if (o.Status is InnkjopStatus.Sendt or InnkjopStatus.Bekreftet or InnkjopStatus.Avvik)
        {
            var ider = o.Linjer.Select(l => l.ComponentId).ToList();
            var koblinger = DokumentTolkService.Koble(o, d, await db.Components.AsNoTracking().Where(c => ider.Contains(c.Id)).ToDictionaryAsync(c => c.Id));
            FyllInn(o, d, koblinger);
            await innkjop.RegistrerBekreftelseAsync(o, b.Avsender);
            var ekstra = koblinger.Where(k => k.Linje is null).Select(k => $"{k.Dokument.Antall} × {k.Dokument.Beskrivelse ?? k.Dokument.Varenummer}").ToList();
            if (ekstra.Count > 0)
            {
                o.Status = InnkjopStatus.Avvik;
                o.HaddeAvvik = true;
                o.AvvikKommentar = "Står i bekreftelsen, men ikke på bestillingen: " + string.Join(", ", ekstra);
            }
        }
        Avslutt(b, InnkjopBilagStatus.Ferdig, o.Id);
        await db.SaveChangesAsync();
    }

    /// Oppretter bestillingen. «varer» har én vare per linje i dokumentet.
    public async Task<Innkjopsordre> OpprettAsync(InnkjopBilag b, IReadOnlyList<int> varer, int? leverandorId = null, int? lagerId = null)
    {
        var d = Innhold(b) ?? throw new InvalidOperationException("Bekreftelsen er ikke lest.");
        var lev = await LeverandorAsync(b, d);
        var levKort = (leverandorId ?? lev.Id) is { } id ? await db.Leverandorer.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id) : null;
        lev = levKort is null ? lev : (levKort.Id, levKort.Navn);
        var register = await db.Components.AsNoTracking().Where(c => varer.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var o = new Innkjopsordre
        {
            Nummer = (await db.Innkjopsordrer.MaxAsync(x => (int?)x.Nummer) ?? 1000) + 1,
            LeverandorId = lev.Id, LeverandorNavn = lev.Navn, LeverandorEpost = levKort?.Epost, LagerId = lagerId ?? await LagerIdAsync(d),
            Status = InnkjopStatus.Bekreftet, OpprettetAv = b.Avsender, Sendt = d.Dato ?? b.Mottatt, BekreftetDato = d.Dato ?? b.Mottatt, BekreftetAv = b.Avsender,
            LeverandorOrdrenr = d.LeverandorOrdrenr, VarReferanse = d.Referanse, ProsjektId = await ProsjektAsync(d.Referanse), Gebyr = d.Gebyr, GebyrTekst = d.GebyrTekst
        };
        foreach (var (l, vareId) in d.Linjer.Zip(varer).Where(x => x.First.Antall > 0))
        {
            var vare = register[vareId];
            o.Linjer.Add(new InnkjopsordreLinje
            {
                ComponentId = vareId, Navn = vare.Navn, Varenummer = l.Varenummer ?? vare.Produktkode, Enhet = vare.Enhet, Antall = l.Antall!.Value, Pris = l.Enhetspris ?? vare.PrisNetto ?? 0m,
                BekreftetAntall = l.Antall, BekreftetPris = l.Enhetspris, BekreftetLevering = l.Leveringsdato ?? d.Leveringsdato
            });
        }
        db.Innkjopsordrer.Add(o);
        await db.SaveChangesAsync();
        LeggVed(b, o);
        Avslutt(b, InnkjopBilagStatus.Ferdig, o.Id);
        await db.SaveChangesAsync();
        return o;
    }

    // Flere avdelinger: lageret med stedsnavnet i leveringsadressen eller merkingen («Mandal»),
    // ellers det første. Kan byttes på bestillingen helt til varene er mottatt.
    public async Task<int> LagerIdAsync(DokumentTolkService.TolketDokument d)
    {
        var lagre = await db.Lagre.AsNoTracking().Where(l => l.Aktiv && l.Type == LagerType.Hovedlager).Select(l => new { l.Id, l.Navn }).ToListAsync();
        foreach (var tekst in new[] { d.Leveringssted, d.Referanse }.Select(Norm).Where(t => t.Length > 0))
        {
            var treff = lagre.Where(l => l.Navn.Split([' ', '-', ',', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Norm)
                .Any(o => o.Length >= 4 && o is not ("LAGER" or "HOVEDLAGER" or "AVDELING" or "BUTIKK" or "VERKSTED") && tekst.Contains(o))).ToList();
            if (lagre.Count > 1 && treff.Count == 1)
            {
                return treff[0].Id;
            }
        }
        return (await lager.HovedlagerAsync()).Id;
    }

    // Prosjektet settes bare når merkingen passer med nøyaktig ett.
    private async Task<int?> ProsjektAsync(string? referanse)
    {
        var r = Norm(referanse);
        if (r.Length < 4)
        {
            return null;
        }
        var treff = (await db.Prosjekter.AsNoTracking().Where(p => p.Status == null || (p.Status != ProsjektStatus.Avsluttet && p.Status != ProsjektStatus.TilbudAvslatt)).Select(p => new { p.Id, p.Navn }).ToListAsync())
            .Where(p => Norm(p.Navn) is { Length: >= 4 } n && (n.Contains(r) || r.Contains(n))).ToList();
        return treff.Count == 1 ? treff[0].Id : null;
    }

    public async Task<Component> NyVareAsync(DokumentTolkService.TolketLinje l, string navn, (int? Id, string Navn) lev)
    {
        var c = new Component { Navn = navn.Trim(), Produktkode = l.Varenummer, PrisNetto = l.Enhetspris, Leverandor = lev.Id is null ? null : lev.Navn, Enhet = "stk", Aktiv = true };
        if (lev.Id is { } id)
        {
            c.Leverandorer.Add(new ComponentLeverandor { LeverandorId = id, Varenummer = l.Varenummer, Navn = l.Beskrivelse, PrisNetto = l.Enhetspris, ErStandard = true });
        }
        db.Components.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    public async Task ForkastAsync(InnkjopBilag b)
    {
        Avslutt(b, InnkjopBilagStatus.Forkastet, null);
        await db.SaveChangesAsync();
    }

    private void LeggVed(InnkjopBilag b, Innkjopsordre o)
    {
        db.InnkjopsordreFiler.Add(new InnkjopsordreFil { InnkjopsordreId = o.Id, Filnavn = b.Filnavn, ContentType = "application/pdf", Data = b.Data, Type = DokumentTolkService.Ordrebekreftelse });
        o.ObFilnavn = b.Filnavn;
    }

    // Filen ligger på bestillingen nå, så den lagres ikke to ganger.
    private static void Avslutt(InnkjopBilag b, InnkjopBilagStatus status, int? ordreId) => (b.Status, b.InnkjopsordreId, b.Data) = (status, ordreId, []);
}
