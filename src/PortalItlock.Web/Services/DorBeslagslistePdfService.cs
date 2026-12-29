using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

public class DorBeslagslistePdfService(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext)
{
    public async Task<List<LagretPdfLinje>> GetSnapshotLinjerAsync(int prosjektId, string? byggetrinn = null)
    {
        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);

        var dorer = await db.Dorer
            .Where(d => d.ProsjektId == prosjektId
                && (valgteByggetrinn == null || (d.Plantegning != null && valgteByggetrinn.Contains(d.Plantegning.Byggetrinn))))
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.Component)
            .ToListAsync();

        return dorer
            .SelectMany(d => d.Komponenter)
            .Where(k => k.Component is not null)
            .GroupBy(k => k.Component!.Navn)
            .Select(g => new LagretPdfLinje(g.Key, g.Sum(x => x.Antall), null))
            .OrderBy(l => l.Navn)
            .ToList();
    }

    // tabell = true: én rad per dør og én kolonne per beslagstype (A3 liggende).
    // Ellers dørkort som før: ett kort per dør.
    public async Task<byte[]?> GenerateAsync(int prosjektId, string? byggetrinn = null, bool tabell = false, DorSkisser.Samling? skisser = null)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        if (prosjekt is null)
        {
            return null;
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);
        var dorer = await HentDorerAsync(prosjektId, valgteByggetrinn);

        // Mal L14: avsenderen (logo, farge, bunntekst) er organisasjonen som er logget inn.
        var org = RapportProfil.Fra(tenantContext.Current);

        if (tabell)
        {
            return Tabell(prosjekt, dorer, org, valgteByggetrinn);
        }

        // F5 (beslagsliste-farge-forslag.html): hvite dørkort med strek i organisasjonens farge
        // ved dørnummeret, «Info om døren» og «Dørbeslag» med kort fargestrek under. Er det plass til flere dører på en side står de etter hverandre; et dørkort
        // som ikke får plass flyttes til neste side i stedet for å deles.
        var document = Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                var undertittel = string.Join(" · ", new[] { prosjekt.Navn, valgteByggetrinn is not null ? $"Byggetrinn {string.Join(", ", valgteByggetrinn)}" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
                ListePdfStil.Topp(page, org, pdfLogo, "Beslagsliste", undertittel);

                page.Content().PaddingTop(12).Column(col =>
                {
                    if (dorer.Count == 0)
                    {
                        col.Item().Text("Ingen dører med registrert beslag i dette prosjektet.").FontColor(Colors.Grey.Darken1);
                        return;
                    }

                    for (var i = 0; i < dorer.Count; i++)
                    {
                        var dor = dorer[i];
                        col.Item().PaddingTop(i == 0 ? 0 : 16).PreventPageBreak().Column(inner =>
                            DorPdfSeksjoner.RenderDorKortF5(inner, dor, org.Aksent, skisser?.Dorer.GetValueOrDefault(dor.Id), skisser?.Forklaring));
                    }
                });

                ListePdfStil.Bunn(page, org, "Beslagsliste");
            });
        });

        return document.GeneratePdf();
    }

    private async Task<List<Dor>> HentDorerAsync(int prosjektId, List<string>? valgteByggetrinn)
    {
        var dorer = await db.Dorer
            .Where(d => d.ProsjektId == prosjektId
                && (valgteByggetrinn == null || (d.Plantegning != null && valgteByggetrinn.Contains(d.Plantegning.Byggetrinn))))
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
            .Include(d => d.Funksjoner)
            .Include(d => d.DorIdMal)
            .OrderBy(d => d.Dornummer)
            .ToListAsync();

        return dorer.Where(d => d.Komponenter.Any(k => k.Component is not null)).ToList();
    }

    private static readonly string[] DorKolonner = ["Dørnr", "Etg", "Dør til", "Dør ID", "Brann", "L/R", "B×H"];

    private static string[] DorFelter(Dor d) =>
        [d.Dornummer, d.Etasje ?? "", d.DorTil ?? "", d.DorIdMal?.Kode?.Trim() ?? "", d.Brann ?? "", d.Slagretning ?? "", d.MalTekst ?? ""];

    // Overflaten står bak varenavnet når den ikke alt er en del av det.
    private static string? OverflateFor(Component c)
    {
        var overflate = string.IsNullOrWhiteSpace(c.Beslagslistenavn) ? c.Overflate?.Trim() : null;
        return string.IsNullOrEmpty(overflate) || c.NavnPaaBeslagsliste.Contains(overflate, StringComparison.OrdinalIgnoreCase) ? null : overflate;
    }

    // Tabellen som Excel-fil: samme rader og kolonner som PDF-en, med filter og låst topprad.
    public async Task<byte[]?> ExcelAsync(int prosjektId, string? byggetrinn = null)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        if (prosjekt is null)
        {
            return null;
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);
        var (typer, rader) = TabellData(await HentDorerAsync(prosjektId, valgteByggetrinn));

        using var bok = new XLWorkbook();
        var ark = bok.AddWorksheet("Beslagsliste");
        ark.Style.Font.FontName = "Arial";
        ark.Style.Font.FontSize = 10;
        ark.Cell(1, 1).SetValue($"Beslagsliste – {prosjekt.Navn}").Style.Font.SetBold().Font.SetFontSize(14);
        ark.Cell(2, 1).SetValue(string.Join(" · ", new[]
        {
            $"P-{prosjekt.Id}",
            valgteByggetrinn is not null ? $"Byggetrinn {string.Join(", ", valgteByggetrinn)}" : null,
            rader.Count == 1 ? "1 dør" : $"{rader.Count} dører",
            DateTime.Now.ToString("dd.MM.yyyy"),
            "LD = levert av dørprodusent"
        }.Where(s => s is not null))).Style.Font.SetFontColor(XLColor.FromHtml("#6B7385"));

        const int hode = 4;
        var titler = DorKolonner.Concat(typer).ToList();
        var bredder = titler.Select(t => t.Length + 4).ToArray(); // plass til filterpilen
        for (var k = 0; k < titler.Count; k++)
        {
            ark.Cell(hode, k + 1).SetValue(titler[k]);
        }

        for (var r = 0; r < rader.Count; r++)
        {
            var (d, celler) = rader[r];
            var tekster = DorFelter(d).Concat(typer.Select(t => string.Join("\n", celler[t].Select(x =>
                x.Komp.Component!.NavnPaaBeslagsliste + (x.Antall > 1 ? $" ×{x.Antall}" : "")
                + (OverflateFor(x.Komp.Component) is { } o ? $" {o}" : "") + (x.Komp.LevertAv == LevertAv.Ld ? " (LD)" : ""))))).ToList();
            for (var k = 0; k < tekster.Count; k++)
            {
                if (tekster[k].Length > 0)
                {
                    ark.Cell(hode + 1 + r, k + 1).SetValue(tekster[k]);
                    bredder[k] = Math.Max(bredder[k], tekster[k].Split('\n').Max(l => l.Length) + 2);
                }
            }
            ark.Row(hode + 1 + r).Height = 14.5 * Math.Max(1, tekster.Max(t => t.Split('\n').Sum(l => 1 + l.Length / 44)));
        }

        for (var k = 0; k < titler.Count; k++)
        {
            ark.Column(k + 1).Width = Math.Clamp(bredder[k], 7, 44);
        }

        var topprad = ark.Range(hode, 1, hode, titler.Count);
        topprad.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E9ECF0"));
        topprad.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin);
        var tabell = ark.Range(hode, 1, hode + Math.Max(rader.Count, 1), titler.Count);
        tabell.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top).Alignment.SetWrapText();
        tabell.Style.Border.SetInsideBorder(XLBorderStyleValues.Hair);
        tabell.SetAutoFilter();
        ark.Range(hode + 1, 1, hode + Math.Max(rader.Count, 1), 1).Style.Font.SetBold();
        ark.SheetView.Freeze(hode, 1);

        ark.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ark.PageSetup.PaperSize = XLPaperSize.A3Paper;
        ark.PageSetup.FitToPages(1, 0);
        ark.PageSetup.SetRowsToRepeatAtTop(hode, hode);

        using var ut = new MemoryStream();
        bok.SaveAs(ut);
        return ut.ToArray();
    }

    // Tabell (beslagsliste-tabell-forslag2.html, nr 1): én rad per dør sortert på dørnummer,
    // etasje i egen kolonne og én kolonne per beslagstype som minst én dør har. Like varer på
    // samme dør slås sammen med ×antall. Det dørprodusenten leverer står grått med «LD».
    private static (List<string> Typer, List<(Dor Dor, Dictionary<string, List<(DorKomponent Komp, int Antall)>> Celler)> Rader) TabellData(List<Dor> dorer)
    {
        var typer = dorer.SelectMany(d => d.Komponenter).Where(k => k.Component is not null)
            .Select(k => k.Type)
            .GroupBy(t => t?.Navn ?? "Annet")
            .Select(g => (Navn: g.Key, Sortering: g.First()?.Sortering ?? int.MaxValue))
            .OrderBy(t => t.Sortering).ThenBy(t => t.Navn, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("nb-NO"), true))
            .Select(t => t.Navn)
            .ToList();

        var rader = dorer
            .OrderBy(d => d.Dornummer, NaturligSammenligner.Instans)
            .Select(d => (Dor: d, Celler: typer.ToDictionary(t => t, t => d.Komponenter
                .Where(k => k.Component is not null && (k.Type?.Navn ?? "Annet") == t)
                .GroupBy(k => (k.ComponentId, k.LevertAv))
                .Select(g => (Komp: g.First(), Antall: g.Sum(k => k.Antall)))
                .OrderBy(x => x.Komp.LevertAv == LevertAv.Ld ? 1 : 0).ThenBy(x => x.Komp.Component!.NavnPaaBeslagsliste)
                .ToList())))
            .ToList();
        return (typer, rader);
    }

    private byte[] Tabell(Prosjekt prosjekt, List<Dor> dorer, RapportProfil org, List<string>? valgteByggetrinn)
    {
        var (typer, rader) = TabellData(dorer);
        var undertittel = string.Join(" · ", new[] { prosjekt.Navn, valgteByggetrinn is not null ? $"Byggetrinn {string.Join(", ", valgteByggetrinn)}" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return Document.Create(doc => doc.Page(page =>
        {
            ListePdfStil.Side(page);
            page.Size(PageSizes.A3.Landscape());
            page.Margin(1.4f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(7.6f).FontColor(ListePdfStil.Ink));
            ListePdfStil.Topp(page, org, pdfLogo, "Beslagsliste", undertittel);

            page.Content().PaddingTop(10).Column(col =>
            {
                ListePdfStil.Info(col,
                    ("Prosjekt", $"P-{prosjekt.Id}"),
                    ("Byggetrinn", valgteByggetrinn is not null ? string.Join(", ", valgteByggetrinn) : "Alle"),
                    ("Dører", rader.Count.ToString()),
                    ("Utskrevet", DateTime.Now.ToString("dd.MM.yyyy")),
                    ("LD", "levert av dørprodusent"));

                if (rader.Count == 0)
                {
                    col.Item().Text("Ingen dører med registrert beslag i dette prosjektet.").FontColor(Colors.Grey.Darken1);
                    return;
                }

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(48);
                        c.ConstantColumn(24);
                        c.RelativeColumn(1.5f);
                        c.RelativeColumn(0.9f);
                        c.RelativeColumn(0.8f);
                        c.ConstantColumn(22);
                        c.RelativeColumn(1f);
                        foreach (var _ in typer)
                        {
                            c.RelativeColumn(1.35f);
                        }
                    });

                    table.Header(h =>
                    {
                        foreach (var t in DorKolonner.Concat(typer))
                        {
                            h.Cell().Background(ListePdfStil.LysGra).PaddingVertical(5).PaddingHorizontal(4)
                                .Text(t.ToUpperInvariant()).FontSize(6.2f).Bold().LetterSpacing(0.03f).FontColor(ListePdfStil.Mut);
                        }
                    });

                    IContainer Celle() => table.Cell().BorderBottom(0.5f).BorderColor(ListePdfStil.Ramme).PaddingVertical(3.5f).PaddingHorizontal(4);

                    foreach (var (d, celler) in rader)
                    {
                        Celle().Text(d.Dornummer).Bold();
                        Celle().Text(d.Etasje ?? "");
                        Celle().Text(d.DorTil ?? "");
                        Celle().Text(d.DorIdMal?.Kode?.Trim() ?? "");
                        Celle().Text(d.Brann ?? "");
                        Celle().Text(d.Slagretning ?? "");
                        Celle().Text(d.MalTekst ?? "");
                        foreach (var t in typer)
                        {
                            Celle().Column(c =>
                            {
                                foreach (var (k, antall) in celler[t])
                                {
                                    var ld = k.LevertAv == LevertAv.Ld;
                                    var navn = k.Component!.NavnPaaBeslagsliste;
                                    var ovfl = OverflateFor(k.Component);
                                    c.Item().Text(x =>
                                    {
                                        var n = x.Span(navn);
                                        if (ld) n.FontColor(ListePdfStil.Mut); else n.SemiBold();
                                        if (antall > 1) x.Span($" ×{antall}").Bold();
                                        if (ovfl is not null)
                                        {
                                            x.Span(" " + ovfl).FontSize(6.6f).FontColor(ListePdfStil.Mut);
                                        }
                                        if (ld) x.Span("  LD").FontSize(5.8f).Bold().FontColor(ListePdfStil.Mut);
                                    });
                                }
                            });
                        }
                    }
                });
            });

            ListePdfStil.Bunn(page, org, "Beslagsliste");
        })).GeneratePdf();
    }
}
