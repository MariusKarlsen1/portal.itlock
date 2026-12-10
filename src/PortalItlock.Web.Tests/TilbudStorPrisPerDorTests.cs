using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Stort tilbud med pris per dør: mange dører med de samme beslagene, og dører med
// mange beslag, skal gi en PDF uten feil.
public class TilbudStorPrisPerDorTests
{
    private sealed class FastTenant : ITenantContext
    {
        public Tenant? Current { get; init; } = new() { Id = 1, Navn = "Testfirma AS", ConnectionString = "" };
    }

    private sealed class TestMiljo(string webRoot) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Test";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Test";
    }

    [Theory]
    [InlineData(64, 6)]
    [InlineData(3, 60)]
    [InlineData(2, 150)]
    [InlineData(5, 4, true)]
    [InlineData(46, 6, false, false)]
    public async Task StortTilbud_MedPrisPerDor_GirPdf(int antallDorer, int beslagPerDor, bool rareTegn = false, bool medSammendrag = true)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn, o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)).Options);
        db.Database.EnsureCreated();

        var p = new Prosjekt { Navn = "Stort bygg", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Kunde AS" } };
        var varer = Enumerable.Range(1, beslagPerDor).Select(i => new Component { Navn = $"Beslag {i} med et ganske langt navn som tar plass " + new string('X', 120), Overflate = "Rustfritt stål børstet", MontasjeMinutterProsjekt = 15, Type = new ComponentType { Navn = "Typenavnsomervelditlangtutenmellomrom" + i } }).ToList();
        var dorer = Enumerable.Range(1, antallDorer).Select(i => new Dor { Dornummer = $"1.{i:00}", Prosjekt = p, DorIdMal = new DorIdMal { Kode = "ID21", Prosjekt = p }, Etasje = i % 2 == 0 ? "1. etasje" : "2. etasje", DorTil = rareTegn ? "Trapperom\u0000\uD800\u0007 ￿\u000B" : "Trapperom " + new string('Y', 80), Notater = string.Join(" ", Enumerable.Repeat("Merknad om døren", 60)), Funksjoner = [new DorFunksjon { Navn = "Automatikk med svært langt navn " + new string('Z', 100), Forkortelse = "AKOS" }] }).ToList();
        db.AddRange(varer);
        db.AddRange(dorer);
        await db.SaveChangesAsync();
        foreach (var d in dorer)
        {
            foreach (var v in varer)
            {
                var nr = varer.IndexOf(v);
                db.DorKomponenter.Add(new DorKomponent { DorId = d.Id, ComponentId = v.Id, Antall = 2, LevertAv = nr % 3 == 1 ? LevertAv.Ld : LevertAv.F, ErOpsjon = nr % 5 == 4 });
            }
        }
        var t = new Tilbud { Prosjekt = p, Tittel = "Lås & beslag", VisAlleDorerFraBeslagsliste = true, VisPrisPerDor = true, SummerAlleBeslag = medSammendrag, VisEnhetspris = medSammendrag, Timepris = 850, Montasjekost = 50000, VisRabattIPdf = true, PrisType = TilbudPrisType.Rabatt, Prosentsats = 10 };
        var r = 0;
        foreach (var v in varer)
        {
            t.Linjer.Add(new TilbudLinje { ComponentId = v.Id, Navn = v.Navn, Utpris = 500, PrisVeiledende = 560, Antall = 2 * antallDorer, MontasjeMinutter = 15, Rekkefolge = r++, LevertAv = r % 3 == 1 ? LevertAv.Ld : LevertAv.F });
        }
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var svc = new TilbudPdfService(db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant());

        var pdf = await svc.GenerateAsync(t.Id);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut) File.WriteAllBytes(Path.Combine(ut, $"tilbud-{antallDorer}x{beslagPerDor}.pdf"), pdf!);

        var sikker = await svc.GenererAsync(t.Id, sikkerSideskift: true);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(sikker!, 0, 4));

        var sjekk = await svc.FinnFeilendeDorerAsync(t.Id);
        Assert.EndsWith("0 feilet.", sjekk[0]);
        Assert.Single(sjekk);
    }

    // Produktsammendrag med «Vis rabatt»: rabatten og montasjen skal med både med og uten enhetspris.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sammendrag_med_rabatt_og_montasje(bool visEnhetspris)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var p = new Prosjekt { Navn = "Testbygg", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Testkunde AS" } };
        var t = new Tilbud { Prosjekt = p, Tittel = "Lås og beslag", SummerAlleBeslag = true, VisEnhetspris = visEnhetspris, VisRabattIPdf = true, Montasjekost = 8800, GyldigTil = new DateTime(2027, 1, 9), Leveringstid = "4–5 uker", KontaktpersonNavn = "Ola Nordmann" };
        t.Linjer.Add(new TilbudLinje { Navn = "Låskasse", Utpris = 900, Antall = 4, RabattProsent = 10, LevertAv = LevertAv.F, Rekkefolge = 0 });
        t.Linjer.Add(new TilbudLinje { Navn = "Sylinder", Utpris = 700, Antall = 2, LevertAv = LevertAv.F, Rekkefolge = 1 });
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var pdf = await new TilbudPdfService(db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant()).GenerateAsync(t.Id);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut) File.WriteAllBytes(Path.Combine(ut, $"rabatt-{visEnhetspris}.pdf"), pdf!);
    }

    // Forsiden med logo i svart og grått: standardlogoen, opplastet PNG på hvit bunn, ødelagt fil og ingen logo.
    [Theory]
    [InlineData("standard")]
    [InlineData("png")]
    [InlineData("feil")]
    [InlineData("ingen")]
    public async Task Forside_med_logo(string hvilken)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var t = new Tilbud { Prosjekt = new Prosjekt { Navn = "Testbygg", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Testkunde AS" } }, Tittel = "Testbygg" };
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 312 98\"><rect width=\"200\" height=\"98\" fill=\"#292927\"/><circle cx=\"256\" cy=\"49\" r=\"49\" fill=\"#835e41\"/></svg>");
        byte[]? logo = hvilken switch { "png" => LagLogo(), "feil" => [1, 2, 3], _ => null };
        var tenant = new FastTenant { Current = hvilken == "standard" ? new Tenant { Id = 1, Navn = "itlock AS", ConnectionString = "", ErStandard = true } : new Tenant { Id = 1, Navn = "Testfirma AS", ConnectionString = "", LogoData = logo, LogoContentType = "image/png" } };
        var pdf = await new TilbudPdfService(db, new PdfLogo(new TestMiljo(webRoot)), tenant).GenerateAsync(t.Id);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut) File.WriteAllBytes(Path.Combine(ut, $"logo-{hvilken}.pdf"), pdf!);
    }

    private static byte[] LagLogo()
    {
        using var bmp = new SkiaSharp.SKBitmap(600, 200);
        using (var lerret = new SkiaSharp.SKCanvas(bmp))
        {
            lerret.Clear(SkiaSharp.SKColors.White);
            using var brun = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#835e41") };
            using var sort = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black };
            lerret.DrawRect(60, 50, 300, 100, sort);
            lerret.DrawCircle(460, 100, 50, brun);
        }
        using var png = SkiaSharp.SKImage.FromBitmap(bmp).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    [Fact]
    public void Logoen_blir_graa_uten_hvit_boks()
    {
        Assert.Equal("<a fill=\"#C2C8D0\" b=\"#C2C8D0\" c=\"#FFFFFF\"/>", LogoGraatone.Svg("<a fill=\"#292929\" b=\"#835e41\" c=\"#fff\"/>", LogoGraatone.Farge));
        using var bmp = SkiaSharp.SKBitmap.Decode(LogoGraatone.Bilde(LagLogo(), "#1F4E8C")!);
        Assert.Equal(450, bmp.Width);
        Assert.Equal(0, bmp.GetPixel(320, 5).Alpha);
        Assert.Equal(255, bmp.GetPixel(10, 50).Alpha);
        Assert.InRange(bmp.GetPixel(400, 50).Alpha, 180, 230);
    }

    [Fact]
    public void Bare_itlock_selv_faar_itlock_logoen()
    {
        static Tenant Org(bool standard, byte[]? logo = null) => new() { Id = 2, Navn = "Annet firma AS", ConnectionString = "", ErStandard = standard, LogoData = logo };
        Assert.True(RapportProfil.Fra(Org(true)).BrukerItlockLogo);
        Assert.False(RapportProfil.Fra(Org(true, LagLogo())).BrukerItlockLogo);
        Assert.False(RapportProfil.Fra(Org(false)).BrukerItlockLogo);
        Assert.False(RapportProfil.Fra(Org(false, [1, 2, 3])).BrukerItlockLogo);
        Assert.False(RapportProfil.Fra(null).BrukerItlockLogo);
        Assert.Equal("Annet firma AS", RapportProfil.Fra(Org(false)).Navn);
    }

    // Hvit logo på mørk boks, og hvit logo på gjennomsiktig: begge skal bli mørke og synlige.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lys_logo_blir_synlig(bool morkBoks)
    {
        using var bmp = new SkiaSharp.SKBitmap(200, 100);
        using (var lerret = new SkiaSharp.SKCanvas(bmp))
        {
            lerret.Clear(morkBoks ? SkiaSharp.SKColors.Black : SkiaSharp.SKColors.Transparent);
            using var hvit = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White };
            lerret.DrawRect(50, 25, 100, 50, hvit);
        }
        using var png = SkiaSharp.SKImage.FromBitmap(bmp).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var ut = SkiaSharp.SKBitmap.Decode(LogoGraatone.Bilde(png.ToArray(), "#1F4E8C")!);
        Assert.Equal(100, ut.Width);
        Assert.Equal(50, ut.Height);
        Assert.Equal(255, ut.GetPixel(50, 25).Alpha);
    }

    [Fact]
    public void Kontaktperson_er_den_som_opprettet_tilbudet()
    {
        var itlock = RapportProfil.Fra(new Tenant { Id = 1, Navn = "itlock AS", ConnectionString = "", ErStandard = true, Epost = "post@test.invalid" });
        var annet = RapportProfil.Fra(new Tenant { Id = 2, Navn = "Annet AS", ConnectionString = "", Epost = "post@annet.invalid" });
        var ola = new Bruker { Navn = "Ola Nordmann", Epost = "ola@test.invalid" };
        var kari = new Bruker { Navn = "Kari Nordmann", Epost = "kari@test.invalid" };
        var skjult = new Bruker { Navn = "Skjult", Epost = "skjult@test.invalid", ErSkjult = true };
        var leder = new Bruker { Navn = FirmaInfo.Kontaktperson, Epost = "post@test.invalid" };

        Assert.Equal(("Ola Nordmann", "ola@test.invalid"), TilbudPdfService.Kontaktperson(itlock, ola, kari));
        Assert.Equal(("Kari Nordmann", "kari@test.invalid"), TilbudPdfService.Kontaktperson(annet, skjult, kari));
        Assert.Equal((FirmaInfo.Kontaktperson, FirmaInfo.Epost), TilbudPdfService.Kontaktperson(itlock, leder, null));
        Assert.Equal((FirmaInfo.Kontaktperson, FirmaInfo.Epost), TilbudPdfService.Kontaktperson(itlock, null, null));
        Assert.Equal((null, "post@annet.invalid"), TilbudPdfService.Kontaktperson(annet, skjult, null));
    }
}
