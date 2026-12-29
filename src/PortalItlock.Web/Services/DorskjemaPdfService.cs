using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Dørskjema (dorskjema-mk1-varianter.html, MK1 med fargestreken øverst fra R10): én dør per side.
// Prosjekt og dato øverst, dørnummer stort med QR til høyre, tykk strek, Døra til venstre og
// Beslag som én enkel liste til høyre, Merknader nederst. Tomme felt vises ikke. Fargen er
// organisasjonens, eller den som er valgt under Maler → Dørskjema.
public class DorskjemaPdfService(ApplicationDbContext db, ITenantContext tenantContext)
{
    public const string Dokument = "dorskjema";

    private static readonly Color Mut = Color.FromHex("#6B7280");
    private static readonly Color Lys = Color.FromHex("#9AA0A6");
    private static readonly Color Strek = Color.FromHex("#1E2329");

    public async Task<byte[]?> GenerateAsync(int prosjektId, string baseUrl, string? byggetrinn = null, int? dorId = null, DorSkisser.Samling? skisser = null)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        if (prosjekt is null)
        {
            return null;
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);
        var dorer = await db.Dorer
            .Where(d => d.ProsjektId == prosjektId && (dorId == null || d.Id == dorId)
                && (valgteByggetrinn == null || (d.Plantegning != null && valgteByggetrinn.Contains(d.Plantegning.Byggetrinn))))
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
            .Include(d => d.Funksjoner)
            .Include(d => d.DorIdMal)
            .AsNoTracking()
            .ToListAsync();
        if (dorId is not null && dorer.Count == 0)
        {
            return null;
        }
        dorer = dorer.OrderBy(d => d.Dornummer, NaturligSammenligner.Instans).ToList();

