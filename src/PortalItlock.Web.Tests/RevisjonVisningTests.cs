using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// En låst versjon viser hele prosjektet slik det var: dører med beslag, tegninger og Dør ID.
public class RevisjonVisningTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly DbContextOptions<ApplicationDbContext> _opts;
    private readonly int _pid, _dor, _tegning, _mal, _las;

    public RevisjonVisningTests()
    {
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options;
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
    public void Dispose() => _conn.Dispose();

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

    private async Task<RevVisning> Original()
    {
        await using var db = Ny();
        var v = await new ProsjektRevisjonService(db).VisningAsync(_pid, 0);
        Assert.False(db.ChangeTracker.HasChanges());
        return v;
    }

    private async Task<byte[]> Fil(string url)
    {
        await using var db = Ny();
        var id = int.Parse(url.Split('/', '?')[2]);
        return url.Split('/')[1] switch
        {
            "plantegningbilde" => (await db.Plantegninger.Include(p => p.Fil).FirstAsync(p => p.Id == id)).Data,
            "plantegningrevisjon" => (await db.PlantegningRevisjoner.FirstAsync(p => p.Id == id)).Data,
            _ => (await db.PlantegningArkiv.FirstAsync(p => p.Id == id)).Data
        };
    }

    [Fact]
    public async Task Original_ViserDorerBeslagTegningOgDorId_SlikDeVar()
    {
        await LaasOriginalOgEndre();
        var v = await Original();
        var d = Assert.Single(v.Dorer);
        Assert.Equal((10d, 20d, _tegning), (d.PosX!.Value, d.PosY!.Value, d.PlantegningId!.Value));
        var k = Assert.Single(d.Komponenter);
        Assert.Equal((2, "Låskasse", "Låskasser"), (k.Antall, k.Component!.Navn, k.Component.Type!.Navn));
        Assert.Equal("EI30", Assert.Single(v.DorIder!).Brann);
        Assert.Equal("ID01", d.DorIdMal!.Kode);
        Assert.Equal([1, 1], await Fil(Assert.Single(v.Tegninger).Url!));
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
        var v = await Original();
        var t = Assert.Single(v.Tegninger);
        Assert.Equal("Plan 1", t.Tegning.Navn);
        Assert.Equal([1, 1], await Fil(t.Url!));
        Assert.Equal(10, v.Dorer[0].PosX);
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
        var v = await Original();
        Assert.Null(v.DorIder);
        Assert.Equal([1, 1], await Fil(Assert.Single(v.Tegninger).Url!));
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
            var en = await new ProsjektRevisjonService(db).VisningAsync(_pid, 1);
            if (!slettet)
            {
                Assert.Equal([2, 2], await Fil(Assert.Single(en.Tegninger).Url!));
            }
            Assert.Equal("EI60", Assert.Single(en.DorIder!).Brann);
        }
        Assert.Equal([1, 1], await Fil(Assert.Single((await Original()).Tegninger).Url!));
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
}
