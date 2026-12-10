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
                        c.RelativeColumn(3f);
                        c.RelativeColumn(3f);
                        c.ConstantColumn(60);
                        c.ConstantColumn(78);
                    });
                    table.Header(h =>
                    {
                        ListePdfStil.HodeTekst(h.Cell(), navnA);
                        ListePdfStil.HodeTekst(h.Cell(), navnB);
                        ListePdfStil.HodeTekst(h.Cell(), "Endring");
                        ListePdfStil.HodeTekst(h.Cell(), "Pris", hoyre: true);
                    });
                    foreach (var g in rader.GroupBy(r => r.DorId))
                    {
                        var d = g.First();
                        table.Cell().ColumnSpan(4).PaddingTop(8).BorderBottom(0.75f).BorderColor(ListePdfStil.Ramme).PaddingVertical(3).PaddingHorizontal(6).Text(t =>
                        {
                            t.Span($"Dør {d.Dornummer}").Bold();
                            t.Span($"  {d.Rom}{(d.Dor == RevType.Ny ? "  ·  Ny dør" : d.Dor == RevType.Fjernet ? "  ·  Fjernet dør" : "")}").FontColor(ListePdfStil.Mut);
                        });
                        foreach (var r in g)
                        {
                            ListePdfStil.Rad(table.Cell(), false).Text(Side(r, r.Fra, r.FraTekst)).FontSize(8.5f);
                            ListePdfStil.Rad(table.Cell(), false).Text(Side(r, r.Til, r.TilTekst)).FontSize(8.5f);
                            ListePdfStil.Rad(table.Cell(), false).Text(r.Type switch { RevType.Ny => "Ny", RevType.Fjernet => "Fjernet", _ => "Endret" }).FontSize(8.5f);
                            ListePdfStil.Rad(table.Cell(), false).AlignRight().Text(r.Kr == 0 ? "" : Kr(r.Kr)).FontSize(8.5f);
                        }
                    }
                    ListePdfStil.SumRad(table.Cell().ColumnSpan(3)).Text("Sum varer eks. mva").Bold();
                    ListePdfStil.SumRad(table.Cell()).AlignRight().Text(Kr(rader.Sum(r => r.Kr))).Bold();
                });
            });
            ListePdfStil.Bunn(page, org, "Endringsliste");
        })).GeneratePdf();
    }

    private static string Side(RevRad r, int antall, string tekst) =>
        tekst.Length == 0 ? "–" : r.Felt == "dør" ? tekst : r.Felt is not null ? $"{r.Navn}: {tekst}" : $"{antall} × {tekst}";

    private static string Kr(decimal v) => v == 0 ? "0 kr" : $"{(v > 0 ? "+" : "−")}{Math.Abs(v).ToString("N0", Nb)} kr";
}
