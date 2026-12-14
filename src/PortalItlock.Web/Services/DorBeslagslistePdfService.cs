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
    public async Task<byte[]?> GenerateAsync(int prosjektId, string? byggetrinn = null, bool tabell = false)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        if (prosjekt is null)
        {
            return null;
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);

        var dorer = await db.Dorer
            .Where(d => d.ProsjektId == prosjektId
                && (valgteByggetrinn == null || (d.Plantegning != null && valgteByggetrinn.Contains(d.Plantegning.Byggetrinn))))
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
            .Include(d => d.Funksjoner)
            .Include(d => d.DorIdMal)
            .OrderBy(d => d.Dornummer)
            .ToListAsync();

        dorer = dorer.Where(d => d.Komponenter.Any(k => k.Component is not null)).ToList();

        // Mal L14: avsenderen (logo, farge, bunntekst) er organisasjonen som er logget inn.
        var org = RapportProfil.Fra(tenantContext.Current);

        if (tabell)
        {
            return Tabell(prosjekt, dorer, org, valgteByggetrinn);
        }

        // B1 (liste-pdf-forslag.html): dørkortene som i tilbuds-PDF-en (lysegrå topp, uten
        // status). Er det plass til flere dører på en side står de etter hverandre; et dørkort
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
                            DorPdfSeksjoner.RenderDorSide(inner, dor, visPris: false, hentUtpris: _ => 0m,
                                hodeBak: ListePdfStil.LysGra, hodeTekst: ListePdfStil.Ink, visStatus: false, fullLevering: true));
                    }
                });

                ListePdfStil.Bunn(page, org, "Beslagsliste");
            });
        });

        return document.GeneratePdf();
    }

    // Tabell (beslagsliste-tabell-forslag2.html, nr 1): én rad per dør sortert på dørnummer,
    // etasje i egen kolonne og én kolonne per beslagstype som minst én dør har. Like varer på
    // samme dør slås sammen med ×antall. Det dørprodusenten leverer står grått med «LD».
    private byte[] Tabell(Prosjekt prosjekt, List<Dor> dorer, RapportProfil org, List<string>? valgteByggetrinn)
    {
        var typer = dorer.SelectMany(d => d.Komponenter).Where(k => k.Component is not null)
            .Select(k => k.Component!.Type)
            .GroupBy(t => t?.Navn ?? "Annet")
            .Select(g => (Navn: g.Key, Sortering: g.First()?.Sortering ?? int.MaxValue))
            .OrderBy(t => t.Sortering).ThenBy(t => t.Navn, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("nb-NO"), true))
            .Select(t => t.Navn)
            .ToList();

        var rader = dorer
            .OrderBy(d => d.Dornummer, NaturligSammenligner.Instans)
            .Select(d => (Dor: d, Celler: typer.ToDictionary(t => t, t => d.Komponenter
                .Where(k => k.Component is not null && (k.Component.Type?.Navn ?? "Annet") == t)
                .GroupBy(k => (k.ComponentId, k.LevertAv))
                .Select(g => (Komp: g.First(), Antall: g.Sum(k => k.Antall)))
                .OrderBy(x => x.Komp.LevertAv == LevertAv.Ld ? 1 : 0).ThenBy(x => x.Komp.Component!.Navn)
                .ToList())))
            .ToList();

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
                        foreach (var t in new[] { "Dørnr", "Etg", "Dør til", "Dør ID", "Brann", "L/R", "B×H" }.Concat(typer))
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
                                    var navn = k.Component!.Navn;
                                    var ovfl = k.Component.Overflate?.Trim();
                                    c.Item().Text(x =>
                                    {
                                        var n = x.Span(navn);
                                        if (ld) n.FontColor(ListePdfStil.Mut); else n.SemiBold();
                                        if (antall > 1) x.Span($" ×{antall}").Bold();
                                        if (!string.IsNullOrEmpty(ovfl) && !navn.Contains(ovfl, StringComparison.OrdinalIgnoreCase))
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
