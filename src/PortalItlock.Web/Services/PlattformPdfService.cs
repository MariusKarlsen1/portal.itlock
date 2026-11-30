using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// PDF-ene adminportalen lager, med Full Kontroll-profil:
// - Tilbud og lisensoversikt for én organisasjon (fra abonnementet)
// - Prislisten med pakker, lisenser og tillegg
// - Lisens- og tjenestevilkår med databehandleravtale
// - Fakturagrunnlag for én periode, satt opp som en vanlig faktura
public class PlattformPdfService(PlatformDbContext db, AbonnementService abonnement, PlattformOppsettService oppsett, IWebHostEnvironment env)
{
    private static readonly CultureInfo Nb = CultureInfo.GetCultureInfo("nb-NO");
    private static readonly Color Aksent = Color.FromHex("#1F4E8C");
    private static readonly Color AksentLys = Color.FromHex("#E7EEF8");
    private static readonly Color Ink = Color.FromHex("#292927");
    private static readonly Color Dempet = Color.FromHex("#5C6270");
    private static readonly Color Linje = Color.FromHex("#E0E3E8");
    private static readonly Color Rad = Color.FromHex("#F7F8FA");

    private static string Kr(decimal v) => v.ToString("#,##0", Nb) + " kr";
    private static string Kr2(decimal v) => v.ToString("#,##0.00", Nb);

    private byte[]? Logo()
    {
        var fil = Path.Combine(env.WebRootPath, "fullkontroll-logo-mark.png");
        return File.Exists(fil) ? File.ReadAllBytes(fil) : null;
    }

    private static void Side(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(1.9f, Unit.Centimetre);
        page.MarginTop(1.5f, Unit.Centimetre);
        page.MarginBottom(1.3f, Unit.Centimetre);
        page.DefaultTextStyle(x => x.FontSize(9.5f).FontColor(Ink).LineHeight(1.35f));
    }

    private void Hode(IContainer c, PlattformInnstillinger inn, string hoyre)
    {
        c.Row(row =>
        {
            row.RelativeItem().Row(r =>
            {
                if (Logo() is { } logo)
                {
                    r.ConstantItem(30).Height(30).Image(logo).FitArea();
                    r.ConstantItem(8);
                }

                r.RelativeItem().AlignMiddle().Column(k =>
                {
                    k.Item().Text("Full Kontroll").FontSize(15).Bold().FontColor(Ink);
                    k.Item().Text($"levert av {inn.Firmanavn}").FontSize(8).FontColor(Dempet);
                });
            });
            row.ConstantItem(170).AlignRight().AlignMiddle().Text(hoyre).FontSize(8.5f).FontColor(Dempet);
        });
    }

    private static void Bunn(IContainer c, PlattformInnstillinger inn)
    {
        c.PaddingTop(6).BorderTop(0.75f).BorderColor(Linje).PaddingTop(5).Row(row =>
        {
            var deler = new[] { inn.Firmanavn, inn.OrgNr is { Length: > 0 } o ? $"Org.nr. {o}" : null, inn.Epost, inn.Telefon, inn.Nettside }
                .Where(s => !string.IsNullOrWhiteSpace(s));
            row.RelativeItem().Text(string.Join("  ·  ", deler)).FontSize(7.5f).FontColor(Dempet);
            row.ConstantItem(60).AlignRight().Text(t =>
            {
                t.Span("Side ").FontSize(7.5f).FontColor(Dempet);
                t.CurrentPageNumber().FontSize(7.5f).FontColor(Dempet);
                t.Span(" av ").FontSize(7.5f).FontColor(Dempet);
                t.TotalPages().FontSize(7.5f).FontColor(Dempet);
            });
        });
    }

    private static void Overskrift(ColumnDescriptor col, string tekst) =>
        col.Item().PaddingTop(14).PaddingBottom(4).Text(tekst).FontSize(12.5f).Bold().FontColor(Aksent);

    // Tekst med «## » som overskrift, «- » som punkt og tom linje som avsnitt.
    private static void Brodtekst(ColumnDescriptor col, string? tekst, string leverandor)
    {
        foreach (var linje in (tekst ?? "").Replace("{Leverandor}", leverandor).Replace("\r", "").Split('\n'))
        {
            var l = linje.Trim();
            if (l.Length == 0)
            {
                col.Item().Height(4);
            }
            else if (l.StartsWith("## "))
            {
                col.Item().PaddingTop(10).PaddingBottom(2).Text(l[3..]).FontSize(11).Bold().FontColor(Aksent);
            }
            else if (l.StartsWith("- "))
            {
                col.Item().PaddingLeft(10).Row(r =>
                {
                    r.ConstantItem(10).Text("•").FontColor(Aksent);
                    r.RelativeItem().Text(l[2..]);
                });
            }
            else
            {
                col.Item().Text(l);
            }
        }
    }

    private static void TabellHode(TableDescriptor t, params (string Tekst, bool Hoyre)[] kolonner)
    {
        t.Header(h =>
        {
            foreach (var (tekst, hoyre) in kolonner)
            {
                var celle = h.Cell().Background(AksentLys).PaddingVertical(5).PaddingHorizontal(6);
                (hoyre ? celle.AlignRight() : celle).Text(tekst).FontSize(8).Bold().FontColor(Aksent);
            }
        });
    }

    private static IContainer Celle(IContainer c, bool hoyre = false, bool sum = false)
    {
        var x = c.BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(5).PaddingHorizontal(6);
        if (sum)
        {
            x = x.Background(Rad);
        }

        return hoyre ? x.AlignRight() : x;
    }

    // ---------- Tilbud (forslag tilbud-full-kontroll-forslag.html) ----------
    // Tre sider: forside med «kort fortalt», flyten og rollene; hvorfor Full
    // Kontroll og prisen satt sammen fra abonnementet; kom i gang, trygghet,
    // betingelser og signatur.

    private static readonly Color Navy = Color.FromHex("#0F1B33");
    private static readonly Color BlaaLys = Color.FromHex("#8FB2F5");
    private static readonly Color Gra = Color.FromHex("#F7F8FA");
    private static readonly Color GronnTekst = Color.FromHex("#2E7D4F");
    private static readonly Color GronnBg = Color.FromHex("#E8F4EC");
    private static readonly Color Oransje = Color.FromHex("#B4501A");
    private static readonly Color MenyTekst = Color.FromHex("#C3CCDD");

    private static void Eyebrow(ColumnDescriptor col, string tekst, float topp = 0) =>
        col.Item().PaddingTop(topp).Text(tekst.ToUpperInvariant()).FontSize(7.5f).Bold().LetterSpacing(0.12f).FontColor(Aksent);

