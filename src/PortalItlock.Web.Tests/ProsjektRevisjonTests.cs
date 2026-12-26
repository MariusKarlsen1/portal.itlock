using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Revisjoner på prosjekt: gamle versjoner er låst, den nyeste er åpen, og
// montørene jobber etter den versjonen som er sendt til dem.
public class ProsjektRevisjonTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly DbContextOptions<ApplicationDbContext> _opts;
    private int _pid, _dorA, _dorB, _las, _pumpe, _automatikk;

    public ProsjektRevisjonTests()
    {
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options;
        using var db = Ny();
        db.Database.EnsureCreated();
        var type = new ComponentType { Navn = "Testtype" };
        var las = new Component { Navn = "Låskasse", Type = type, PrisVeiledende = 1000, MontasjeMinutterProsjekt = 15 };
        var pumpe = new Component { Navn = "Dørlukker", Type = type, PrisVeiledende = 3000, MontasjeMinutterProsjekt = 30 };
        var auto = new Component { Navn = "Automatikk", Type = type, PrisVeiledende = 15000, MontasjeMinutterProsjekt = 150 };
        var p = new Prosjekt { Navn = "Testbygg", Status = ProsjektStatus.Tilbud };
        var a = new Dor { Dornummer = "101", DorTil = "Kontor", Brann = "EI30" };
        var b = new Dor { Dornummer = "102", DorTil = "Lager" };
        a.Komponenter.Add(new DorKomponent { Component = las, Antall = 1 });
        a.Komponenter.Add(new DorKomponent { Component = pumpe, Antall = 1 });
        b.Komponenter.Add(new DorKomponent { Component = las, Antall = 1 });
        p.Dorer.AddRange([a, b]);
        db.AddRange(p, auto);
        db.SaveChanges();
        (_pid, _dorA, _dorB, _las, _pumpe, _automatikk) = (p.Id, a.Id, b.Id, las.Id, pumpe.Id, auto.Id);
    }

    private ApplicationDbContext Ny() => new(_opts);

    public void Dispose() => _conn.Dispose();

    // Revisjon 1: automatikk inn og dørlukker ut på dør 101, ny dør 103.
    private async Task<int> LagRevisjon1()
    {
        await using var db = Ny();
        await new ProsjektRevisjonService(db).NyAsync(_pid, "Automatikk", "Ola Nordmann");
        db.DorKomponenter.Add(new DorKomponent { DorId = _dorA, ComponentId = _automatikk });
        db.DorKomponenter.Remove(await db.DorKomponenter.FirstAsync(k => k.DorId == _dorA && k.ComponentId == _pumpe));
        (await db.Dorer.FirstAsync(d => d.Id == _dorA)).Brann = "EI60";
        var ny = new Dor { ProsjektId = _pid, Dornummer = "103" };
        ny.Komponenter.Add(new DorKomponent { ComponentId = _las, Antall = 2 });
        db.Dorer.Add(ny);
        await db.SaveChangesAsync();
        return ny.Id;
    }

    [Fact]
    public async Task NyRevisjon_LaserOriginalen_OgMontoreneBeholderDen()
    {
        await LagRevisjon1();
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);

        var alle = await svc.HentAsync(_pid);
        Assert.Equal(["Original", "Revisjon 1"], alle.Select(r => r.Navn));
        Assert.True(alle[0].ForMontorer);
        Assert.False(alle[1].ForMontorer);
        Assert.Equal(1, await svc.AapenNrAsync(_pid));

        var original = await svc.InnholdAsync(_pid, 0);
        Assert.Equal(2, original.Count);
        Assert.Equal("EI30", original[0].Brann);
        Assert.Equal([_las, _pumpe], original[0].Varer.Select(v => v.ComponentId).Order());
        Assert.Equal(3, (await svc.InnholdAsync(_pid, 1)).Count);
    }

    [Fact]
    public async Task Sammenligning_ViserNyttEndretOgFjernet_OgRiktigSum()
    {
        var ny = await LagRevisjon1();
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);
        var a = await svc.InnholdAsync(_pid, 0);
        var b = await svc.InnholdAsync(_pid, 1);
        var priser = await svc.PriserAsync(_pid, a.Concat(b).SelectMany(d => d.Varer).Select(v => v.ComponentId));

        var rader = ProsjektRevisjonService.Sammenlign(a, b, priser);
        Assert.Equal(RevType.Ny, rader.Single(r => r.DorId == _dorA && r.ComponentId == _automatikk).Type);
        Assert.Equal(RevType.Fjernet, rader.Single(r => r.DorId == _dorA && r.ComponentId == _pumpe).Type);
        Assert.Equal("EI60", rader.Single(r => r.Felt == "Brannklasse").TilTekst);
        Assert.Equal(RevType.Ny, rader.First(r => r.DorId == ny).Dor);
        Assert.DoesNotContain(rader, r => r.DorId == _dorB && r.Type != RevType.Lik);

        var diff = ProsjektRevisjonService.Sum(b, priser) - ProsjektRevisjonService.Sum(a, priser);
        Assert.Equal(14000, diff); // +15000 automatikk, −3000 dørlukker, +2 × 1000 låskasse
        Assert.Equal(diff, rader.Sum(r => r.Kr));
        Assert.Equal(diff, ProsjektRevisjonService.PerVare(a, b, priser).Sum(r => r.Kr));
        Assert.Equal(150, rader.Sum(r => r.Minutter)); // +150 −30 +30
    }

    [Fact]
    public async Task Montor_SerIkkeNyeBeslagOgDorer_OgLagringSletterIngenting()
    {
        var ny = await LagRevisjon1();
        await using (var db = Ny())
        {
            var dorer = await db.Dorer.Where(d => d.ProsjektId == _pid).Include(d => d.Komponenter).ToListAsync();
            var beskjed = ProsjektRevisjonService.TilpassMontor(db, dorer, await ProsjektRevisjonService.MontorVersjonAsync(db, _pid));

            Assert.DoesNotContain(dorer, d => d.Id == ny);
            var dorA = dorer.Single(d => d.Id == _dorA);
            Assert.Equal([_las], dorA.Komponenter.Select(k => k.ComponentId));
            Assert.Equal(["1 × Dørlukker"], beskjed[_dorA]);

            dorA.Komponenter[0].Montert = true;
            dorA.Status = MontasjeStatus.FerdigMontert;
            await db.SaveChangesAsync();
        }
        await using (var db = Ny())
        {
            var dorA = await db.Dorer.Include(d => d.Komponenter).SingleAsync(d => d.Id == _dorA);
            Assert.Equal([_las, _automatikk], dorA.Komponenter.Select(k => k.ComponentId).Order());
            Assert.True(dorA.Komponenter.Single(k => k.ComponentId == _las).Montert);

            // Sendes revisjonen, ser montøren alt, og døren er ikke ferdig lenger.
            await new ProsjektRevisjonService(db).SendTilMontorerAsync(_pid, 1);
        }
        await using (var db = Ny())
        {
            Assert.Null(await ProsjektRevisjonService.MontorVersjonAsync(db, _pid));
            Assert.Equal(MontasjeStatus.Montert, (await db.Dorer.FindAsync(_dorA))!.Status);
            Assert.Equal([1], await db.ProsjektRevisjoner.Where(r => r.ForMontorer).Select(r => r.Nr).ToListAsync());
        }
    }

    [Fact]
    public async Task Angre_EnVare_EttFelt_OgHeleDoren_MedGjorOm()
    {
        var ny = await LagRevisjon1();
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);

        Assert.Null((await svc.AngreAsync(_pid, 0, _dorA, _pumpe, null)).Feil);
        Assert.Null((await svc.AngreAsync(_pid, 0, _dorA, null, "Brannklasse")).Feil);
        var dor = (await svc.DagensAsync(_pid)).Single(d => d.Id == _dorA);
        Assert.Equal("EI30", dor.Brann);
        Assert.Equal([_las, _pumpe, _automatikk], dor.Varer.Select(v => v.ComponentId).Order());

        var (feil, forrige) = await svc.AngreAsync(_pid, 0, ny, null, null);
        Assert.Null(feil);
        Assert.DoesNotContain(await svc.DagensAsync(_pid), d => d.Id == ny);
        await svc.SettDorAsync(_pid, ny, forrige);
        Assert.Equal(2, (await svc.DagensAsync(_pid)).Single(d => d.Id == ny).Varer.Single().Antall);
    }

    [Fact]
    public async Task NyRevisjonFraOriginal_SetterDoreneTilbake_OgBevarerRevisjon1()
    {
        var ny = await LagRevisjon1();
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);

        var res = await svc.NyAsync(_pid, null, null, fraNr: 0);
        Assert.Equal(2, res.Nr);
        Assert.Empty(res.Beholdt);
        var a = await svc.InnholdAsync(_pid, 0);
        Assert.All(ProsjektRevisjonService.Sammenlign(a, await svc.InnholdAsync(_pid, 2), new Dictionary<int, decimal>()), r => Assert.Equal(RevType.Lik, r.Type));
        Assert.Contains(await svc.InnholdAsync(_pid, 1), d => d.Id == ny);
    }

    [Fact]
    public async Task DorMedHistorikk_FjernesIkke()
    {
        var ny = await LagRevisjon1();
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);
        (await db.Dorer.FindAsync(ny))!.Status = MontasjeStatus.Montert;
        await db.SaveChangesAsync();

        Assert.NotNull((await svc.AngreAsync(_pid, 0, ny, null, null)).Feil);
        Assert.Equal(["103"], (await svc.NyAsync(_pid, null, null, fraNr: 0)).Beholdt);
        Assert.True(await db.Dorer.AnyAsync(d => d.Id == ny));
    }

    [Fact]
    public async Task UtenRevisjoner_ErAltSomFor()
    {
        await using var db = Ny();
        var svc = new ProsjektRevisjonService(db);
        Assert.Empty(await svc.HentAsync(_pid));
        Assert.Null(await svc.AapenNrAsync(_pid));
        Assert.Null(await ProsjektRevisjonService.MontorVersjonAsync(db, _pid));
    }

    [Fact]
    public async Task Pdfer_HuskerKundeOgVersjon_OgGodkjentTilbudBeholderSin()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        await using var db = Ny();
        var t = new Tilbud { ProsjektId = _pid, Tittel = "Lås & beslag" };
        t.Linjer.Add(new TilbudLinje { ComponentId = _las, Navn = "Låskasse", Utpris = 1000, Antall = 2 });
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();
        Assert.Null(await ProsjektRevisjonService.ForTilbudAsync(db, t));

        var lager = new LagretPdfService(db);
        await lager.LagreAsync(OrdrebekreftelsePdfService.EntityType, t.Id, "OB.pdf", [1]);
        await LagRevisjon1();
        Assert.Equal(1, await ProsjektRevisjonService.ForTilbudAsync(db, t));
        await lager.LagreAsync("Tilbud", t.Id, "Tilbud.pdf", [1], mottaker: "Testkunde AS", revisjonNr: 1);
        var pdf = Assert.Single(await lager.HentAsync("Tilbud", t.Id));
        Assert.Equal(("Testkunde AS", 1), (pdf.Mottaker, pdf.RevisjonNr));

        // Godkjent før revisjonen ble laget: gjelder fortsatt Original.
        t.Status = EndringsmeldingStatus.Godkjent;
        Assert.Equal(0, await ProsjektRevisjonService.ForTilbudAsync(db, t));
        t.Status = EndringsmeldingStatus.Utkast;

        var rot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(rot, "itlock-logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var logo = new PdfLogo(new Miljo(rot));
        var tilbudPdf = await new TilbudPdfService(db, logo, new Firma()).GenerateAsync(t.Id);
        var liste = new RevisjonPdfService(db, logo, new Firma(), new ProsjektRevisjonService(db));
        var endringer = await liste.GenerateAsync(_pid, 0, 1);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(tilbudPdf!, 0, 4));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(endringer!, 0, 4));
        Assert.Null(await liste.GenerateAsync(_pid, 1, 0));
        Assert.Null(await liste.GenerateAsync(_pid, 0, 7));
        if (Environment.GetEnvironmentVariable("TPDF_UT") is { Length: > 0 } ut)
        {
            File.WriteAllBytes(Path.Combine(ut, "rev-tilbud.pdf"), tilbudPdf!);
            File.WriteAllBytes(Path.Combine(ut, "rev-endringer.pdf"), endringer!);
        }
    }

    [Fact]
    public void Montorer_SerIkkeFanenRevisjoner() =>
        Assert.Contains("revisjoner", ModulRettigheter.SkjulteProsjektFaner(BrukerRolle.Montor));

    private sealed class Firma : ITenantContext
    {
        public Tenant? Current { get; } = new() { Id = 1, Navn = "Testfirma AS", ConnectionString = "" };
    }

    private sealed class Miljo(string rot) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = rot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Test";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = rot;
        public string EnvironmentName { get; set; } = "Test";
    }

    // Byttes en vare i en annen av samme type, vises det på én linje med Før og Etter.
    [Fact]
    public void Linjer_SamlerByttetVare_MenIkkeForskjelligeTyper()
    {
        static RevVare V(int id, string navn, string type) => new(id, navn, type, 1, "stk", LevertAv.F, null, false, 10);
        RevDor Dor(string brann, params RevVare[] varer) => new() { Id = 1, Dornummer = "101", Brann = brann, Varer = [.. varer] };
        var priser = new Dictionary<int, decimal> { [1] = 1000, [2] = 4100, [3] = 450, [4] = 1200 };

        var rader = ProsjektRevisjonService.Sammenlign(
            [Dor("EI30", V(1, "Låskasse A", "Låskasse"), V(3, "Lukker", "Dørlukker"))],
            [Dor("EI60", V(2, "Låskasse B", "Låskasse"), V(4, "Leser", "Kortleser"))], priser);
        var linjer = ProsjektRevisjonService.Linjer(rader);

        Assert.Equal(4, linjer.Count);
        var bytte = Assert.Single(linjer, l => l.Hva == "Låskasse");
        Assert.Equal(("Låskasse A, 1 stk", "Låskasse B, 1 stk", 3100m, 2), (bytte.Foer, bytte.Etter, bytte.Kr, bytte.Rader.Length));
        Assert.Contains(linjer, l => l is { Hva: "Brannklasse", Foer: "EI30", Etter: "EI60" });
        Assert.Contains(linjer, l => l is { Hva: "Dørlukker", Etter: "", Kr: -450 });
        Assert.Contains(linjer, l => l is { Hva: "Kortleser", Foer: "", Kr: 1200 });
        Assert.Equal(rader.Sum(r => r.Kr), linjer.Sum(l => l.Kr));

        // En helt ny dør har bare «Etter».
        var ny = ProsjektRevisjonService.Linjer(ProsjektRevisjonService.Sammenlign([], [Dor("EI30", V(1, "Låskasse A", "Låskasse"))], priser));
        Assert.Equal("", Assert.Single(ny).Foer);
    }
}
