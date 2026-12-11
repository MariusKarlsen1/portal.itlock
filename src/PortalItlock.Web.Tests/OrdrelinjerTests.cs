using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

// Grupper, tekst og montering på ordrelinjene, og «Enkelt tilbud» som PDF.
public class OrdrelinjerTests
{
    private static readonly List<PrisKode> Koder =
    [
        new() { Id = 1, Kode = "TA100", Navn = "Timer montør", Type = PrisKodeType.Arbeid, Enhet = PrisKodeEnhet.Time, ErMontasje = true, Kostpris = 500, Salgspris = 990, Aktiv = true },
    ];

    private static Arbeidsordre Ordre()
    {
        var o = new Arbeidsordre { Tittel = "Test", ErDirekte = true };
        for (var i = 1; i <= 3; i++)
        {
            o.Varer.Add(new ArbeidsordreVare { Id = i, Navn = $"V{i}", Antall = 1, Utpris = 100, Kostpris = 50, Component = new Component { Navn = "x", MontasjeMinutterArbeidsordre = 40, MontasjeMinutterProsjekt = 20 } });
        }
        return o;
    }

    private static string Navn(Arbeidsordre o) => string.Join(" ", Ordrelinjer.Rader(o).Select(r => r.Vare?.Navn ?? r.Tekst!.Tekst));

    // V1, G1: V2, G2: V3
    private static Arbeidsordre MedGrupper()
    {
        var o = Ordre();
        o.TekstlinjerJson = OrdreTekstlinje.Skriv([new() { Id = 1, Tekst = "G1", Rekkefolge = 2 }, new() { Id = 2, Tekst = "G2", Rekkefolge = 4 }]);
        o.Varer[0].Rekkefolge = 1;
        o.Varer[1].Rekkefolge = 3;
        o.Varer[2].Rekkefolge = 5;
        return o;
    }

    private static string Etter(int id, int maal)
    {
        var o = MedGrupper();
        var r = Ordrelinjer.Rader(o);
        Ordrelinjer.Flytt(r, id, maal);
        Ordrelinjer.Lagre(o, r);
        return Navn(o);
    }

    [Theory]
    [InlineData(1, 2, "G1 V2 V1 G2 V3")] // vare ned
    [InlineData(3, -1, "V1 V3 G1 V2 G2")] // vare opp til en gruppe
    [InlineData(-1, 3, "V1 G2 V3 G1 V2")] // gruppe ned, forbi hele den neste
    [InlineData(-2, 2, "V1 G2 V3 G1 V2")] // gruppe opp, foran hele den forrige
    [InlineData(-1, 2, "V1 G1 V2 G2 V3")] // slippes inni seg selv: ingen endring
    public void Flytting(int id, int maal, string fasit) => Assert.Equal(fasit, Etter(id, maal));

    [Fact]
    public void Ny_vare_havner_sist_og_ny_gruppe_etter_den_igjen()
    {
        var o = MedGrupper();
        Assert.Equal(100, Ordrelinjer.Delsum(Ordrelinjer.Rader(o), -1));
        Assert.False(Ordrelinjer.FlyttHakk(Ordrelinjer.Rader(o), 3, 1));
        Assert.True(Ordrelinjer.FlyttHakk(Ordrelinjer.Rader(o), -2, -1));
        o.Varer.Add(new ArbeidsordreVare { Id = 4, Navn = "V4" });
        Assert.EndsWith("V3 V4", Navn(o));
        Ordrelinjer.LeggTil(o, OrdreTekstType.Tekst);
        Assert.Equal(6, Ordrelinjer.Rader(o).FindIndex(r => r.Id == -3));
    }

    [Fact]
    public void Grupper_kommer_aldri_paa_fakturaen_men_rekkefolgen_folger_med()
    {
        var o = MedGrupper();
        (o.Varer[0].Rekkefolge, o.Varer[2].Rekkefolge) = (5, 1);
        var (linjer, _) = TripletexSyncService.ByggOrdrelinjer(o, Koder, TripletexOverforingsType.AlleLinjer, null, null, 0, []);
        Assert.Equal(["V3", "V2", "V1"], linjer.Select(l => l.Beskrivelse));
    }

