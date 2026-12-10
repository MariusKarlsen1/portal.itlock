using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

public class TripletexOrdreCsvService(ApplicationDbContext db)
{
    // itlock bruker 25% mva på alt (samme sats som TilbudPdfService), som i Tripletex' importformat
    // tilsvarer kode "3". Sjekk MVA-kodeoversikten i Tripletex hvis dette ikke stemmer for din bedrift.
    private const string MvaKode25Prosent = "3";

    public async Task<(byte[]? Data, string? Feil)> GenerateAsync(int tilbudId)
    {
        var tilbud = await db.Tilbud
            .Include(t => t.Prosjekt).ThenInclude(p => p!.Kunde)
            .Include(t => t.Linjer)
            .FirstOrDefaultAsync(t => t.Id == tilbudId);

        if (tilbud is null)
        {
            return (null, "Fant ikke tilbudet.");
        }

        var kunde = tilbud.Prosjekt?.Kunde;
        if (kunde is null)
        {
            return (null, "Tilbudet må være koblet til et prosjekt med kunde for å kunne eksporteres.");
        }

        if (string.IsNullOrWhiteSpace(kunde.TripletexKundenummer))
        {
            return (null, $"Kunden \"{kunde.Navn}\" mangler Tripletex kundenummer. Legg det inn under Kunder først.");
        }

        var linjer = tilbud.Linjer
            .Where(l => l.LevertAv == LevertAv.F)
            .OrderBy(l => l.Rekkefolge)
            .ToList();

        var minutter = linjer.Sum(l => (l.MontasjeMinutter ?? 0) * l.Antall);
        var arbeidstidTimer = tilbud.EstimertTimerOverride ?? (minutter / 60m);
        var kalkulertMontasjekost = Math.Round(tilbud.Timepris * arbeidstidTimer, 2);
        var montasjekost = tilbud.Montasjekost ?? kalkulertMontasjekost;

        if (linjer.Count == 0 && montasjekost <= 0)
        {
            return (null, "Tilbudet har ingen varer eller montasjekost levert av itlock å eksportere.");
        }

        // Normal leveringstid for itlock er 4-5 uker (jf. standard tilbudsforside) - brukes som forslag,
        // juster gjerne i Tripletex sitt importvindu før du bekrefter.
        var rader = linjer.Select(l => (l.Navn, l.Utpris, (decimal)l.Antall)).ToList();
        if (montasjekost > 0)
        {
            rader.Add(("Montasje", montasjekost, 1));
        }

        var csv = Bygg(tilbud.Id, DateTime.Today, DateTime.Today.AddDays(28), kunde.TripletexKundenummer, null, null, rader);
        return (TilFil(csv), null);
    }

    // Importfil for en arbeidsordre: nøyaktig de samme linjene som
    // «Send til Tripletex» ville sendt (TripletexSyncService.ByggOrdrelinjer),
    // til bruk før API-nøkkelen er på plass. Importeres i Tripletex under Ordre.
    public async Task<(string? Csv, string? Feil)> ArbeidsordreAsync(int arbeidsordreId, TripletexOverforingsType type,
        decimal? akontoBelop, string? akontoKommentar, decimal akontoInnestaaende, CancellationToken ct = default)
    {
        var ordre = await db.Arbeidsordre.AsNoTracking()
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
            return (null, "Fant ikke arbeidsordren.");
        }

        var kunde = ordre.Kunde ?? ordre.Prosjekt?.Kunde;
        if (kunde is null)
        {
            return (null, "Arbeidsordren har ingen kunde. Velg kunde under Rediger først.");
        }

        if (string.IsNullOrWhiteSpace(kunde.TripletexKundenummer))
        {
            return (null, $"Kunden «{kunde.Navn}» mangler kundenummer fra Tripletex. Legg det inn på kundekortet under Rediger, og prøv igjen.");
        }

        var koder = await db.PrisKoder.AsNoTracking().ToListAsync(ct);
        var tidligere = type == TripletexOverforingsType.Sluttfaktura
            ? await OverforingBeregner.TidligereAkontoerAsync(db, ordre, ct)
            : [];
        var (linjer, feil) = TripletexSyncService.ByggOrdrelinjer(ordre, koder, type, akontoBelop, akontoKommentar, akontoInnestaaende, tidligere);
        if (feil is not null)
        {
            return (null, feil);
        }
        if (linjer.Count == 0)
        {
            return (null, "Ingen ordrelinjer å eksportere - ordren har ingen varer eller timer.");
        }

