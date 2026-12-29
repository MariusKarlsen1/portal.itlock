using System.Globalization;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

/// <summary>
/// Delt oppsett for å rendre én "dørside" (infoboks + dørfunksjoner + beslagsliste),
/// brukt både av den frittstående beslagslisten og av dør-seksjonen i tilbuds-PDFen.
/// Mal L14 (beslagsliste-pdf-forslag.html): fargestripe med dørnummer, dør til og
/// status, infofelter i fire kolonner, dørfunksjoner som merker, beslagstabell og
/// merknad - i organisasjonens farge (aksent/aksentLys), slik at malen passer for
/// alle bedriftene i portalen.
/// </summary>
public static class DorPdfSeksjoner
{
    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");
    private static readonly Color Linje = Color.FromHex("#ECE4D6");

    // hodeBak/hodeTekst: lys topp på dørkortet og beslagstabellen (tilbudet bruker
    // forsidens lyseblå); uten dem er toppen mørk med hvit tekst som før.
    public static void RenderDorSide(ColumnDescriptor col, Dor dor, bool visPris, Func<DorKomponent, decimal> hentUtpris,
        Color? aksent = null, Color? aksentLys = null, Color? hodeBak = null, Color? hodeTekst = null, bool visStatus = true, decimal montasje = 0, bool fullLevering = false)
    {
        var farge = aksent ?? PdfStil.Accent;
        var lys = aksentLys ?? PdfStil.Sand;
        var komponenter = dor.Komponenter.Where(k => k.Component is not null).OrderBy(k => k.Type?.Navn).ThenBy(k => k.Component!.Navn).ToList();

        // Fargestripe: dørnummer og dør til til venstre, status til høyre.
        var lysHode = hodeBak is not null;
        var hBak = hodeBak ?? farge;
        var hTekst = hodeTekst ?? Colors.White;
        col.Item().Background(hBak).CornerRadiusTopLeft(4).CornerRadiusTopRight(4).PaddingVertical(7).PaddingHorizontal(10).Row(row =>
        {
            row.RelativeItem().AlignMiddle().Text(t =>
            {
                t.Span(dor.Dornummer).FontSize(14).Bold().FontColor(hTekst);
                if (!string.IsNullOrWhiteSpace(dor.DorTil))
                {
                    t.Span("   " + dor.DorTil).FontSize(9).FontColor(lysHode ? Colors.Grey.Darken2 : Color.FromHex("#E8FFFFFF"));
                }
            });
            // Montasjestatus er ikke relevant i et tilbud.
            if (visStatus)
            {
                row.AutoItem().AlignMiddle().Background(lysHode ? Colors.White : Color.FromHex("#2EFFFFFF")).CornerRadius(8).PaddingVertical(2).PaddingHorizontal(8)
                    .Text(dor.Status.Visningsnavn()).FontSize(7.5f).Bold().FontColor(hTekst);
            }
        });

        col.Item().Border(0.75f).BorderColor(PdfStil.SandBorder).CornerRadiusBottomLeft(4).CornerRadiusBottomRight(4).Padding(11).Column(inner =>
        {
            RenderInfoGrid(inner, dor, farge, visStatus);

            if (dor.Funksjoner.Count > 0)
            {
                inner.Item().PaddingTop(9).Column(fc =>
                {
                    SeksjonTittel(fc, "Dørfunksjoner", farge, lys);
                    fc.Item().PaddingTop(4).Inlined(il =>
                    {
                        il.Spacing(4);
                        foreach (var f in dor.Funksjoner.IFastRekkefolge())
                        {
                            il.Item().Background(lys).CornerRadius(8).PaddingVertical(2).PaddingHorizontal(7).Text(t =>
                            {
                                if (!string.IsNullOrWhiteSpace(f.Forkortelse))
                                {
                                    t.Span(f.Forkortelse + " ").FontSize(8).Bold().FontColor(farge);
                                }
                                t.Span(f.Navn).FontSize(8).SemiBold();
                            });
                        }
                    });
                });
            }

            RenderBeslagsliste(inner, komponenter, visPris, hentUtpris, farge, lys, hBak, hTekst, montasje, fullLevering);

            inner.Item().PaddingTop(10).Background(lys).CornerRadius(3).PaddingVertical(7).PaddingHorizontal(9).Column(m =>
            {
                m.Item().Text("MERKNAD").FontSize(6.8f).Bold().FontColor(farge).LetterSpacing(0.08f);
                m.Item().PaddingTop(2).Text(string.IsNullOrWhiteSpace(dor.Notater) ? "–" : dor.Notater).FontSize(9);
            });
        });
    }

