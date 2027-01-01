using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Forsidene organisasjonen kan velge på tilbud, med farge og felt.
public class TilbudForsiderTests
{
    private sealed class FastTenant(Tenant t) : ITenantContext
    {
        public Tenant? Current => t;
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

    private static PdfLogo Logo()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"><rect width=\"30\" height=\"10\" fill=\"#292927\"/></svg>");
        return new PdfLogo(new TestMiljo(webRoot));
    }

    [Fact]
    public void IdeneErUnike() => Assert.Equal(TilbudForsider.Alle.Count, TilbudForsider.Alle.Select(m => m.Id).Distinct().Count());

    [Fact]
    public void TekstfargenKanAlltidLeses()
    {
        foreach (var farge in new[] { "#E0A91B", "#FFFF00", "#FFFFFF", "#1F4E8C", "#000000" })
        {
            Assert.True(ForsideFarger.Kontrast(ForsideFarger.Lag(farge, "lys").Tekst, "#FFFFFF") >= 5, farge);
        }
    }

    [Theory]
    [InlineData("tull", "lys")]
    [InlineData(null, "lys")]
    [InlineData("gra", "gra")]
    [InlineData("#12ab34", "#12ab34")]
    public void FeltetRenses(string? inn, string ut) => Assert.Equal(ut, ForsideFarger.RensFelt(inn));

    [Fact]
    public void FeltetFolgerFargen()
    {
        Assert.NotEqual(ForsideFarger.Lag("#1F4E8C", "lys").Felt, ForsideFarger.Lag("#A32A2A", "lys").Felt);
        Assert.Equal(ForsideFarger.Gra, ForsideFarger.Lag("#1F4E8C", "gra").Felt);
    }

    [Fact]
    public async Task AlleForsiderKanTegnes_OgBlirEnSide()
    {
        var logo = Logo();
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var kunde = new Kunde { Navn = "Testkunde Eiendomsforvaltning og Drift Sørlandet AS", Adresse = "Testveien 2", Postnr = "4611", Sted = "Kristiansand" };
        var t = new Tilbud { Prosjekt = new Prosjekt { Navn = "Testbygget", Status = ProsjektStatus.Tilbud, Kunde = kunde }, Tittel = "Testbygget borettslag, nye låser og adgangskontroll i alle oppganger", KontaktpersonNavn = "Kari Nordmann", GyldigTil = DateTime.Today.AddDays(30), Leveringstid = "4-5 uker etter skriftlig bestilling" };
        db.Tilbud.Add(t);
        var valg = new TilbudForsideOppsett { Farge = "#1F4E8C", Felt = "middels" };
        db.TilbudForsideOppsett.Add(valg);
        await db.SaveChangesAsync();
        var tenant = new Tenant { Id = 1, Navn = "Låsesmeden Testesen og Sønn AS", ConnectionString = "", Adresse = "Testgata 1", Postnr = "4400", Sted = "Flekkefjord", OrgNr = "999999999", Nettside = "www.testlas.test" };
        var svc = new TilbudPdfService(db, logo, new FastTenant(tenant));
        var ut = Environment.GetEnvironmentVariable("TPDF_UT");

        var forste = 0;
        foreach (var medBilde in new[] { false, true })
        {
            if (medBilde)
            {
                using var bmp = new SkiaSharp.SKBitmap(1600, 900);
                using (var c = new SkiaSharp.SKCanvas(bmp)) c.Clear(SkiaSharp.SKColors.SteelBlue);
                using var img = SkiaSharp.SKImage.FromBitmap(bmp);
                db.TilbudBilder.Add(new TilbudBilde { TilbudId = t.Id, Filnavn = "bygg.jpg", ContentType = "image/jpeg", Data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80).ToArray() });
                await db.SaveChangesAsync();
            }
            foreach (var mal in TilbudForsider.Alle)
            {
                valg.Mal = mal.Id;
                await db.SaveChangesAsync();
                var pdf = await svc.GenerateAsync(t.Id);
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
                var sider = PDFtoImage.Conversion.GetPageCount(pdf!);
                if (forste == 0) forste = sider;
                Assert.Equal(forste, sider);
                if (ut is { Length: > 0 }) File.WriteAllBytes(Path.Combine(ut, $"forside-{mal.Id}-{(medBilde ? "m" : "u")}.pdf"), pdf!);
            }
        }
    }

    [Fact]
    public async Task EnkeltTilbudKanFaForside()
    {
        var logo = Logo();
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var t = new Tilbud { Prosjekt = new Prosjekt { Navn = "Testbygget", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Testkunde AS" } }, Tittel = "Nye låser", PdfEnkel = true, KontaktpersonNavn = "Kari Nordmann", GyldigTil = DateTime.Today.AddDays(30), Leveringstid = "2-3 uker" };
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();
        var svc = new TilbudPdfService(db, logo, new FastTenant(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" }));
        var uten = PDFtoImage.Conversion.GetPageCount((await svc.GenerateAsync(t.Id))!);
        t.EnkelMedForside = true;
        await db.SaveChangesAsync();
        var pdf = (await svc.GenerateAsync(t.Id))!;
        Assert.Equal(uten + 1, PDFtoImage.Conversion.GetPageCount(pdf));
        // Forsiden først, så forbehold på egen side, og til slutt tilbudet. Et tømt felt gir ingen side.
        t.Forside = "<p><br></p><p>&nbsp;</p>";
        await db.SaveChangesAsync();
        Assert.Equal(uten + 1, PDFtoImage.Conversion.GetPageCount((await svc.GenerateAsync(t.Id))!));
        t.Forside = "<h2>Forbehold</h2><ul><li>Prisen gjelder i normal arbeidstid.</li><li>Strøm skal være klart.</li></ul>";
        await db.SaveChangesAsync();
        pdf = (await svc.GenerateAsync(t.Id))!;
        Assert.Equal(uten + 2, PDFtoImage.Conversion.GetPageCount(pdf));
        t.EnkelMedForside = false;
        await db.SaveChangesAsync();
        Assert.Equal(uten + 1, PDFtoImage.Conversion.GetPageCount((await svc.GenerateAsync(t.Id))!));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            for (var i = 0; i < 3; i++)
            {
                using var side = File.Create(Path.Combine(ut, $"enkel-side{i + 1}.png"));
                PDFtoImage.Conversion.SavePng(side, pdf, page: i);
            }
        }
    }

    [Fact]
    public void EksempelbildeErJpeg()
    {
        var logo = Logo();
        var org = RapportProfil.Fra(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" }, "#2F6B4F");
        var ut = Environment.GetEnvironmentVariable("TPDF_UT");
        foreach (var mal in TilbudForsider.Alle)
        {
            foreach (var medBilde in new[] { false, true })
            {
                var bilde = TilbudForsider.Eksempel(mal, ForsideFarger.Lag("#2F6B4F", "lys"), org, logo, medBilde);
                Assert.Equal(0xFF, bilde[0]);
                if (ut is { Length: > 0 }) File.WriteAllBytes(Path.Combine(ut, $"eks-{mal.Id}-{(medBilde ? "m" : "u")}.jpg"), bilde);
            }
        }
    }

    // Forsidene brukt på FDV-dokumentasjonen (forslag). Skriver bilder når TPDF_UT er satt.
    [Fact]
    public void ForsideneKanBrukesPaFdv()
    {
        var logo = Logo();
        var org = RapportProfil.Fra(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" }, "#2F6B4F");
        var ut = Environment.GetEnvironmentVariable("TPDF_UT");
        using var bmp = new SkiaSharp.SKBitmap(1200, 800);
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(SkiaSharp.SKColor.Parse("#D9E4EF"));
            using var m = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#7D8FA4") };
            c.DrawRect(140, 230, 600, 400, m);
            m.Color = SkiaSharp.SKColor.Parse("#62768E");
            c.DrawRect(740, 140, 340, 490, m);
            m.Color = SkiaSharp.SKColor.Parse("#B4BDC7");
            c.DrawRect(0, 630, 1200, 170, m);
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        var bilde = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85).ToArray();
        foreach (var mal in TilbudForsider.Alle)
        {
            foreach (var medBilde in new[] { false, true })
            {
                var d = new ForsideInnhold(org, logo, "FDV-dokumentasjon", "Testbygget, blokk C", "Forvaltning, drift og vedlikehold · Testveien 10, 4611 Kristiansand",
                    "Testkunde AS", ["Testveien 2", "4611 Kristiansand"],
                    "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
                    [("", "11.12.2026")], medBilde ? bilde : null,
                    "Byggeier", "Overlevering", "Service og feil", ["900 00 000", "service@testlas.test"], "Utarbeidet av");
                var jpg = QuestPDF.Fluent.GenerateExtensions.GenerateImages(QuestPDF.Fluent.Document.Create(doc => TilbudForsider.Tegn(doc, mal, ForsideFarger.Lag("#2F6B4F", "lys"), d)),
                    new QuestPDF.Infrastructure.ImageGenerationSettings { ImageFormat = QuestPDF.Infrastructure.ImageFormat.Jpeg, ImageCompressionQuality = QuestPDF.Infrastructure.ImageCompressionQuality.High, RasterDpi = 88 })
                    .First();
                Assert.Equal(0xFF, jpg[0]);
                if (ut is { Length: > 0 }) File.WriteAllBytes(Path.Combine(ut, $"fdv-{mal.Id}-{(medBilde ? "m" : "u")}.jpg"), jpg);
            }
        }
    }

    [Fact]
    public void ForsideneKanBrukesPaServiceavtale()
    {
        var logo = Logo();
        var org = RapportProfil.Fra(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" }, "#2F6B4F");
        var ut = Environment.GetEnvironmentVariable("TPDF_UT");
        using var bmp = new SkiaSharp.SKBitmap(1200, 800);
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(SkiaSharp.SKColor.Parse("#D9E4EF"));
            using var m = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#7D8FA4") };
            c.DrawRect(140, 230, 600, 400, m);
            m.Color = SkiaSharp.SKColor.Parse("#62768E");
            c.DrawRect(740, 140, 340, 490, m);
            m.Color = SkiaSharp.SKColor.Parse("#B4BDC7");
            c.DrawRect(0, 630, 1200, 170, m);
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        var bilde = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85).ToArray();
        foreach (var mal in TilbudForsider.Alle)
        {
            foreach (var medBilde in new[] { false, true })
            {
                var d = new ForsideInnhold(org, logo, "Serviceavtale SA-2026-012", "Tilbud på serviceavtale", "Testbygget, blokk C · Testveien 10, 4611 Kristiansand",
                    "Testkunde AS", ["v/ Kari Nordmann", "Testveien 2", "4611 Kristiansand"],
                    "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
                    [("Dato", "14.12.2026"), ("Gyldig til", "13.01.2027"), ("Service", "2 ganger i året"), ("Dører", "84")], medBilde ? bilde : null,
                    "Tilbud til", "Om avtalen");
                var jpg = QuestPDF.Fluent.GenerateExtensions.GenerateImages(QuestPDF.Fluent.Document.Create(doc => TilbudForsider.Tegn(doc, mal, ForsideFarger.Lag("#2F6B4F", "lys"), d)),
                    new QuestPDF.Infrastructure.ImageGenerationSettings { ImageFormat = QuestPDF.Infrastructure.ImageFormat.Jpeg, ImageCompressionQuality = QuestPDF.Infrastructure.ImageCompressionQuality.High, RasterDpi = 88 })
                    .First();
                Assert.Equal(0xFF, jpg[0]);
                if (ut is { Length: > 0 }) File.WriteAllBytes(Path.Combine(ut, $"sa-{mal.Id}-{(medBilde ? "m" : "u")}.jpg"), jpg);
            }
        }
    }

    [Fact]
    public void ForsideneKanBrukesPaServicerapport()
    {
        var logo = Logo();
        var org = RapportProfil.Fra(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" }, "#2F6B4F");
        var ut = Environment.GetEnvironmentVariable("TPDF_UT");
        using var bmp = new SkiaSharp.SKBitmap(1200, 800);
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(SkiaSharp.SKColor.Parse("#D9E4EF"));
            using var m = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColor.Parse("#7D8FA4") };
            c.DrawRect(140, 230, 600, 400, m);
            m.Color = SkiaSharp.SKColor.Parse("#62768E");
            c.DrawRect(740, 140, 340, 490, m);
            m.Color = SkiaSharp.SKColor.Parse("#B4BDC7");
            c.DrawRect(0, 630, 1200, 170, m);
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        var bilde = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85).ToArray();
        foreach (var mal in TilbudForsider.Alle)
        {
            foreach (var medBilde in new[] { false, true })
            {
                var d = new ForsideInnhold(org, logo, "Servicerapport SR-2026-041", "Testbygget, blokk C", "Service 11.12.2026 · Testveien 10, 4611 Kristiansand",
                    "Testkunde AS", ["v/ Kari Nordmann", "Testveien 2", "4611 Kristiansand"],
                    "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
                    [("Utført", "11.12.2026"), ("Dører", "7 kontrollert"), ("Avvik", "2"), ("Neste", "Juni 2027")], medBilde ? bilde : null,
                    "Kunde", "Om servicen", null, null, "Utført av");
                var jpg = QuestPDF.Fluent.GenerateExtensions.GenerateImages(QuestPDF.Fluent.Document.Create(doc => TilbudForsider.Tegn(doc, mal, ForsideFarger.Lag("#2F6B4F", "lys"), d)),
                    new QuestPDF.Infrastructure.ImageGenerationSettings { ImageFormat = QuestPDF.Infrastructure.ImageFormat.Jpeg, ImageCompressionQuality = QuestPDF.Infrastructure.ImageCompressionQuality.High, RasterDpi = 88 })
                    .First();
                Assert.Equal(0xFF, jpg[0]);
                if (ut is { Length: > 0 }) File.WriteAllBytes(Path.Combine(ut, $"sr-{mal.Id}-{(medBilde ? "m" : "u")}.jpg"), jpg);
            }
        }
    }

    [Fact]
    public void LangTittelFaarMindreSkrift()
    {
        Assert.Equal(39, TilbudForsider.TittelStorrelse("Nye låser", 480, 100, 39));
        Assert.True(TilbudForsider.TittelStorrelse("Testbygget borettslag, nye låser og adgangskontroll i alle oppganger", 480, 100, 39) < 39);
    }
}
