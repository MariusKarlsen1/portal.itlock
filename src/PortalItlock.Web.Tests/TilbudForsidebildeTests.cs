using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using SkiaSharp;

namespace PortalItlock.Web.Tests;

// Prosjektbilde på forsiden: skaleres og lagres som JPEG, beskjæres til feltet i PDF-en.
public class TilbudForsidebildeTests
{
    private sealed class FastTenant : ITenantContext
    {
        public Tenant? Current { get; } = new() { Id = 1, Navn = "Testfirma AS", ConnectionString = "" };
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

    private static byte[] Png(int b, int h)
    {
        using var bmp = new SKBitmap(b, h);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.SteelBlue);
        }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Fact]
    public void Forbered_SkalererNedOgLagerJpeg()
    {
        var (data, feil) = TilbudForsidebilde.Forbered(Png(4000, 3000));
        Assert.Null(feil);
        using var bmp = SKBitmap.Decode(data);
        Assert.Equal(2400, bmp.Width);
        Assert.Equal(1800, bmp.Height);
        Assert.Equal(0xFF, data![0]);
        Assert.Equal(0xD8, data[1]);
    }

    [Fact]
    public void Forbered_AvviserFilSomIkkeErBilde()
    {
        var (data, feil) = TilbudForsidebilde.Forbered("ikke et bilde"u8.ToArray());
        Assert.Null(data);
        Assert.NotNull(feil);
    }

    [Fact]
    public void Beskjaer_GirRiktigFormat()
    {
        var bilde = TilbudForsidebilde.Forbered(Png(1600, 900)).Data!;
        using var bmp = SKBitmap.Decode(TilbudForsidebilde.Beskjaer(bilde, 600, 700));
        Assert.Equal(600, bmp.Width);
        Assert.Equal(700, bmp.Height);
    }

    [Fact]
    public async Task Pdf_MedForsidebilde_GirPdf()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();

        var p = new Prosjekt { Navn = "Kverneland skole", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Kunde AS" } };
        var t = new Tilbud { Prosjekt = p, Tittel = "Lås & beslag", Leveringstid = "4-5 uker" };
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();
        db.TilbudBilder.Add(new TilbudBilde { TilbudId = t.Id, Filnavn = "bygg.jpg", ContentType = "image/jpeg", Data = TilbudForsidebilde.Forbered(Png(1600, 900)).Data! });
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var svc = new TilbudPdfService(db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant());

        var pdf = await svc.GenerateAsync(t.Id);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut) File.WriteAllBytes(Path.Combine(ut, "tilbud-forsidebilde.pdf"), pdf!);
    }
}
