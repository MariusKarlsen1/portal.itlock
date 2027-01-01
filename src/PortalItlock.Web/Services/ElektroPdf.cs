using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Tilbudet som PDF, til kunden og til oss. Samme mal som «Enkelt tilbud» i Lås og beslag
// (TilbudEnkelPdf). Bygges bare av det kunden ser (ElektroKundeTilbud).
public static class ElektroPdf
{
    private static readonly System.Globalization.CultureInfo Kultur = System.Globalization.CultureInfo.GetCultureInfo("nb-NO");

    public static byte[] Lag(ElektroTilbud t, ElektroKundeTilbud v, Tenant? tenant, PdfLogo logo)
    {
        var org = RapportProfil.Fra(tenant);
        var signert = t.Status == ElektroStatus.Signert;
        var valgte = ElektroBeregning.Les<ElektroInnhold>(t.Innhold).Tillegg.SelectMany(ElektroBeregning.AlleLinjer).Where(l => l.Valgt).Select(l => l.Id).ToHashSet();
        var sum = ElektroBeregning.KundeSum(v, valgte);
        static string Kr(decimal d) => d.ToString("N2", Kultur);

        var linjer = new List<TilbudLinje>();
        var tall = new Dictionary<TilbudLinje, TilbudEnkelPdf.LinjeTall>();
        void Linje(string navn, TilbudEnkelPdf.LinjeTall x)
        {
            var l = new TilbudLinje { Navn = navn };
            linjer.Add(l);
            tall[l] = x;
        }
        var vis = v.Valg;
        var belop = ElektroBeregning.KundeBelop(v, valgte);
        // Vises rabatten, står enhetsprisen før rabatt. Ellers er den trukket fra.
        TilbudEnkelPdf.LinjeTall Tall(ElektroKundeLinje l) => new(
            $"{l.Antall.ToString("0.##", Kultur)} stk",
            l.Antall > 0 ? Kr(Math.Round((vis.Rabatt ? l.Pris : belop[l.Id]) / l.Antall, 2)) : "",
            $"{v.Rabatt.ToString("0.##", Kultur)} %", belop[l.Id], vis.Tekst ? l.Beskrivelse : null);
        void Del(ElektroKundeDel d, string over, Func<ElektroKundeLinje, bool> med)
        {
            var navn = over == "" ? d.Navn : $"{over} – {d.Navn}";
            var egne = d.Linjer.Where(med).ToList();
            if (egne.Count > 0)
            {
                linjer.Add(new TilbudLinje { Navn = navn, ErGruppering = true });
                egne.ForEach(l => Linje(l.Navn, Tall(l)));
            }
            d.Rom.ForEach(r => Del(r, navn, med));
        }
        v.Deler.ForEach(d => Del(d, "", _ => true));
        // Valgte tillegg er med i summen og står som egne grupper.
        v.Tillegg.ForEach(d => Del(d, "Tillegg", l => valgte.Contains(l.Id)));

        var tilbud = new Tilbud
        {
            Tittel = v.Navn, OpprettetDato = v.Dato ?? NorskTid.Idag, GyldigTil = v.GyldigTil,
            ForesporselBeskrivelse = v.Beskrivelse, VisForesporselIPdf = true,
            VisEnhetspris = vis.Enhetspris, EnkelVisBelop = vis.Belop, EnkelVisDelsum = vis.Delsum, EnkelVisMva = vis.Mva
        };
        var kunde = new[] { v.KundeNavn }.Concat((v.KundeAdresse ?? "").Split([',', '\n'])).Select(s => s?.Trim() ?? "").Where(s => s != "").ToList();
        var bunn = string.Join(" · ", new[] { org.Navn, org.Adresse, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var resten = signert ? [] : v.Tillegg.Select(d => (d.Navn, Linjer: ElektroBeregning.AlleLinjer(d).Where(l => !valgte.Contains(l.Id)).ToList())).Where(d => d.Linjer.Count > 0).ToList();

        return TilbudEnkelPdf.Lag(org, logo, tilbud, "Tilbud", signert ? " · signert" : "", bunn, kunde, null, v.Kontakt, linjer, [], vis.Rabatt, _ => 0, sum,
            nr: v.Nummer.ToString(), tallFor: l => tall[l], etter: Etter, sider: Angreskjema);

        void Etter(ColumnDescriptor col)
        {
            if (resten.Count > 0)
            {
                col.Item().EnsureSpace(80).PaddingTop(20).BorderBottom(1).BorderColor(ListePdfStil.Ink).PaddingBottom(4).Row(r =>
                {
                    r.RelativeItem().Text("Tillegg du kan velge (ikke med i summen)").FontSize(10).Bold();
                    r.ConstantItem(90).AlignRight().Text(v.ErPrivat ? "inkl. mva" : "eks. mva").FontSize(7).FontColor(ListePdfStil.Mut);
                });
                foreach (var (navn, valg) in resten)
                {
                    col.Item().EnsureSpace(40).PaddingTop(8).PaddingBottom(2).Text(navn).FontSize(10).Bold();
                    foreach (var l in valg)
                    {
                        col.Item().PaddingVertical(3).Row(r =>
                        {
                            r.RelativeItem().Text(x =>
                            {
                                x.Span(l.Navn);
                                if (vis.Tekst && !string.IsNullOrWhiteSpace(l.Beskrivelse))
                                {
                                    x.Span($"\n{l.Beskrivelse.Trim()}").FontSize(7.5f).FontColor(ListePdfStil.Mut);
                                }
                            });
                            r.ConstantItem(60).AlignRight().Text($"{l.Antall.ToString("0.##", Kultur)} stk");
                            r.ConstantItem(90).AlignRight().Text(Kr(l.Pris * (1 - v.Rabatt / 100) * (v.ErPrivat ? 1 + ElektroBeregning.Mva : 1)));
                        });
                    }
                }
            }
            if (v.Forbehold.Count > 0)
            {
                col.Item().EnsureSpace(50).PaddingTop(20).Text("Tilbudet forutsetter").FontSize(10).Bold();
                v.Forbehold.ForEach(f => col.Item().PaddingTop(2).Text("– " + f));
            }
            if (signert)
            {
                col.Item().ShowEntire().PaddingTop(22).Column(s =>
                {
                    s.Item().Text("Godtatt av kunden").FontSize(10).Bold();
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
        }

        void Angreskjema(IDocumentContainer doc)
        {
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
        }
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
