using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Lagerliste som PDF (lagerliste-pdf-forslag.html, nr. 8): hvert lager og hver bil for seg
// med egen sum, og alt lagt sammen nederst. Prisen er varens nettopris eks. mva.
// Varer som er reservert til en ordre, står i en egen gruppe og ikke på lageret.
// ExcelAsync gir det samme som én tabell med filter.
public class LagerlistePdfService(ApplicationDbContext db, LagerService lagerSvc, PdfLogo logo, ITenantContext tenantContext)
{
    // Til: ordren eller prosjektet varen er reservert til (bare i gruppen «Reservert»).
    public sealed record Linje(Component Vare, int Antall, string? Til = null)
    {
        public decimal? Netto => Vare.PrisNetto;
        public decimal Sum => Antall * (Netto ?? 0m);
    }

    public sealed record Gruppe(Lager Lager, List<Linje> Linjer)
    {
        public decimal Sum => Linjer.Sum(l => l.Sum);
    }

    private readonly ReservasjonService reservasjon = new(db, lagerSvc);
    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");

    /// Varene som ligger på hvert lager. Varer og lagre uten beholdning er ikke med.
    public async Task<List<Gruppe>> HentAsync(int? lagerId = null, IReadOnlyCollection<int>? bareVarer = null)
    {
        var varer = await db.Components.AsNoTracking().Where(c => c.ILagerstyring && c.Aktiv).ToDictionaryAsync(c => c.Id);
        var reservert = await reservasjon.ReservertPerLagerAsync();
        var beholdning = (await lagerSvc.BeholdningAsync(lagerId: lagerId))
            .Where(b => b.Antall != 0 && varer.ContainsKey(b.ComponentId) && (bareVarer is null || bareVarer.Contains(b.ComponentId)))
            .Select(b => b with { Antall = b.Antall - reservert.GetValueOrDefault((b.ComponentId, b.LagerId)) })
            .Where(b => b.Antall != 0)
            .ToLookup(b => b.LagerId);
        var lagre = await db.Lagre.AsNoTracking().Where(l => lagerId == null || l.Id == lagerId).ToListAsync();
        var grupper = lagre.Where(l => beholdning[l.Id].Any())
            .OrderBy(l => l.Type switch { LagerType.Hovedlager => 0, LagerType.Prosjektlager => 1, _ => 2 })
            .ThenBy(l => l.Navn, StringComparer.Create(Kultur, true))
            .Select(l => new Gruppe(l, beholdning[l.Id].Select(b => new Linje(varer[b.ComponentId], b.Antall))
                .OrderBy(x => x.Vare.Navn, StringComparer.Create(Kultur, true)).ToList()))
            .ToList();
        if (lagerId is null && await ReservertAsync(varer, bareVarer) is { Count: > 0 } linjer)
        {
            grupper.Add(new Gruppe(new Lager { Navn = "Reservert til ordre", Type = LagerType.Hovedlager }, linjer));
        }

        return grupper;
    }

    private async Task<List<Linje>> ReservertAsync(Dictionary<int, Component> varer, IReadOnlyCollection<int>? bareVarer) =>
        (await db.LagerReservasjoner.AsNoTracking().Include(r => r.Arbeidsordre).Include(r => r.Prosjekt).Where(r => r.Antall > r.Plukket).ToListAsync())
            .Where(r => varer.ContainsKey(r.ComponentId) && (bareVarer is null || bareVarer.Contains(r.ComponentId)))
            .Select(r => new Linje(varer[r.ComponentId], r.Antall - r.Plukket,
                r.Arbeidsordre is { } a ? $"{a.Nr} {a.Tittel}" : r.Prosjekt?.Navn))
            .OrderBy(l => l.Til, StringComparer.Create(Kultur, true)).ThenBy(l => l.Vare.Navn, StringComparer.Create(Kultur, true)).ToList();

