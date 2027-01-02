using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Varer på en ordre går fra lageret til «Reservert», og trekkes når ordren er fakturert.
public class LagerReservertTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly LagerService _lager;
    private readonly ReservasjonService _res;
    private readonly PlukkService _plukk;
    private readonly Component _las = new() { Navn = "Låskasse", ILagerstyring = true };
    private readonly Lager _hoved = new() { Navn = "Hovedlager", Type = LagerType.Hovedlager };
    private readonly Lager _bil = new() { Navn = "Bil 1", Type = LagerType.Bil };
    private readonly Prosjekt _prosjekt = new() { Navn = "Testbygget", Status = ProsjektStatus.Aktiv };

    public LagerReservertTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_las, _hoved, _bil, _prosjekt);
        _db.SaveChanges();
        _lager = new LagerService(_db);
        _res = new ReservasjonService(_db, _lager);
        _plukk = new PlukkService(_db, _lager);
        _lager.RegistrerAsync(_las.Id, _hoved.Id, 10, LagerBevegelseType.Tilgang, null, null, "Test").GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task<Arbeidsordre> OrdreAsync(int antall, ArbeidsordreStatus status = ArbeidsordreStatus.Ny, bool plukket = false, int? prosjektId = null)
    {
        var o = new Arbeidsordre
        {
            Tittel = "Bytte lås", Status = status, ProsjektId = prosjektId,
            Varer = [new() { Navn = "Låskasse", ComponentId = _las.Id, Antall = antall, Plukket = plukket, PlukketDato = plukket ? DateTime.Now : null }]
        };
        _db.Add(o);
        await _db.SaveChangesAsync();
        return o;
    }

    private async Task StatusAsync(Arbeidsordre o, ArbeidsordreStatus s)
    {
        await _db.Arbeidsordre.Where(a => a.Id == o.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, s));
        _db.ChangeTracker.Clear();
        await _plukk.SynkForbrukAsync();
        await _res.SikreAlleAsync(null);
    }

    private Task<int> Fysisk() => _lager.AntallAsync(_las.Id, _hoved.Id);
    private async Task<int> Reservert() => (await _res.ReservertPerLagerAsync()).GetValueOrDefault((_las.Id, _hoved.Id));

    private InnkjopService Innkjop => new(_db, _lager, _res, null!, null!, null!);
    private async Task<(int Antall, int Venter)> ResAsync(int ordre) =>
        await _db.LagerReservasjoner.AsNoTracking().Where(r => r.ArbeidsordreId == ordre).Select(r => new ValueTuple<int, int>(r.Antall, r.Venter)).FirstOrDefaultAsync();

    [Fact]
    public async Task BestillAlt_TarIkkeFraLageretOgFaarVarenSomBestillesTilJobben()
    {
        var annen = await OrdreAsync(20);
        var o = await OrdreAsync(4);
        await _db.Arbeidsordre.Where(a => a.Id == annen.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.PlanlagtDato, DateTime.Today));
        var kilde = new ReservasjonService.Kilde(null, o.Id);
        var behov = await _res.ArbeidsordreBehovAsync(o.Id);

        await _res.SettBestillAltAsync(kilde, true, behov, null);
        await _res.SikreAlleAsync(null);
        Assert.Equal((0, 4), await ResAsync(o.Id));
        Assert.Equal((10, 10), await ResAsync(annen.Id));
        Assert.Equal(4, (await _res.IkkeBestiltAsync())[(kilde, _las.Id)]);
        Assert.Equal(10, (await Innkjop.ForslagAsync()).Single().Antall);

        var bestilling = await Innkjop.OpprettAsync(null, "Leverandør", null, [(_las.Id, 4)]);
        bestilling.ArbeidsordreId = o.Id;
        bestilling.Status = InnkjopStatus.Bekreftet;
        await _db.SaveChangesAsync();
        Assert.Empty(await _res.IkkeBestiltAsync());
        Assert.Equal(10, (await Innkjop.ForslagAsync()).Single().Antall);

        await Innkjop.MottaAsync(bestilling, new Dictionary<int, int> { [bestilling.Linjer[0].Id] = 4 }, null, null, null);
        _db.ChangeTracker.Clear();
        Assert.Equal((4, 0), await ResAsync(o.Id));
        Assert.Equal((10, 10), await ResAsync(annen.Id));

        // Det som er mottatt til jobben, blir ikke gitt tilbake om valget settes på nytt.
        await _res.SettBestillAltAsync(kilde, true, behov, null);
        Assert.Equal((4, 0), await ResAsync(o.Id));
    }

    [Fact]
    public async Task BestillAlt_KanByttesFremOgTilbake()
    {
        var o = await OrdreAsync(4);
        await _res.SikreAlleAsync(null);
        var kilde = new ReservasjonService.Kilde(null, o.Id);
        var behov = await _res.ArbeidsordreBehovAsync(o.Id);

        await _res.SettBestillAltAsync(kilde, true, behov, null);
        _db.ChangeTracker.Clear();
        Assert.Equal((0, 4), await ResAsync(o.Id));
        await _res.SettBestillAltAsync(kilde, false, behov, null);
        Assert.Equal((4, 0), await ResAsync(o.Id));
    }

    [Fact]
    public async Task BestillAlt_NyOrdreArverFraProsjektet_MenGamleBeholderSitt()
    {
        var gammel = await OrdreAsync(2, prosjektId: _prosjekt.Id);
        await _res.SettBestillAltAsync(new(_prosjekt.Id, null), true, new Dictionary<int, int>(), null);
        var ny = await OrdreAsync(3, prosjektId: _prosjekt.Id);
        await _res.SikreAlleAsync(null);
        Assert.Equal((2, 0), await ResAsync(gammel.Id));
        Assert.Equal((0, 3), await ResAsync(ny.Id));
    }

    [Fact]
    public async Task ReservertTilFakturertOgTrekkesEnGang()
    {
        var o = await OrdreAsync(4);
        await _res.SikreAlleAsync(null);
        Assert.Equal((10, 4), (await Fysisk(), await Reservert()));

        await _db.ArbeidsordreVarer.ExecuteUpdateAsync(u => u.SetProperty(v => v.Plukket, true).SetProperty(v => v.PlukketDato, DateTime.Now));
        await StatusAsync(o, ArbeidsordreStatus.Pakket);
        Assert.Equal((10, 4), (await Fysisk(), await Reservert()));
        await StatusAsync(o, ArbeidsordreStatus.Ferdig);
        Assert.Equal((10, 4), (await Fysisk(), await Reservert()));

        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal((6, 0), (await Fysisk(), await Reservert()));
        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal(6, await Fysisk());

        // Åpnet igjen og fakturert på nytt: ikke trukket to ganger.
        await StatusAsync(o, ArbeidsordreStatus.Ny);
        Assert.Equal((6, 0), (await Fysisk(), await Reservert()));
        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal(6, await Fysisk());
    }

    [Fact]
    public async Task FakturertUtenReservasjonTrekkesMenAldriUnderNull()
    {
        var o = await OrdreAsync(12);
        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal(0, await Fysisk());
    }

    [Fact]
    public async Task GamleOrdreOgGammeltPlukkRoresIkke()
    {
        var gammel = await OrdreAsync(2, ArbeidsordreStatus.Fakturert);
        await OrdreAsync(3, plukket: true);
        await _db.Arbeidsordre.Where(a => a.Id == gammel.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.LagerTrukketDato, (DateTime?)DateTime.Now));
        _db.LagerInnstillinger.Add(new LagerInnstillinger { ReservertTilFakturertFra = DateTime.Now.AddMinutes(1) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await _plukk.SynkForbrukAsync();
        await _res.SikreAlleAsync(null);
        Assert.Equal((10, 0), (await Fysisk(), await Reservert()));
    }

    [Fact]
    public async Task OrdrenOvertarFraDoreneUtenATelleToGanger()
    {
        var dor = new Dor { Dornummer = "1", ProsjektId = _prosjekt.Id, Komponenter = [new() { ComponentId = _las.Id, Antall = 5, LevertAv = LevertAv.F }] };
        _db.Add(dor);
        await _db.SaveChangesAsync();
        var kilde = Assert.Single(await _res.AlleBehovAsync(), b => b.Kilde.ProsjektId == _prosjekt.Id);
        Assert.Equal(5, kilde.Behov[_las.Id]);
        await _res.ReserverAsync(kilde.Kilde, kilde.Behov, null);

        var o = await OrdreAsync(3, prosjektId: _prosjekt.Id);
        await _res.SikreAlleAsync(null);
        Assert.Equal((10, 5), (await Fysisk(), await Reservert())); // 3 på ordren, 2 igjen på dørene
        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal((7, 2), (await Fysisk(), await Reservert()));
        Assert.Equal(_prosjekt.Id, (await _db.LagerBevegelser.SingleAsync(b => b.Type == LagerBevegelseType.Forbruk)).ProsjektId);
    }

    [Fact]
    public async Task FraBilTrekkesMedEnGangFraHovedlagerReserveres()
    {
        var o = await OrdreAsync(1);
        await _lager.FlyttAsync(_las.Id, _hoved.Id, _bil.Id, 4, null, null, null);
        await _plukk.BruktAsync(_las.Id, _bil.Id, 2, null, o.Id, null, null, null);
        await _plukk.BruktAsync(_las.Id, _hoved.Id, 3, null, o.Id, null, null, null);
        await _res.SikreAlleAsync(null);
        Assert.Equal(2, await _lager.AntallAsync(_las.Id, _bil.Id));
        Assert.Equal((6, 4), (await Fysisk(), await Reservert()));
        await StatusAsync(o, ArbeidsordreStatus.Fakturert);
        Assert.Equal((2, 0), (await Fysisk(), await Reservert()));
        Assert.Equal(2, await _lager.AntallAsync(_las.Id, _bil.Id));
    }

    [Fact]
    public async Task RegistreringIAppErAvSomStandard()
    {
        Assert.False(await _res.RegistrerIAppAsync());
        await _res.SettRegistrerIAppAsync(true);
        Assert.True(await _res.RegistrerIAppAsync());
        Assert.True(await _res.ReserverAutomatiskAsync());
    }
}
