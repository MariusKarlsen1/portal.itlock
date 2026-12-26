using System.Globalization;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;

namespace PortalItlock.Web.Services;

/// Endringslisten mellom to versjoner av et prosjekt, til kunden eller til eget bruk.
public class RevisjonPdfService(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext, ProsjektRevisjonService revisjoner)
{
    private static readonly CultureInfo Nb = CultureInfo.GetCultureInfo("nb-NO");

    public async Task<byte[]?> GenerateAsync(int prosjektId, int fra, int til)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        var versjoner = (await revisjoner.HentAsync(prosjektId)).Select(r => r.Nr).ToHashSet();
        if (prosjekt is null || fra >= til || !versjoner.Contains(fra) || !versjoner.Contains(til))
        {
            return null;
        }
        var a = await revisjoner.InnholdAsync(prosjektId, fra);
        var b = await revisjoner.InnholdAsync(prosjektId, til);
        var priser = await revisjoner.PriserAsync(prosjektId, a.Concat(b).SelectMany(d => d.Varer).Select(v => v.ComponentId));
        var rader = ProsjektRevisjonService.Sammenlign(a, b, priser).Where(r => r.Type != RevType.Lik).ToList();
        var org = RapportProfil.Fra(tenantContext.Current);
        var kunde = prosjekt.KundeId is { } kid ? await db.Kunder.FindAsync(kid) : null;
        var (navnA, navnB) = (ProsjektRevisjon.NavnFor(fra), ProsjektRevisjon.NavnFor(til));

        return Document.Create(doc => doc.Page(page =>
        {
            ListePdfStil.Side(page);
            ListePdfStil.Topp(page, org, pdfLogo, "Endringsliste", prosjekt.Navn);
            page.Content().PaddingTop(12).Column(col =>
            {
                ListePdfStil.Info(col,
                    ("Kunde", kunde?.Navn ?? "–"),
                    ("Fra", navnA),
                    ("Til", navnB),
                    ("Utskrevet", DateTime.Now.ToString("dd.MM.yyyy")),
                    ("Varer eks. mva", Kr(rader.Sum(r => r.Kr))));

                if (rader.Count == 0)
                {
                    col.Item().Text("Ingen forskjeller mellom versjonene.");
                    return;
                }
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(2.2f);
                        c.RelativeColumn(1.6f);
                        c.RelativeColumn(3f);
                        c.RelativeColumn(3f);
                        c.ConstantColumn(72);
                    });
                    table.Header(h =>
                    {
                        ListePdfStil.HodeTekst(h.Cell(), "Dør");
                        ListePdfStil.HodeTekst(h.Cell(), "Hva");
                        ListePdfStil.HodeTekst(h.Cell(), "Før");
                        ListePdfStil.HodeTekst(h.Cell(), "Etter");
                        ListePdfStil.HodeTekst(h.Cell(), "Pris", hoyre: true);
                    });
                    foreach (var g in rader.GroupBy(r => r.DorId))
                    {
                        var d = g.First();
                        var forste = true;
                        foreach (var l in ProsjektRevisjonService.Linjer(g))
                        {
                            ListePdfStil.Rad(table.Cell(), false).Text(t =>
                            {
                                t.DefaultTextStyle(x => x.FontSize(8.5f));
                                if (forste)
                                {
                                    t.Span($"{d.Dornummer} {d.Rom}".Trim()).Bold();
                                    t.Line("");
                                    t.Span(d.Dor == RevType.Ny ? "Ny dør" : d.Dor == RevType.Fjernet ? "Fjernet dør" : "Endret").FontColor(ListePdfStil.Mut);
                                }
                            });
                            forste = false;
                            ListePdfStil.Rad(table.Cell(), false).Text(l.Hva).FontSize(8.5f);
                            var foer = ListePdfStil.Rad(table.Cell(), false).Text(l.Foer.Length == 0 ? "–" : l.Foer).FontSize(8.5f);
                            if (l.Foer.Length > 0 && l.Etter.Length == 0)
                            {
                                foer.Strikethrough();
                            }
                            ListePdfStil.Rad(table.Cell(), false).Text(l.Etter.Length == 0 ? "–" : l.Etter).FontSize(8.5f).Bold();
                            ListePdfStil.Rad(table.Cell(), false).AlignRight().Text(l.Kr == 0 ? "–" : Kr(l.Kr)).FontSize(8.5f);
                        }
                    }
                    ListePdfStil.SumRad(table.Cell().ColumnSpan(4)).Text("Sum varer eks. mva").Bold();
                    ListePdfStil.SumRad(table.Cell()).AlignRight().Text(Kr(rader.Sum(r => r.Kr))).Bold();
                });
            });
            ListePdfStil.Bunn(page, org, "Endringsliste");
        })).GeneratePdf();
    }

    private static string Kr(decimal v) => v == 0 ? "0 kr" : $"{(v > 0 ? "+" : "−")}{Math.Abs(v).ToString("N0", Nb)} kr";
}
