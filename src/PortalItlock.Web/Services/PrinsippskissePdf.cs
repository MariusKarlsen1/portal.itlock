using Microsoft.JSInterop;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Prinsippskissen som PDF: ett liggende A4-ark med logoen til organisasjonen øverst til høyre.
// Skissen tegnes i nettleseren (js/prinsippskisse.js) og kommer hit som bilder.
public class PrinsippskissePdf(IJSRuntime js, ITenantContext tenantContext, PdfLogo logo)
{
    public sealed record Tegn(string Navn, string Bilde);

    public sealed record Innhold(string Inn, string Ut, List<string> Deler, List<string> Funksjoner, List<Tegn> Forklaring);

    public async Task LastNedAsync(PrinsippskisseTegning tegning, string tittel, string under)
    {
        var innhold = await js.InvokeAsync<Innhold>("prinsippskisse.tilPdf", tegning);
        var pdf = Lag(innhold, tittel, under, RapportProfil.Fra(tenantContext.Current), logo, DateTime.Now);
        await js.InvokeVoidAsync("rapport.lastNedFil", Filnavn(tittel), pdf);
    }

    public static string Filnavn(string tittel) =>
        string.Concat(tittel.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '-' : c)).Trim() + ".pdf";

    public static byte[] Lag(Innhold innhold, string tittel, string under, RapportProfil org, PdfLogo logo, DateTime dato) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(1.3f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(ListePdfStil.Ink));
            ListePdfStil.Topp(page, org, logo, tittel,
                string.Join(" · ", new[] { under, dato.ToString("dd.MM.yyyy") }.Where(s => !string.IsNullOrWhiteSpace(s))));

            page.Content().PaddingTop(10).Column(col =>
            {
                // Lavere skisse når listen under trenger plass, så alt får plass på ett ark.
                var rader = (innhold.Deler.Count + 3) / 4;
                col.Item().Height(Math.Max(230, 370 - rader * 14)).Row(row =>
                {
                    foreach (var (navn, bilde) in new[] { ("Sett fra innsiden", innhold.Inn), ("Sett fra utsiden", innhold.Ut) })
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().AlignCenter().Text(navn).FontSize(10).SemiBold();
                            c.Item().PaddingTop(4).AlignCenter().Image(Convert.FromBase64String(bilde)).FitArea();
                        });
                    }
                });

                if (innhold.Deler.Count > 0)
                {
                    col.Item().PaddingTop(8).BorderTop(0.5f).BorderColor(ListePdfStil.Linje).PaddingTop(6).Table(t =>
                    {
                        t.ColumnsDefinition(c => { for (var i = 0; i < 4; i++) { c.RelativeColumn(); } });
                        for (var i = 0; i < innhold.Deler.Count; i++)
                        {
                            var (nr, navn) = (i + 1, innhold.Deler[i]);
                            t.Cell().PaddingBottom(3).PaddingRight(6).Row(r =>
                            {
                                r.ConstantItem(18).Text($"{nr}").FontSize(8).Bold();
                                r.RelativeItem().Text(navn).FontSize(8).ClampLines(1);
                            });
                        }
                    });
                }

                col.Item().PaddingTop(8).BorderTop(0.5f).BorderColor(ListePdfStil.Linje).PaddingTop(7).Inlined(rad =>
                {
                    rad.HorizontalSpacing(16);
                    rad.VerticalSpacing(5);
                    rad.BaselineMiddle();
                    foreach (var f in innhold.Funksjoner)
                    {
                        rad.Item().Border(0.6f).BorderColor(ListePdfStil.Ramme).CornerRadius(3).PaddingVertical(2).PaddingHorizontal(6).Text(f).FontSize(8).SemiBold();
                    }
                    foreach (var tegn in innhold.Forklaring)
                    {
                        rad.Item().Row(r =>
                        {
                            r.AutoItem().Width(20).Height(12).Image(Convert.FromBase64String(tegn.Bilde)).FitArea();
                            r.AutoItem().PaddingLeft(5).AlignMiddle().Text(tegn.Navn).FontSize(8);
                        });
                    }
                });
            });

            ListePdfStil.Bunn(page, org, "Prinsippskisse");
        })).GeneratePdf();
}