        return (Lag(ordre, kunde, linjer), null);
    }

    // Prisen er etter rabatt, og varenummeret står først i teksten. Kolonnen
    // ORDER LINE - PROD NO brukes ikke, for da oppretter Tripletex varer som mangler.
    public static string Lag(Arbeidsordre ordre, Kunde kunde, IReadOnlyList<TripletexService.OrdreLinjeInput> linjer)
    {
        var dato = ordre.FullfortDato ?? DateTime.Today;
        return Bygg(ordre.Id, dato, dato, kunde.TripletexKundenummer ?? "",
            ArbeidsordreOkonomiBeregner.OrdreReferanse(ordre), ArbeidsordreOkonomiBeregner.KommentarTilKunde(ordre),
            linjer.Select(l => (
                string.IsNullOrWhiteSpace(l.Varenummer) ? l.Beskrivelse : $"{l.Varenummer} {l.Beskrivelse}",
                Math.Round(l.EnhetsprisEksMva * (1 - l.RabattProsent / 100m), 2),
                l.Antall)).ToList());
    }

    // Tripletex' eksempelfil for ordreimport: disse kolonnene, i denne rekkefølgen.
    // Ordreopplysningene står bare på første linje. Navn, adresse og e-post tas
    // ikke med, for da overskriver importen kunden i Tripletex.
    private static string Bygg(int ordreNr, DateTime ordreDato, DateTime leveringsDato, string kundenummer,
        string? referanse, string? kommentar, IReadOnlyList<(string Tekst, decimal Pris, decimal Antall)> linjer)
    {
        var kolonner = new List<(string Navn, string? Verdi)>
        {
            ("ORDER NO", ordreNr.ToString(CultureInfo.InvariantCulture)),
            ("ORDER DATE", ordreDato.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("CUSTOMER NO", kundenummer.Trim()),
            ("DELIVERY DATE", leveringsDato.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        };
        // Tas bare med når de er fylt ut, ellers er filen helt lik eksempelet.
        if (!string.IsNullOrWhiteSpace(referanse))
        {
            kolonner.Add(("REFERENCE NO", referanse));
        }
        if (!string.IsNullOrWhiteSpace(kommentar))
        {
            kolonner.Add(("COMMENTS", kommentar));
        }

        var sb = new StringBuilder();
        void Rad(IEnumerable<string?> felter) => sb.Append(string.Join(';', felter.Select(f => CsvFelt(f ?? "")))).Append("\r\n");

        Rad([.. kolonner.Select(k => k.Navn), "ORDER LINE - DESCRIPTION", "ORDER LINE - UNIT PRICE", "ORDER LINE - COUNT", "ORDER LINE - VAT CODE"]);
        for (var i = 0; i < linjer.Count; i++)
        {
            var l = linjer[i];
            Rad([.. kolonner.Select((k, nr) => i == 0 || nr == 0 ? k.Verdi : ""), l.Tekst, Tall(l.Pris), Tall(l.Antall), MvaKode25Prosent]);
        }
        return sb.ToString();
    }

    // Komma som desimaltegn, men vanlig minustegn (nb-NO gir «−», som ikke leses som minus).
    private static string Tall(decimal verdi) => verdi.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    // Som en CSV lagret fra norsk Excel: ANSI uten BOM. Med BOM foran blir den første
    // overskriften feil, og «ORDER NO» kan mangle ved import.
    public static byte[] TilFil(string csv) => Encoding.Latin1.GetBytes(csv
        .Replace('–', '-').Replace('—', '-').Replace('−', '-').Replace('’', '\'').Replace('‘', '\'')
        .Replace('“', '\'').Replace('”', '\'').Replace("…", "...").Replace('•', '-').Replace("€", "EUR"));

    private static string CsvFelt(string verdi)
    {
        // Ett felt er alltid én linje uten semikolon, så kolonnene ikke forskyves.
        verdi = verdi.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Replace(';', ',').Trim();
        return verdi.Contains('"') ? $"\"{verdi.Replace("\"", "\"\"")}\"" : verdi;
    }
}
