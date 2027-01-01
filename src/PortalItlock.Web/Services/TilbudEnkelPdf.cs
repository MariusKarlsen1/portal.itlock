using System.Globalization;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// «Enkelt tilbud»: kunde og firma øverst, linjene under og summen nederst. Rekkefølgen er
// forsiden fra Maler (huk på tilbudet), så forbehold og betingelser, og til slutt tilbudet.
public static class TilbudEnkelPdf
{
    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");
    private static readonly Color Strek = Color.FromHex("#1E2430");
    private static readonly Color Tynn = Color.FromHex("#D9DDE3");
    private static readonly Color Dempet = Color.FromHex("#5B6680");
    private const decimal Mva = 0.25m;

    // Enhetsprisen før rabatt. Veiledende pris når den stemmer med rabatten, ellers regnet tilbake.
    public static decimal ForRabatt(decimal utpris, decimal? veiledende, decimal rabatt)
    {
        if (rabatt <= 0 || rabatt >= 100) return utpris;
        return veiledende is { } v && Math.Abs(Math.Round(v * (1 - rabatt / 100m), 2) - utpris) <= 0.02m
            ? v : Math.Round(utpris / (1 - rabatt / 100m), 2);
    }

    // Et tømt tekstfelt kan ha igjen tomme avsnitt. Det skal ikke gi en blank side.
    private static bool HarTekst(string? html) => !string.IsNullOrWhiteSpace(html)
        && !string.IsNullOrWhiteSpace(System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<(?!img)[^>]*>", "")));

    /// Tekstene på en linje når antall og beløp ikke kan regnes rett fra linjen (Elektro).
    public sealed record LinjeTall(string Antall, string Pris, string Rabatt, decimal Belop, string? Under);

    public static byte[] Lag(RapportProfil org, PdfLogo logo, Tilbud tilbud, string tittel, string revTekst, string bunnLinje,
        List<string> kundeLinjer, string? deresKontakt, string? varKontakt, List<TilbudLinje> linjer,
        List<(string Navn, decimal Belop)> montering, bool visRabatt, Func<TilbudLinje, decimal> rabattFor, decimal totaltEks, Action<ColumnDescriptor>? dorer = null, Action<IDocumentContainer>? forside = null,
        Func<TilbudLinje, LinjeTall>? tallFor = null, Action<ColumnDescriptor>? etter = null, Action<IDocumentContainer>? sider = null, string? nr = null)
    {
        var visLinjer = linjer.Count > 0 || montering.Count > 0;
        var visPris = tilbud.VisEnhetspris;
        var visBelop = tilbud.EnkelVisBelop;
        var visDelsum = tilbud.EnkelVisDelsum;
        // Uten beløp på linjene er beløpskolonnene bare til delsummene.
        var belopKol = visBelop || (visDelsum && linjer.Any(l => l.ErGruppering));
        var visMva = tilbud.EnkelVisMva && belopKol;
        // Med mva på linjene står summen i tabellen, under kolonnene den hører til.
        var sumITabellen = visMva && visLinjer && dorer is null;
        var tall = (uint)(2 + (visPris ? 1 : 0) + (visRabatt ? 1 : 0)); // kolonnene før beløp eks. mva
        var alle = tall + (belopKol ? 1u : 0u) + (visMva ? 2u : 0u);
        var mva = Math.Round(totaltEks * Mva, 2);
        static string Kr(decimal v) => v.ToString("N2", Kultur);
        static string Inkl(decimal v) => Kr(v + Math.Round(v * Mva, 2));

        void Bunn(PageDescriptor page) => page.Footer().PaddingTop(8).Row(r =>
        {
            r.RelativeItem().Text(bunnLinje).FontSize(7).FontColor(Dempet).ClampLines(1);
            r.ConstantItem(120).AlignRight().Text(x =>
            {
                x.DefaultTextStyle(s => s.FontSize(7).FontColor(Dempet));
                x.Span("Side ");
                x.CurrentPageNumber();
                x.Span(" / ");
                x.TotalPages();
            });
        });

        // Forbehold og betingelser står på egen side foran tilbudet.
        void Forbehold(IDocumentContainer doc) => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(1.7f, Unit.Centimetre);
            page.MarginVertical(1.4f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Strek).LineHeight(1.25f));
            page.Header().PaddingBottom(22).Row(r =>
            {
                r.RelativeItem().AlignBottom().Column(c =>
                {
                    c.Item().Text($"{tittel} {nr ?? tilbud.Nr}{revTekst}").FontColor(Dempet);
                    c.Item().Text(tilbud.Tittel).FontSize(12).Bold();
                });
                r.ConstantItem(220).Element(e => org.TegnLogo(e, logo, 34, hoyrestilt: true));
            });
            page.Content().Column(col => ForsideRenderer.Render(col, tilbud.Forside!));
            Bunn(page);
        });

        return Document.Create(doc => { forside?.Invoke(doc); if (HarTekst(tilbud.Forside)) { Forbehold(doc); } doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(1.7f, Unit.Centimetre);
            page.MarginVertical(1.4f, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Strek).LineHeight(1.25f));

            page.Content().Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().PaddingTop(34).Column(c =>
                    {
                        foreach (var l in kundeLinjer) c.Item().Text(l).FontSize(10);
                    });
                    r.ConstantItem(220).Column(c =>
                    {
                        c.Item().Element(e => org.TegnLogo(e, logo, 34, hoyrestilt: true));
                        c.Item().PaddingTop(8).AlignRight().Text(org.Navn).Bold();
                        foreach (var l in new[] { org.Adresse, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}", org.Telefon is null ? null : $"Telefon {org.Telefon}", org.Epost, org.Nettside })
                        {
                            if (!string.IsNullOrWhiteSpace(l)) c.Item().AlignRight().Text(l).FontSize(8.5f);
                        }
                    });
                });

                col.Item().PaddingTop(26).Text($"{tittel}{revTekst}").FontSize(20).Bold();
                // Tilbudet og kontaktene til venstre, datoene til høyre, med en kant i fargen.
                col.Item().PaddingTop(8).BorderLeft(2.2f).BorderColor(org.Aksent).PaddingLeft(10).Row(r =>
                {
                    static void F(ColumnDescriptor k, float bredde, string navn, string? verdi)
                    {
                        if (string.IsNullOrWhiteSpace(verdi)) return;
                        k.Item().PaddingVertical(2).Row(rad =>
                        {
                            rad.ConstantItem(bredde).Text(navn).FontColor(Dempet);
                            rad.RelativeItem().PaddingRight(10).Text(verdi.Trim()).SemiBold();
                        });
                    }
                    r.RelativeItem(1.5f).Column(k =>
                    {
                        F(k, 88, $"{tittel}snummer", nr ?? tilbud.Nr);
                        F(k, 88, "Gjelder", tilbud.Tittel);
                        F(k, 88, "Deres kontakt", deresKontakt);
                        F(k, 88, "Vår kontakt", varKontakt);
                    });
                    r.RelativeItem().Column(k =>
                    {
                        F(k, 66, "Dato", tilbud.OpprettetDato.ToString("dd.MM.yyyy"));
                        F(k, 66, "Gyldig til", tilbud.GyldigTil?.ToString("dd.MM.yyyy"));
                        F(k, 66, "Levering", tilbud.Leveringstid);
                    });
                });

                if (tilbud.VisForesporselIPdf && !string.IsNullOrWhiteSpace(tilbud.ForesporselBeskrivelse))
                {
                    col.Item().PaddingTop(16).Text(tilbud.ForesporselBeskrivelse.Trim()).LineHeight(1.35f);
                }

                if (visLinjer)
                col.Item().PaddingTop(20).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn();
                        c.ConstantColumn(46);
                        if (visPris) c.ConstantColumn(62);
                        if (visRabatt) c.ConstantColumn(40);
                        if (belopKol) c.ConstantColumn(68);
                        if (visMva) { c.ConstantColumn(60); c.ConstantColumn(70); }
                    });
                    t.Header(h =>
                    {
                        void H(string navn, string? under = null, bool hoyre = true)
                        {
                            var c = h.Cell().BorderBottom(1).BorderColor(Strek).PaddingVertical(4).PaddingLeft(hoyre ? 4 : 0);
                            (hoyre ? c.AlignRight() : c).Text(x =>
                            {
                                if (hoyre) x.AlignRight();
                                x.Line(navn).FontSize(8.5f).Bold();
                                x.Span(under ?? " ").FontSize(7).FontColor(Dempet);
                            });
                        }
                        H("Beskrivelse", hoyre: false);
                        H("Antall");
                        if (visPris) H("Enh.pris", "eks. mva");
                        if (visRabatt) H("Rabatt");
                        if (belopKol) H("Beløp", "eks. mva");
                        if (visMva) { H("Mva", "25 %"); H("Beløp", "inkl. mva"); }
                    });

                    void Tall(string s, bool fet = false, bool strek = false)
                    {
                        var c = t.Cell();
                        var txt = (strek ? c.BorderTop(0.5f).BorderColor(Tynn) : c).PaddingVertical(3).PaddingLeft(4).AlignRight().Text(s);
                        if (fet) txt.Bold();
                    }
                    void Linje(string navn, string antall, string pris, string rabatt, decimal belop, string? varenr = null, string? under = null)
                    {
                        t.Cell().PaddingVertical(3).Text(x =>
                        {
                            x.Span(navn);
                            if (!string.IsNullOrWhiteSpace(varenr) && tilbud.EnkelVisVarenr)
                            {
                                x.Span($"\n{varenr.Trim()}").FontSize(7.5f).FontColor(Dempet);
                            }
                            if (!string.IsNullOrWhiteSpace(under))
                            {
                                x.Span($"\n{under.Trim()}").FontSize(7.5f).FontColor(Dempet);
                            }
                        });
                        Tall(antall);
                        if (visPris) Tall(pris);
                        if (visRabatt) Tall(rabatt);
                        if (belopKol) Tall(visBelop ? Kr(belop) : "");
                        if (visMva) { Tall(visBelop ? Kr(Math.Round(belop * Mva, 2)) : ""); Tall(visBelop ? Inkl(belop) : ""); }
                    }
                    void Gruppe(string navn, string? tekst)
                    {
                        if (!string.IsNullOrWhiteSpace(navn)) t.Cell().ColumnSpan(alle).PaddingTop(10).PaddingBottom(2).Text(navn.Trim()).FontSize(10).Bold();
                        if (!string.IsNullOrWhiteSpace(tekst)) t.Cell().ColumnSpan(alle).PaddingBottom(4).Text(tekst.Trim()).Italic();
                    }
                    void Delsum(decimal sum)
                    {
                        t.Cell().ColumnSpan(tall).BorderTop(0.5f).BorderColor(Tynn).PaddingVertical(3).Text("Delsum").SemiBold();
                        Tall(Kr(sum), true, true);
                        if (visMva) { Tall("", false, true); Tall(Inkl(sum), true, true); }
                    }

                    decimal? delsum = null;
                    var iGruppe = 0;
                    void Slutt()
                    {
                        if (visDelsum && delsum is { } d && iGruppe > 0) Delsum(d);
                        delsum = null;
                        iGruppe = 0;
                    }
                    foreach (var l in linjer)
                    {
                        if (l.ErGruppering)
                        {
                            Slutt();
                            Gruppe(l.Navn, l.Beskrivelse);
                            delsum = 0;
                            continue;
                        }
                        if (tallFor is not null)
                        {
                            var x = tallFor(l);
                            Linje(l.Navn, x.Antall, x.Pris, x.Rabatt, x.Belop, under: x.Under);
                            delsum += x.Belop;
                            iGruppe++;
                            continue;
                        }
                        var rabatt = visRabatt ? rabattFor(l) : 0;
                        var belop = l.Utpris * l.Antall;
                        Linje(l.Navn, $"{l.Antall} {(string.IsNullOrWhiteSpace(l.Enhet) ? "stk" : l.Enhet)}", Kr(ForRabatt(l.Utpris, l.PrisVeiledende, rabatt)),
                            rabatt > 0 ? $"{rabatt.ToString("0.##", Kultur)} %" : "", belop, l.Component?.Produktkode);
                        delsum += belop;
                        iGruppe++;
                    }
                    var harGrupper = linjer.Any(l => l.ErGruppering);
                    Slutt();
                    if (montering.Count > 0)
                    {
                        if (harGrupper)
                        {
                            Gruppe("Montering", null);
                            delsum = 0;
                        }
                        foreach (var (navn, belop) in montering)
                        {
                            Linje(navn, "1 stk", Kr(belop), "", belop);
                            delsum += belop;
                            iGruppe++;
                        }
                        Slutt();
                    }

                    if (sumITabellen)
                    {
                        t.Cell().ColumnSpan(tall).PaddingTop(12).BorderTop(1).BorderColor(Strek).PaddingVertical(4).Text("Sum").Bold().FontSize(10.5f);
                        foreach (var v in new[] { totaltEks, mva, totaltEks + mva })
                        {
                            t.Cell().PaddingTop(12).BorderTop(1).BorderColor(Strek).PaddingVertical(4).AlignRight().Text(Kr(v)).Bold();
                        }
                    }
                });

                dorer?.Invoke(col);

                if (!sumITabellen)
                col.Item().PaddingTop(dorer is not null ? 10 : visLinjer ? 0 : 12).ShowEntire().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(100); });
                    void Sum(string navn, decimal v, bool fet, bool forst)
                    {
                        var c = t.Cell().PaddingTop(forst ? 12 : 0).BorderTop(forst || fet ? 1 : 0).BorderColor(Strek).PaddingVertical(4).Text(navn);
                        var b = t.Cell().PaddingTop(forst ? 12 : 0).BorderTop(forst || fet ? 1 : 0).BorderColor(Strek).PaddingVertical(4).AlignRight().Text(Kr(v));
                        if (fet) { c.Bold().FontSize(10.5f); b.Bold(); }
                    }
                    Sum("Sum eks. mva", totaltEks, false, true);
                    Sum("Mva 25 %", mva, false, false);
                    Sum("Sum inkl. mva", totaltEks + mva, true, false);
                });

                etter?.Invoke(col);
            });

            Bunn(page);
        }); sider?.Invoke(doc); }).GeneratePdf();
    }
}
