using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Tilbudet som PDF, til kunden og til oss. Bygges bare av det kunden ser (ElektroKundeTilbud).
public static class ElektroPdf
{
    public static byte[] Lag(ElektroTilbud t, ElektroKundeTilbud v, Tenant? tenant, PdfLogo logo)
    {
        var org = RapportProfil.Fra(tenant);
        var signert = t.Status == ElektroStatus.Signert;
        var valgte = ElektroBeregning.Les<ElektroInnhold>(t.Innhold).Tillegg.SelectMany(ElektroBeregning.AlleLinjer).Where(l => l.Valgt).Select(l => l.Id).ToHashSet();
        var mva = v.ErPrivat ? 1 + ElektroBeregning.Mva : 1;
        string Pris(decimal d) => ElektroService.Kr(Math.Round(d * mva, MidpointRounding.AwayFromZero));
        var sum = ElektroBeregning.KundeSum(v, valgte);
        var medMva = Math.Round(sum * (1 + ElektroBeregning.Mva), MidpointRounding.AwayFromZero);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                ListePdfStil.Topp(page, org, logo, signert ? "Signert tilbud" : "Tilbud", v.Navn);
                page.Content().PaddingTop(12).Column(col =>
                {
                    ListePdfStil.Fakta(col, ("Kunde", v.KundeNavn), ("Adresse", v.KundeAdresse), ("Tilbud", v.Nummer.ToString()),
                        ("Dato", v.Dato?.ToString("dd.MM.yyyy")), ("Gyldig til", v.GyldigTil?.ToString("dd.MM.yyyy")));
                    if (!string.IsNullOrWhiteSpace(v.Kontakt))
                    {
                        col.Item().PaddingBottom(8).Text($"Kontaktperson: {string.Join(" · ", new[] { v.Kontakt, org.Telefon, v.KontaktEpost }.Where(s => !string.IsNullOrWhiteSpace(s)))}").FontSize(9);
                    }
                    if (!string.IsNullOrWhiteSpace(v.Beskrivelse))
                    {
                        col.Item().PaddingBottom(10).Text(v.Beskrivelse).FontSize(10);
                    }

                    void Linje(ElektroKundeLinje l, float innrykk, bool visPris) => col.Item().BorderBottom(0.5f).BorderColor(ListePdfStil.Linje).PaddingVertical(4).PaddingLeft(innrykk).Row(r =>
                    {
                        r.RelativeItem().Text(x =>
                        {
                            x.Span(l.Navn);
                            if (!string.IsNullOrWhiteSpace(l.Beskrivelse))
                            {
                                x.Span($"  {l.Beskrivelse}").FontSize(8).FontColor(ListePdfStil.Mut);
                            }
                        });
                        r.ConstantItem(50).AlignRight().Text($"{l.Antall:0.##} stk");
                        r.ConstantItem(85).AlignRight().Text(visPris ? Pris(l.Pris) : "");
                    });
                    void Del(ElektroKundeDel d, float innrykk)
                    {
                        col.Item().EnsureSpace(45).PaddingTop(innrykk == 0 ? 10 : 5).BorderBottom(innrykk == 0 ? 0.9f : 0.5f).BorderColor(innrykk == 0 ? ListePdfStil.Ink : ListePdfStil.Linje).PaddingBottom(3).PaddingLeft(innrykk).Row(r =>
                        {
                            r.RelativeItem().Text(d.Navn).FontSize(innrykk == 0 ? 11 : 9.5f).Bold();
                            r.ConstantItem(100).AlignRight().Text(v.VisPriser ? Pris(d.Sum) : "").Bold();
                        });
                        d.Rom.ForEach(x => Del(x, innrykk + 10));
                        d.Linjer.ForEach(l => Linje(l, innrykk + 10, v.VisPriser));
                    }
                    v.Deler.ForEach(d => Del(d, 0));

                    // Signert: bare det kunden valgte. Ellers alle tilleggene med pris.
                    var tillegg = v.Tillegg.Select(d => (d.Navn, Linjer: ElektroBeregning.AlleLinjer(d).Where(l => !signert || valgte.Contains(l.Id)).ToList())).Where(d => d.Linjer.Count > 0).ToList();
                    if (tillegg.Count > 0)
                    {
                        col.Item().EnsureSpace(60).PaddingTop(14).Text(signert ? "Valgte tillegg" : "Tillegg du kan velge (ikke med i summen)").FontSize(11).Bold();
                        foreach (var (navn, linjer) in tillegg)
                        {
                            col.Item().PaddingTop(4).Text(navn).SemiBold();
                            linjer.ForEach(l => Linje(l, 10, true));
                        }
                    }

                    col.Item().ShowEntire().PaddingTop(14).AlignRight().Width(230).Column(s =>
                    {
                        void Rad(string a, string b, bool stor = false) => s.Item().BorderTop(stor ? 0.9f : 0).BorderColor(ListePdfStil.Ink).PaddingVertical(3).Row(r =>
                        {
                            r.RelativeItem().Text(x => Tekst(x, a));
                            r.AutoItem().Text(x => Tekst(x, b));
                            void Tekst(TextDescriptor x, string tekst)
                            {
                                var s2 = x.Span(tekst).FontSize(stor ? 12 : 9);
                                if (stor)
                                {
                                    s2.Bold();
                                }
                            }
                        });
                        if (v.Rabatt > 0)
                        {
                            Rad("Rabatt", $"{v.Rabatt:0.##} %");
                        }
                        Rad("Sum eks. mva", ElektroService.Kr(sum));
                        Rad("Mva 25 %", ElektroService.Kr(medMva - sum));
                        Rad("Totalt inkl. mva", ElektroService.Kr(medMva), true);
                        s.Item().Text(v.ErPrivat ? "Prisene over er inkl. mva." : "Prisene over er eks. mva.").FontSize(7.5f).FontColor(ListePdfStil.Mut);
                    });

                    if (v.Forbehold.Count > 0)
                    {
                        col.Item().EnsureSpace(50).PaddingTop(14).Text("Tilbudet forutsetter").Bold();
                        v.Forbehold.ForEach(f => col.Item().PaddingTop(2).Text("– " + f));
                    }

                    if (signert)
                    {
                        col.Item().ShowEntire().PaddingTop(20).Column(s =>
                        {
                            s.Item().Text("Godtatt av kunden").FontSize(11).Bold();
                            if (Bilde(t.Signatur) is { } bilde)
                            {
                                s.Item().PaddingTop(4).Width(200).Height(67).Image(bilde).FitArea();
                            }
                            s.Item().Width(220).BorderTop(0.6f).BorderColor(ListePdfStil.Ink).PaddingTop(3).Text($"{t.SignertAv}, {t.SignertDato:dd.MM.yyyy}").SemiBold();
                            s.Item().PaddingTop(3).Text($"Ønsket oppstart: {t.Oppstart}");
                            if (v.Angrerett)
                            {
                                s.Item().PaddingTop(3).Text(t.StartForFrist
                                    ? "Kunden ønsker at arbeidet starter før angrefristen er ute, og forstår at det som er utført må betales ved angring."
                                    : "Kunden har ikke bedt om at arbeidet starter før angrefristen er ute.");
                            }
                        });
                    }
                });
                ListePdfStil.Bunn(page, org, $"Tilbud {v.Nummer}");
            });

            if (v.Angrerett)
            {
                doc.Page(page =>
                {
                    ListePdfStil.Side(page);
                    ListePdfStil.Topp(page, org, logo, "Angreskjema", $"Tilbud {v.Nummer} · {v.Navn}");
                    page.Content().PaddingTop(16).Column(c =>
                    {
                        c.Spacing(14);
                        c.Item().Text("Fyll ut og send inn dette skjemaet hvis du vil gå fra avtalen. Fristen er 14 dager fra dagen avtalen ble inngått.").FontSize(10);
                        c.Item().Text($"Til: {org.Bunntekst}").FontSize(10);
                        c.Item().Text($"Jeg/vi underretter herved om at jeg/vi ønsker å gå fra min/vår avtale om følgende tjeneste: {v.Navn} (tilbud {v.Nummer})").FontSize(10);
                        foreach (var felt in new[] { "Avtalen ble inngått (dato)", "Navn", "Adresse", "Underskrift (hvis skjemaet sendes på papir)", "Dato" })
                        {
                            c.Item().PaddingTop(10).BorderBottom(0.6f).BorderColor(ListePdfStil.Ink).PaddingBottom(18).Text(felt).FontSize(8).FontColor(ListePdfStil.Mut);
                        }
                    });
                    ListePdfStil.Bunn(page, org, $"Tilbud {v.Nummer}");
                });
            }
        }).GeneratePdf();
    }

    private static Image? Bilde(string? dataUrl)
    {
        try
        {
            return dataUrl is null ? null : Image.FromBinaryData(Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]));
        }
        catch (Exception)
        {
            return null;
        }
    }
}