    // Én rad per vare per lager, så det kan filtreres og sorteres på alle kolonnene.
    // Summen øverst følger filteret.
    public async Task<byte[]?> ExcelAsync(int? lagerId = null, IReadOnlyCollection<int>? bareVarer = null)
    {
        var grupper = await HentAsync(lagerId, bareVarer);
        if (grupper.Count == 0)
        {
            return null;
        }

        var plasser = (await db.VareLagerplasser.AsNoTracking().ToListAsync()).ToDictionary(p => (p.ComponentId, p.LagerId), p => p.Hylle);
        var typer = await db.ComponentTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Navn);
        var rader = grupper.SelectMany(g => g.Linjer.Select(l => (g.Lager, Linje: l))).ToList();

        using var bok = new XLWorkbook();
        var ark = bok.AddWorksheet("Lagerliste");
        ark.Style.Font.FontName = "Arial";
        ark.Style.Font.FontSize = 10;
        ark.Cell(1, 1).SetValue("Lagerliste").Style.Font.SetBold().Font.SetFontSize(14);
        ark.Cell(2, 1).SetValue($"{(grupper.Count == 1 && lagerId is not null ? grupper[0].Lager.Navn : "Alle lagre")} · per {DateTime.Now:dd.MM.yyyy} · nettopriser uten mva.")
            .Style.Font.SetFontColor(XLColor.FromHtml("#6B7385"));

        const int hode = 5;
        string[] titler = ["Lager", "Leverandør", "Produsent", "Komponenttype", "Varenr.", "Varenavn", "EAN", "Hylle", "Antall", "Netto", "Sum", "Reservert til"];
        const int antallKol = 9, nettoKol = 10, sumKol = 11;
        var siste = hode + rader.Count;
        for (var k = 0; k < titler.Length; k++)
        {
            ark.Cell(hode, k + 1).SetValue(titler[k]);
        }

        for (var i = 0; i < rader.Count; i++)
        {
            var (lager, l) = rader[i];
            var v = l.Vare;
            var r = hode + 1 + i;
            string?[] tekster =
            [
                lager.Navn, v.Leverandor, v.Produsent, v.ComponentTypeId is { } t ? typer.GetValueOrDefault(t) : null, v.Produktkode,
                string.IsNullOrWhiteSpace(v.Navn2) ? v.Navn : $"{v.Navn} {v.Navn2}", v.Gtin, plasser.GetValueOrDefault((v.Id, lager.Id))
            ];
            for (var k = 0; k < tekster.Length; k++)
            {
                if (!string.IsNullOrWhiteSpace(tekster[k]))
                {
                    ark.Cell(r, k + 1).SetValue(tekster[k]);
                }
            }

            ark.Cell(r, antallKol).SetValue(l.Antall);
            if (l.Netto is { } netto)
            {
                ark.Cell(r, nettoKol).SetValue(netto);
            }

            ark.Cell(r, sumKol).SetFormulaA1($"I{r}*J{r}");
            if (l.Til is not null)
            {
                ark.Cell(r, titler.Length).SetValue(l.Til);
            }
        }

        // 109: teller bare radene som vises.
        ark.Cell(3, antallKol - 1).SetValue("Sum");
        ark.Cell(3, antallKol).SetFormulaA1($"SUBTOTAL(109,I{hode + 1}:I{siste})");
        ark.Cell(3, sumKol).SetFormulaA1($"SUBTOTAL(109,K{hode + 1}:K{siste})");
        ark.Range(3, antallKol - 1, 3, sumKol).Style.Font.SetBold();
        ark.Column(antallKol).Style.NumberFormat.Format = "#,##0";
        ark.Columns(nettoKol, sumKol).Style.NumberFormat.Format = "#,##0.00";

