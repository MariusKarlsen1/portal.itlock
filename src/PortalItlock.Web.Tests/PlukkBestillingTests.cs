using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Plukk på arbeidsordren telles på prosjektets plukkliste, og det som er bestilt
// til prosjektet bestilles ikke på nytt.
public class PlukkBestillingTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Prosjekt _prosjekt = new() { Navn = "Testbygget" };
    private readonly Component _las = new() { Navn = "Låskasse 565" };
    private readonly Component _sylinder = new() { Navn = "Sylinder" };
    private readonly Lager _hoved = new() { Navn = "Hovedlager", Type = LagerType.Hovedlager };

    public PlukkBestillingTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_prosjekt, _las, _sylinder, _hoved);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private PlukkBestilling Svc() => new(_db, null!, new ReservasjonService(_db, new LagerService(_db)));

    [Fact]
    public async Task PlukkPaOrdrenTellesPaProsjektet()
    {
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _las.Id, 8);
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _las.Id, -3);
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _sylinder.Id, -2);
        Assert.Equal(5, (await _db.PlukklisteLinjer.SingleAsync(l => l.ComponentId == _las.Id)).AntallPlukket);
        Assert.False(await _db.PlukklisteLinjer.AnyAsync(l => l.ComponentId == _sylinder.Id));
        await PlukkBestilling.EndrePlukketAsync(_db, null, _las.Id, 4);
        Assert.Equal(5, (await _db.PlukklisteLinjer.SingleAsync(l => l.ComponentId == _las.Id)).AntallPlukket);
    }

    [Theory]
    [InlineData(true, 0, 5, 5)]
    [InlineData(false, 3, 5, 3)]
    [InlineData(false, 7, 5, 0)]
    public void PlukketAntall(bool plukket, int delvis, int antall, int forventet) =>
        Assert.Equal(forventet, PlukkBestilling.Plukket(plukket, antall, delvis));

    [Fact]
    public async Task BestiltTilProsjektetBestillesIkkePaNytt()
    {
        var io = new Innkjopsordre { Nummer = 1188, LeverandorNavn = "Testgrossisten AS", LagerId = _hoved.Id, ProsjektId = _prosjekt.Id, Status = InnkjopStatus.Sendt };
        io.Linjer.Add(new InnkjopsordreLinje { ComponentId = _las.Id, Navn = "Låskasse 565", Antall = 4 });
        var annet = new Innkjopsordre { Nummer = 1189, LeverandorNavn = "Testgrossisten AS", LagerId = _hoved.Id, Status = InnkjopStatus.Sendt };
        annet.Linjer.Add(new InnkjopsordreLinje { ComponentId = _sylinder.Id, Navn = "Sylinder", Antall = 10 });
        _db.AddRange(io, annet);
        await _db.SaveChangesAsync();

        var svc = Svc();
        var bestilt = await svc.BestiltAsync(_prosjekt.Id);
        Assert.Equal(4, bestilt[_las.Id].Antall);
        Assert.Equal("IO-1188", bestilt[_las.Id].Nummer);
        Assert.False(bestilt.ContainsKey(_sylinder.Id));

        var mangler = await svc.ManglerAsync(_prosjekt.Id, null, new Dictionary<int, int> { [_las.Id] = 6, [_sylinder.Id] = 2 });
        Assert.Equal(2, mangler[_las.Id]);
        Assert.Equal(2, mangler[_sylinder.Id]);
    }

    [Fact]
    public async Task LagerDekkerFoerBestilling()
    {
        _db.LagerBevegelser.Add(new LagerBevegelse { LagerId = _hoved.Id, ComponentId = _sylinder.Id, Antall = 5 });
        await _db.SaveChangesAsync();
        var mangler = await Svc().ManglerAsync(_prosjekt.Id, null, new Dictionary<int, int> { [_sylinder.Id] = 7 });
        Assert.Equal(2, mangler[_sylinder.Id]);
    }

    [Fact]
    public async Task PlukklistePaOrdrenKanSkrivesUt()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var tilbud = new Tilbud { ProsjektId = _prosjekt.Id, Tittel = "Nye låser" };
        tilbud.Linjer.Add(new TilbudLinje { Navn = "Låskasse 565", ComponentId = _las.Id, Antall = 8, AntallPlukket = 3 });
        _db.Tilbud.Add(tilbud);
        await _db.SaveChangesAsync();
        var ordre = new Arbeidsordre { Tittel = "Montering", ProsjektId = _prosjekt.Id, TilbudId = tilbud.Id };
        ordre.Varer.Add(new ArbeidsordreVare { Navn = "Sylinder", ComponentId = _sylinder.Id, Antall = 2 });
        _db.Arbeidsordre.Add(ordre);
        await _db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        var pdf = await new ArbeidsordrePlukklistePdf(_db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant()).GenerateAsync(ordre.Id, "https://test.invalid");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            using var side = File.Create(Path.Combine(ut, "ao-plukkliste.png"));
            PDFtoImage.Conversion.SavePng(side, pdf!, page: 0);
        }
        Assert.Null(await new ArbeidsordrePlukklistePdf(_db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant()).GenerateAsync(9999));
    }

    [Fact]
    public async Task HentehyllePerVare_FolgerOrdrenNaarDenErLikEllerTom()
    {
        var ordre = new Arbeidsordre { Tittel = "Hylletest", Hentehylle = "4B" };
        _db.Arbeidsordre.Add(ordre);
        await _db.SaveChangesAsync();

        await Hentehyller.LagreAsync(_db, ordre.Id, _las.Id, "7", ordre.Hentehylle);
        await Hentehyller.LagreAsync(_db, ordre.Id, _sylinder.Id, "4b", ordre.Hentehylle);
        var egne = await Hentehyller.HentAsync(_db, ordre.Id);

        Assert.Equal("7", Hentehyller.For(egne, _las.Id, ordre.Hentehylle));
        Assert.Equal("4B", Hentehyller.For(egne, _sylinder.Id, ordre.Hentehylle));
        Assert.Single(egne);

        await Hentehyller.LagreAsync(_db, ordre.Id, _las.Id, "", ordre.Hentehylle);
        Assert.Empty(await Hentehyller.HentAsync(_db, ordre.Id));
    }

    [Fact]
    public async Task PlukklistePdfFolgerValgetIVis()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var dor = new Dor { Dornummer = "009-1", ProsjektId = _prosjekt.Id };
        dor.Komponenter.Add(new DorKomponent { ComponentId = _las.Id, Antall = 5 });
        dor.Komponenter.Add(new DorKomponent { ComponentId = _sylinder.Id, Antall = 5 });
        _db.Dorer.Add(dor);
        var godkjent = new Tilbud { ProsjektId = _prosjekt.Id, Tittel = "Del 1", Status = EndringsmeldingStatus.Godkjent };
        godkjent.Linjer.Add(new TilbudLinje { Navn = "Låskasse 565", ComponentId = _las.Id, Antall = 2 });
        var apent = new Tilbud { ProsjektId = _prosjekt.Id, Tittel = "Del 2" };
        apent.Linjer.Add(new TilbudLinje { Navn = "Sylinder", ComponentId = _sylinder.Id, Antall = 3 });
        _db.Tilbud.AddRange(godkjent, apent);
        await _db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        var service = new PlukklistePdfService(_db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant());

        var bareGodkjent = await service.HentBehovAsync(_prosjekt.Id, null, "godkjente");
        Assert.Equal([(_las.Id, 2)], bareGodkjent.Select(b => (b.ComponentId, b.Antall)));
        var ettTilbud = await service.HentBehovAsync(_prosjekt.Id, null, $"t{apent.Id}");
        Assert.Equal([(_sylinder.Id, 3)], ettTilbud.Select(b => (b.ComponentId, b.Antall)));
        Assert.Equal(2, (await service.HentBehovAsync(_prosjekt.Id, null, "alle")).Count);
        Assert.Equal(10, (await service.HentBehovAsync(_prosjekt.Id, null, null)).Sum(b => b.Antall));
        var pdf = await service.GenerateAsync(_prosjekt.Id, null, "godkjente", "https://test.invalid");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            using var side = File.Create(Path.Combine(ut, "prosjekt-plukkliste.png"));
            PDFtoImage.Conversion.SavePng(side, pdf!, page: 0);
        }
    }

    [Fact]
    public async Task BeslagslisteSomTabellKanSkrivesUt()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var dor = new Dor { Dornummer = "009-1", ProsjektId = _prosjekt.Id, Etasje = "1", DorTil = "Sluse", Slagretning = "H" };
        dor.Komponenter.Add(new DorKomponent { ComponentId = _las.Id, Antall = 1, LevertAv = LevertAv.Ld });
        dor.Komponenter.Add(new DorKomponent { ComponentId = _sylinder.Id, Antall = 2 });
        _db.Dorer.Add(dor);
        await _db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        var service = new DorBeslagslistePdfService(_db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant());
        var tabell = await service.GenerateAsync(_prosjekt.Id, null, tabell: true);
        var kort = await service.GenerateAsync(_prosjekt.Id);

        // Samme tabell som Excel-fil: én rad per dør, antall og LD bak varenavnet.
        using (var bok = new ClosedXML.Excel.XLWorkbook(new MemoryStream((await service.ExcelAsync(_prosjekt.Id))!)))
        {
            var ark = bok.Worksheet(1);
            Assert.Equal("Dørnr", ark.Cell(4, 1).GetString());
            Assert.Equal("009-1", ark.Cell(5, 1).GetString());
            Assert.Equal("Sluse", ark.Cell(5, 3).GetString());
            Assert.Equal("Annet", ark.Cell(4, 8).GetString());
            Assert.Equal(["Sylinder ×2", "Låskasse 565 (LD)"], ark.Cell(5, 8).GetString().Split('\n').Select(s => s.Trim()));
            Assert.True(ark.AutoFilter.IsEnabled);
        }
        Assert.Null(await service.ExcelAsync(9999));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(tabell!, 0, 4));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(kort!, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            using var side = File.Create(Path.Combine(ut, "beslag-tabell.png"));
            PDFtoImage.Conversion.SavePng(side, tabell!, page: 0);
            using var kortSide = File.Create(Path.Combine(ut, "beslag-kort.png"));
            PDFtoImage.Conversion.SavePng(kortSide, kort!, page: 0);
        }
    }

    [Fact]
    public async Task DorskjemaKanSkrivesUtForProsjektOgEnDor()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var dor = new Dor { Dornummer = "009-2", ProsjektId = _prosjekt.Id, Etasje = "1", DorTil = "Sluse", Slagretning = "H", Notater = "Tilkobles brannsignal." };
        dor.Komponenter.Add(new DorKomponent { ComponentId = _las.Id, Antall = 1, LevertAv = LevertAv.Ld });
        dor.Komponenter.Add(new DorKomponent { ComponentId = _sylinder.Id, Antall = 2 });
        _db.Dorer.Add(dor);
        await _db.SaveChangesAsync();

        var service = new DorskjemaPdfService(_db, new FastTenant());
        var alle = await service.GenerateAsync(_prosjekt.Id, "https://test.invalid");
        var en = await service.GenerateAsync(_prosjekt.Id, "https://test.invalid", dorId: dor.Id);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(alle!, 0, 4));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(en!, 0, 4));
        Assert.Null(await service.GenerateAsync(_prosjekt.Id, "https://test.invalid", dorId: 999999));

        var eksempel = DorskjemaPdfService.Lag("Testbygget", [DorskjemaEksempel.Dor()], RapportProfil.Fra(null), _ => "https://test.invalid/dor/1");
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            using var side = File.Create(Path.Combine(ut, "dorskjema-eksempel.png"));
            PDFtoImage.Conversion.SavePng(side, eksempel, page: 0);
            using var ekte = File.Create(Path.Combine(ut, "dorskjema-en.png"));
            PDFtoImage.Conversion.SavePng(ekte, en!, page: 0);
        }
    }

    // Tegner ingenting, men teller hvor mange skisser som blir bestilt.
    private sealed class SkisseJs(string png) : Microsoft.JSInterop.IJSRuntime
    {
        public int Tegnet { get; private set; }

        public ValueTask<T> InvokeAsync<T>(string navn, object?[]? args)
        {
            if (navn == "prinsippskisse.forklaringTilDokument")
            {
                return ValueTask.FromResult((T)(object)new List<DorSkisser.Forklaring> { new("Innfelt", png) });
            }
            var antall = ((IEnumerable<PrinsippskisseTegning>)args![0]!).Count();
            Tegnet += antall;
            return ValueTask.FromResult((T)(object)Enumerable.Repeat(new DorSkisser.Par(png, png), antall).ToList());
        }

        public ValueTask<T> InvokeAsync<T>(string navn, CancellationToken stopp, object?[]? args) => InvokeAsync<T>(navn, args);
    }

    [Fact]
    public async Task PrinsippskisseKommerMedPaaValgteDorer()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var type = new ComponentType { Navn = "Låskasse 1" };
        var laas = new Component { Navn = "Skisselås", Type = type, Overflate = "Rst" };
        Dor Ny(string nr, bool medLaas)
        {
            var d = new Dor { Dornummer = nr, ProsjektId = _prosjekt.Id, DorTil = "Sluse", Notater = "Merk" };
            d.Komponenter.Add(medLaas ? new DorKomponent { Component = laas, Antall = 1 } : new DorKomponent { ComponentId = _sylinder.Id, Antall = 1 });
            _db.Dorer.Add(d);
            return d;
        }
        var (a, b, uten) = (Ny("S-1", true), Ny("S-2", true), Ny("S-3", false));
        await _db.SaveChangesAsync();

        using var bilde = new SkiaSharp.SKBitmap(30, 60);
        var js = new SkisseJs(Convert.ToBase64String(bilde.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray()));
        var minne = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var skisser = new DorSkisser(_db, minne, new FastTenant(), js);

        // Alle: like dører tegnes én gang, og døra uten beslag som kan tegnes får ingen.
        var alle = skisser.Hent(await skisser.TegnAsync(_prosjekt.Id, null, null))!;
        Assert.Equal(1, js.Tegnet);
        Assert.True(alle.Dorer.ContainsKey(a.Id) && alle.Dorer.ContainsKey(b.Id));
        Assert.False(alle.Dorer.ContainsKey(uten.Id));

        // Valgte: bare den som er huket av. Ukjent nøkkel gir ingenting.
        var nokkel = await skisser.TegnAsync(_prosjekt.Id, new HashSet<int> { b.Id }, null);
        var valgte = skisser.Hent(nokkel)!;
        Assert.Equal([b.Id], valgte.Dorer.Keys);
        Assert.Null(skisser.Hent("finnes-ikke"));
        Assert.Null(new DorSkisser(_db, minne, new AnnenTenant(), js).Hent(nokkel));

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        var kort = await new DorBeslagslistePdfService(_db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant()).GenerateAsync(_prosjekt.Id, skisser: valgte);
        var skjema = await new DorskjemaPdfService(_db, new FastTenant()).GenerateAsync(_prosjekt.Id, "https://test.invalid", skisser: valgte);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(kort!, 0, 4));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(skjema!, 0, 4));
    }

    private sealed class AnnenTenant : ITenantContext
    {
        public Tenant? Current { get; } = new() { Id = 987, Navn = "Annen", ConnectionString = "" };
    }

    [Fact]
    public async Task ImportmalenGjenkjennesAvImportenOgKanSkrivesUt()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var excel = VareimportMal.Excel();
        var (kolonner, rader) = new PrisimportService(_db).LesFil(new MemoryStream(excel));
        var valgt = PrisimportService.AutoMatchKolonner(kolonner);
        int Kol(string overskrift) => kolonner.Single(k => k.Overskrift == overskrift).Indeks;
        Assert.Equal(Kol("Artikkelnr"), valgt.Produktkode);
        Assert.Equal(Kol("Varenavn"), valgt.Navn);
        Assert.Equal(Kol("Varenavn 2"), valgt.Navn2);
        Assert.Equal(Kol("Beskrivelse"), valgt.Beskrivelse);
        Assert.Equal(Kol("GTIN"), valgt.Gtin);
        Assert.Equal(Kol("Varegruppe"), valgt.Varegruppe);
        Assert.Equal(Kol("Overflate"), valgt.Overflate);
        Assert.Equal(Kol("Konsept"), valgt.Konsept);
        Assert.Equal(Kol("Enhet"), valgt.Enhet);
        Assert.Equal(Kol("Nettopris"), valgt.PrisNetto);
        Assert.Equal(Kol("Veiledende pris"), valgt.PrisVeiledende);
        Assert.Equal(Kol("Rabattgruppe"), valgt.Rabattgruppe);
        Assert.Equal(Kol("Komponenttype"), valgt.Komponenttype);
        Assert.Equal(Kol("Produktgruppe"), valgt.Produktgruppe);
        Assert.Equal(Kol("Lagervare (J/N)"), valgt.Lager);
        Assert.Equal(Kol("Inaktiv (A/I)"), valgt.Inaktiv);
        Assert.Single(rader);

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(webRoot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"30\" height=\"10\"/>");
        var pdf = await new VareimportMal(_db, new FastTenant(), new PdfLogo(new TestMiljo(webRoot))).PdfAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            using var side = File.Create(Path.Combine(ut, "importmal.png"));
            PDFtoImage.Conversion.SavePng(side, pdf, page: 0);
        }
    }

    private sealed class FastTenant : ITenantContext
    {
        public Tenant? Current => null;
    }

    private sealed class TestMiljo(string webRoot) : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = webRoot;
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "Test";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = webRoot;
        public string EnvironmentName { get; set; } = "Test";
    }
}
