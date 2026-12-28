using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// En låst versjon viser hele prosjektet slik det var i de vanlige spørringene: dører med beslag, tegninger og Dør ID.
public class RevisjonVisningTests : IDisposable
{
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"revisjon-{Guid.NewGuid():N}.db");
    private readonly DbContextOptions<ApplicationDbContext> _opts;
    private readonly int _pid, _dor, _tegning, _mal, _las;

    public RevisjonVisningTests()
    {
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options;
        using var db = Ny();
        db.Database.EnsureCreated();
        var las = new Component { Navn = "Låskasse", Type = new ComponentType { Navn = "Låskasser" } };
        var p = new Prosjekt { Navn = "Testbygg", Status = ProsjektStatus.Tilbud };
        var tegning = new Plantegning { Navn = "Plan 1", Filnavn = "a.png", ContentType = "image/png", Data = [1, 1], Prosjekt = p, OpprettetDato = DateTime.UtcNow.AddDays(-2) };
        var mal = new DorIdMal { Kode = "ID01", Brann = "EI30", Prosjekt = p };
        db.AddRange(p, tegning, mal, las);
        db.SaveChanges();
        var dor = new Dor { ProsjektId = p.Id, Dornummer = "101", PlantegningId = tegning.Id, PosX = 10, PosY = 20, DorIdMalId = mal.Id };
        dor.Komponenter.Add(new DorKomponent { ComponentId = las.Id, Antall = 2 });
        db.Dorer.Add(dor);
        db.SaveChanges();
        (_pid, _dor, _tegning, _mal, _las) = (p.Id, dor.Id, tegning.Id, mal.Id, las.Id);
    }

    private ApplicationDbContext Ny() => new(_opts);
    public void Dispose()
    {
        using (var c = new SqliteConnection($"Data Source={_fil}"))
        {
            SqliteConnection.ClearPool(c);
        }
        File.Delete(_fil);
    }

    private async Task LaasOriginalOgEndre()
    {
        await using var db = Ny();
        await new ProsjektRevisjonService(db).NyAsync(_pid, null, null);
        var d = await db.Dorer.Include(x => x.Komponenter).FirstAsync(x => x.Id == _dor);
        (d.PosX, d.PosY) = (80, 90);
        d.Komponenter.Clear();
        (await db.DorIdMaler.FirstAsync(m => m.Id == _mal)).Brann = "EI60";
        await db.SaveChangesAsync();
        var t = await db.Plantegninger.Include(x => x.Fil).FirstAsync(x => x.Id == _tegning);
        await PlantegningOpplasting.NyRevisjonAsync(db, t, "b.png", "image/png", [2, 2]);
    }

    private async Task Slett()
    {
        await using var db = Ny();
        await ProsjektRevisjonGrunnlag.SlettTegningAsync(db, await db.Plantegninger.FirstAsync(x => x.Id == _tegning));
    }

    private async Task<ApplicationDbContext> Aapne(int nr)
    {
        var db = Ny();
        await LaastVersjon.AapneAsync(db, _pid, nr);
        Assert.Equal((_pid, nr), db.LaastVersjon);
        return db;
    }

    // Samme spørringer som prosjektsiden og dørkortet.
    private static Task<Dor> Dor(ApplicationDbContext db) => db.Dorer.Include(d => d.Komponenter).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
        .Include(d => d.Funksjoner).Include(d => d.DorIdMal).Include(d => d.Plantegning).SingleAsync();

    private static Task<Plantegning> Tegning(ApplicationDbContext db) => db.Plantegninger.Include(p => p.Fil).SingleAsync();

    [Fact]
    public async Task Original_ViserDorerBeslagTegningOgDorId_SlikDeVar()
    {
        await LaasOriginalOgEndre();
        await using var db = await Aapne(0);
        var d = await Dor(db);
        Assert.Equal((10d, 20d, _tegning), (d.PosX!.Value, d.PosY!.Value, d.PlantegningId!.Value));
        var k = Assert.Single(d.Komponenter);
        Assert.Equal((2, "Låskasse", "Låskasser"), (k.Antall, k.Component!.Navn, k.Component.Type!.Navn));
        Assert.Equal("EI30", (await db.DorIdMaler.SingleAsync()).Brann);
        Assert.Equal("ID01", d.DorIdMal!.Kode);
        Assert.Equal("Plan 1", d.Plantegning!.Navn);
        Assert.Equal([1, 1], (await Tegning(db)).Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlettetTegning_VisesFortsattIOriginal(bool utenGrunnlag)
    {
        await LaasOriginalOgEndre();
        if (utenGrunnlag)
        {
            await using var db = Ny();
            await db.ProsjektRevisjoner.ExecuteUpdateAsync(s => s.SetProperty(r => r.Grunnlag, (string?)null));
        }
        await Slett();
        await using var laast = await Aapne(0);
        var t = await Tegning(laast);
        Assert.Equal(("Plan 1", "a.png"), (t.Navn, t.Filnavn));
        Assert.Equal([1, 1], t.Data);
        Assert.Equal(10, (await Dor(laast)).PosX);
    }

    [Fact]
    public async Task VersjonUtenGrunnlag_FinnerTegningenSomGjaldtDa()
    {
        await LaasOriginalOgEndre();
        await using (var db = Ny())
        {
            await db.ProsjektRevisjoner.ExecuteUpdateAsync(s => s.SetProperty(r => r.Grunnlag, (string?)null));
            db.Plantegninger.Add(new Plantegning { ProsjektId = _pid, Navn = "Ny plan", Filnavn = "c.png", ContentType = "image/png", Data = [3], OpprettetDato = DateTime.UtcNow.AddMinutes(1) });
            await db.SaveChangesAsync();
        }
        await using var laast = await Aapne(0);
        Assert.Equal([1, 1], (await Tegning(laast)).Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NyRevisjonFraOriginal_FaarTegningPlasseringOgDorIdTilbake(bool slettet)
    {
        await LaasOriginalOgEndre();
        if (slettet)
        {
            await Slett();
        }
        await using (var db = Ny())
        {
            await new ProsjektRevisjonService(db).NyAsync(_pid, null, null, fraNr: 0);
        }
        await using (var db = Ny())
        {
            var d = await db.Dorer.Include(x => x.Komponenter).Include(x => x.DorIdMal).FirstAsync();
            Assert.Equal((10d, _tegning), (d.PosX!.Value, d.PlantegningId!.Value));
            Assert.Equal(_las, Assert.Single(d.Komponenter).ComponentId);
            Assert.Equal("EI30", d.DorIdMal!.Brann);
            Assert.Equal([1, 1], (await db.Plantegninger.Include(p => p.Fil).FirstAsync()).Data);
            // Revisjon 1 er låst med sin egen tegning.
            await using var en = await Aapne(1);
            if (!slettet)
            {
                Assert.Equal([2, 2], (await Tegning(en)).Data);
            }
            Assert.Equal("EI60", (await en.DorIdMaler.SingleAsync()).Brann);
        }
        await using var original = await Aapne(0);
        Assert.Equal([1, 1], (await Tegning(original)).Data);
    }

    // Siden har dørene i minnet fra før de ble endret et annet sted.
    [Fact]
    public async Task NyRevisjonFraOriginal_NaarSidenHuskerGamleDorer_SettesLikevelTilbake()
    {
        await using var side = Ny();
        await side.Dorer.Include(d => d.Komponenter).Include(d => d.DorIdMal).Include(d => d.Plantegning).LoadAsync();
        await LaasOriginalOgEndre();
        await new ProsjektRevisjonService(side).NyAsync(_pid, null, null, fraNr: 0);
        await using var db = Ny();
        var d = await db.Dorer.Include(x => x.Komponenter).FirstAsync();
        Assert.Equal(10, d.PosX);
        Assert.Equal(2, Assert.Single(d.Komponenter).Antall);
        Assert.Equal([1, 1], (await db.Plantegninger.Include(p => p.Fil).FirstAsync()).Data);
    }

    [Fact]
    public async Task SlettetDorId_KommerTilbakePaaDoren()
    {
        await LaasOriginalOgEndre();
        await using var db = Ny();
        await db.Dorer.ExecuteUpdateAsync(s => s.SetProperty(d => d.DorIdMalId, (int?)null));
        await db.DorIdMaler.ExecuteDeleteAsync();
        db.DorIdMaler.Add(new DorIdMal { ProsjektId = _pid, Kode = "ID01", Brann = "EI90" });
        await db.SaveChangesAsync();
        await new ProsjektRevisjonService(db).NyAsync(_pid, null, null, fraNr: 0);
        await using var ny = Ny();
        Assert.Equal("EI30", (await ny.Dorer.Include(d => d.DorIdMal).FirstAsync()).DorIdMal!.Brann);
        Assert.Single(await ny.DorIdMaler.ToListAsync());
    }

    [Fact]
    public async Task LaastVersjon_KanIkkeEndres_OgViserDetEkteEtterpaa()
    {
        await LaasOriginalOgEndre();
        await using var db = await Aapne(0);
        var d = await Dor(db);
        d.Dornummer = "Endret";
        d.Komponenter.Clear();
        db.Dorer.Add(new Dor { ProsjektId = _pid, Dornummer = "Ny" });
        (await db.Prosjekter.SingleAsync()).Navn = "Endret";
        (await db.Plantegninger.SingleAsync()).Navn = "Endret";
        await db.SaveChangesAsync();
        await db.Plantegninger.ExecuteUpdateAsync(s => s.SetProperty(p => p.Navn, "Endret"));
        await db.Dorer.ExecuteDeleteAsync();

        // Ny revisjon og sammenligning leser de ekte tabellene mens versjonen er åpen.
        Assert.Equal(80, (await new ProsjektRevisjonService(db).InnholdAsync(_pid, 1)).Single().PosX);

        LaastVersjon.Lukk(db);
        Assert.Null(db.LaastVersjon);
        await using var annen = Ny();
        foreach (var x in new[] { db, annen })
        {
            var ekte = await Dor(x);
            Assert.Equal(("101", 80d), (ekte.Dornummer, ekte.PosX!.Value));
            Assert.Empty(ekte.Komponenter);
            Assert.Equal("Testbygg", (await x.Prosjekter.SingleAsync()).Navn);
            var t = await Tegning(x);
            Assert.Equal("Plan 1", t.Navn);
            Assert.Equal([2, 2], t.Data);
        }
    }

    [Fact]
    public async Task SlettetDorOgVareMedNyttNavn_VisesSomDeVar()
    {
        await LaasOriginalOgEndre();
        await using (var db = Ny())
        {
            await db.Dorer.ExecuteDeleteAsync();
            await db.Components.ExecuteUpdateAsync(s => s.SetProperty(c => c.Navn, "Nytt navn"));
        }
        await using var laast = await Aapne(0);
        var d = await Dor(laast);
        Assert.Equal((_dor, "101"), (d.Id, d.Dornummer));
        Assert.Equal("Låskasse", Assert.Single(d.Komponenter).Component!.Navn);
    }

    [Fact]
    public async Task Prinsippskissen_FolgerBeslagetIVersjonen_OgBeholdesVedNyRevisjon()
    {
        await LaasOriginalOgEndre();
        await using (var db = Ny())
        {
            await db.Dorer.Where(d => d.Id == _dor).ExecuteUpdateAsync(s => s.SetProperty(d => d.PrinsippskisseValg, new PrinsippskisseValg { Merking = true }.TilJson()));
            await db.ComponentTypes.ExecuteUpdateAsync(s => s.SetProperty(t => t.Navn, "Låskasse 1"));
        }
        await using (var db = await Aapne(0))
        {
            var json = await LaastVersjon.PrinsippskisseValgAsync(db, _dor);
            Assert.True(PrinsippskisseValg.Les(json).Merking);
            Assert.Contains("laas1", PrinsippskisseRegler.FraDor(await Dor(db), PrinsippskisseValg.Les(json)).Tegning.Deler);
        }
        await using (var db = Ny())
        {
            await new ProsjektRevisjonService(db).NyAsync(_pid, null, null, 0);
        }
        await using (var db = Ny())
        {
            Assert.NotNull((await db.Dorer.SingleAsync()).PrinsippskisseValg);
        }
    }

    [Fact]
    public async Task AapenVersjon_LaasesIkke()
    {
        await LaasOriginalOgEndre();
        await using var db = Ny();
        await LaastVersjon.AapneAsync(db, _pid, 1);
        Assert.Null(db.LaastVersjon);
        Assert.Equal((5, 2), LaastVersjon.FraUrl("https://x.test/prosjekter/5?fane=dorer&versjon=5-2"));
        Assert.Null(LaastVersjon.FraUrl("https://x.test/prosjekter/5?versjon=abc"));
    }
}