        ark.Range(hode, 1, hode, titler.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E9ECF0"))
            .Border.SetBottomBorder(XLBorderStyleValues.Thin);
        ark.Range(hode, antallKol, hode, sumKol).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        var tabell = ark.Range(hode, 1, siste, titler.Length);
        tabell.Style.Border.SetInsideBorder(XLBorderStyleValues.Hair);
        tabell.SetAutoFilter();
        double[] bredder = [20, 22, 18, 20, 18, 44, 17, 12, 11, 12, 14, 34];
        for (var k = 0; k < bredder.Length; k++)
        {
            ark.Column(k + 1).Width = bredder[k];
        }

        ark.SheetView.Freeze(hode, 0);
        ark.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ark.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ark.PageSetup.FitToPages(1, 0);
        ark.PageSetup.SetRowsToRepeatAtTop(hode, hode);

        bok.RecalculateAllFormulas();
        using var ut = new MemoryStream();
        bok.SaveAs(ut);
        return ut.ToArray();
    }

    public async Task<byte[]?> GenerateAsync(bool medBilde, int? lagerId = null, IReadOnlyCollection<int>? bareVarer = null)
    {
        var grupper = await HentAsync(lagerId, bareVarer);
        if (grupper.Count == 0)
        {
            return null;
        }

        var bilder = new Dictionary<int, Image>();
        if (medBilde)
        {
            var ider = grupper.SelectMany(g => g.Linjer).Select(l => l.Vare.Id).Distinct().ToList();
            foreach (var id in await db.KomponenterMedFilAsync("BildeData", ider))
            {
                // Én vare om gangen, så store originalbilder ikke blir liggende i minnet sammen.
                var vare = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
                if (Miniatyr(vare?.BildeData) is { } bilde)
                {
                    bilder[id] = bilde;
                }
                db.ChangeTracker.Clear();
            }
        }

        var under = grupper.Count == 1 && lagerId is not null ? grupper[0].Lager.Navn : "Alle lagre";
        return Lag(grupper, medBilde ? bilder : null, under, RapportProfil.Fra(tenantContext.Current), logo, DateTime.Now);
    }

    private static Image? Miniatyr(byte[]? data)
    {
        try
        {
            // Null fra BildeMiniatyr betyr at bildet alt er lite nok (eller ukjent format).
            return data is { Length: > 0 } ? Image.FromBinaryData(BildeMiniatyr.Lag(data, 140, trimKanter: true)?.Data ?? data) : null;
        }
        catch (Exception)
        {
            return null; // et ødelagt bilde skal ikke stoppe listen
        }
    }

    public static byte[] Lag(List<Gruppe> grupper, IReadOnlyDictionary<int, Image>? bilder, string under, RapportProfil org, PdfLogo logo, DateTime dato) =>
        Document.Create(doc => doc.Page(page =>
        {
            ListePdfStil.Side(page);
            ListePdfStil.Topp(page, org, logo, "Lagerliste", $"{under} · per {dato:dd.MM.yyyy}");
            page.Content().PaddingTop(14).Column(col =>
            {
                foreach (var g in grupper)
                {
                    col.Item().EnsureSpace(90).PaddingBottom(18).Column(c =>
                    {
                        // Navnet står én gang, over varene. Summen kommer etter den siste varen.
                        c.Item().PaddingBottom(2).Text(g.Lager.Navn).FontSize(11.5f).Bold().FontColor(org.Aksent);
                        c.Item().Table(t => Lagertabell(t, g, bilder));
                        c.Item().ShowEntire().BorderTop(0.9f).BorderColor(ListePdfStil.Ink).PaddingVertical(5).PaddingHorizontal(5).Row(r =>
                        {
                            r.RelativeItem().Text($"Sum {g.Lager.Navn}").FontSize(10).Bold();
                            r.AutoItem().Text(Kr(g.Sum) + " kr").FontSize(10).Bold();
                        });
                    });
                }
                if (grupper.Count > 1)
                {
                    col.Item().ShowEntire().Table(t => Oppsummert(t, grupper));
                }

                var utenPris = grupper.SelectMany(g => g.Linjer).Where(l => l.Netto is null).Select(l => l.Vare.Id).Distinct().Count();
                col.Item().PaddingTop(6).PaddingHorizontal(5).Text("Nettopriser uten mva." + (utenPris == 0 ? ""
                    : $" {utenPris} {(utenPris == 1 ? "vare" : "varer")} mangler nettopris og er ikke med i summen.")).FontSize(7.5f).FontColor(ListePdfStil.Mut);
            });
            ListePdfStil.Bunn(page, org, "Lagerliste");
        })).GeneratePdf();