    private static MonteringPlan Plan() => new() { Montering = true, Timer = 4, Timekost = 500, Timepris = 1000, Rigg = true, RiggProsent = 10, Kjoring = true, KjoringAntall = 2, KjoringKost = 100, KjoringPris = 300 };

    [Fact]
    public void Fastpris_fakturerer_planen_og_ikke_forte_timer_i_tillegg()
    {
        var o = Ordre();
        o.Type = ArbeidsordreType.Fastpris;
        o.MonteringJson = Plan().Skriv();
        o.Timeregistreringer = [new Timeregistrering { Start = TimeSpan.FromHours(8), Slutt = TimeSpan.FromHours(10), Fakturerbar = true }];
        o.KodeLinjer =
        [
            new ArbeidsordreKodeLinje { Kode = "K", Navn = "Kjøring", Type = PrisKodeType.Kjoring, Antall = 1, Salgspris = 500 },
            new ArbeidsordreKodeLinje { Kode = "M", Navn = "Materiell", Type = PrisKodeType.Materiell, Antall = 1, Salgspris = 70 },
        ];
        Assert.Equal(300 + 70 + 4000 + 400 + 600, ArbeidsordreBeregningHelper.BeregnVareSum(o, Koder));
        Assert.Equal(150 + 2000 + 200 + 200, ArbeidsordreBeregningHelper.BeregnVareKost(o, Koder));
        var (linjer, _) = TripletexSyncService.ByggOrdrelinjer(o, Koder, TripletexOverforingsType.AlleLinjer, null, null, 0, []);
        var m = Assert.Single(linjer, l => l.Beskrivelse == "Montering");
        Assert.Equal(("TA100", 4m, 1000m), (m.Varenummer!, m.Antall, m.EnhetsprisEksMva));
        Assert.Null(Assert.Single(linjer, l => l.Beskrivelse == "Rigg/drift").Varenummer);

        // Tid medgått: overslaget faktureres ikke, det gjør timene som er ført.
        o.Type = ArbeidsordreType.TidMedgatt;
        Assert.Equal(300 + 70 + 500 + 2 * 990, ArbeidsordreBeregningHelper.BeregnVareSum(o, Koder));

        // Salgsordre bruker ikke montering.
        o.Type = ArbeidsordreType.Fastpris;
        o.ErDirektesalg = true;
        Assert.Empty(MonteringBeregner.Linjer(o, Koder));
    }

    [Fact]
    public void Timer_fra_varene_rundes_til_halvtime()
    {
        var p = Plan();
        Assert.Equal(2m, MonteringBeregner.TimerFraVarene(p, Ordre().Varer));
        p.Kilde = "p";
        Assert.Equal(1m, MonteringBeregner.TimerFraVarene(p, Ordre().Varer));
        p.Minutter[1] = 50;
        Assert.Equal(1.5m, MonteringBeregner.TimerFraVarene(p, Ordre().Varer));
    }

    [Fact]
    public void Pris_for_rabatt()
    {
        Assert.Equal(1000, TilbudEnkelPdf.ForRabatt(850, 1000, 15));
        Assert.Equal(900, TilbudEnkelPdf.ForRabatt(810, 1000, 10));
        Assert.Equal(810, TilbudEnkelPdf.ForRabatt(810, 1000, 0));
    }

