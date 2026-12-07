using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// «Egendefinerte dører» på tilbudet: sammendraget, summen og dørlisten i PDF-en
// gjelder bare de avhukede dørene. Uten valget gjelder alle dørene som før.
public class TilbudEgendefinerteDorerTests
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

    [Fact]
    public async Task BareValgteDorer_KommerMedIPdfGrunnlaget()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();

        var p = new Prosjekt { Navn = "Testbygg", Status = ProsjektStatus.Tilbud, Kunde = new Kunde { Navn = "Kunde AS" } };
        var sylinder = new Component { Navn = "Sylinder" };
        var laskasse = new Component { Navn = "Låskasse" };
        var d1 = new Dor { Dornummer = "1.01", Prosjekt = p };
        var d2 = new Dor { Dornummer = "1.02", Prosjekt = p };
        db.AddRange(sylinder, laskasse, d1, d2);
        await db.SaveChangesAsync();
        db.DorKomponenter.AddRange(
            new DorKomponent { DorId = d1.Id, ComponentId = sylinder.Id, Antall = 1, LevertAv = LevertAv.F },
            new DorKomponent { DorId = d2.Id, ComponentId = sylinder.Id, Antall = 1, LevertAv = LevertAv.F },
            new DorKomponent { DorId = d2.Id, ComponentId = laskasse.Id, Antall = 2, LevertAv = LevertAv.F });
        var t = new Tilbud { Prosjekt = p, Tittel = "Lås & beslag", VisAlleDorerFraBeslagsliste = true, VisPrisPerDor = true, SummerAlleBeslag = true };
        t.Linjer.Add(new TilbudLinje { ComponentId = sylinder.Id, Navn = "Sylinder", Utpris = 2000, Antall = 2, Rekkefolge = 1 });
        t.Linjer.Add(new TilbudLinje { ComponentId = laskasse.Id, Navn = "Låskasse", Utpris = 1000, Antall = 2, Rekkefolge = 2 });
        db.Tilbud.Add(t);
        await db.SaveChangesAsync();

        var webRoot = Directory.CreateTempSubdirectory().FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "itlock-logo.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>");
        var svc = new TilbudPdfService(db, new PdfLogo(new TestMiljo(webRoot)), new FastTenant());

        var alle = await svc.GetSnapshotLinjerAsync(t.Id);
        Assert.Equal(2, alle!.Count);
        Assert.Equal(2, alle.Single(l => l.Navn == "Sylinder").Antall);

        t.EgendefinerteDorer = d1.Id.ToString();
        await db.SaveChangesAsync();
        var valgte = await svc.GetSnapshotLinjerAsync(t.Id);
        var linje = Assert.Single(valgte!);
        Assert.Equal("Sylinder", linje.Navn);
        Assert.Equal(1, linje.Antall);

        var pdf = await svc.GenerateAsync(t.Id);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf!, 0, 4));

        Assert.Null(TilbudPdfService.LesEgendefinerteDorer(null));
        Assert.Empty(TilbudPdfService.LesEgendefinerteDorer("")!);
    }

    [Fact]
    public void Montasjen_SkaleresTilValgteDorer()
    {
        // 64 dører med lik montasjetid og fast montasjekost: én valgt dør = 1/64 av montasjen.
        var t = new Tilbud { Tittel = "Lås", Montasjekost = 64000 };
        t.Linjer.Add(new TilbudLinje { ComponentId = 1, Navn = "Sylinder", Utpris = 1000, Antall = 64, MontasjeMinutter = 30, LevertAv = LevertAv.F });
        var valgt = new List<TilbudLinje> { new() { ComponentId = 1, Navn = "Sylinder", Utpris = 1000, Antall = 1, MontasjeMinutter = 30, LevertAv = LevertAv.F } };
        Assert.Equal(1m / 64m, TilbudPdfService.MontasjeAndel(t, valgt, new Dictionary<int, int?>()));

        // Minuttene fra Montering-fanen går foran minuttene på linjen.
        Assert.Equal(1m / 64m, TilbudPdfService.MontasjeAndel(t, valgt, new Dictionary<int, int?> { [1] = 45 }));

        // Uten montasjetid brukes andelen av varene.
        t.Linjer[0].MontasjeMinutter = 0;
        valgt[0].MontasjeMinutter = 0;
        Assert.Equal(1m / 64m, TilbudPdfService.MontasjeAndel(t, valgt, new Dictionary<int, int?>()));
    }

    [Fact]
    public void PrisPerDor_MontasjeErMinutterGangerTimepris()
    {
        // 3 sylindre à 30 min på én dør og timepris 800 kr: 1,5 t × 800 = 1 200 kr.
        Assert.Equal(1200m, TilbudPdfService.MontasjeForDor(90, 800));
        Assert.Equal(0m, TilbudPdfService.MontasjeForDor(0, 800));
        Assert.Equal(133.33m, TilbudPdfService.MontasjeForDor(10, 800));
    }
}
