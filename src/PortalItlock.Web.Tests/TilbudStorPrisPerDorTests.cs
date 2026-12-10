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
        var t = new Tilbud { Prosjekt = p, Tittel = "Lås og beslag", SummerAlleBeslag = true, VisEnhetspris = visEnhetspris, VisRabattIPdf = true, Montasjekost = 8800 };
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
}