        var valg = await db.TilbudForsideOppsett.AsNoTracking().FirstOrDefaultAsync(o => o.Dokument == Dokument);
        var org = RapportProfil.Fra(tenantContext.Current, valg?.Farge);
        return Lag(prosjekt.Navn, dorer, org, d => $"{baseUrl}/dor/{d.Id}", skisser);
    }

    // Brukes også av forhåndsvisningen under Maler, med en eksempeldør.
    public static byte[] Lag(string prosjektnavn, List<Dor> dorer, RapportProfil org, Func<Dor, string?> lenke, DorSkisser.Samling? skisser = null)
    {
        var dato = DateTime.Now.ToString("dd.MM.yyyy");
        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                page.MarginTop(1.6f, Unit.Centimetre);
                // R10: tynn strek i organisasjonens farge helt øverst på arket.
                page.Background().AlignTop().Height(5).Background(org.Aksent);
                page.Header().PaddingBottom(14).Row(r =>
                {
                    r.RelativeItem().Text(prosjektnavn).FontSize(8.5f).SemiBold().FontColor(Mut);
                    r.AutoItem().Text(dato).FontSize(8.5f).FontColor(Mut);
                });
                page.Content().Column(col =>
                {
                    if (dorer.Count == 0)
                    {
                        col.Item().Text("Ingen dører i dette prosjektet.").FontColor(Mut);
                        return;
                    }
                    for (var i = 0; i < dorer.Count; i++)
                    {
                        if (i > 0)
                        {
                            col.Item().PageBreak();
                        }
                        Dor(col, dorer[i], lenke(dorer[i]), skisser);
                    }
                });
                ListePdfStil.Bunn(page, org, "Dørskjema");
            });
        }).GeneratePdf();
    }

    private static void Dor(ColumnDescriptor col, Dor dor, string? lenke, DorSkisser.Samling? skisser)
    {
        var funksjoner = string.Join(" · ", dor.Funksjoner.IFastRekkefolge().Select(f => f.Navn));
        var underlinje = string.Join(" · ", new[] { dor.DorTil, string.IsNullOrWhiteSpace(dor.Romnr) ? null : "rom " + dor.Romnr }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

        // Toppen: dørnummer, dør til / rom og funksjonene, QR til høyre.
        col.Item().BorderBottom(2f).BorderColor(Strek).PaddingBottom(14).Row(r =>
        {
            r.RelativeItem().Column(c =>
            {
                c.Item().Text(dor.Dornummer).FontSize(26).Bold().LetterSpacing(-0.02f);
                if (underlinje.Length > 0)
                {
                    c.Item().PaddingTop(2).Text(underlinje).FontSize(10).FontColor(Mut);
                }
                if (funksjoner.Length > 0)
                {
                    c.Item().PaddingTop(5).Text(funksjoner).FontSize(8.5f).SemiBold();
                }
            });
            if (!string.IsNullOrWhiteSpace(lenke))
            {
                r.ConstantItem(62).AlignRight().Image(QrCodeService.GeneratePng(lenke, 8));
            }
        });

        // Med prinsippskisse: Døra, Beslag og Merknader til venstre, skissen i egen spalte til høyre.
        if (skisser?.Dorer.GetValueOrDefault(dor.Id) is { } skisse)
        {
            col.Item().PaddingTop(16).Row(r =>
            {
                r.RelativeItem(1.75f).Column(c =>
                {
                    Overskrift(c, "Døra");
                    Felter(c, DorFelter(dor), 92);
                    c.Item().Height(16);
                    Overskrift(c, "Beslag");
                    Beslag(c, dor);
                    Merknader(c, dor);
                });
                r.ConstantItem(24);
                r.RelativeItem().Column(c =>
                {
                    Overskrift(c, "Prinsippskisse");
                    DorSkisser.Spalte(c, skisse, skisser.Forklaring, 190);
                });
            });
            return;
        }

        col.Item().PaddingTop(16).Row(r =>
        {
            r.RelativeItem(1f).Column(c =>
            {
                Overskrift(c, "Døra");
                Felter(c, DorFelter(dor), 92);
            });
            r.ConstantItem(26);
            r.RelativeItem(1.15f).Column(c =>
            {
                Overskrift(c, "Beslag");
                Beslag(c, dor);
            });
        });

        Merknader(col, dor);
    }

    // MK1: merknadene som egen del under en tynn strek.
    private static void Merknader(ColumnDescriptor col, Dor dor)
    {
        var merknader = new List<(string, string?)> { ("Merknad", dor.Notater), ("Info til montør", dor.MontorInfo) };
        if (merknader.Any(m => !string.IsNullOrWhiteSpace(m.Item2)))
        {
            col.Item().PaddingTop(20).BorderTop(0.75f).BorderColor(Strek).PaddingTop(12).Column(c =>
            {
                Overskrift(c, "Merknader");
                Felter(c, merknader, 92);
            });
        }
    }

    private static List<(string, string?)> DorFelter(Dor dor)
    {
        var felter = new List<(string, string?)>
        {
            ("Etasje", dor.Etasje),
            ("Rom nr.", dor.Romnr),
            ("Dør til", dor.DorTil),
            ("Sone", dor.Sone),
            ("Dør ID", dor.DorIdMal?.Kode?.Trim()),
            ("Bredde × høyde", dor.MalTekst is null ? null : dor.MalTekst + " mm"),
            ("Slagretning", dor.Slagretning),
            ("Fri bredde 0,86", dor.FriBredde086 is null ? null : dor.FriBredde086.Value ? "Ja" : "Nei"),
            ("Brann", dor.Brann),
            ("Lyd", dor.Lyd),
            ("Energi", dor.Energi),
            ("Dørkonstruksjon", string.IsNullOrWhiteSpace(dor.Dortype) ? null : dor.Dortype + (dor.ToFloyet ? " · 2-fløyet" : " · 1-fløyet")),
        };
        if (dor.Dortype == "Aluminium")
        {
            felter.Add(("Profil", dor.AluProfil?.Trim()));
        }
        return felter;
    }

    private static void Overskrift(ColumnDescriptor col, string tekst) =>
        col.Item().PaddingBottom(8).Text(tekst.ToUpperInvariant()).FontSize(7.5f).Bold().LetterSpacing(0.12f);

    private static void Felter(ColumnDescriptor col, List<(string Etikett, string? Verdi)> felter, float bredde)
    {
        var synlige = felter.Where(f => !string.IsNullOrWhiteSpace(f.Verdi)).ToList();
        if (synlige.Count == 0)
        {
            col.Item().Text("Ingen opplysninger registrert.").FontColor(Lys);
            return;
        }
        foreach (var (etikett, verdi) in synlige)
        {
            col.Item().PaddingBottom(3.5f).Row(r =>
            {
                r.ConstantItem(bredde).Text(etikett).FontSize(8.5f).FontColor(Mut);
                r.RelativeItem().Text(verdi!.Trim()).FontSize(9).SemiBold();
            });
        }
    }

    // O8F: én enkel liste uten gruppeoverskrifter. Beslagstype til venstre, vare fet med
    // overflate og antall grått etter. Det dørprodusenten leverer står grått med «LD».
    private static void Beslag(ColumnDescriptor col, Dor dor)
    {
        var varer = dor.Komponenter.Where(k => k.Component is not null).IFastRekkefolge()
            .GroupBy(k => (k.ComponentId != 0 ? k.ComponentId.ToString() : k.Component!.Navn, k.LevertAv))
            .Select(g => (Komp: g.First(), Antall: g.Sum(k => k.Antall)))
            .ToList();
        if (varer.Count == 0)
        {
            col.Item().Text("Ingen beslag registrert på denne døra.").FontColor(Lys);
            return;
        }
        foreach (var (k, antall) in varer)
        {
            var ld = k.LevertAv == LevertAv.Ld;
            col.Item().PaddingBottom(3.5f).Row(r =>
            {
                r.ConstantItem(108).Text(k.Type?.Navn ?? "Annet").FontSize(8.5f).FontColor(Mut);
                r.RelativeItem().Text(t =>
                {
                    var navn = t.Span(k.Component!.NavnPaaBeslagsliste).FontSize(9).FontColor(ld ? Lys : ListePdfStil.Ink);
                    if (!ld)
                    {
                        navn.SemiBold();
                    }
                    if (!string.IsNullOrWhiteSpace(k.Component.Overflate))
                    {
                        t.Span("  " + k.Component.Overflate.Trim()).FontSize(8.5f).FontColor(Lys);
                    }
                    if (antall > 1)
                    {
                        t.Span($"  × {antall}").FontSize(8.5f).FontColor(Lys);
                    }
                    if (k.LevertAv != LevertAv.F)
                    {
                        t.Span("  " + k.LevertAv.ToString().ToUpperInvariant()).FontSize(7.5f).Bold().FontColor(Lys);
                    }
                });
            });
        }
    }
}

