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

    private static readonly CultureInfo NorskKultur = CultureInfo.GetCultureInfo("nb-NO");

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

        var sb = new StringBuilder();
        sb.Append(string.Join(';',
            "ORDER NO", "ORDER DATE", "DELIVERY DATE", "CUSTOMER NO", "CUSTOMER NAME", "CUSTOMER EMAIL", "CUSTOMER PHONE",
            "POSTAL ADDR - LINE 1", "POSTAL ADDR - POSTAL NO", "POSTAL ADDR - CITY",
            "ORDER LINE - DESCRIPTION", "ORDER LINE - UNIT PRICE", "ORDER LINE - COUNT", "ORDER LINE - VAT CODE"));
        sb.Append("\r\n");

        var orderNo = tilbud.Id.ToString(CultureInfo.InvariantCulture);
        var orderDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Normal leveringstid for itlock er 4-5 uker (jf. standard tilbudsforside) - brukes som forslag,
        // juster gjerne i Tripletex sitt importvindu før du bekrefter.
        var deliveryDate = DateTime.Today.AddDays(28).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var forsteRad = true;

        void SkrivRad(string beskrivelse, decimal enhetspris, int antall)
        {
            string[] felter = forsteRad
                ?
                [
                    orderNo, orderDate, deliveryDate, kunde.TripletexKundenummer!, kunde.Navn, kunde.Epost ?? "", kunde.Telefon ?? "",
                    kunde.Adresse ?? "", kunde.Postnr ?? "", kunde.Sted ?? "",
                    beskrivelse, enhetspris.ToString("0.##", NorskKultur), antall.ToString(CultureInfo.InvariantCulture), MvaKode25Prosent
                ]
                :
                [
                    orderNo, "", "", "", "", "", "",
                    "", "", "",
                    beskrivelse, enhetspris.ToString("0.##", NorskKultur), antall.ToString(CultureInfo.InvariantCulture), MvaKode25Prosent
                ];

            sb.Append(string.Join(';', felter.Select(CsvFelt)));
            sb.Append("\r\n");
            forsteRad = false;
        }

        foreach (var l in linjer)
        {
            SkrivRad(l.Navn, l.Utpris, l.Antall);
        }

        if (montasjekost > 0)
        {
            SkrivRad("Montasje", montasjekost, 1);
        }

        var bom = new byte[] { 0xEF, 0xBB, 0xBF };
        var tekst = Encoding.UTF8.GetBytes(sb.ToString());
        return ([.. bom, .. tekst], null);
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

    public static string Lag(Arbeidsordre ordre, Kunde kunde, IReadOnlyList<TripletexService.OrdreLinjeInput> linjer)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(';',
            "ORDER NO", "ORDER DATE", "DELIVERY DATE", "CUSTOMER NO", "CUSTOMER NAME", "CUSTOMER EMAIL", "CUSTOMER PHONE",
            "POSTAL ADDR - LINE 1", "POSTAL ADDR - POSTAL NO", "POSTAL ADDR - CITY",
            "ORDER LINE - DESCRIPTION", "ORDER LINE - UNIT PRICE", "ORDER LINE - COUNT", "ORDER LINE - VAT CODE"));
        sb.Append("\r\n");

        var orderNo = ordre.Id.ToString(CultureInfo.InvariantCulture);
        var dato = (ordre.FullfortDato ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var forste = true;
        foreach (var l in linjer)
        {
            // Importen har ingen egen rabattkolonne, så rabatten ligger i prisen.
            // Varenummeret står først i teksten.
            var pris = Math.Round(l.EnhetsprisEksMva * (1 - l.RabattProsent / 100m), 2);
            var tekst = string.IsNullOrWhiteSpace(l.Varenummer) ? l.Beskrivelse : $"{l.Varenummer} {l.Beskrivelse}";
            string[] felter = forste
                ?
                [
                    orderNo, dato, dato, kunde.TripletexKundenummer ?? "", kunde.Navn, kunde.Epost ?? "", kunde.Telefon ?? "",
                    kunde.Adresse ?? "", kunde.Postnr ?? "", kunde.Sted ?? "",
                    tekst, pris.ToString("0.##", NorskKultur), l.Antall.ToString("0.##", NorskKultur), MvaKode25Prosent
                ]
                :
                [
                    orderNo, "", "", "", "", "", "", "", "", "",
                    tekst, pris.ToString("0.##", NorskKultur), l.Antall.ToString("0.##", NorskKultur), MvaKode25Prosent
                ];
            sb.Append(string.Join(';', felter.Select(CsvFelt)));
            sb.Append("\r\n");
            forste = false;
        }

        return sb.ToString();
    }

    private static string CsvFelt(string verdi)
    {
        if (verdi.Contains(';') || verdi.Contains('"') || verdi.Contains('\n'))
        {
            return $"\"{verdi.Replace("\"", "\"\"")}\"";
        }

        return verdi;
    }
}