    // Overskrift der en del står i kursiv blå, som på nettsiden.
    private static void Tittel(ColumnDescriptor col, string vanlig, string kursiv, string etter = "") =>
        col.Item().PaddingTop(2).PaddingBottom(5).Text(t =>
        {
            t.Span(vanlig).FontSize(15).Bold().FontColor(Navy);
            t.Span(kursiv).FontSize(15).Italic().FontColor(Aksent);
            if (etter.Length > 0) t.Span(etter).FontSize(15).Bold().FontColor(Navy);
        });

    private static void Fordel(IContainer c, string tittel, string tekst) =>
        c.PaddingBottom(9).Row(r =>
        {
            r.ConstantItem(20).Height(20).Background(GronnBg).CornerRadius(6).AlignCenter().AlignMiddle().Text("✓").FontSize(9).Bold().FontColor(GronnTekst);
            r.ConstantItem(8);
            r.RelativeItem().Column(k =>
            {
                k.Item().Text(tittel).FontSize(9.5f).Bold();
                k.Item().Text(tekst).FontSize(8.5f).FontColor(Dempet);
            });
        });

    private static void Fordeler(ColumnDescriptor col, params (string Tittel, string Tekst)[] fordeler) =>
        col.Item().PaddingTop(4).Table(t =>
        {
            t.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(16); c.RelativeColumn(); });
            for (var i = 0; i < fordeler.Length; i += 2)
            {
                var (a, at) = fordeler[i];
                t.Cell().Element(c => Fordel(c, a, at));
                t.Cell();
                if (i + 1 < fordeler.Length)
                {
                    var (b, bt) = fordeler[i + 1];
                    t.Cell().Element(c => Fordel(c, b, bt));
                }
                else
                {
                    t.Cell();
                }
            }
        });

    private void Logo(IContainer c, bool lys)
    {
        c.Row(r =>
        {
            if (lys)
            {
                // På mørk bakgrunn: merket tegnes med lyse ruter (bildet har mørke ruter).
                r.ConstantItem(26).Height(26).Column(m =>
                {
                    m.Spacing(3);
                    foreach (var rad in new[] { (Colors.White, Colors.White), (Colors.White, Color.FromHex("#5B8DEF")) })
                    {
                        m.Item().Height(11.5f).Row(mr =>
                        {
                            mr.Spacing(3);
                            mr.RelativeItem().Background(rad.Item1).CornerRadius(3);
                            mr.RelativeItem().Background(rad.Item2).CornerRadius(3);
                        });
                    }
                });
                r.ConstantItem(8);
            }
            else if (Logo() is { } logo)
            {
                r.ConstantItem(26).Height(26).Image(logo).FitArea();
                r.ConstantItem(8);
            }
            r.AutoItem().AlignMiddle().Column(k =>
            {
                k.Item().Text("Full Kontroll").FontSize(12.5f).Bold().FontColor(lys ? Colors.White : Navy);
                k.Item().Text("Designet for låssmedbedrifter").FontSize(7.5f).FontColor(lys ? MenyTekst : Dempet);
            });
        });
    }

    public async Task<byte[]?> TilbudAsync(int tenantId)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant is null)
        {
            return null;
        }

        var inn = await oppsett.HentAsync();
        var abo = await abonnement.SikreAbonnementAsync(tenant);
        var linjer = (await abonnement.LinjerAsync(tenant.Id)).Where(l => l.Antall > 0).ToList();
        var pakke = abo.Pakke is null ? null : await db.PrisPakker.AsNoTracking().FirstOrDefaultAsync(p => p.Nokkel == abo.Pakke);
        var etablering = abo.Etableringsgebyr ?? (await db.PrisProdukter.AsNoTracking().FirstOrDefaultAsync(p => p.Nokkel == PrisProdukt.Etablering))?.Kr ?? 0;
        var rabatt = AbonnementService.RabattProsent(linjer, inn);
        var rabattBelop = Math.Round(AbonnementService.Rabattgrunnlag(linjer) * rabatt / 100m, 2);
        var perManed = AbonnementService.Maanedsbelop(linjer, inn);
        var gratis = inn.GratisManeder;
        var proveDager = abo.ProveperiodeTil is { } pt && pt.Date > DateTime.Today ? (pt.Date - DateTime.Today).Days : 30;
        var nummer = $"FK-{DateTime.Today:yyyy}-{tenant.Id:000}";
        var avsender = inn.Kontaktperson ?? inn.Firmanavn;
        // Den gamle standardteksten nevnte kundeportalen, som er tatt bort. Da brukes den nye.
        var intro = string.IsNullOrWhiteSpace(inn.TilbudIntro) || inn.TilbudIntro.Contains("kundene får sin egen portal") ? Vilkar.StandardTilbudIntro : inn.TilbudIntro;

        void Bunntekst(IContainer c) => c.PaddingTop(6).BorderTop(0.75f).BorderColor(Linje).PaddingTop(5).Row(r =>
        {
            r.RelativeItem().Text($"Full Kontroll  ·  Tilbud {nummer}").FontSize(7.5f).FontColor(Dempet);
            r.ConstantItem(70).AlignRight().Text(t =>
            {
                t.Span("Side ").FontSize(7.5f).FontColor(Dempet);
                t.CurrentPageNumber().FontSize(7.5f).FontColor(Dempet);
                t.Span(" av ").FontSize(7.5f).FontColor(Dempet);
                t.TotalPages().FontSize(7.5f).FontColor(Dempet);
            });
        });

        return Document.Create(d =>
        {
            // ===== Side 1: forside =====
            d.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.DefaultTextStyle(x => x.FontSize(9.5f).FontColor(Ink).LineHeight(1.35f));
                page.Footer().PaddingHorizontal(48).PaddingBottom(22).Element(Bunntekst);
                page.Content().Column(col =>
                {
                    // Mørkeblått felt med logo og stor overskrift.
                    col.Item().Background(Navy).PaddingHorizontal(48).PaddingTop(30).PaddingBottom(26).Column(k =>
                    {
                        k.Item().Element(c => Logo(c, true));
                        k.Item().PaddingTop(30).Width(400).Text(t =>
                        {
                            t.Span("Fra første henvendelse til ").FontSize(27).Bold().FontColor(Colors.White).LineHeight(1.08f);
                            t.Span("betalt faktura").FontSize(27).Italic().FontColor(BlaaLys).LineHeight(1.08f);
                            t.Span(" – i én portal").FontSize(27).Bold().FontColor(Colors.White).LineHeight(1.08f);
                        });
                        k.Item().PaddingTop(10).Width(380).Text($"Tilbud på Full Kontroll til {tenant.Navn}. Laget av en låssmedbedrift, for låssmedbedrifter.").FontSize(10.5f).FontColor(MenyTekst);
                    });

                    // Til, fra og tilbudsnummer.
                    col.Item().Background(Gra).BorderBottom(0.75f).BorderColor(Linje).PaddingHorizontal(48).PaddingVertical(12).Row(r =>
                    {
                        void Felt(RowDescriptor rad, string etikett, IEnumerable<string?> linjer2) => rad.RelativeItem().Column(k =>
                        {
                            k.Item().PaddingBottom(2).Text(etikett.ToUpperInvariant()).FontSize(7).Bold().LetterSpacing(0.1f).FontColor(Dempet);
                            foreach (var l in linjer2.Where(s => !string.IsNullOrWhiteSpace(s)))
                            {
                                k.Item().Text(l!).FontSize(9);
                            }
                        });
                        Felt(r, "Til", [tenant.Navn, tenant.Kundeansvarlig is { Length: > 0 } ka ? $"Att: {ka}" : null, tenant.Adresse, $"{tenant.Postnr} {tenant.Sted}".Trim()]);
                        Felt(r, "Fra", ["Full Kontroll", avsender == "Full Kontroll" ? null : avsender, inn.Telefon, inn.Epost]);
                        Felt(r, "Tilbud", [$"Nr. {nummer}", $"Dato {DateTime.Today:dd.MM.yyyy}", $"Gyldig til {DateTime.Today.AddDays(30):dd.MM.yyyy}"]);
                    });

                    col.Item().PaddingHorizontal(48).PaddingTop(18).Column(k =>
                    {
                        // Kort fortalt + nøkkeltall.
                        k.Item().Row(r =>
                        {
                            r.RelativeItem(1.4f).Column(v =>
                            {
                                Eyebrow(v, "Kort fortalt");
                                Tittel(v, "Det dere ", "får");
                                foreach (var avsnitt in intro.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
                                {
                                    v.Item().PaddingBottom(5).Text(avsnitt.Replace("\n", " ").Replace("{Leverandor}", inn.Firmanavn).Trim()).FontSize(9.5f);
                                }
                            });
                            r.ConstantItem(22);
                            r.RelativeItem().PaddingTop(16).Table(t =>
                            {
                                t.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(8); c.RelativeColumn(); });
                                void Tall(string verdi, string tekst) => t.Cell().PaddingBottom(7).Background(AksentLys).CornerRadius(8).Padding(8).Column(c =>
                                {
                                    c.Item().Text(verdi).FontSize(17).Bold().FontColor(Navy);
                                    c.Item().Text(tekst).FontSize(7.5f).FontColor(Dempet);
                                });
                                Tall("1", "portal for kontor, montør og kunde");
                                t.Cell();
                                Tall(proveDager.ToString(Nb), "dager gratis prøveperiode");
                                Tall("0", "dobbeltføring mot Tripletex eller PowerOffice");
                                t.Cell();
                                Tall("1", "oppstartsdag, så er dere i gang");
                            });
                        });

                        // Flyten i seks steg, med linje bak sirklene.
                        Eyebrow(k, "Slik flyter jobben", 12);
                        Tittel(k, "Én jobb, ", "seks steg", ", null papir");
                        var steg = new (string Navn, string Tekst)[]
                        {
                            ("Forespørsel", "Fra nettskjema eller e-post"),
                            ("Tilbud", "Dørpakker og varer, PDF til kunden"),
                            ("Prosjekt", "Låsplan, dører og plantegning"),
                            ("Montering", "Montøren ser jobben i appen"),
                            ("Faktura", "Ferdigmeldt jobb går til økonomisystemet"),
                            ("Service", "Serviceavtale og FDV til byggeier"),
                        };
                        k.Item().PaddingTop(4).Layers(l =>
                        {
                            l.Layer().PaddingTop(11).PaddingHorizontal(40).LineHorizontal(1.5f).LineColor(Aksent);
                            l.PrimaryLayer().Row(r =>
                            {
                                for (var i = 0; i < steg.Length; i++)
                                {
                                    var (navn, tekst) = steg[i];
                                    var nr = i + 1;
                                    r.RelativeItem().PaddingHorizontal(3).Column(c =>
                                    {
                                        c.Item().AlignCenter().Width(23).Height(23).Background(Colors.White).Border(1.5f).BorderColor(Aksent).CornerRadius(11.5f)
                                            .AlignCenter().AlignMiddle().Text(nr.ToString(Nb)).FontSize(8.5f).Bold().FontColor(Aksent);
                                        c.Item().PaddingTop(5).AlignCenter().Text(navn).FontSize(8.5f).Bold().FontColor(Navy);
                                        c.Item().PaddingTop(1).AlignCenter().Text(tekst).FontSize(7.3f).FontColor(Dempet).AlignCenter();
                                    });
                                }
                            });
                        });

                        // Rollene.
                        Eyebrow(k, "For hele firmaet", 12);
                        Tittel(k, "Hver rolle får ", "sitt");
                        var roller = new (string Kode, string Navn, (string Fet, string Resten)[] Punkter)[]
                        {
                            ("KO", "Kontoret", [("Tilbud på minutter", " med dørpakker og egne priser"), ("Oversikt", " over prosjekter, ordre og hva som venter på faktura"), ("Prosjektøkonomi", " med budsjett og etterkalkyle")]),
                            ("MO", "Montøren", [("Min dag", " med jobbene som skal gjøres"), ("Låsplan og dører", " i lomma, med bilder og sjekklister"), ("Timer og varer", " føres der jobben gjøres")]),
                            ("KU", "Kunden", [("Låsplan", " til godkjenning, signert digitalt"), ("Sluttrapport og FDV", " rett i innboksen"), ("Driftsportal", " for byggeier og vaktmester")]),
                        };
                        k.Item().PaddingTop(2).ShowEntire().Row(r =>
                        {
                            for (var i = 0; i < roller.Length; i++)
                            {
                                var (kode, navn, punkter) = roller[i];
                                if (i > 0) r.ConstantItem(10);
                                r.RelativeItem().Border(0.75f).BorderColor(Linje).CornerRadius(10).Column(c =>
                                {
                                    c.Item().Background(Navy).CornerRadiusTopLeft(10).CornerRadiusTopRight(10).PaddingVertical(7).PaddingHorizontal(9).Row(h =>
                                    {
                                        h.ConstantItem(18).Height(18).Background(Color.FromHex("#2B5FB4")).CornerRadius(5).AlignCenter().AlignMiddle().Text(kode).FontSize(6).Bold().FontColor(Colors.White);
                                        h.ConstantItem(6);
                                        h.RelativeItem().AlignMiddle().Text(navn).FontSize(9.5f).Bold().FontColor(Colors.White);
                                    });
                                    c.Item().Padding(9).Column(p =>
                                    {
                                        foreach (var (fet, resten) in punkter)
                                        {
                                            p.Item().PaddingBottom(3).Row(pr =>
                                            {
                                                pr.ConstantItem(9).Text("•").FontColor(Aksent);
                                                pr.RelativeItem().Text(t => { t.Span(fet).Bold().FontSize(8.3f); t.Span(resten).FontSize(8.3f).FontColor(Dempet); });
                                            });
                                        }
                                    });
                                });
                            }
                        });
                    });
                });
            });

            // ===== Side 2 og 3: hvorfor, pris, kom i gang og betingelser =====
            d.Page(page =>
            {
                Side(page);
                page.Header().PaddingBottom(4).BorderBottom(2).BorderColor(Navy).PaddingBottom(8).Row(r =>
                {
                    r.RelativeItem().Element(c => Logo(c, false));
                    r.ConstantItem(160).AlignRight().AlignMiddle().Text($"Tilbud {nummer}\n{tenant.Navn}").FontSize(8).FontColor(Dempet).AlignRight();
                });
                page.Footer().Element(Bunntekst);
                page.Content().PaddingTop(16).Column(col =>
                {
                    Eyebrow(col, "Hvorfor Full Kontroll");
                    Tittel(col, "Laget for ", "låssmeder", ", ikke for alle");
                    Fordeler(col,
                        ("Låsplan og nøkler i kjernen", "Sylindre, nøkler og hovednøkkelsystem med kvittering for utlevering, rett på prosjektet."),
                        ("Dører og beslag fra plantegningen", "Dør-ID, mål og slagretning leses inn, og beslagene følger døra hele veien."),
                        ("Faktura uten å skrive noe på nytt", "Ferdige ordre går til Tripletex eller PowerOffice Go som ordre klar til fakturering."),
                        ("Montørapp som virker i felt", "Bilder, sjekklister, timer og varer føres på stedet."),
                        ("CE og risikovurdering", "For automatiske dører, med varsel før CE går ut."),
                        ("Serviceavtaler som gir faste inntekter", "Servicebesøk, påminnelser og driftsportal for byggeier."));
                    col.Item().PaddingTop(4).BorderLeft(3).BorderColor(Aksent).PaddingLeft(10).PaddingVertical(3)
                        .Text("Laget av en låssmedbedrift som selv trengte et system som forsto faget.").FontSize(11).Italic().FontColor(Navy);

                    // Prisen satt sammen fra abonnementet.
                    Eyebrow(col, "Deres pris", 22);
                    Tittel(col, "Satt sammen for ", tenant.Navn);
                    col.Item().Border(1.5f).BorderColor(Navy).CornerRadius(12).Column(k =>
                    {
                        k.Item().Background(Navy).CornerRadiusTopLeft(11).CornerRadiusTopRight(11).PaddingVertical(11).PaddingHorizontal(14).Row(r =>
                        {
                            r.RelativeItem().AlignMiddle().Column(p =>
                            {
                                p.Item().Text(pakke is null ? "Abonnement" : $"Pakke {pakke.Navn}").FontSize(12).Bold().FontColor(Colors.White);
                                if (!string.IsNullOrWhiteSpace(pakke?.Beskrivelse)) p.Item().Text(pakke!.Beskrivelse).FontSize(8).FontColor(MenyTekst);
                            });
                            r.ConstantItem(150).AlignRight().Column(p =>
                            {
                                p.Item().AlignRight().Text(Kr(perManed)).FontSize(19).Bold().FontColor(Colors.White);
                                p.Item().AlignRight().Text("per måned eks. mva").FontSize(7.5f).FontColor(MenyTekst);
                            });
                        });
                        k.Item().Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.RelativeColumn(3.2f); c.RelativeColumn(0.9f); c.RelativeColumn(1.3f); c.RelativeColumn(1.4f); });
                            t.Header(h =>
                            {
                                foreach (var (tekst, hoyre) in new[] { ("Hva", false), ("Antall", true), ("Pris", true), ("Per måned", true) })
                                {
                                    var celle = h.Cell().Background(Gra).BorderBottom(0.75f).BorderColor(Linje).PaddingVertical(5).PaddingHorizontal(10);
                                    (hoyre ? celle.AlignRight() : celle).Text(tekst.ToUpperInvariant()).FontSize(7).Bold().LetterSpacing(0.08f).FontColor(Dempet);
                                }
                            });
                            IContainer C(IContainer c, bool hoyre = false) { var x = c.BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(5).PaddingHorizontal(10); return hoyre ? x.AlignRight() : x; }
                            foreach (var l in linjer)
                            {
                                var tillegg = l.Type is PrisType.Modul;
                                t.Cell().Element(c => C(c)).Text(tx =>
                                {
                                    if (tillegg) tx.Span("+ ").Bold().FontColor(Oransje);
                                    tx.Span(l.Navn).SemiBold();
                                });
                                t.Cell().Element(c => C(c, true)).Text(l.PakkeStorrelse > 1 ? $"{l.Antall} ({l.Enheter} pk.)" : l.Antall.ToString(Nb));
                                t.Cell().Element(c => C(c, true)).Text(l.PakkeStorrelse > 1 ? $"{Kr(l.Pris)} / {l.PakkeStorrelse}" : Kr(l.Pris));
                                t.Cell().Element(c => C(c, true)).Text(Kr(l.Sum));
                            }
                            if (rabatt > 0 && rabattBelop > 0)
                            {
                                t.Cell().ColumnSpan(3).Element(c => C(c)).Text($"Volumrabatt {rabatt} % på lisenser").FontColor(GronnTekst);
                                t.Cell().Element(c => C(c, true)).Text("−" + Kr(rabattBelop)).FontColor(GronnTekst);
                            }
                            t.Cell().ColumnSpan(3).Background(AksentLys).PaddingVertical(7).PaddingHorizontal(10).Text("Sum per måned").Bold().FontColor(Navy);
                            t.Cell().Background(AksentLys).PaddingVertical(7).PaddingHorizontal(10).AlignRight().Text(Kr(perManed)).Bold().FontColor(Navy);
                        });
                    });

                    if (etablering > 0)
                    {
                        col.Item().PaddingTop(10).Border(0.75f).BorderColor(Color.FromHex("#B9C3D3")).CornerRadius(10).PaddingVertical(9).PaddingHorizontal(14).Row(r =>
                        {
                            r.RelativeItem().Column(k =>
                            {
                                k.Item().Text("Oppstart, én gang").FontSize(10.5f).Bold().FontColor(Navy);
                                k.Item().Text("Oppsett, import av kunder og varer, og opplæring av administratorer, prosjektledere og montører.").FontSize(8.3f).FontColor(Dempet);
                            });
                            r.ConstantItem(110).AlignRight().AlignMiddle().Text(Kr(etablering)).FontSize(12).Bold().FontColor(Navy);
                        });
                    }

                    if (gratis > 0 && perManed > 0)
                    {
                        col.Item().PaddingTop(8).Text($"Velger dere årlig forskudd, får dere {gratis} måneder gratis: {Kr(perManed * (12 - gratis))} per år i stedet for {Kr(perManed * 12)}.").FontSize(8.5f).FontColor(Dempet);
                    }

                    // ===== Kom i gang =====
                    col.Item().PageBreak();
                    Eyebrow(col, "Kom i gang");
                    Tittel(col, "Tre steg til ", "full kontroll");
                    col.Item().PaddingTop(2).Row(r =>
                    {
                        var trinn = new (string Navn, string Tekst)[]
                        {
                            ("Signer", $"Signer tilbudet. Dere får egen adresse{(string.IsNullOrWhiteSpace(tenant.Subdomene) ? "" : $", {tenant.Subdomene}.full-kontroll.no")}."),
                            ("Oppstartsdag", "Vi setter opp firma, logo og økonomisystem, importerer kunder og varer, og lærer opp alle."),
                            ("I drift", $"Dere jobber i portalen fra dag én. Første faktura kommer etter {proveDager} dager."),
                        };
                        for (var i = 0; i < trinn.Length; i++)
                        {
                            var (navn, tekst) = trinn[i];
                            var nr = i + 1;
                            if (i > 0) r.ConstantItem(10);
                            r.RelativeItem().Background(Gra).Border(0.75f).BorderColor(Linje).CornerRadius(10).Padding(11).Column(k =>
                            {
                                k.Item().Row(h =>
                                {
                                    h.ConstantItem(18).Height(18).Background(Aksent).CornerRadius(9).AlignCenter().AlignMiddle().Text(nr.ToString(Nb)).FontSize(8).Bold().FontColor(Colors.White);
                                    h.ConstantItem(6);
                                    h.RelativeItem().AlignMiddle().Text(navn).FontSize(10).Bold().FontColor(Navy);
                                });
                                k.Item().PaddingTop(5).Text(tekst).FontSize(8.5f).FontColor(Dempet);
                            });
                        }
                    });

                    Eyebrow(col, "Trygt og norsk", 22);
                    Tittel(col, "Dataene er ", "deres");
                    Fordeler(col,
                        ("Egen database per firma", "Dataene deres ligger adskilt fra andre kunder."),
                        ("Backup hver natt", "Kryptert og lagret utenfor serveren."),
                        ("Tofaktor-innlogging", "Kan kreves for alle brukere."),
                        ("Databehandleravtale", "Følger med, i tråd med GDPR."));

                    Eyebrow(col, "Betingelser", 18);
                    Tittel(col, "Det ", "praktiske");
                    var punkter = new List<string>
                    {
                        "Tilbudet gjelder i 30 dager.",
                        "Alle priser er i NOK og uten mva.",
                        $"Abonnementet faktureres {abo.Intervall.Visningsnavn().ToLowerInvariant()}. Betalingsfrist {abo.BetalingsfristDager} dager.",
                        "Nye lisenser faktureres fra de aktiveres. Prisene kan reguleres hvert år etter konsumprisindeksen.",
                        "Opplæring og arbeid utover oppstartsdagen faktureres etter medgått tid, etter avtale.",
                    };
                    if (abo.ProveperiodeTil is { } prove) punkter.Add($"Prøveperiode til {prove:dd.MM.yyyy}. Abonnementet faktureres fra dagen etter.");
                    if (abo.BindingTil is { } binding) punkter.Add($"Binding til {binding:dd.MM.yyyy}.");
                    punkter.Add($"Lisens- og tjenestevilkår for Full Kontroll versjon {inn.VilkarVersjon}, med databehandleravtale, gjelder.");
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(); c.ConstantColumn(16); c.RelativeColumn(); });
                        var halv = (punkter.Count + 1) / 2;
                        for (var i = 0; i < halv; i++)
                        {
                            void Punkt(string? p) => t.Cell().PaddingBottom(4).Row(r =>
                            {
                                if (p is null) return;
                                r.ConstantItem(9).Text("•").FontColor(Aksent);
                                r.RelativeItem().Text(p).FontSize(8.5f).FontColor(Dempet);
                            });
                            Punkt(punkter[i]);
                            t.Cell();
                            Punkt(i + halv < punkter.Count ? punkter[i + halv] : null);
                        }
                    });

                    col.Item().PaddingTop(30).Row(r =>
                    {
                        r.RelativeItem().AlignBottom().Column(k =>
                        {
                            k.Item().Text("Med vennlig hilsen").FontSize(8.5f).FontColor(Dempet);
                            k.Item().Text(avsender).FontSize(11).Bold().FontColor(Navy);
                            k.Item().Text(string.Join("  ·  ", new[] { inn.Telefon, inn.Epost, inn.Nettside }.Where(s => !string.IsNullOrWhiteSpace(s)))).FontSize(8.5f).FontColor(Dempet);
                        });
                        r.ConstantItem(30);
                        r.RelativeItem().AlignBottom().Column(k =>
                        {
                            k.Item().Height(36);
                            k.Item().BorderTop(0.75f).BorderColor(Dempet).PaddingTop(4).Text($"Signatur {tenant.Navn} · dato").FontSize(8).FontColor(Dempet);
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    // ---------- Prisliste ----------

    // Prisdokumentet (Prisliste og moduler → Dokument): oppstart, pakkene,
    // lisenspriser per pakke, tilleggsmoduler som kan legges til alle pakker,
    // andre priser, driftslisenser, rabatt og betingelser.
    public async Task<byte[]> PrislisteAsync()
    {
        var inn = await oppsett.HentAsync();
        var produkter = await abonnement.PrislisteAsync();
        var pakker = await db.PrisPakker.AsNoTracking().OrderBy(p => p.Rekkefolge).ToListAsync();
        var pakkePriser = await db.PakkePriser.AsNoTracking().ToListAsync();
        var andre = AnnenPris.Les((await db.PlattformInnstillinger.AsNoTracking().FirstOrDefaultAsync())?.AndrePriserJson);
        decimal? Egen(string pakke, string produkt) => pakkePriser.FirstOrDefault(x => x.PakkeNokkel == pakke && x.ProduktNokkel == produkt)?.Kr;
        decimal PrisI(string pakke, PrisProdukt p) => Egen(pakke, p.Nokkel) ?? p.Kr;
        var lisenser = produkter.Where(p => p.Type == PrisType.Lisens && (p.PakkeStorrelse ?? 1) <= 1).ToList();
        var moduler = produkter.Where(p => p.Type == PrisType.Modul).ToList();
        var drift = produkter.FirstOrDefault(p => p.Type == PrisType.Lisens && (p.PakkeStorrelse ?? 1) > 1);
        var etablering = produkter.FirstOrDefault(p => p.Type == PrisType.Engang);
        string Pr(decimal v) => v.ToString("#,##0", Nb) + ",-";
        var kolonner = pakker.Count == 0 ? new List<(string Nokkel, string Navn)> { ("", "Pris") } : pakker.Select(p => (p.Nokkel, p.Navn)).ToList();

        decimal Eksempel(string pakke)
        {
            decimal L(LisensType t) => lisenser.FirstOrDefault(p => p.Nokkel == PrisProdukt.ForLisens(t)) is { } p ? (pakke == "" ? p.Kr : PrisI(pakke, p)) : 0;
            return L(LisensType.Admin) + L(LisensType.Prosjektleder) + 2 * L(LisensType.Montor);
        }

        void Del(ColumnDescriptor col, string eyebrow, string vanlig, string kursiv, float topp = 18)
        {
            Eyebrow(col, eyebrow, topp);
            Tittel(col, vanlig, kursiv);
        }

        return Document.Create(d => d.Page(page =>
        {
            Side(page);
            page.Header().PaddingBottom(4).BorderBottom(2).BorderColor(Navy).PaddingBottom(8).Row(r =>
            {
                r.RelativeItem().Element(c => Logo(c, false));
                r.ConstantItem(170).AlignRight().AlignMiddle().Text($"Prisliste {DateTime.Today:yyyy}\nGjelder fra {DateTime.Today:dd.MM.yyyy}").FontSize(8).FontColor(Dempet).AlignRight();
            });
            page.Footer().Element(c => Bunn(c, inn));
            page.Content().PaddingTop(14).Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("Hva koster ").FontSize(21).Bold().FontColor(Navy);
                    t.Span("Full Kontroll?").FontSize(21).Italic().FontColor(Aksent);
                });
                col.Item().PaddingTop(2).Text("Alle priser er i NOK uten mva. Lisenser og moduler faktureres per måned.").FontSize(9).FontColor(Dempet);

                if (etablering is not null && etablering.Kr > 0)
                {
                    col.Item().PaddingTop(12).Border(0.75f).BorderColor(Color.FromHex("#B9C3D3")).CornerRadius(10).PaddingVertical(9).PaddingHorizontal(14).Row(r =>
                    {
                        r.RelativeItem().Column(k =>
                        {
                            k.Item().Text("Oppstart, én gang").FontSize(10.5f).Bold().FontColor(Navy);
                            k.Item().Text(string.IsNullOrWhiteSpace(etablering.Beskrivelse) ? "Oppsett, import og opplæring." : etablering.Beskrivelse).FontSize(8.3f).FontColor(Dempet);
                        });
                        r.ConstantItem(110).AlignRight().AlignMiddle().Text(Pr(etablering.Kr)).FontSize(12).Bold().FontColor(Navy);
                    });
                }

                // Pakkene som kort.
                if (pakker.Count > 0)
                {
                    Del(col, "Pakkene", "Velg ", "pakken som passer");
                    col.Item().Row(r =>
                    {
                        for (var i = 0; i < pakker.Count; i++)
                        {
                            var p = pakker[i];
                            if (i > 0) r.ConstantItem(10);
                            r.RelativeItem().Border(p.Nokkel == "pro" ? 1.5f : 0.75f).BorderColor(p.Nokkel == "pro" ? Navy : Linje).CornerRadius(10).Column(k =>
                            {
                                k.Item().Background(Navy).CornerRadiusTopLeft(10).CornerRadiusTopRight(10).PaddingVertical(8).PaddingHorizontal(10).Row(h =>
                                {
                                    h.RelativeItem().Text(p.Navn).FontSize(12).Bold().FontColor(Colors.White);
                                    if (p.Nokkel == "pro") h.AutoItem().AlignMiddle().Background(Color.FromHex("#2B5FB4")).CornerRadius(6).PaddingHorizontal(5).PaddingVertical(1).Text("Mest valgt").FontSize(6.5f).Bold().FontColor(Colors.White);
                                });
                                k.Item().Padding(10).Column(c =>
                                {
                                    if (!string.IsNullOrWhiteSpace(p.Beskrivelse)) c.Item().PaddingBottom(5).Text(p.Beskrivelse).FontSize(8.3f).FontColor(Dempet);
                                    c.Item().Text(Kr(Eksempel(p.Nokkel))).FontSize(15).Bold().FontColor(Navy);
                                    c.Item().PaddingBottom(5).Text("per måned, med 1 admin, 1 prosjektleder og 2 montører").FontSize(7).FontColor(Dempet);
                                    foreach (var punkt in (p.Innhold ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                                    {
                                        c.Item().PaddingTop(2).Row(pr =>
                                        {
                                            pr.ConstantItem(11).Text("✓").FontSize(8.5f).Bold().FontColor(GronnTekst);
                                            pr.RelativeItem().Text(punkt).FontSize(8.5f);
                                        });
                                    }
                                });
                            });
                        }
                    });
                }

                // Lisenser og tilleggsmoduler per pakke.
                Del(col, "Priser per måned", pakker.Count > 0 ? "Lisenser per " : "Lisenser og ", pakker.Count > 0 ? "pakke" : "moduler");
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(3);
                        foreach (var _ in kolonner) c.RelativeColumn(1.2f);
                    });
                    t.Header(h =>
                    {
                        h.Cell().Background(Navy).PaddingVertical(6).PaddingHorizontal(8).Text("Lisenstype").FontSize(8.5f).Bold().FontColor(Colors.White);
                        foreach (var (_, navn) in kolonner)
                        {
                            h.Cell().Background(Navy).PaddingVertical(6).PaddingHorizontal(8).AlignRight().Text(navn).FontSize(8.5f).Bold().FontColor(Colors.White);
                        }
                    });
                    IContainer C(IContainer c, bool hoyre, Color? bg = null)
                    {
                        var x = c.ShowEntire().Background(bg ?? Colors.White).BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(5).PaddingHorizontal(8);
                        return hoyre ? x.AlignRight() : x;
                    }
                    foreach (var l in lisenser)
                    {
                        t.Cell().Element(c => C(c, false)).Column(k =>
                        {
                            k.Item().Text(l.Navn).SemiBold();
                            if (!string.IsNullOrWhiteSpace(l.Beskrivelse)) k.Item().Text(l.Beskrivelse).FontSize(7.5f).FontColor(Dempet);
                        });
                        foreach (var (nokkel, _) in kolonner)
                        {
                            t.Cell().Element(c => C(c, true)).Text(Pr(nokkel == "" ? l.Kr : PrisI(nokkel, l)));
                        }
                    }

                    if (moduler.Count > 0)
                    {
                        var gul = Color.FromHex("#FFF6DD");
                        t.Cell().ColumnSpan((uint)(kolonner.Count + 1)).Background(Gra).BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(5).PaddingHorizontal(8)
                            .Text("TILLEGGSMODULER – KAN LEGGES TIL ALLE PAKKER").FontSize(7).Bold().LetterSpacing(0.08f).FontColor(Dempet);
                        foreach (var m in moduler)
                        {
                            t.Cell().Element(c => C(c, false, gul)).Column(k =>
                            {
                                k.Item().Text(m.Navn).SemiBold().FontColor(Oransje);
                                if (!string.IsNullOrWhiteSpace(m.Beskrivelse)) k.Item().Text(m.Beskrivelse).FontSize(7.5f).FontColor(Dempet);
                            });
                            foreach (var (nokkel, _) in kolonner)
                            {
                                var pris = nokkel == "" ? m.Kr : PrisI(nokkel, m);
                                var inkludert = nokkel != "" && Egen(nokkel, m.Nokkel) == 0;
                                t.Cell().Element(c => C(c, true, gul)).Text(inkludert ? "Inkludert" : Pr(pris)).FontColor(inkludert ? GronnTekst : Ink).SemiBold();
                            }
                        }
                    }
                });

                if (andre.Count > 0)
                {
                    Del(col, "Andre priser", "CE og ", "andre tjenester");
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(3.4f); c.RelativeColumn(1.2f); c.RelativeColumn(1.1f); });
                        TabellHode(t, ("Hva", false), ("Enhet", false), ("Pris", true));
                        foreach (var a in andre)
                        {
                            t.Cell().Element(c => Celle(c)).Column(k =>
                            {
                                k.Item().Text(a.Navn).SemiBold();
                                if (!string.IsNullOrWhiteSpace(a.Beskrivelse)) k.Item().Text(a.Beskrivelse).FontSize(7.5f).FontColor(Dempet);
                            });
                            t.Cell().Element(c => Celle(c)).Text(a.Enhet);
                            t.Cell().Element(c => Celle(c, true)).Text(Pr(a.Kr));
                        }
                    });
                }

                if (drift is not null && drift.Kr > 0)
                {
                    var storrelse = drift.PakkeStorrelse ?? 10;
                    Del(col, "Driftslisenser", "For byggeier og ", "vaktmester");
                    col.Item().PaddingBottom(4).Text($"Selges i pakker à {storrelse}. Én lisens kan ha tilgang til flere bygg og serviceavtaler.").FontSize(8.5f).FontColor(Dempet);
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(1.3f); c.RelativeColumn(1.3f); });
                        TabellHode(t, ("Antall", false), ("Per måned", true), ("Per år", true));
                        for (var n = 1; n <= 6; n++)
                        {
                            var nn = n;
                            t.Cell().Element(c => Celle(c)).Text($"Driftslisens {(nn - 1) * storrelse + 1}–{nn * storrelse} lisenser");
                            t.Cell().Element(c => Celle(c, true)).Text(Pr(drift.Kr * nn));
                            t.Cell().Element(c => Celle(c, true)).Text(Pr(drift.Kr * nn * 12));
                        }
                    });
                }

                col.Item().ShowEntire().Column(rb =>
                {
                Del(rb, "Rabatt og betingelser", "Det ", "praktiske");
                rb.Item().Row(r =>
                {
                    r.RelativeItem().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(1); });
                        TabellHode(t, ("Antall lisenser", false), ("Rabatt", true));
                        if (inn.VolumrabattAktiv)
                        {
                            t.Cell().Element(c => Celle(c)).Text($"{inn.Rabatt1FraAntall}–{Math.Max(inn.Rabatt1FraAntall, inn.Rabatt2FraAntall - 1)}");
                            t.Cell().Element(c => Celle(c, true)).Text($"{inn.Rabatt1Prosent} %");
                            t.Cell().Element(c => Celle(c)).Text($"{inn.Rabatt2FraAntall} eller flere");
                            t.Cell().Element(c => Celle(c, true)).Text($"{inn.Rabatt2Prosent} %");
                        }
                        if (inn.GratisManeder > 0)
                        {
                            t.Cell().Element(c => Celle(c)).Text("Årlig forskudd");
                            t.Cell().Element(c => Celle(c, true)).Text($"{inn.GratisManeder} mnd gratis");
                        }
                    });
                    r.ConstantItem(20);
                    r.RelativeItem(1.4f).Column(k =>
                    {
                        foreach (var p in new[]
                        {
                            "Alle priser er i NOK og uten mva.",
                            "Lisenser og moduler faktureres per måned, eller årlig på forskudd.",
                            "Nye lisenser faktureres fra de aktiveres.",
                            "Prisene kan reguleres hvert år etter konsumprisindeksen.",
                            $"Lisens- og tjenestevilkår for Full Kontroll versjon {inn.VilkarVersjon} gjelder.",
                        })
                        {
                            k.Item().PaddingBottom(3).Row(pr =>
                            {
                                pr.ConstantItem(9).Text("•").FontColor(Aksent);
                                pr.RelativeItem().Text(p).FontSize(8.5f).FontColor(Dempet);
                            });
                        }
                    });
                });
                });
            });
        })).GeneratePdf();
    }

    // ---------- Vilkår og databehandleravtale ----------

    public async Task<byte[]> VilkarAsync()
    {
        var inn = await oppsett.HentAsync();
        return Document.Create(d =>
        {
            d.Page(page =>
            {
                Side(page);
                page.Content().AlignMiddle().Column(col =>
                {
                    if (Logo() is { } logo)
                    {
                        col.Item().AlignCenter().Height(60).Image(logo).FitHeight();
                    }

                    col.Item().PaddingTop(16).AlignCenter().Text("Full Kontroll").FontSize(26).Bold().FontColor(Ink);
                    col.Item().PaddingTop(30).AlignCenter().Text("Lisens- og tjenestevilkår").FontSize(18).Bold();
                    col.Item().AlignCenter().Text("med databehandleravtale (GDPR)").FontSize(13).FontColor(Dempet);
                    col.Item().PaddingTop(30).AlignCenter().Text(inn.Firmanavn).FontSize(10);
                    col.Item().AlignCenter().Text($"Versjon {inn.VilkarVersjon} · gjelder fra {inn.VilkarGjelderFra:dd.MM.yyyy}").FontSize(10).FontColor(Dempet);
                });
            });
            d.Page(page =>
            {
                Side(page);
                page.Header().Element(c => Hode(c, inn, $"Vilkår versjon {inn.VilkarVersjon}"));
                page.Footer().Element(c => Bunn(c, inn));
                page.Content().PaddingTop(14).Column(col =>
                {
                    col.Item().Text("Lisens- og tjenestevilkår for Full Kontroll").FontSize(16).Bold();
                    Brodtekst(col, inn.VilkarTekst ?? Vilkar.StandardVilkar, inn.Firmanavn);
                    col.Item().PageBreak();
                    col.Item().Text("Databehandleravtale (GDPR)").FontSize(16).Bold();
                    Brodtekst(col, inn.DatabehandlerTekst ?? Vilkar.StandardDatabehandleravtale, inn.Firmanavn);
                });
            });
        }).GeneratePdf();
    }

    // ---------- Fakturagrunnlag ----------

    public async Task<byte[]?> FakturaAsync(int fakturaId)
    {
        var f = await db.PlattformFakturaer.AsNoTracking().Include(x => x.Linjer).Include(x => x.Tenant).FirstOrDefaultAsync(x => x.Id == fakturaId);
        return f?.Tenant is { } tenant ? await FakturaAsync(f, tenant, null) : null;
    }

    // Neste faktura slik den blir, før den er lagret som utkast.
    public async Task<byte[]?> NesteFakturaAsync(int tenantId)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant is null)
        {
            return null;
        }

        var f = await abonnement.ForhandsvisNesteAsync(tenant);
        f.Opprettet = DateTime.Now;
        return await FakturaAsync(f, tenant, "FORHÅNDSVISNING");
    }

    private async Task<byte[]> FakturaAsync(PlattformFaktura f, Tenant tenant, string? overskrift)
    {
        var inn = await oppsett.HentAsync();
        var abo = await db.TenantAbonnementer.AsNoTracking().FirstOrDefaultAsync(a => a.TenantId == tenant.Id);
        var dato = f.Fakturadato ?? f.Opprettet.Date;
        var forfall = f.Forfall ?? dato.AddDays(abo?.BetalingsfristDager ?? 14);
        var sumEks = f.Linjer.Sum(l => l.Belop);
        var mva = Math.Round(sumEks * 0.25m, 2);
        var tittel = overskrift ?? (f.TripletexFakturaNummer is null ? "FAKTURAGRUNNLAG" : "FAKTURA");

        return Document.Create(d => d.Page(page =>
        {
            Side(page);
            page.Footer().Element(c => Bunn(c, inn));
            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().PaddingTop(30).Column(k =>
                    {
                        k.Item().Text(tenant.Navn);
                        if (!string.IsNullOrWhiteSpace(tenant.Adresse)) k.Item().Text(tenant.Adresse);
                        if (!string.IsNullOrWhiteSpace(tenant.Postnr) || !string.IsNullOrWhiteSpace(tenant.Sted)) k.Item().Text($"{tenant.Postnr} {tenant.Sted}".Trim());
                    });
                    row.ConstantItem(240).Column(k =>
                    {
                        k.Item().Row(r =>
                        {
                            if (Logo() is { } logo)
                            {
                                r.ConstantItem(26).Height(26).Image(logo).FitArea();
                                r.ConstantItem(7);
                            }

                            r.RelativeItem().AlignMiddle().Text("Full Kontroll").FontSize(14).Bold();
                        });
                        k.Item().PaddingTop(10).Text(inn.Firmanavn).Bold();
                        foreach (var (lbl, v) in new[] { ("", inn.Adresse), ("", $"{inn.Postnr} {inn.Sted}".Trim()), ("Org.nr.:", inn.OrgNr), ("Telefon:", inn.Telefon), ("E-post:", inn.Epost) })
                        {
                            if (string.IsNullOrWhiteSpace(v)) continue;
                            k.Item().Row(r => { r.ConstantItem(55).Text(lbl).FontSize(8.5f); r.RelativeItem().Text(v).FontSize(8.5f); });
                        }
                    });
                });

                col.Item().PaddingTop(26).Row(row =>
                {
                    row.RelativeItem();
                    row.ConstantItem(240).Column(k =>
                    {
                        k.Item().Text(tittel).FontSize(16).Bold();
                        void Felt(string l, string v, bool fet = false) => k.Item().Row(r =>
                        {
                            r.RelativeItem().Text(l);
                            var t = r.RelativeItem().AlignRight().Text(v);
                            if (fet) t.Bold();
                        });
                        k.Item().Height(6);
                        Felt("Fakturanr.:", f.TripletexFakturaNummer?.ToString(Nb) ?? "Lages i Tripletex", true);
                        Felt("Fakturadato:", dato.ToString("dd.MM.yyyy"));
                        Felt("Periode:", AbonnementService.PeriodeTekst(f.PeriodeFra, f.PeriodeTil));
                        k.Item().PaddingTop(8).Text("Betalingsinformasjon").Bold();
                        Felt("Forfallsdato:", forfall.ToString("dd.MM.yyyy"));
                        if (!string.IsNullOrWhiteSpace(inn.Kontonummer)) Felt("Kontonummer:", inn.Kontonummer!);
                    });
                });

                col.Item().PaddingTop(20).Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(4); c.RelativeColumn(0.9f); c.RelativeColumn(1.3f); c.RelativeColumn(1.3f); c.RelativeColumn(1.1f); c.RelativeColumn(1.3f); });
                    t.Header(h =>
                    {
                        foreach (var (tekst, hoyre) in new[] { ("Beskrivelse", false), ("Antall", true), ("Enh.pris (eks. mva)", true), ("Beløp (eks. mva)", true), ("Mva (25 %)", true), ("Beløp (inkl. mva)", true) })
                        {
                            var c = h.Cell().BorderBottom(1).BorderColor(Ink).PaddingVertical(4).PaddingHorizontal(4);
                            (hoyre ? c.AlignRight() : c).Text(tekst).FontSize(8).Italic();
                        }
                    });
                    foreach (var l in f.Linjer.OrderBy(x => x.Rekkefolge))
                    {
                        var lmva = Math.Round(l.Belop * 0.25m, 2);
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).Text(l.Tekst);
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).AlignRight().Text(l.Antall.ToString("0.##", Nb));
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).AlignRight().Text(Kr2(l.Pris));
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).AlignRight().Text(Kr2(l.Belop));
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).AlignRight().Text(Kr2(lmva));
                        t.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(4).AlignRight().Text(Kr2(l.Belop + lmva));
                    }

                    var betales = string.IsNullOrWhiteSpace(inn.Kontonummer) ? "Å betale" : $"Betales til bankkonto {inn.Kontonummer}";
                    t.Cell().ColumnSpan(4).BorderBottom(1).BorderColor(Ink).PaddingVertical(5).PaddingHorizontal(4).Text(betales).Bold();
                    t.Cell().ColumnSpan(2).BorderBottom(1).BorderColor(Ink).PaddingVertical(5).PaddingHorizontal(4).AlignRight().Text($"NOK {Kr2(sumEks + mva)}").Bold();
                });

                if (f.TripletexFakturaNummer is null)
                {
                    col.Item().PaddingTop(14).Text("Dette er et grunnlag. Selve fakturaen med KID sendes fra regnskapssystemet.").FontSize(8).FontColor(Dempet);
                }
            });
        })).GeneratePdf();
    }
}
