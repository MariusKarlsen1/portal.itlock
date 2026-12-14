using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Servicerapport for en servicerunde: forside (valgt under Maler, ellers den gamle
// med grå kolonne), en innholdsside med sidetall, og en oppsummering med kunde,
// utført av og om servicen, det som bør følges opp, utført arbeid, funn (bare
// dørene med avvik), byttede deler, sjekkliste, bilder og signaturer. Er det mange punkter å følge opp, står
// bare de kritiske i det grå feltet, og alle punktene får egne sider bakerst.
// Enkel og nøytral, slik at den passer for alle organisasjoner: bare logoen har
// farge, og deler uten innhold faller bort.
public class ServicerapportPdfService(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext)
{
    private static readonly Color Graa = Color.FromHex("#F0F1F3");
    private static readonly Color Skille = Color.FromHex("#D3D5D8");
    private static readonly Color Linje = Color.FromHex("#E7E8EA");
    private static readonly Color Dempet = Color.FromHex("#55554F");
    private static readonly Color Svak = Color.FromHex("#6B6B68");
    private static readonly Color Brodtekst = Color.FromHex("#3B3B39");

    // Tegnes som figur: skriften i PDF-en har ikke tegnet for hake.
    private const string Hake = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='M4 13l5 6L20 6' fill='none' stroke='#292927' stroke-width='3' stroke-linecap='round' stroke-linejoin='round'/></svg>";
    private const string PunktSeksjon = "punkter";

    public async Task<byte[]?> GenerateAsync(int servicerundeId)
    {
        // Lest uten sporing: rapporten legger til midlertidige rader (byttede deler
        // fra komponentloggen) som aldri skal lagres.
        var runde = await db.Servicerunder.AsNoTracking()
            .Include(r => r.Prosjekt).ThenInclude(p => p!.Kunde)
            .Include(r => r.Prosjekt).ThenInclude(p => p!.Prosjektleder)
            .Include(r => r.UtfortAvBruker)
            .Include(r => r.Deler).ThenInclude(d => d.Dor)
            .Include(r => r.Sjekkpunkter)
            .Include(r => r.Dorer).ThenInclude(d => d.Punkter)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == servicerundeId);

        if (runde is null)
        {
            return null;
        }

        // Dør for dør: deler som er byttet på dørene mens runden pågikk (komponentloggen).
        if (runde.DorForDor && runde.Dorer.Count > 0)
        {
            var dorIder = runde.Dorer.Select(d => d.DorId).ToList();
            var fra = runde.Dato.Date;
            var til = runde.FullfortDato ?? DateTime.Now;
            var bytter = await db.DorKomponentLogger.AsNoTracking()
                .Where(l => dorIder.Contains(l.DorId) && l.Hendelse == DorKomponentHendelse.Fjernet && l.Tidspunkt >= fra && l.Tidspunkt <= til && l.Merknad != null)
                .ToListAsync();
            foreach (var b in bytter)
            {
                var dn = runde.Dorer.First(d => d.DorId == b.DorId).Dornummer;
                runde.Deler.Add(new ServicerundeDel { Beskrivelse = b.Merknad!, Dor = new Dor { Dornummer = dn }, Dato = b.Tidspunkt });
            }
        }

        runde.Media = await db.ServicerundeMedia
            .Where(m => m.ServicerundeId == servicerundeId && m.ContentType.StartsWith("image/"))
            .OrderBy(m => m.OpprettetDato)
            .ToListAsync();

        // Forside valgt under Maler → Servicerapport-forsider. Uten valg: forsiden som før.
        var forsideValg = await db.TilbudForsideOppsett.AsNoTracking().FirstOrDefaultAsync(o => o.Dokument == "servicerapport");
        var forsideMal = TilbudForsider.Finn(forsideValg?.Mal);
        var temaFarge = forsideValg?.Farge is { } egenFarge && ForsideFarger.ErFarge(egenFarge) ? egenFarge : OrganisasjonTema.FraId(tenantContext.Current?.Tema).Primaer;
        var forsideFarger = ForsideFarger.Lag(temaFarge, forsideValg?.Felt);
        var org = RapportProfil.Fra(tenantContext.Current, forsideValg?.Farge is null ? null : forsideFarger.Tekst);
        // Bilde av bygget: det første bildet fra runden, ellers fra et tilbud i prosjektet.
        var forsidebilde = forsideMal is null ? null
            : runde.Media.Select(m => m.Data).FirstOrDefault()
              ?? (runde.ProsjektId is { } pid ? await db.TilbudBilder.AsNoTracking().Where(b => b.Tilbud!.ProsjektId == pid).OrderBy(b => b.Id).Select(b => b.Data).FirstOrDefaultAsync() : null);

        return Bygg(runde, org, pdfLogo, forsideMal, forsideFarger, forsidebilde);
    }

    // Innholdet på forsiden når en av forsidene fra Maler brukes.
    public static ForsideInnhold Forsideinnhold(Servicerunde runde, RapportProfil org, PdfLogo pdfLogo, byte[]? bilde)
    {
        var prosjekt = runde.Prosjekt;
        var kunde = prosjekt?.Kunde;
        var dato = runde.Dato.ToString("dd.MM.yyyy");
        var tittel = !string.IsNullOrWhiteSpace(prosjekt?.Navn) ? prosjekt.Navn : "Servicerapport";
        var bygg = string.Join(", ", new[] { prosjekt?.Adresse, string.Join(" ", new[] { prosjekt?.Postnr, prosjekt?.Sted }.Where(s => !string.IsNullOrWhiteSpace(s))) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var kontakt = !string.IsNullOrWhiteSpace(prosjekt?.Kontaktperson) ? prosjekt.Kontaktperson : kunde?.Kontaktperson;
        var kundeLinjer = new[]
        {
            string.IsNullOrWhiteSpace(kontakt) ? null : $"v/ {kontakt}",
            kunde?.Adresse,
            string.Join(" ", new[] { kunde?.Postnr, kunde?.Sted }.Where(s => !string.IsNullOrWhiteSpace(s)))
        }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();
        var utforer = runde.UtfortAvBruker ?? prosjekt?.Prosjektleder;
        var utforerLinjer = new[] { org.Telefon, utforer?.Epost ?? org.Epost }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();
        var fakta = new List<(string, string)> { (runde.ErPlanlagt ? "Planlagt" : "Utført", dato) };
        if (runde.NesteServiceDato is { } neste)
        {
            fakta.Add(("Neste", neste.ToString("dd.MM.yyyy")));
        }

        return new ForsideInnhold(org, pdfLogo, $"Servicerapport {runde.Id}", tittel,
            string.Join(" · ", new[] { $"Service {dato}", bygg }.Where(s => !string.IsNullOrWhiteSpace(s))),
            kunde?.Navn, kundeLinjer, utforer?.Navn, utforerLinjer, fakta, bilde,
            "Kunde", "Om servicen", null, null, "Utført av");
    }

    public static byte[] Bygg(Servicerunde runde, RapportProfil org, PdfLogo pdfLogo,
        ForsideMal? forsideMal = null, ForsideFarger? forsideFarger = null, byte[]? forsidebilde = null)
    {
        var dato = runde.Dato.ToString("dd.MM.yyyy");
        var erUtfort = !runde.ErPlanlagt;
        var tittel = !string.IsNullOrWhiteSpace(runde.Prosjekt?.Navn) ? runde.Prosjekt.Navn : "Servicerapport";
        var nesteService = runde.NesteServiceDato?.ToString("dd.MM.yyyy");
        var anbefalinger = ServiceAnbefalinger.Tolk(runde.Anbefalinger);

        var document = Document.Create(doc =>
        {
            if (forsideMal is not null && forsideFarger is not null)
            {
                TilbudForsider.Tegn(doc, forsideMal, forsideFarger, Forsideinnhold(runde, org, pdfLogo, forsidebilde));
            }
            else
            {
                doc.Page(page => Forside(page, runde, org, pdfLogo, tittel, dato, nesteService, erUtfort));
            }

            // Hva rapporten inneholder, med sidetall. Bare deler som har innhold er med.
            var dorer = runde.DorForDor ? runde.Dorer.OrderBy(d => d.Rekkefolge).ToList() : [];
            var harFunn = dorer.Any(d => d.Status == ServicerundeDorStatus.Avvik);
            var deler = new List<(string Navn, string Seksjon)> { ("Oppsummering", "s-oppsummering") };
            if (!string.IsNullOrWhiteSpace(runde.Anbefalinger)) deler.Add(("Bør følges opp", "s-folg"));
            if (!string.IsNullOrWhiteSpace(runde.StatusBeskrivelse)) deler.Add((erUtfort ? "Utført arbeid" : "Planlagt arbeid", "s-arbeid"));
            if (harFunn) deler.Add(("Funn", "s-funn"));
            if (runde.Deler.Count > 0) deler.Add(("Byttede deler", "s-deler"));
            if (runde.Sjekkpunkter.Count > 0) deler.Add(("Sjekkliste", "s-sjekk"));
            if (runde.Media.Count > 0) deler.Add(("Bilder", "s-bilder"));
            deler.Add(("Signatur", "s-signatur"));

            doc.Page(page =>
            {
                Innholdsside(page, org, pdfLogo, runde, tittel);
                page.Content().Column(col => Innhold(col, deler));
            });

            doc.Page(page =>
            {
                Innholdsside(page, org, pdfLogo, runde, tittel);

                page.Content().Column(col =>
                {
                    col.Item().Section("s-oppsummering").Text("Oppsummering").FontSize(20).Bold().LineHeight(1.2f);
                    col.Item().PaddingTop(2).Text($"{(erUtfort ? "Service" : "Planlagt service")} {dato}").FontSize(9.6f).FontColor(Dempet);
                    col.Item().PaddingTop(8).LineHorizontal(1.5f).LineColor(org.Aksent);
                    Blokker(col, runde, org, dato, nesteService, erUtfort);

                    Oppfolging(col, runde.Anbefalinger, anbefalinger, org);

                    if (!string.IsNullOrWhiteSpace(runde.StatusBeskrivelse))
                    {
                        col.Item().PaddingTop(18).EnsureSpace(60).Section("s-arbeid").Column(c =>
                        {
                            Overskrift(c, erUtfort ? "Utført arbeid" : "Planlagt arbeid", org);
                            RapportMal.Tekst(c.Item().PaddingTop(4).DefaultTextStyle(x => x.FontColor(Brodtekst)), ServiceAnbefalinger.MedPunkter(runde.StatusBeskrivelse));
                        });
                    }

                    if (harFunn)
                    {
                        Funn(col, dorer, org);
                    }
                    ByttedeDeler(col, runde.Deler, org);
                    Sjekkliste(col, runde.Sjekkpunkter.OrderBy(p => p.Rekkefolge).ToList(), erUtfort, org);
                    Bilder(col, runde.Media.Select(m => m.Data).ToList(), org);
                    Signatur(col, runde, org, dato);
                });
            });

            if (anbefalinger.HarEgneSider)
            {
                doc.Page(page =>
                {
                    Innholdsside(page, org, pdfLogo, runde, tittel);
                    page.Content().Column(col => PunktSider(col, anbefalinger.Linjer, tittel, dato));
                });
            }
        });

        return document.GeneratePdf();
    }

    private static void Innholdsside(PageDescriptor page, RapportProfil org, PdfLogo pdfLogo, Servicerunde runde, string tittel)
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(40);
        page.MarginTop(30);
        page.MarginBottom(24);
        page.DefaultTextStyle(x => x.FontSize(10.4f).FontColor(PdfStil.Ink).LineHeight(1.42f));
        // Logo til venstre, rapportnummer og bygg til høyre, tynn linje under.
        page.Header().PaddingBottom(18).Column(c =>
        {
            c.Item().Row(r =>
            {
                r.RelativeItem().AlignBottom().Element(e => org.TegnLogo(e, pdfLogo, 18));
                r.RelativeItem().AlignRight().AlignBottom().Column(h =>
                {
                    h.Item().AlignRight().Text($"Servicerapport {runde.Id}").FontSize(8).FontColor(Svak);
                    h.Item().AlignRight().Text(tittel).FontSize(8).FontColor(Svak);
                });
            });
            c.Item().PaddingTop(6).LineHorizontal(0.5f).LineColor(Skille);
        });
        Bunn(page.Footer(), org);
    }

    // Side 2: hva rapporten inneholder, med sidetall.
    private static void Innhold(ColumnDescriptor col, List<(string Navn, string Seksjon)> deler)
    {
        col.Item().Text("Innhold").FontSize(20).Bold().LineHeight(1.2f);
        col.Item().PaddingTop(14);
        foreach (var (navn, seksjon) in deler)
        {
            col.Item().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(7).Row(r =>
            {
                r.RelativeItem().Text(navn).FontSize(10.6f);
                r.ConstantItem(40).AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(10.6f).FontColor(Dempet));
                    t.BeginPageNumberOfSection(seksjon);
                });
            });
        }
    }

    // Tre blokker som på forsiden: kunde, utført av og om servicen (utført og neste).
    private static void Blokker(ColumnDescriptor col, Servicerunde runde, RapportProfil org, string dato, string? nesteService, bool erUtfort)
    {
        var prosjekt = runde.Prosjekt;
        var kunde = prosjekt?.Kunde;
        var utforer = runde.UtfortAvBruker ?? prosjekt?.Prosjektleder;
        col.Item().PaddingTop(12).Row(r =>
        {
            r.Spacing(20);
            r.RelativeItem().Column(c =>
            {
                Etikett(c, "Kunde", org);
                c.Item().PaddingTop(2).Text(kunde?.Navn ?? "–").FontSize(10.6f).Bold();
                var adr = string.Join(", ", new[] { kunde?.Adresse, string.Join(" ", new[] { kunde?.Postnr, kunde?.Sted }.Where(s => !string.IsNullOrWhiteSpace(s))) }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (adr.Length > 0) c.Item().Text(adr).FontSize(8.8f).FontColor(Dempet);
            });
            r.RelativeItem().Column(c =>
            {
                Etikett(c, "Utført av", org);
                c.Item().PaddingTop(2).Text(utforer?.Navn ?? org.Navn ?? "–").FontSize(10.6f).Bold();
                if (!string.IsNullOrWhiteSpace(org.Telefon)) c.Item().Text(org.Telefon).FontSize(8.8f).FontColor(Dempet);
            });
            r.RelativeItem().Column(c =>
            {
                Etikett(c, "Om servicen", org);
                Fakta(c, erUtfort ? "Utført" : "Planlagt", dato);
                if (!string.IsNullOrWhiteSpace(nesteService)) Fakta(c, "Neste", nesteService);
            });
        });
    }

    private static void Fakta(ColumnDescriptor c, string navn, string verdi) =>
        c.Item().PaddingTop(2).Row(r =>
        {
            r.RelativeItem().Text(navn).FontSize(9).FontColor(Dempet);
            r.AutoItem().Text(verdi).FontSize(10).Bold();
        });

    // Funn: bare dørene med avvik, med én linje om hvor mange som ble kontrollert.
    private static void Funn(ColumnDescriptor col, List<ServicerundeDor> dorer, RapportProfil org)
    {
        var avvik = dorer.Where(d => d.Status == ServicerundeDorStatus.Avvik).ToList();
        col.Item().PaddingTop(18).Section("s-funn").Column(c =>
        {
            Overskrift(c, "Funn", org);
            var kontrollert = dorer.Count(d => d.Status != ServicerundeDorStatus.IkkeKontrollert);
            c.Item().PaddingTop(2).Text($"{kontrollert} {(kontrollert == 1 ? "dør" : "dører")} kontrollert. {avvik.Count} med avvik{(kontrollert > avvik.Count ? ", resten uten anmerkning" : "")}.")
                .FontSize(9.4f).FontColor(Brodtekst);
            c.Item().PaddingTop(4).DefaultTextStyle(x => x.FontSize(9.4f)).Table(table =>
            {
                table.ColumnsDefinition(cd => { cd.ConstantColumn(64); cd.RelativeColumn(2); cd.RelativeColumn(4); });
                table.Header(h =>
                {
                    foreach (var kolonne in new[] { "Dør", "Rom", "Funn" })
                    {
                        h.Cell().BorderBottom(0.75f).BorderColor(PdfStil.Ink).PaddingVertical(3.5f).PaddingRight(8).Text(kolonne).FontSize(8).SemiBold().FontColor(Svak);
                    }
                });
                foreach (var d in avvik)
                {
                    var punkter = d.Punkter.Where(p => p.Status == ServicerundeDorStatus.Avvik).OrderBy(p => p.Rekkefolge).ToList();
                    var tekst = punkter.Count > 0
                        ? string.Join(". ", punkter.Select(p => string.IsNullOrWhiteSpace(p.Kommentar) ? p.Tekst : $"{p.Tekst}: {p.Kommentar}"))
                        : null;
                    tekst = string.Join(". ", new[] { tekst, d.Notat }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    Celle(table).Text(d.Dornummer).SemiBold();
                    Celle(table).Text(string.IsNullOrWhiteSpace(d.Rom) ? "–" : d.Rom);
                    Celle(table).Text(tekst.Length > 0 ? tekst : "Avvik");
                }
            });
        });
    }

    private static void Forside(PageDescriptor page, Servicerunde runde, RapportProfil org, PdfLogo pdfLogo,
        string tittel, string dato, string? nesteService, bool erUtfort)
    {
        var prosjekt = runde.Prosjekt;
        var kunde = prosjekt?.Kunde;
        var adresse = !string.IsNullOrWhiteSpace(prosjekt?.Adresse) ? prosjekt.Adresse : kunde?.Adresse;
        var kundeKontakt = !string.IsNullOrWhiteSpace(prosjekt?.Kontaktperson) ? prosjekt.Kontaktperson : kunde?.Kontaktperson;

        // Mangler kundenavnet, vises det vi har om kunden i stedet.
        var (kundeEtikett, kundeLinje) = !string.IsNullOrWhiteSpace(kunde?.Navn)
            ? ("Kunde", kunde.Navn)
            : !string.IsNullOrWhiteSpace(kundeKontakt)
                ? ("Kontaktperson hos kunden", kundeKontakt)
                : ("Adresse", adresse);
        var kundeAdresse = kundeEtikett == "Adresse" ? null : adresse;
        var kontaktperson = prosjekt?.Prosjektleder ?? runde.UtfortAvBruker;
        var kontaktNavn = kontaktperson?.Navn ?? (org.ErStandard ? FirmaInfo.Kontaktperson : null);
        var kontaktEpost = kontaktperson?.Epost ?? org.Epost;

        page.Size(PageSizes.A4);
        page.Margin(0);
        page.DefaultTextStyle(x => x.FontSize(10).FontColor(PdfStil.Ink).LineHeight(1.35f));
        page.Background().AlignLeft().Width(160).Background(Graa).Extend();

        page.Content().Row(row =>
        {
            row.ConstantItem(160).PaddingVertical(42).PaddingHorizontal(20).Column(kol =>
            {
                kol.Item().Element(e => org.TegnLogo(e, pdfLogo, 26));
                kol.Item().ExtendVertical().AlignBottom().Column(bunn =>
                {
                    if (!string.IsNullOrWhiteSpace(kontaktNavn))
                    {
                        Etikett(bunn, "Kontaktperson");
                        bunn.Item().PaddingTop(2).Text(kontaktNavn).FontSize(9.5f).SemiBold();
                        KontaktLinje(bunn, kontaktEpost);
                        bunn.Item().Height(12);
                    }

                    if (!string.IsNullOrWhiteSpace(org.Telefon) || !string.IsNullOrWhiteSpace(org.Epost))
                    {
                        Etikett(bunn, "Service og feil");
                        bunn.Item().Height(2);
                        KontaktLinje(bunn, org.Telefon);
                        KontaktLinje(bunn, org.Epost);
                        bunn.Item().Height(12);
                    }

                    Etikett(bunn, "Firma");
                    bunn.Item().Height(2);
                    KontaktLinje(bunn, org.Navn);
                    KontaktLinje(bunn, org.Adresse);
                    KontaktLinje(bunn, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}");
                });
            });

            row.RelativeItem().PaddingVertical(42).PaddingHorizontal(40).Column(kol =>
            {
                kol.Item().Height(150);
                Etikett(kol, "Servicerapport");
                kol.Item().PaddingTop(6).Text(tittel).FontSize(28).Bold().LineHeight(1.15f);
                kol.Item().PaddingTop(4).Text($"{(erUtfort ? "Service" : "Planlagt service")} {dato}").FontSize(12).FontColor(Dempet);

                if (!string.IsNullOrWhiteSpace(kundeLinje))
                {
                    kol.Item().PaddingTop(45).Column(c =>
                    {
                        Etikett(c, kundeEtikett);
                        c.Item().PaddingTop(2).Text(kundeLinje).FontSize(12).SemiBold();
                        if (!string.IsNullOrWhiteSpace(kundeAdresse))
                        {
                            c.Item().Text(kundeAdresse).FontSize(9).FontColor(Dempet);
                        }
                    });
                }

                kol.Item().PaddingTop(20).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn();
                        c.RelativeColumn();
                    });

                    var felter = new (string Etikett, string? Verdi)[]
                    {
                        (erUtfort ? "Utført" : "Planlagt", dato),
                        ("Utført av", runde.UtfortAvBruker?.Navn),
                        ("Neste service", nesteService),
                        ("Rapport nr.", runde.Id.ToString())
                    };
                    foreach (var (etikett, verdi) in felter.Where(f => !string.IsNullOrWhiteSpace(f.Verdi)))
                    {
                        t.Cell().PaddingBottom(10).Column(c =>
                        {
                            Etikett(c, etikett);
                            c.Item().PaddingTop(1).Text(verdi).FontSize(10.4f).SemiBold();
                        });
                    }
                });

                if (!string.IsNullOrWhiteSpace(runde.Forside))
                {
                    kol.Item().PaddingTop(10).BorderTop(0.75f).BorderColor(Skille).PaddingTop(10)
                        .DefaultTextStyle(x => x.FontColor(Brodtekst))
                        .Column(tekst => ForsideRenderer.Render(tekst, runde.Forside));
                }
            });
        });
    }

    // Grått felt øverst. Det vises bare når det finnes noe å følge opp eller en
    // neste service, og tar da bare med det som faktisk er fylt ut. Lang tekst
    // står ikke her: da vises antall punkter, hvor de står og det som er kritisk.
    // «Bør følges opp» som en vanlig del, uten farget felt. Lang tekst står ikke her:
    // da vises antall punkter, hvor de står og det som er kritisk.
    private static void Oppfolging(ColumnDescriptor col, string? anbefalinger, ServiceAnbefalinger.Tolking tolking, RapportProfil org)
    {
        if (string.IsNullOrWhiteSpace(anbefalinger))
        {
            return;
        }

        col.Item().PaddingTop(18).EnsureSpace(60).Section("s-folg").Column(c =>
        {
            Overskrift(c, "Bør følges opp", org);
            if (tolking.ErLang)
            {
                Sammendrag(c, tolking);
            }
            else
            {
                RapportMal.Tekst(c.Item().PaddingTop(4).DefaultTextStyle(x => x.FontColor(Brodtekst)), ServiceAnbefalinger.MedPunkter(anbefalinger));
            }
        });
    }

    private static void Sammendrag(ColumnDescriptor col, ServiceAnbefalinger.Tolking tolking)
    {
        if (tolking.HarEgneSider)
        {
            col.Item().PaddingTop(3).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(11).Medium());
                t.Span(tolking.Antall switch
                {
                    0 => "Teksten står på side ",
                    1 => "1 punkt står på side ",
                    var n => $"{n} punkter står på side "
                });
                t.BeginPageNumberOfSection(PunktSeksjon);
                t.Span(".");
            });
        }

        if (tolking.Kritisk.Count == 0)
        {
            return;
        }

        if (tolking.HarEgneSider)
        {
            col.Item().Height(10);
        }

        Etikett(col, "Kritisk", null);
        foreach (var linje in tolking.Kritisk)
        {
            col.Item().PaddingTop(4).Text(t =>
            {
                t.DefaultTextStyle(x => x.FontSize(10));
                if (linje.Dor is not null)
                {
                    t.Span(linje.Dor).Bold();
                    t.Span(" – ");
                }

                t.Span(linje.Tekst);
            });
        }
    }

    // Alle punktene: overskriftene fra teksten som grå felt, og en rad per dør.
    private static void PunktSider(ColumnDescriptor col, IReadOnlyList<ServiceAnbefalinger.Linje> linjer, string tittel, string dato)
    {
        col.Item().Section(PunktSeksjon).Text("Bør følges opp").FontSize(20).Bold().LineHeight(1.2f);
        col.Item().PaddingTop(2).PaddingBottom(4).Text($"{tittel} · {dato}").FontSize(9.6f).FontColor(Dempet);

        foreach (var linje in linjer)
        {
            switch (linje.Type)
            {
                // EnsureSpace holder overskriften sammen med raden under.
                case ServiceAnbefalinger.LinjeType.Overskrift:
                    col.Item().PaddingTop(12).EnsureSpace(60).Background(Graa).PaddingVertical(4.5f).PaddingHorizontal(7.5f)
                        .Text(linje.Tekst).FontSize(9.8f).Bold();
                    break;
                case ServiceAnbefalinger.LinjeType.Rad:
                    col.Item().EnsureSpace(36).BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4.5f).PaddingHorizontal(7.5f)
                        .DefaultTextStyle(x => x.FontSize(9.4f)).Row(r =>
                        {
                            r.ConstantItem(122).PaddingRight(10).Text(linje.Dor).Bold();
                            r.RelativeItem().Text(linje.Tekst);
                        });
                    break;
                default:
                    col.Item().PaddingVertical(5).PaddingHorizontal(7.5f)
                        .Text(linje.Tekst).FontSize(9.4f).FontColor(Brodtekst);
                    break;
            }
        }
    }

    private static void ByttedeDeler(ColumnDescriptor col, ICollection<ServicerundeDel> deler, RapportProfil org)
    {
        if (deler.Count == 0)
        {
            return;
        }

        col.Item().PaddingTop(18).Section("s-deler").Column(c =>
        {
            Overskrift(c, "Byttede deler", org);
            c.Item().PaddingTop(4).DefaultTextStyle(x => x.FontSize(9.4f)).Table(table =>
            {
                table.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(60);
                    cd.RelativeColumn(2);
                    cd.RelativeColumn(3);
                });

                table.Header(h =>
                {
                    foreach (var kolonne in new[] { "Dør", "Hva ble byttet", "Hva var galt" })
                    {
                        h.Cell().BorderBottom(0.75f).BorderColor(PdfStil.Ink).PaddingVertical(3.5f).PaddingRight(8)
                            .Text(kolonne).FontSize(8).SemiBold().FontColor(Svak);
                    }
                });

                foreach (var del in deler.OrderBy(d => d.Dato))
                {
                    Celle(table).Text(del.Dor?.Dornummer ?? "–").SemiBold();
                    Celle(table).Text(del.Beskrivelse);
                    Celle(table).Text(string.IsNullOrWhiteSpace(del.Feil) ? "–" : del.Feil);
                }
            });
        });
    }

    private static IContainer Celle(TableDescriptor table) =>
        table.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(4.5f).PaddingRight(8);

    private static void Sjekkliste(ColumnDescriptor col, List<ServicerundeSjekkpunkt> punkter, bool erUtfort, RapportProfil org)
    {
        if (punkter.Count == 0)
        {
            return;
        }

        col.Item().PaddingTop(18).Section("s-sjekk").Column(c =>
        {
            Overskrift(c, "Sjekkliste", org);
            c.Item().PaddingTop(3).DefaultTextStyle(x => x.FontSize(9.4f)).Table(table =>
            {
                table.ColumnsDefinition(cd =>
                {
                    cd.RelativeColumn();
                    cd.ConstantColumn(20);
                    cd.RelativeColumn();
                });

                for (var i = 0; i < punkter.Count; i++)
                {
                    if (i % 2 == 1)
                    {
                        table.Cell();
                    }

                    var punkt = punkter[i];
                    table.Cell().BorderBottom(0.5f).BorderColor(Linje).PaddingVertical(3.75f).Row(r =>
                    {
                        if (punkt.Fullfort)
                        {
                            r.ConstantItem(14).PaddingTop(2.25f).AlignLeft().Width(9).Height(9).Svg(Hake).FitArea();
                        }
                        else
                        {
                            r.ConstantItem(14).Text("–").Bold();
                        }

                        r.RelativeItem().Text(t =>
                        {
                            t.Span(punkt.Tekst).FontColor(punkt.Fullfort ? PdfStil.Ink : Dempet);
                            if (!punkt.Fullfort && erUtfort)
                            {
                                t.Span(" · Ikke utført").FontColor(Dempet);
                            }
                        });
                    });
                }
            });
        });
    }

    private static void Bilder(ColumnDescriptor col, List<byte[]> bilder, RapportProfil org)
    {
        if (bilder.Count == 0)
        {
            return;
        }

        var rader = bilder.Chunk(3).ToList();
        for (var i = 0; i < rader.Count; i++)
        {
            var rad = rader[i];
            var rad0 = col.Item().PaddingTop(i == 0 ? 18 : 7.5f);
            if (i == 0)
            {
                rad0 = rad0.Section("s-bilder");
            }
            rad0.ShowEntire().Column(c =>
            {
                if (i == 0)
                {
                    Overskrift(c, "Bilder", org);
                }

                c.Item().PaddingTop(i == 0 ? 5 : 0).Row(r =>
                {
                    r.Spacing(7.5f);
                    foreach (var bilde in rad)
                    {
                        r.RelativeItem().Height(112).Image(PdfBilde.Forminsk(bilde)).FitArea();
                    }

                    for (var tom = rad.Length; tom < 3; tom++)
                    {
                        r.RelativeItem();
                    }
                });
            });
        }
    }

    // Står nederst på siste side: ExtendVertical tar resten av siden, og får
    // signaturene ikke plass der, flyttes de samlet til en ny side.
    private static void Signatur(ColumnDescriptor col, Servicerunde runde, RapportProfil org, string dato)
    {
        var prosjekt = runde.Prosjekt;
        var kunde = prosjekt?.Kunde;
        var kontakt = !string.IsNullOrWhiteSpace(prosjekt?.Kontaktperson) ? prosjekt.Kontaktperson : kunde?.Kontaktperson;
        var utfort = string.Join(" · ", new[]
        {
            string.Join(", ", new[] { runde.UtfortAvBruker?.Navn, org.Navn }.Where(s => !string.IsNullOrWhiteSpace(s))),
            dato
        });
        var kvittert = !string.IsNullOrWhiteSpace(runde.KundeSignertAv)
            ? $"{runde.KundeSignertAv}{(kunde?.Navn is { Length: > 0 } kn ? $", {kn}" : "")} · {runde.KundeSignertDato:dd.MM.yyyy}"
            : string.Join(", ", new[] { kontakt, kunde?.Navn }.Where(s => !string.IsNullOrWhiteSpace(s)));

        col.Item().ExtendVertical().AlignBottom().PaddingTop(20).PaddingBottom(14).ShowEntire().Section("s-signatur").Row(r =>
        {
            r.Spacing(30);
            var i = 0;
            foreach (var tekst in new[] { utfort, string.IsNullOrWhiteSpace(kvittert) ? "Kunde" : kvittert })
            {
                var erKunde = i++ == 1;
                r.RelativeItem().Column(c =>
                {
                    if (erKunde && runde.KundeSignatur is { Length: > 0 } sig)
                    {
                        c.Item().Height(42).AlignLeft().Image(sig).FitHeight();
                    }
                    else
                    {
                        c.Item().Height(28);
                    }
                    c.Item().LineHorizontal(0.75f).LineColor(PdfStil.Ink);
                    c.Item().PaddingTop(3).Text(tekst).FontSize(8.4f).FontColor(Svak);
                });
            }
        });
    }

    private static void Bunn(IContainer footer, RapportProfil org) => footer.Row(row =>
    {
        row.RelativeItem().Text(org.Bunntekst).FontSize(7.8f).FontColor(Svak);
        row.ConstantItem(70).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(x => x.FontSize(7.8f).FontColor(Svak));
            t.Span("Side ");
            t.CurrentPageNumber();
            t.Span(" av ");
            t.TotalPages();
        });
    });

    private static void Overskrift(ColumnDescriptor col, string tekst, RapportProfil? org = null) =>
        col.Item().Text(tekst).FontSize(11).Bold().FontColor(org?.Aksent ?? PdfStil.Ink);

    private static void Etikett(ColumnDescriptor col, string tekst, RapportProfil? org = null) =>
        col.Item().Text(tekst.ToUpperInvariant()).FontSize(7.4f).Bold().FontColor(org?.Aksent ?? Dempet).LetterSpacing(0.05f);

    private static void KontaktLinje(ColumnDescriptor col, string? tekst)
    {
        if (!string.IsNullOrWhiteSpace(tekst))
        {
            col.Item().Text(tekst).FontSize(8.8f).FontColor(Dempet);
        }
    }
}
