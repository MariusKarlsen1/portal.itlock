using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Malen for vareimport (Varer → Importer varer), som PDF til utskrift og som Excel-fil å fylle ut.
// Kolonnene og reglene er de samme som PrisimportService leser: overskriftene her blir gjenkjent
// automatisk av AutoMatchKolonner, så kolonnevalget i steg 2 stemmer uten at noe må endres.
public class VareimportMal(ApplicationDbContext db, ITenantContext tenantContext, PdfLogo logo)
{
    public sealed record Kolonne(string Overskrift, string Innhold, string Eksempel, bool Pakrevd = false);

    // Rekkefølgen betyr noe: «Varenavn» må stå før «Varenavn 2», ellers kan navnet bli hentet fra feil kolonne.
    public static readonly Kolonne[] Kolonner =
    [
        new("Artikkelnr", "Leverandørens varenummer. Varer med samme nummer i portalen blir oppdatert, nye nummer blir nye varer.", "1560", true),
        new("Varenavn", "Navnet på varen. Påkrevd for nye varer.", "Låskasse 1560"),
        new("Varenavn 2", "Ekstra navnelinje.", "Smal profil"),
        new("Beskrivelse", "Lengre beskrivelse av varen.", "Låskasse for smalprofildør"),
        new("GTIN", "Strekkode (EAN/GTIN).", "7038520015601"),
        new("Varegruppe", "Leverandørens varegruppe eller kategori.", "Låskasser"),
        new("Overflate", "Overflate eller farge.", "Rst"),
        new("Konsept", "Serie eller konsept.", "ASSA 1560"),
        new("Enhet", "Stk, Par, M eller Sett. Tallene 1–4 betyr det samme.", "Stk"),
        new("Nettopris", "Innkjøpspris uten mva. Brukes bare når varen ikke har rabattgruppe.", "845,00"),
        new("Veiledende pris", "Leverandørens veiledende pris uten mva.", "1 290,00"),
        new("Rabattgruppe", "Koden til en rabattgruppe som finnes i portalen. Da regnes nettoprisen ut fra veiledende pris.", "A1"),
        new("Komponenttype", "Navnet på en komponenttype som finnes i portalen, for eksempel Låskasse.", "Låskasse"),
        new("Produktgruppe", "Produktgruppe. Finnes den ikke, blir den opprettet.", "Mekanisk"),
        new("Lagervare (J/N)", "J = lagervare, N = ikke lagervare. Tomt = uendret.", "J"),
        new("Inaktiv (A/I)", "A = aktiv, I = inaktiv. Tomt = uendret.", "A"),
    ];

    private static readonly string[] Regler =
    [
        "Bruk første ark i filen, og ha overskriftene på første rad.",
        "Én vare per rad. Tomme rader hoppes over.",
        "Artikkelnr må være fylt ut på alle rader. Nye varer må også ha Varenavn.",
        "Priser skrives som tall uten mva, med komma eller punktum. «kr» og mellomrom er greit.",
        "Kolonner du ikke trenger kan slettes. Rekkefølgen er valgfri, men Varenavn må stå før Varenavn 2.",
        "Lagre som Excel (.xlsx). Nye varer blir inaktive til du har sjekket dem.",
    ];

    public async Task<byte[]> PdfAsync()
    {
        var typer = await db.ComponentTypes.AsNoTracking().OrderBy(t => t.Sortering).ThenBy(t => t.Navn).Select(t => t.Navn).ToListAsync();
        var grupper = await db.Rabattgrupper.AsNoTracking().OrderBy(r => r.Leverandor).ThenBy(r => r.Kode)
            .Select(r => new { r.Kode, r.Navn, r.Leverandor, r.RabattProsent }).ToListAsync();
        var org = RapportProfil.Fra(tenantContext.Current);
        var mut = ListePdfStil.Mut;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                ListePdfStil.Topp(page, org, logo, "Mal for vareimport", "Slik må Excel-filen se ut");
                page.Content().Column(col =>
                {
                    col.Spacing(4);
                    col.Item().PaddingBottom(8).Text("Kolonner").FontSize(11).Bold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(105);
                            c.RelativeColumn();
                            c.ConstantColumn(105);
                        });
                        t.Header(h =>
                        {
                            h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Overskrift i filen"));
                            h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Hva som skal stå der"));
                            h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Eksempel"));
                        });
                        foreach (var k in Kolonner)
                        {
                            t.Cell().Element(ListePdfStil.RadTynn).Text(x =>
                            {
                                x.Span(k.Overskrift).SemiBold();
                                if (k.Pakrevd)
                                {
                                    x.Span("  påkrevd").FontSize(7.5f).Bold().FontColor(org.Aksent);
                                }
                            });
                            t.Cell().Element(ListePdfStil.RadTynn).Text(k.Innhold);
                            t.Cell().Element(ListePdfStil.RadTynn).Text(k.Eksempel).FontColor(mut);
                        }
                    });

                    col.Item().PaddingTop(16).PaddingBottom(4).Text("Regler").FontSize(11).Bold();
                    for (var i = 0; i < Regler.Length; i++)
                    {
                        var nr = i + 1;
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(16).Text($"{nr}.").FontColor(mut);
                            r.RelativeItem().Text(Regler[nr - 1]);
                        });
                    }

                    if (typer.Count > 0)
                    {
                        col.Item().PaddingTop(16).PaddingBottom(4).Text("Komponenttyper i portalen").FontSize(11).Bold();
                        col.Item().Text(string.Join(" · ", typer)).FontColor(mut);
                    }

                    if (grupper.Count > 0)
                    {
                        col.Item().PaddingTop(16).PaddingBottom(4).Text("Rabattgrupper i portalen").FontSize(11).Bold();
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(70);
                                c.RelativeColumn();
                                c.RelativeColumn();
                                c.ConstantColumn(55);
                            });
                            t.Header(h =>
                            {
                                h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Kode"));
                                h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Navn"));
                                h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Leverandør"));
                                h.Cell().Element(c => ListePdfStil.HodeTynn(c, "Rabatt", hoyre: true));
                            });
                            foreach (var g in grupper)
                            {
                                t.Cell().Element(ListePdfStil.RadTynn).Text(g.Kode).SemiBold();
                                t.Cell().Element(ListePdfStil.RadTynn).Text(g.Navn);
                                t.Cell().Element(ListePdfStil.RadTynn).Text(g.Leverandor).FontColor(mut);
                                t.Cell().Element(ListePdfStil.RadTynn).AlignRight().Text($"{g.RabattProsent:0.##} %");
                            }
                        });
                    }
                });
                ListePdfStil.Bunn(page, org, "Mal for vareimport");
            });
        }).GeneratePdf();
    }

    // Excel-filen: overskriftene på rad 1 og én eksempelrad som viser formatet. Eksempelraden må slettes før import.
    public static byte[] Excel()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Varer");
        for (var i = 0; i < Kolonner.Length; i++)
        {
            var k = Kolonner[i];
            var hode = ws.Cell(1, i + 1);
            hode.Value = k.Overskrift;
            hode.Style.Font.Bold = true;
            hode.CreateComment().AddText(k.Innhold);
            var eks = ws.Cell(2, i + 1);
            eks.Value = k.Eksempel;
            eks.Style.Font.FontColor = XLColor.Gray;
            eks.Style.Font.Italic = true;
        }
        ws.Cell(2, 1).CreateComment().AddText("Eksempelrad. Slett denne raden før du importerer.");
        ws.Row(1).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(8, 40);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
