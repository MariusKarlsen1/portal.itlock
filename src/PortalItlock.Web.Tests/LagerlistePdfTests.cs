using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using SkiaSharp;

namespace PortalItlock.Web.Tests;

// Lagerlisten: delt per lager, med varens nettopris og sum, med eller uten bilde.
public class LagerlistePdfTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly string _webRoot = Directory.CreateTempSubdirectory().FullName;
    private readonly Lager _hoved = new() { Navn = "Hovedlager", Type = LagerType.Hovedlager };
    private readonly Lager _mandal = new() { Navn = "Lager Mandal", Type = LagerType.Hovedlager };
    private readonly Lager _bil = new() { Navn = "Bil 1", Type = LagerType.Bil };
    private readonly Component _las = new() { Navn = "Låskasse 565", Produktkode = "ST565-50", PrisNetto = 412.50m, Snittkost = 300m, ILagerstyring = true, Aktiv = true };
    private readonly Component _utenPris = new() { Navn = "Skilt", ILagerstyring = true, Aktiv = true };
    private readonly Component _tom = new() { Navn = "Tom vare", PrisNetto = 10m, ILagerstyring = true, Aktiv = true };

    public LagerlistePdfTests()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        File.WriteAllText(Path.Combine(_webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_hoved, _mandal, _bil, _las, _utenPris, _tom);
        _db.SaveChanges();
        Inn(_las, _hoved, 10);
        Inn(_las, _bil, 2);
        Inn(_utenPris, _hoved, 3);
        Inn(_tom, _hoved, 4);
        Inn(_tom, _hoved, -4);
        _db.SaveChanges();
    }

    private void Inn(Component c, Lager l, int antall) =>
        _db.LagerBevegelser.Add(new LagerBevegelse { ComponentId = c.Id, LagerId = l.Id, Antall = antall, Type = LagerBevegelseType.Tilgang });

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_webRoot, true);
        _conn.Dispose();
    }

    private LagerlistePdfService Svc() => new(_db, new LagerService(_db), new PdfLogo(new Miljo { WebRootPath = _webRoot }), new Ingen());

    [Fact]
    public async Task DeltPerLagerMedNettopris()
    {
        var g = await Svc().HentAsync();
        Assert.Equal(["Hovedlager", "Bil 1"], g.Select(x => x.Lager.Navn)); // tomt lager og tomme varer er ikke med
        Assert.Equal(["Låskasse 565", "Skilt"], g[0].Linjer.Select(l => l.Vare.Navn));
        Assert.Equal(4125m, g[0].Sum); // netto, ikke snittkost
        Assert.Equal(825m, g[1].Sum);
        Assert.Equal("Bil 1", Assert.Single(await Svc().HentAsync(_bil.Id)).Lager.Navn);
        Assert.Equal(_utenPris.Id, Assert.Single(Assert.Single(await Svc().HentAsync(null, [_utenPris.Id])).Linjer).Vare.Id);
    }

    [Fact]
    public async Task ExcelMedFilterOgReservert()
    {
        var ordre = new Arbeidsordre { Tittel = "Bytte lås" };
        _las.Leverandor = "Testgrossisten";
        _db.Add(ordre);
        await _db.SaveChangesAsync();
        _db.Add(new LagerReservasjon { ComponentId = _las.Id, LagerId = _hoved.Id, ArbeidsordreId = ordre.Id, Antall = 4 });
        await _db.SaveChangesAsync();

        using var bok = new ClosedXML.Excel.XLWorkbook(new MemoryStream((await Svc().ExcelAsync())!));
        var ark = bok.Worksheet(1);
        Assert.True(ark.AutoFilter.IsEnabled);
        Assert.Equal("Leverandør", ark.Cell(5, 2).GetString());
        Assert.Equal(("Hovedlager", "Testgrossisten", 6), (ark.Cell(6, 1).GetString(), ark.Cell(6, 2).GetString(), ark.Cell(6, 9).GetValue<int>()));
        Assert.Equal(("Reservert til ordre", 4), (ark.Cell(9, 1).GetString(), ark.Cell(9, 9).GetValue<int>()));
        Assert.Contains("Bytte lås", ark.Cell(9, 12).GetString());
        Assert.Equal(4950m, ark.Cell(3, 11).GetValue<decimal>()); // 12 stk, også de reserverte
        Assert.Null(await Svc().ExcelAsync(_mandal.Id));
    }

    [Fact]
    public async Task PdfMedOgUtenBilde()
    {
        using var bmp = new SKBitmap(400, 300);
        bmp.Erase(SKColors.White);
        using (var c = new SKCanvas(bmp)) c.DrawRect(100, 80, 200, 140, new SKPaint { Color = SKColors.SteelBlue });
        using var png = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        var vare = await _db.LastFilerAsync(_db.Components.FirstOrDefaultAsync(c => c.Id == _las.Id));
        vare!.BildeData = png.ToArray();
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var med = await Svc().GenerateAsync(true);
        var uten = await Svc().GenerateAsync(false);
        Assert.True(med!.Length > uten!.Length + 200);
        Assert.Null(await Svc().GenerateAsync(true, _mandal.Id));
    }

    [Fact]
    public async Task OdelagtBildeStopperIkkeListen()
    {
        var vare = await _db.LastFilerAsync(_db.Components.FirstOrDefaultAsync(c => c.Id == _las.Id));
        vare!.BildeData = [1, 2, 3, 4];
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Assert.NotNull(await Svc().GenerateAsync(true));
    }

    private sealed class Ingen : ITenantContext
    {
        public Tenant? Current => null;
    }

    private sealed class Miljo : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }
}
