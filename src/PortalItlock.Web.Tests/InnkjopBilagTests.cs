using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Tests;

// Ordrebekreftelse videresendt til innkjøpsadressen blir en bestilling med alt fylt inn.
public class InnkjopBilagTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Component _oval = new() { Navn = "Ovalsylinder", Produktkode = "C50S.111.SD.SE" };
    private readonly Component _din = new() { Navn = "Halvsylinder", Produktkode = "D50S.511.SD" };
    private readonly Leverandor _lev = new() { Navn = "Nordlås" };
    private readonly Prosjekt _prosjekt = new() { Navn = "Sira Kraft" };

    static InnkjopBilagTests() => QuestPDF.Settings.License = LicenseType.Community;

    public InnkjopBilagTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_oval, _din, _lev, _prosjekt, new Lager { Navn = "Hovedlager", Type = LagerType.Hovedlager },
            new Bruker { Navn = "Kari", Epost = "kari@testlas.invalid", PasswordHash = "x", Rolle = BrukerRolle.Admin });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private InnkjopBilagService Svc()
    {
        var lager = new LagerService(_db);
        var tenant = new TenantContext(new Microsoft.AspNetCore.Http.HttpContextAccessor(), null!, null!);
        tenant.Bruk(new Tenant { Id = 1, Navn = "Testlås AS", ConnectionString = "" });
        // Uten AI: leseren må klare dokumentet med de faste reglene.
        return new InnkjopBilagService(_db, new InnkjopService(_db, lager, new ReservasjonService(_db, lager), null!, null!, tenant), lager,
            new DokumentTolkService(null!, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), new Miljo()), tenant, NullLogger<InnkjopBilagService>.Instance);
    }

    private sealed class Miljo : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    // Samme oppsett som en vanlig bekreftelse: varenavn over flere linjer, rabatt i prosent og gebyr som egen linje.
    private static byte[] Pdf(string total = "51 667,50", string antall = "10", string sum1 = "33 502,00") => Document.Create(d => d.Page(p =>
    {
        p.Size(PageSizes.A4);
        p.DefaultTextStyle(t => t.FontSize(7));
        p.Content().Layers(l =>
        {
            l.PrimaryLayer().Extend();
            void T(float x, float y, string t) => l.Layer().TranslateX(x).TranslateY(y).Text(t);
            T(185, 34, "ORDREBEKREFTELSE"); T(187, 56, "Ordrenummer"); T(311, 56, "179567"); T(187, 69, "Dato"); T(311, 69, "28.12.2026");
            T(36, 114, "Testlås AS"); T(257, 114, "Kundenummer"); T(380, 114, "6358");
            T(36, 126, "Testveien 2"); T(36, 206, "Delivery Address"); T(36, 218, "Testlås AS"); T(36, 230, "Testveien 2"); T(36, 242, "4515 MANDAL"); T(36, 254, "Norway"); T(257, 126, "Kundens innkjøpsnummer"); T(380, 126, "SIRA KRAFT");
            T(257, 140, "Din referanse"); T(380, 140, "Kari"); T(257, 165, "Forsendelses dato"); T(380, 165, "31.12.2026");
            T(257, 240, "Prosjekt ID"); T(257, 252, "Prosjektnavn");
            T(337, 328, "Forsendelses"); T(38, 334, "Nummer"); T(136, 334, "Beskrivelse"); T(281, 334, "Antall"); T(400, 334, "Pris pr enhet"); T(456, 334, "Rabatt %"); T(543, 334, "Totalt"); T(337, 339, "dato");
            T(38, 369, "C50S.111.SD.SE"); T(136, 369, "Ovalsylinder S50"); T(283, 369, antall); T(339, 369, "31.12.26"); T(401, 369, "4 786,00"); T(458, 369, "30"); T(532, 369, sum1);
            T(136, 381, "Lav NFC antenne Rustfri");
            T(136, 392, "DIN-Sylinder S50 Halv Lav NFC"); T(38, 397, "D50S.511.SD"); T(283, 397, "5"); T(339, 397, "31.12.26"); T(401, 397, "5 155,00"); T(458, 397, "30"); T(532, 397, "18 042,50");
            T(136, 402, "30/10mm Rustfri"); T(136, 413, "Justerbar svingarm");
            T(38, 426, "HF1"); T(136, 426, "Ekspedisjonsgebyr"); T(283, 426, "1"); T(339, 426, "31.12.26"); T(401, 426, "123,00"); T(543, 426, "123,00");
            T(459, 471, "Totalt NOK"); T(526, 471, total);
            T(36, 735, "Nordlås Oy"); T(257, 735, "Tel."); T(367, 735, "+358 40 000 000");
        });
    })).GeneratePdf();

    [Fact]
    public void LeserLinjerRabattGebyrOgMerking()
    {
        var r = OrdrebekreftelseLeser.Les(Pdf())!;
        var d = r.Dokument;
        Assert.True(r.Sikker);
        Assert.Equal(("179567", "SIRA KRAFT"), (d.LeverandorOrdrenr, d.Referanse));
        Assert.Equal("Testlås AS, Testveien 2, 4515 MANDAL, Norway", d.Leveringssted);
        Assert.Equal((new DateTime(2026, 12, 28), 123m, "Ekspedisjonsgebyr"), (d.Dato, d.Gebyr, d.GebyrTekst));
        Assert.Equal([("C50S.111.SD.SE", 10, 3350.20m), ("D50S.511.SD", 5, 3608.50m)], d.Linjer.Select(l => (l.Varenummer!, l.Antall!.Value, l.Enhetspris!.Value)));
        Assert.Equal("Ovalsylinder S50 Lav NFC antenne Rustfri", d.Linjer[0].Beskrivelse);
        Assert.Equal("DIN-Sylinder S50 Halv Lav NFC 30/10mm Rustfri Justerbar svingarm", d.Linjer[1].Beskrivelse);
        Assert.All(d.Linjer, l => Assert.Equal(new DateTime(2026, 12, 31), l.Leveringsdato));
    }

    [Theory]
    [InlineData("51 999,00", "10")]
    [InlineData("51 667,50", "11")]
    public void TallSomIkkeGaarOppErIkkeSikre(string total, string antall) => Assert.False(OrdrebekreftelseLeser.Les(Pdf(total, antall))!.Sikker);

    [Theory]
    [InlineData("4786,00", 4786)]
    [InlineData("1.234,50", 1234.5)]
    [InlineData("1,234.50", 1234.5)]
    [InlineData("1.234", 1234)]
    [InlineData("12.5", 12.5)]
    public void Tall(string t, double v) => Assert.Equal((decimal)v, OrdrebekreftelseLeser.Verdi(t));

    [Fact]
    public async Task BlirBestillingMedPdfEnGang()
    {
        Assert.True(await Svc().TaImotAsync("e1", "kari@testlas.invalid", "Kari", [("OB 179567.pdf", Pdf())]));
        Assert.True(await Svc().TaImotAsync("e1", "kari@testlas.invalid", "Kari", [("OB 179567.pdf", Pdf())]));
        var o = await _db.Innkjopsordrer.Include(x => x.Linjer).SingleAsync();
        Assert.Equal((InnkjopStatus.Bekreftet, _lev.Id, "179567", "SIRA KRAFT", _prosjekt.Id, 123m), (o.Status, o.LeverandorId!.Value, o.LeverandorOrdrenr, o.VarReferanse, o.ProsjektId!.Value, o.Gebyr));
        Assert.Equal([(_oval.Id, 10, 3350.20m), (_din.Id, 5, 3608.50m)], o.Linjer.OrderBy(l => l.Id).Select(l => (l.ComponentId, l.Antall, l.Pris)));
        var fil = await _db.InnkjopsordreFiler.SingleAsync();
        Assert.Equal((o.Id, "OB 179567.pdf"), (fil.InnkjopsordreId, fil.Filnavn));
        Assert.Empty((await _db.InnkjopBilag.SingleAsync()).Data);
        Assert.Empty(await _db.LagerBevegelser.ToListAsync());

        // Ny utgave av samme bekreftelse oppdaterer bestillingen.
        await Svc().TaImotAsync("e2", "kari@testlas.invalid", "Kari", [("OB ny.pdf", Pdf("48 317,30", "9", "30 151,80"))]);
        Assert.Equal(InnkjopStatus.Avvik, (await _db.Innkjopsordrer.SingleAsync()).Status);
        Assert.Equal(2, await _db.InnkjopsordreFiler.CountAsync());
    }

    [Fact]
    public async Task LeveringsadressenVelgerAvdelingensLager()
    {
        var mandal = new Lager { Navn = "Avdeling Mandal", Type = LagerType.Hovedlager };
        _db.Add(mandal);
        await _db.SaveChangesAsync();
        await Svc().TaImotAsync("e1", "kari@testlas.invalid", "Kari", [("OB.pdf", Pdf())]);
        Assert.Equal(mandal.Id, (await _db.Innkjopsordrer.SingleAsync()).LagerId);
    }

    [Fact]
    public async Task BekrefterDetSomErBestiltIPortalen()
    {
        var io = new Innkjopsordre { Nummer = 1042, LeverandorId = _lev.Id, LeverandorNavn = _lev.Navn, LagerId = 1, Status = InnkjopStatus.Sendt };
        io.Linjer.Add(new InnkjopsordreLinje { ComponentId = _oval.Id, Navn = "Ovalsylinder", Varenummer = "C50S.111.SD.SE", Antall = 10, Pris = 3350.20m });
        io.Linjer.Add(new InnkjopsordreLinje { ComponentId = _din.Id, Navn = "Halvsylinder", Varenummer = "D50S.511.SD", Antall = 5, Pris = 3608.50m });
        _db.Add(io);
        await _db.SaveChangesAsync();
        await Svc().TaImotAsync("e1", "kari@testlas.invalid", "Kari", [("OB.pdf", Pdf())]);
        var o = await _db.Innkjopsordrer.SingleAsync();
        Assert.Equal((InnkjopStatus.Bekreftet, "179567"), (o.Status, o.LeverandorOrdrenr));
    }

    [Fact]
    public async Task UkjentVareVelgesOgHuskes()
    {
        _din.Produktkode = "INTERN-7";
        await _db.SaveChangesAsync();
        await Svc().TaImotAsync("e1", "kari@testlas.invalid", "Kari", [("OB.pdf", Pdf())]);
        Assert.Empty(await _db.Innkjopsordrer.ToListAsync());
        var b = await _db.InnkjopBilag.SingleAsync();
        Assert.Equal([_oval.Id, null], await Svc().VarerAsync(InnkjopBilagService.Innhold(b)!, _lev.Id));
        await Svc().OpprettAsync(b, [_oval.Id, _din.Id]);
        Assert.Equal([_oval.Id, _din.Id], await Svc().VarerAsync(InnkjopBilagService.Innhold(b)!, _lev.Id));
    }

    [Fact]
    public async Task UkjentAvsenderLesesIkkeOgUtenPdfGaarTilMeldinger()
    {
        Assert.False(await Svc().TaImotAsync("e0", "kari@testlas.invalid", "Kari", [("a.pdf", "<html>"u8.ToArray())]));
        Assert.True(await Svc().TaImotAsync("e1", "noen@annet.invalid", null, [("OB.pdf", Pdf())]));
        var b = await _db.InnkjopBilag.SingleAsync();
        Assert.True(b.UkjentAvsender);
        Assert.Null(b.Lest);
        Assert.Empty(await _db.Innkjopsordrer.ToListAsync());
    }

    [Fact]
    public void AdressenGirOrganisasjonen()
    {
        Assert.Equal("testlas", InnkjopBilagService.FinnNavn(["Innkjop-Testlas@full-kontroll.no"]));
        Assert.Null(InnkjopBilagService.FinnNavn(["testlas@full-kontroll.no", "innkjop-testlas@annet.no"]));
    }
}