    private sealed class Miljo(string webRoot) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Test";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Test";
    }

    private sealed class Firma : ITenantContext
    {
        public Tenant? Current { get; } = new() { Id = 1, Navn = "Testfirma AS", ConnectionString = "", Adresse = "Testgata 1", Postnr = "4600", Sted = "Kristiansand", OrgNr = "999 999 999", Telefon = "900 00 000", Epost = "post@testfirma.test", Nettside = "www.testfirma.test" };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Enkelt_tilbud_og_ordrebekreftelse_blir_pdf(bool a)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var kunde = new Kunde { Navn = "Testkunde AS", Adresse = "Testveien 2", Postnr = "4515", Sted = "Mandal" };
        var vare = new Component { Navn = "Nøkkel blått lokk", Produktkode = "NK-100" };
        var prosjekt = new Prosjekt { Navn = "P", Kunde = kunde };
        for (var i = 1; i <= 3; i++) prosjekt.Dorer.Add(new Dor { Dornummer = $"D{i}", Komponenter = [new DorKomponent { Component = vare, Antall = 10, LevertAv = LevertAv.F }] });
        var t = new Tilbud { Prosjekt = prosjekt, Timepris = 900, Tittel = "Låser til boliger", PdfEnkel = true, EnkelVisMva = a, EnkelVisDelsum = a, VisRabattIPdf = a, Montasjekost = 4500, KontaktpersonNavn = "Kari Nordmann", GyldigTil = DateTime.Today.AddDays(30), Forside = "Betalingsbetingelser 30 dager." };
        t.Linjer.Add(new TilbudLinje { Navn = "Låser til boligene", ErGruppering = true, Beskrivelse = "Det er medtatt i tilbudet:\n- 15 låser\n\nIkke medtatt:\n- Montering", Rekkefolge = 1 });
        t.Linjer.Add(new TilbudLinje { Navn = "Ovalsylinder utendørs rustfri med et ganske langt navn", Antall = 15, Utpris = 3121.20m, PrisVeiledende = 3672, RabattProsent = 15, Rekkefolge = 2 });
        t.Linjer.Add(new TilbudLinje { Navn = "Sylinderskilt", Antall = 15, Utpris = 84, Rekkefolge = 3 });
        t.Linjer.Add(new TilbudLinje { Navn = "Nøkler", ErGruppering = true, Rekkefolge = 4 });
        t.Linjer.Add(new TilbudLinje { Navn = "Nøkkel blått lokk", Component = vare, MontasjeMinutter = 6, Antall = 30, Utpris = 481, Rekkefolge = 5 });
        db.Tilbud.Add(t);

        var o = MedGrupper();
        o.Varer.ForEach(v => { v.Id = 0; v.Component = null; });
        o.Kunde = kunde;
        o.Type = a ? ArbeidsordreType.Fastpris : ArbeidsordreType.TidMedgatt;
        o.MonteringJson = Plan().Skriv();
        Ordrelinjer.LeggTil(o, OrdreTekstType.Tekst);
        var tekster = OrdreTekstlinje.Les(o.TekstlinjerJson);
        tekster.Single(x => x.Type == OrdreTekstType.Tekst).Tekst = "Nøklene merkes med farge.\nLeveres i egen pose.";
        o.TekstlinjerJson = OrdreTekstlinje.Skriv(tekster);
        db.Arbeidsordre.Add(o);
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var logo = new PdfLogo(new Miljo(webRoot));
        var pdf = await new TilbudPdfService(db, logo, new Firma()).GenerateAsync(t.Id);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf!, 0, 4));
        // Alle kombinasjonene av valgene gir en PDF.
        for (var i = 0; i < 32; i++)
        {
            (t.VisEnhetspris, t.SummerAlleBeslag, t.SkjulVarenummerISammendrag, t.VisAlleDorerFraBeslagsliste, t.VisPrisPerDor) =
                ((i & 1) > 0, (i & 2) > 0, (i & 4) > 0, (i & 8) > 0, (i & 16) > 0);
            t.ForesporselBeskrivelse = "Vi viser til befaringen.";
            await db.SaveChangesAsync();
            var v = await new TilbudPdfService(db, logo, new Firma()).GenerateAsync(t.Id);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(v!, 0, 4));
            if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } mappe) File.WriteAllBytes(Path.Combine(mappe, $"valg-{a}-{i}.pdf"), v!);
        }
        var ob = await new OrdrebekreftelsePdfService(db, logo, new Firma()).LagForArbeidsordreAsync(o.Id, null);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(ob!.Pdf, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            File.WriteAllBytes(Path.Combine(ut, $"enkel-{a}.pdf"), pdf!);
            File.WriteAllBytes(Path.Combine(ut, $"ob-{a}.pdf"), ob.Pdf);
        }
    }
}