    private static void SeksjonTittel(ColumnDescriptor col, string tittel, Color farge, Color lys)
    {
        col.Item().BorderBottom(0.75f).BorderColor(lys).PaddingBottom(2)
            .Text(tittel).FontSize(8.5f).Bold().FontColor(farge);
    }

    private static void RenderInfoGrid(ColumnDescriptor inner, Dor dor, Color farge, bool visStatus)
    {
        inner.Item().Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn();
                c.RelativeColumn();
                c.RelativeColumn();
                c.RelativeColumn();
            });

            void Felt(string label, string? verdi)
            {
                table.Cell().PaddingVertical(3).PaddingRight(6).Column(fc =>
                {
                    fc.Item().Text(label.ToUpperInvariant()).FontSize(6.6f).Bold().FontColor(farge).LetterSpacing(0.05f);
                    fc.Item().PaddingTop(1).Text(string.IsNullOrWhiteSpace(verdi) ? "-" : verdi).FontSize(9.3f).SemiBold();
                });
            }

            Felt("Dør ID", dor.DorIdMal?.Kode?.Trim());
            Felt("Dør til", dor.DorTil);
            Felt("Rom nr.", dor.Romnr);
            Felt("Etasje", dor.Etasje);
            Felt("Sone", dor.Sone);
            Felt("Dørkonstruksjon", string.IsNullOrWhiteSpace(dor.Dortype) ? null : dor.Dortype + (dor.ToFloyet ? " · 2-fløyet" : " · 1-fløyet"));
            // Profil (f.eks. SAPA) skrives bare ut når døren er aluminium og profilen er fylt ut.
            if (dor.Dortype == "Aluminium" && !string.IsNullOrWhiteSpace(dor.AluProfil))
            {
                Felt("Profil", dor.AluProfil.Trim());
            }
            Felt("Bredde × høyde (mm)", dor.MalTekst);
            Felt("Slagretning", dor.Slagretning);
            Felt("Fri bredde 0,86", dor.FriBredde086 is null ? null : (dor.FriBredde086.Value ? "Ja" : "Nei"));
            if (visStatus)
            {
                Felt("Status", dor.Status.Visningsnavn());
            }
            Felt("Brann", dor.Brann);
            Felt("Lyd", dor.Lyd);
            if (visStatus)
            {
                Felt("Montert dato", dor.MontertDato?.ToString("dd.MM.yyyy"));
            }
        });
    }

    private static void RenderBeslagsliste(ColumnDescriptor inner, List<DorKomponent> komponenter, bool visPris, Func<DorKomponent, decimal> hentUtpris, Color farge, Color lys, Color hBak, Color hTekst, decimal montasje, bool fullLevering)
    {
        inner.Item().PaddingTop(10).Column(bc =>
        {
            SeksjonTittel(bc, "Beslag", farge, lys);

            if (komponenter.Count == 0)
            {
                bc.Item().PaddingTop(4).Text("Ingen beslag registrert på denne døren.").FontSize(9).FontColor(Colors.Grey.Darken1);
                return;
            }

            var sumVarer = 0m;
            var visOverflate = komponenter.Any(k => !string.IsNullOrWhiteSpace(k.Component!.Overflate));

            bc.Item().PaddingTop(5).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2.3f);
                    columns.RelativeColumn(3.4f);
                    if (visOverflate)
                    {
                        columns.RelativeColumn(1.4f);
                    }
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(1f);
                    columns.RelativeColumn(1.5f);
                    if (visPris)
                    {
                        columns.RelativeColumn(1.5f);
                        columns.RelativeColumn(1.5f);
                    }
                });

                table.Header(header =>
                {
                    IContainer Hode() => header.Cell().Background(hBak).PaddingVertical(5).PaddingHorizontal(6);
                    Hode().Text("Beslagstype").FontSize(8).Bold().FontColor(hTekst);
                    Hode().Text("Beskrivelse").FontSize(8).Bold().FontColor(hTekst);
                    if (visOverflate)
                    {
                        Hode().Text("Overflate").FontSize(8).Bold().FontColor(hTekst);
                    }
                    Hode().Text("Enhet").FontSize(8).Bold().FontColor(hTekst);
                    Hode().AlignRight().Text("Antall").FontSize(8).Bold().FontColor(hTekst);
                    Hode().Text("Levering").FontSize(8).Bold().FontColor(hTekst);
                    if (visPris)
                    {
                        Hode().AlignRight().Text("Pris").FontSize(8).Bold().FontColor(hTekst);
                        Hode().AlignRight().Text("Totalt").FontSize(8).Bold().FontColor(hTekst);
                    }
                });

                foreach (var k in komponenter)
                {
                    var visPrisPaLinje = visPris && k.LevertAv == LevertAv.F;
                    IContainer Rad() => table.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(6);

                    Rad().Text(k.Type?.Navn ?? "").FontSize(8.5f);
                    Rad().Text(k.Component!.Navn).FontSize(8.5f).SemiBold();
                    if (visOverflate)
                    {
                        Rad().Text(k.Component.Overflate ?? "").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                    }
                    Rad().Text(k.Enhet ?? k.Component.Enhet ?? "Stk").FontSize(8.5f);
                    Rad().AlignRight().Text(k.Antall.ToString()).FontSize(8.5f).Bold();
                    Rad().Text(fullLevering && k.LevertAv == LevertAv.F ? ListePdfStil.Levering(k.LevertAv) : k.LevertAv.Visningsnavn()).FontSize(8.5f);
                    if (visPris)
                    {
                        var utpris = visPrisPaLinje ? hentUtpris(k) : 0m;
                        if (visPrisPaLinje)
                        {
                            sumVarer += utpris * k.Antall;
                        }
                        Rad().AlignRight().Text(visPrisPaLinje ? FormatKr(utpris) : "–").FontSize(8.5f);
                        Rad().AlignRight().Text(visPrisPaLinje ? FormatKr(utpris * k.Antall) : "–").FontSize(8.5f);
                    }
                }

                // Dørens del av montasjen (fordelt etter minuttene på varene).
                if (visPris && montasje > 0)
                {
                    var kolonner = (uint)(visOverflate ? 8 : 7);
                    table.Cell().ColumnSpan(kolonner - 1).BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(6)
                        .Text("Montasje").FontSize(8.5f).SemiBold();
                    table.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4).PaddingHorizontal(6)
                        .AlignRight().Text(FormatKr(montasje)).FontSize(8.5f);
                }
            });

            if (visPris)
            {
                bc.Item().AlignRight().PaddingTop(4).Background(lys).PaddingVertical(4).PaddingHorizontal(8)
                    .Text($"Sum: {FormatKr(sumVarer + montasje)}").Bold().FontSize(9.5f).FontColor(farge);
            }
        });
    }

    private static string FormatKr(decimal value) => value.ToString("N2", Kultur) + " kr";

    // ---------- Beslagsliste F5 (beslagsliste-farge-forslag.html) ----------
    // Hvitt dørkort med tynn ramme. Øverst bare dørnummer og «dør til», med en loddrett strek i
    // organisasjonens farge til venstre. Så «Info om døren» og «Dørbeslag», hver med en kort strek
    // i fargen under overskriften (H4). Tynne linjer, ingen grå flater; LD-varer grå med merke.
    // Merknad vises bare når den er fylt ut. Brukes bare av beslagslisten, ikke av tilbudet.
    private static readonly Color F5Ramme = Color.FromHex("#E1E5EB");
    private static readonly Color F5Linje = Color.FromHex("#ECECEA");
    private static readonly Color F5Mut = Color.FromHex("#6B7385");
    private static readonly Color F5Lys = Color.FromHex("#9AA0A6");

    public static void RenderDorKortF5(ColumnDescriptor col, Dor dor, Color aksent, DorSkisser.Skisse? skisse = null, IReadOnlyList<DorSkisser.Tegn>? forklaring = null)
    {
        var komponenter = dor.Komponenter.Where(k => k.Component is not null).OrderBy(k => k.Type?.Navn).ThenBy(k => k.Component!.Navn).ToList();

        col.Item().Border(0.75f).BorderColor(F5Ramme).CornerRadius(6).Column(kort =>
        {
            // Hode: strek i fargen + dørnummer og dør til.
            kort.Item().BorderBottom(0.75f).BorderColor(F5Ramme).Row(row =>
            {
                row.ConstantItem(3.5f).CornerRadiusTopLeft(5).Background(aksent);
                row.RelativeItem().PaddingVertical(9).PaddingHorizontal(11).Text(t =>
                {
                    t.Span(dor.Dornummer).FontSize(14).Bold().FontColor(ListePdfStil.Ink);
                    if (!string.IsNullOrWhiteSpace(dor.DorTil))
                    {
                        t.Span("   " + dor.DorTil).FontSize(9.5f).FontColor(F5Mut);
                    }
                });
            });

            // Med prinsippskisse: dørinfo og beslag til venstre, skissen i egen spalte til høyre.
            var smal = skisse is not null;
            var omraade = kort.Item().PaddingHorizontal(12).PaddingTop(10).PaddingBottom(12);
            if (skisse is null)
            {
                omraade.Column(Innhold);
            }
            else
            {
                omraade.Row(rad =>
                {
                    rad.RelativeItem(1.9f).Column(Innhold);
                    rad.ConstantItem(16);
                    rad.RelativeItem().Column(c =>
                    {
                        F5Overskrift(c, "Prinsippskisse", aksent);
                        DorSkisser.Spalte(c, skisse, forklaring ?? [], 178);
                    });
                });
            }

            void Innhold(ColumnDescriptor inner)
            {
                F5Overskrift(inner, "Info om døren", aksent);
                F5Info(inner, dor, smal ? 3 : 4);

                inner.Item().PaddingTop(12);
                F5Overskrift(inner, "Dørbeslag", aksent);
                F5Beslag(inner, komponenter, smal);

                if (!string.IsNullOrWhiteSpace(dor.Notater))
                {
                    inner.Item().PaddingTop(10).Border(0.75f).BorderColor(F5Ramme).CornerRadius(5).PaddingVertical(7).PaddingHorizontal(9).Column(m =>
                    {
                        m.Item().Text("MERKNAD").FontSize(6.6f).SemiBold().FontColor(F5Lys).LetterSpacing(0.06f);
                        m.Item().PaddingTop(2).Text(dor.Notater).FontSize(9);
                    });
                }
            }
        });
    }

    private static void F5Overskrift(ColumnDescriptor col, string tittel, Color aksent)
    {
        col.Item().Text(tittel).FontSize(9).Bold().FontColor(ListePdfStil.Ink);
        col.Item().PaddingTop(3).PaddingBottom(6).Width(20).Height(2).CornerRadius(1).Background(aksent);
    }

    private static void F5Info(ColumnDescriptor col, Dor dor, int kolonner)
    {
        var funksjoner = string.Join(", ", dor.Funksjoner.IFastRekkefolge()
            .Select(f => string.IsNullOrWhiteSpace(f.Forkortelse) ? f.Navn : $"{f.Forkortelse} {f.Navn}"));

        var felter = new List<(string Etikett, string? Verdi)>
        {
            ("Dør ID", dor.DorIdMal?.Kode?.Trim()),
            ("Dør til", dor.DorTil),
            ("Rom nr.", dor.Romnr),
            ("Etasje", dor.Etasje),
            ("Sone", dor.Sone),
            ("Dørkonstruksjon", string.IsNullOrWhiteSpace(dor.Dortype) ? null : dor.Dortype + (dor.ToFloyet ? " · 2-fløyet" : " · 1-fløyet")),
        };
        if (dor.Dortype == "Aluminium" && !string.IsNullOrWhiteSpace(dor.AluProfil))
        {
            felter.Add(("Profil", dor.AluProfil.Trim()));
        }
        felter.Add(("Bredde × høyde (mm)", dor.MalTekst));
        felter.Add(("Slagretning", dor.Slagretning));
        felter.Add(("Fri bredde 0,86", dor.FriBredde086 is null ? null : (dor.FriBredde086.Value ? "Ja" : "Nei")));
        felter.Add(("Brann", dor.Brann));
        felter.Add(("Lyd", dor.Lyd));
        felter.Add(("Dørfunksjoner", string.IsNullOrWhiteSpace(funksjoner) ? null : funksjoner));

        col.Item().Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                for (var i = 0; i < kolonner; i++)
                {
                    c.RelativeColumn();
                }
            });

            foreach (var (etikett, verdi) in felter)
            {
                table.Cell().PaddingVertical(3).PaddingRight(8).Column(fc =>
                {
                    fc.Item().Text(etikett.ToUpperInvariant()).FontSize(6.4f).SemiBold().FontColor(F5Lys).LetterSpacing(0.06f);
                    fc.Item().PaddingTop(1).Text(string.IsNullOrWhiteSpace(verdi) ? "–" : verdi).FontSize(9.2f).SemiBold();
                });
            }
        });
    }

    private static void F5Beslag(ColumnDescriptor col, List<DorKomponent> komponenter, bool smal)
    {
        if (komponenter.Count == 0)
        {
            col.Item().Text("Ingen beslag registrert på denne døren.").FontSize(9).FontColor(F5Mut);
            return;
        }

        // Smal liste (ved siden av skissen): overflaten står bak varenavnet og enheten bak antallet.
        var visOverflate = !smal && komponenter.Any(k => !string.IsNullOrWhiteSpace(k.Component!.Overflate));

        col.Item().Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2.2f);
                c.RelativeColumn(3.6f);
                if (visOverflate)
                {
                    c.RelativeColumn(1.2f);
                }
                if (!smal)
                {
                    c.RelativeColumn(0.9f);
                }
                c.RelativeColumn(smal ? 1.15f : 0.9f);
                c.RelativeColumn(1.3f);
            });

            table.Header(h =>
            {
                ListePdfStil.HodeTynn(h.Cell(), "Beslagstype");
                ListePdfStil.HodeTynn(h.Cell(), "Beskrivelse");
                if (visOverflate)
                {
                    ListePdfStil.HodeTynn(h.Cell(), "Overflate");
                }
                if (!smal)
                {
                    ListePdfStil.HodeTynn(h.Cell(), "Enhet");
                }
                ListePdfStil.HodeTynn(h.Cell(), "Antall", hoyre: true);
                ListePdfStil.HodeTynn(h.Cell(), "Levering");
            });

            foreach (var k in komponenter)
            {
                var ld = k.LevertAv == LevertAv.Ld;
                var tekst = ld ? F5Lys : ListePdfStil.Ink;
                IContainer Rad() => table.Cell().BorderBottom(0.5f).BorderColor(F5Linje).PaddingVertical(4.5f).PaddingHorizontal(5);

                Rad().Text(k.Type?.Navn ?? "").FontSize(8.5f).FontColor(ld ? F5Lys : F5Mut);
                Rad().Text(x =>
                {
                    var besk = x.Span(k.Component!.NavnPaaBeslagsliste).FontSize(8.5f).FontColor(tekst);
                    if (!ld)
                    {
                        besk.SemiBold();
                    }
                    if (smal && !string.IsNullOrWhiteSpace(k.Component.Overflate))
                    {
                        x.Span("  " + k.Component.Overflate.Trim()).FontSize(8).FontColor(F5Lys);
                    }
                });
                if (visOverflate)
                {
                    Rad().Text(k.Component!.Overflate ?? "").FontSize(8.5f).FontColor(ld ? F5Lys : F5Mut);
                }
                var enhet = k.Enhet ?? k.Component!.Enhet ?? "Stk";
                if (!smal)
                {
                    Rad().Text(enhet).FontSize(8.5f).FontColor(ld ? F5Lys : F5Mut);
                }
                var antall = Rad().AlignRight().Text(smal ? $"{k.Antall} {enhet.ToLowerInvariant()}" : k.Antall.ToString()).FontSize(8.5f).FontColor(tekst);
                if (!ld)
                {
                    antall.Bold();
                }
                if (k.LevertAv == LevertAv.F)
                {
                    Rad().Text("Fra oss").FontSize(8.5f).FontColor(F5Mut);
                }
                else
                {
                    Rad().AlignLeft().Border(0.6f).BorderColor(F5Ramme).CornerRadius(3).PaddingHorizontal(4).PaddingVertical(0.5f)
                        .Text(k.LevertAv.ToString().ToUpperInvariant()).FontSize(7.5f).Bold().FontColor(F5Mut);
                }
            }
        });
    }
}