    private static void Lagertabell(TableDescriptor t, Gruppe g, IReadOnlyDictionary<int, Image>? bilder)
    {
        t.ColumnsDefinition(c =>
        {
            if (bilder is not null) c.ConstantColumn(36);
            c.ConstantColumn(88);
            c.RelativeColumn();
            c.ConstantColumn(46);
            c.ConstantColumn(66);
            c.ConstantColumn(78);
        });
        // Bare kolonnetitlene gjentas når lageret går over flere sider.
        t.Header(h =>
        {
            if (bilder is not null) ListePdfStil.HodeTynn(h.Cell(), " ");
            ListePdfStil.HodeTynn(h.Cell(), "Varenr.");
            ListePdfStil.HodeTynn(h.Cell(), "Varenavn");
            ListePdfStil.HodeTynn(h.Cell(), "Antall", hoyre: true);
            ListePdfStil.HodeTynn(h.Cell(), "Netto", hoyre: true);
            ListePdfStil.HodeTynn(h.Cell(), "Sum", hoyre: true);
        });
        foreach (var l in g.Linjer)
        {
            var v = l.Vare;
            if (bilder is not null)
            {
                var celle = t.Cell().BorderBottom(0.5f).BorderColor(ListePdfStil.Linje).PaddingVertical(3).AlignMiddle().Height(26).Width(30).AlignCenter().AlignMiddle();
                if (bilder.TryGetValue(v.Id, out var bilde)) celle.Image(bilde).FitArea();
            }
            ListePdfStil.RadTynn(t.Cell()).Text(v.Produktkode ?? "–").FontSize(8.5f).FontColor(ListePdfStil.Mut);
            ListePdfStil.RadTynn(t.Cell()).Text(x =>
            {
                x.Span(string.IsNullOrWhiteSpace(v.Navn2) ? v.Navn : $"{v.Navn} {v.Navn2}");
                if (l.Til is not null) x.Span($"  {l.Til}").FontSize(8).FontColor(ListePdfStil.Mut);
            });
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Antall.ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Netto is { } n ? Kr(n) : "–");
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Netto is null ? "–" : Kr(l.Sum)).SemiBold();
        }
    }

    private static void Oppsummert(TableDescriptor t, List<Gruppe> grupper)
    {
        t.ColumnsDefinition(c =>
        {
            c.RelativeColumn();
            c.ConstantColumn(60);
            c.ConstantColumn(60);
            c.ConstantColumn(100);
        });
        ListePdfStil.HodeTynn(t.Cell(), "Oppsummert");
        ListePdfStil.HodeTynn(t.Cell(), "Varer", hoyre: true);
        ListePdfStil.HodeTynn(t.Cell(), "Antall", hoyre: true);
        ListePdfStil.HodeTynn(t.Cell(), "Sum", hoyre: true);
        foreach (var g in grupper)
        {
            ListePdfStil.RadTynn(t.Cell()).Text(g.Lager.Navn);
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(g.Linjer.Count.ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(g.Linjer.Sum(l => l.Antall).ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(Kr(g.Sum));
        }
        var varer = grupper.SelectMany(g => g.Linjer).Select(l => l.Vare.Id).Distinct().Count();
        ListePdfStil.SumTynn(t.Cell()).Text("Sum lagerverdi").FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(varer.ToString("N0", Kultur)).FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(grupper.Sum(g => g.Linjer.Sum(l => l.Antall)).ToString("N0", Kultur)).FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(Kr(grupper.Sum(g => g.Sum)) + " kr").FontSize(11).Bold();
    }

    private static string Kr(decimal v) => v.ToString("N2", Kultur);
}