// Eksempeldøra som vises under Maler → Dørskjema. Lages bare i minnet, lagres aldri.
public static class DorskjemaEksempel
{
    public static Dor Dor()
    {
        var typer = new Dictionary<string, ComponentType>();
        ComponentType T(string navn) => typer.TryGetValue(navn, out var t) ? t : typer[navn] = new ComponentType { Navn = navn, Sortering = typer.Count };
        DorKomponent K(string type, string navn, string? overflate = null, int antall = 1) =>
            new() { Antall = antall, Component = new Component { Navn = navn, Overflate = overflate, Type = T(type) } };

        return new Dor
        {
            Dornummer = "F 2 037.1",
            DorTil = "Bro / rømning bygg D",
            Romnr = "F2-037",
            Etasje = "2",
            Dortype = "Tre",
            Bredde = 1190,
            Hoyde = 2090,
            Slagretning = "Venstre",
            Brann = "EI 30-Sa",
            Notater = "Tilkobles brannsignal.",
            MontorInfo = "ADK alltid låst.",
            DorIdMal = new DorIdMal { Kode = "ID 24" },
            Funksjoner = [new DorFunksjon { Navn = "Rømning" }, new DorFunksjon { Navn = "Automatikk" }, new DorFunksjon { Navn = "Adgangskontroll" }],
            Komponenter =
            [
                K("Låskasse", "1560"), K("Sluttstykke", "ST925 / ST9501"), K("Sylinder", "5555C", "Fkrm"),
                K("Vrider", "1024.00", "Rst"), K("Skilt", "1301.02.AA", "Rst"), K("Dørautomatikk", "ED100 m/glideskinne"),
                K("Utstyr dørautomatikk", "AK-205", antall: 2), K("Magnetkontakt", "DC107"), K("Nødutstyr", "MCP4A + kabel"),
                K("Kortleser", "Kortleser inn"), K("Kortleser", "Kortleser ut"), K("Dørstopper", "SK8950", "Grå"),
            ],
        };
    }
}
