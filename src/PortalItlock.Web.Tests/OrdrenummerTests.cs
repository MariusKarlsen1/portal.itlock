using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Nummerserien for tilbud og ordre, avdelinger, varer som ikke telles på lager
// og statusene på salgsordre.
public class OrdrenummerTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly DbContextOptions<ApplicationDbContext> _opts;

    public OrdrenummerTests()
    {
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options;
        using var db = Ny();
        db.Database.EnsureCreated();
        db.Prosjekter.Add(new Prosjekt { Navn = "Testprosjekt" });
        db.SaveChanges();
    }

    private ApplicationDbContext Ny() => new(_opts);
    public void Dispose() => _conn.Dispose();

    private static async Task<T> Lagre<T>(ApplicationDbContext db, T o) where T : class
    {
        db.Add(o);
        await db.SaveChangesAsync();
        return o;
    }

    private static Arbeidsordre O(int? tilbud = null) => new() { Tittel = "Ordre", TilbudId = tilbud };

    [Fact]
    public async Task Ordre_fra_tilbud_faar_tilbudets_nummer()
    {
        await using var db = Ny();
        var pid = (await db.Prosjekter.FirstAsync()).Id;
        var t = await Lagre(db, new Tilbud { Tittel = "Tilbud", ProsjektId = pid });
        Assert.Equal(("10001", 10001), (t.Nr, t.Nummer));
        Assert.Equal("10001", (await Lagre(db, O(t.Id))).Nummer);
        Assert.Equal("10001-2", (await Lagre(db, O(t.Id))).Nummer);
        Assert.Equal("10001-3", (await Lagre(db, O(t.Id))).Nummer);
        Assert.Equal("10002", (await Lagre(db, O())).Nummer);
        Assert.Equal(10003, (await Lagre(db, new Tilbud { Tittel = "To", ProsjektId = pid })).Nummer);
        // Lagring på nytt endrer ikke nummeret.
        t.Tittel = "Endret";
        await db.SaveChangesAsync();
        Assert.Equal(10001, t.Nummer);
        // Flere i samme lagring.
        var t4 = new Tilbud { Tittel = "Fire", ProsjektId = pid };
        db.AddRange(t4, new Arbeidsordre { Tittel = "A", Tilbud = t4 }, new Arbeidsordre { Tittel = "B", Tilbud = t4 });
        await db.SaveChangesAsync();
        Assert.Equal(["10004", "10004-2"], await db.Arbeidsordre.Where(a => a.TilbudId == t4.Id).OrderBy(a => a.Nummer).Select(a => a.Nummer!).ToListAsync());
    }

    [Fact]
    public async Task Gamle_tilbud_og_ordre_vises_som_for()
    {
        await using var db = Ny();
        var pid = (await db.Prosjekter.FirstAsync()).Id;
        var t = await Lagre(db, new Tilbud { Tittel = "Gammelt", ProsjektId = pid });
        await db.Tilbud.ExecuteUpdateAsync(s => s.SetProperty(x => x.Nummer, (int?)null));
        db.ChangeTracker.Clear();
        t = await db.Tilbud.SingleAsync();
        Assert.Equal($"T-{t.OpprettetDato.Year}-{t.Id:000}", t.Nr);
        // En ny ordre fra et gammelt tilbud får neste ledige nummer.
        Assert.Equal("10002", (await Lagre(db, O(t.Id))).Nummer);
        Assert.Equal("AO-7", new Arbeidsordre { Id = 7, Tittel = "x" }.Nr);
    }

    [Fact]
    public async Task Gamle_tilbud_og_ordre_faar_nummer()
    {
        await using var db = Ny();
        var pid = (await db.Prosjekter.FirstAsync()).Id;
        var t1 = await Lagre(db, new Tilbud { Tittel = "En", ProsjektId = pid, OpprettetDato = new DateTime(2026, 1, 1) });
        var t2 = await Lagre(db, new Tilbud { Tittel = "To", ProsjektId = pid, OpprettetDato = new DateTime(2026, 3, 1) });
        var fri = O(); fri.OpprettetDato = new DateTime(2026, 2, 1);
        await Lagre(db, fri);
        var a = await Lagre(db, O(t1.Id));
        var b = await Lagre(db, O(t1.Id));
        await db.Tilbud.ExecuteUpdateAsync(s => s.SetProperty(x => x.Nummer, (int?)null));
        await db.Arbeidsordre.ExecuteUpdateAsync(s => s.SetProperty(x => x.Nummer, (string?)null));
        db.ChangeTracker.Clear();
        await Ordrenummer.SettNesteAsync(db, 500);
        for (var i = 0; i < 2; i++) Ordrenummer.GiGamleNummer(db); // andre gang skal ikke endre noe
        Assert.Equal([500, 502], await db.Tilbud.OrderBy(x => x.Id).Select(x => x.Nummer!.Value).ToListAsync());
        var o = await Ordrenummer.OrdreAsync(db);
        Assert.Equal(("501", "500", "500-2"), (o[fri.Id], o[a.Id], o[b.Id]));
        Assert.Equal(503, await Ordrenummer.NesteAsync(db));
        Assert.NotEqual(0, t2.Id);
    }

    [Fact]
    public async Task Neste_nummer_maa_vaere_hoyere_enn_brukt()
    {
        await using var db = Ny();
        Assert.Equal(10001, await Ordrenummer.NesteAsync(db));
        Assert.Null(await Ordrenummer.SettNesteAsync(db, 178));
        Assert.Equal("178", (await Lagre(db, O())).Nummer);
        Assert.NotNull(await Ordrenummer.SettNesteAsync(db, 178));
        Assert.NotNull(await Ordrenummer.SettNesteAsync(db, 0));
        Assert.Null(await Ordrenummer.SettNesteAsync(db, 500));
        Assert.Equal("500", (await Lagre(db, O())).Nummer);
    }

    [Fact]
    public async Task Vare_som_ikke_telles_paa_lager()
    {
        await using var db = Ny();
        var lager = await Lagre(db, new Lager { Navn = "Hovedlager" });
        var frakt = await Lagre(db, new Component { Navn = "Frakt", IkkePaLager = true });
        var vare = await Lagre(db, new Component { Navn = "Sylinder", ILagerstyring = true });
        var s = new LagerService(db);
        await s.RegistrerAsync(frakt.Id, lager.Id, -1, LagerBevegelseType.Forbruk, null, null, null);
        await s.RegistrerAsync(vare.Id, lager.Id, 2, LagerBevegelseType.Mottak, null, null, null);
        await db.SaveChangesAsync();
        Assert.Equal(vare.Id, (await db.LagerBevegelser.SingleAsync()).ComponentId);
        Assert.False(frakt.ILagerstyring);
    }

    [Fact]
    public async Task Salg_per_avdeling()
    {
        await using var db = Ny();
        var avd = await Lagre(db, new Avdeling { Navn = "Kristiansand" });
        Arbeidsordre F(int? a, decimal pris) => new()
        {
            Tittel = "Salg", ErDirekte = true, ErDirektesalg = true, AvdelingId = a, Status = ArbeidsordreStatus.Fakturert, FakturertDato = DateTime.Today,
            Varer = [new() { Navn = "Vare", Antall = 1, Utpris = pris, Plukket = true }]
        };
        db.AddRange(F(avd.Id, 1000), F(avd.Id, 500), F(null, 200));
        await db.SaveChangesAsync();
        var rader = await AvdelingSalg.HentAsync(db, DateTime.Today, DateTime.Today.AddDays(1), medKassa: true);
        Assert.Equal(["Kristiansand", AvdelingSalg.Uten, AvdelingSalg.OverDisk], rader.Select(r => r.Navn));
        Assert.Equal([1500m, 200m, 0m], rader.Select(r => r.Sum));
        Assert.Equal(2, rader[0].Antall);
    }

    [Fact]
    public void Statuser_paa_salgsordre()
    {
        Assert.DoesNotContain(ArbeidsordreStatus.Pakket, ArbeidsordreStatusExtensions.Rekkefolge);
        Assert.DoesNotContain(ArbeidsordreStatus.Pagaende, ArbeidsordreStatusExtensions.ForSalgsordre);
        Assert.Equal("Klar til levering", ArbeidsordreStatus.KlarTilHenting.Visningsnavn(ArbeidsordreType.Leveres));
        Assert.Equal("Klar til henting", ArbeidsordreStatus.KlarTilHenting.Visningsnavn(ArbeidsordreType.Hentes));
        Assert.Equal(Enum.GetValues<ArbeidsordreStatus>().Order(), ArbeidsordreStatusExtensions.Alle.Order());
    }

    [Fact]
    public void Logo_i_egne_farger_paa_tilbudsforsiden()
    {
        static byte[] Png(SkiaSharp.SKColor flate, SkiaSharp.SKColor merke)
        {
            using var b = new SkiaSharp.SKBitmap(40, 20);
            b.Erase(flate);
            for (var x = 10; x < 20; x++) for (var y = 5; y < 15; y++) b.SetPixel(x, y, merke);
            using var d = b.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return d.ToArray();
        }
        var blaa = new SkiaSharp.SKColor(0x19, 0x47, 0x83);
        // Hvit bakgrunn blir flatens farge, merket beholder sin.
        using var ut = SkiaSharp.SKBitmap.Decode(LogoGraatone.EgneFarger(Png(SkiaSharp.SKColors.White, blaa), "#EFF1F4", "#1F4E8C"));
        Assert.Equal(new SkiaSharp.SKColor(0xEF, 0xF1, 0xF4), ut.GetPixel(0, 0));
        Assert.True(ut.GetPixel(15, 10).Blue > 100 && ut.GetPixel(15, 10).Red < 40);
        // Gjennomsiktig logo i farger er urørt, hvit logo på gjennomsiktig blir synlig.
        var klar = Png(SkiaSharp.SKColors.Transparent, blaa);
        Assert.Same(klar, LogoGraatone.EgneFarger(klar, "#EFF1F4", "#1F4E8C"));
        using var hvit = SkiaSharp.SKBitmap.Decode(LogoGraatone.EgneFarger(Png(SkiaSharp.SKColors.Transparent, SkiaSharp.SKColors.White), "#EFF1F4", "#1F4E8C"));
        // Tomme kanter er skåret bort, så bare merket på 10 x 10 er igjen.
        Assert.Equal((10, 10), (hvit.Width, hvit.Height));
        Assert.True(hvit.GetPixel(5, 5).Red < 100);
        Assert.Null(LogoGraatone.EgneFarger([1, 2, 3], "#EFF1F4", "#1F4E8C"));
    }
}
