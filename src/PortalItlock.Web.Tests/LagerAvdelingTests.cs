using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Flere hovedlagre er flere avdelinger, med hvert sitt minimum og hver sine bestillingsforslag.
public class LagerAvdelingTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly LagerService _lager;
    private readonly Component _las = new() { Navn = "Låskasse", ILagerstyring = true };
    private readonly Lager _en = new() { Navn = "Kristiansand", Type = LagerType.Hovedlager };
    private readonly Lager _to = new() { Navn = "Mandal", Type = LagerType.Hovedlager };
    private readonly Lager _bil = new() { Navn = "Bil 1", Type = LagerType.Bil };

    public LagerAvdelingTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_las, _en);
        _db.SaveChanges();
        _lager = new LagerService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private InnkjopService Innkjop => new(_db, _lager, new ReservasjonService(_db, _lager), null!, null!, null!);
    private Task InnAsync(Lager l, int antall) => _lager.RegistrerAsync(_las.Id, l.Id, antall, LagerBevegelseType.Tilgang, null, null, "Test");

    private async Task ToAvdelingerAsync()
    {
        _db.Add(_to);
        await _db.SaveChangesAsync();
        _bil.AvdelingId = _to.Id;
        _db.Add(_bil);
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task EttLager_BrukerMinimumPaaVarenOgFyllerOppTilValgtAntall()
    {
        await InnAsync(_en, 3);
        await _lager.SettMinimumAsync(_las.Id, _en.Id, 5, null);
        Assert.Equal(5, _las.Minimumsbeholdning);
        Assert.Equal(7, (await Innkjop.ForslagAsync()).Single().Antall);

        await _lager.SettMinimumAsync(_las.Id, _en.Id, 5, 20);
        var f = (await Innkjop.ForslagAsync()).Single();
        Assert.Equal(17, f.Antall);
        Assert.Null(f.LagerId);
    }

    [Fact]
    public async Task BilerHorerTilSinAvdelingEllersDenForste()
    {
        await ToAvdelingerAsync();
        var uten = new Lager { Navn = "Bil 2", Type = LagerType.Bil };
        _db.Add(uten);
        await _db.SaveChangesAsync();
        var a = LagerService.Avdelinger(await _db.Lagre.ToListAsync());
        Assert.Equal(_to.Id, a[_bil.Id]);
        Assert.Equal(_en.Id, a[uten.Id]);
        Assert.Equal(_to.Id, a[_to.Id]);
    }

    [Fact]
    public async Task ToAvdelinger_FaarHvertSittForslag()
    {
        await _lager.SettMinimumAsync(_las.Id, _en.Id, 4, null);
        await ToAvdelingerAsync();
        await InnAsync(_en, 10);
        await InnAsync(_bil, 1);
        // Det gamle minimumet følger den første avdelingen, og summen står på varen.
        await _lager.SettMinimumAsync(_las.Id, _to.Id, 3, 8);
        Assert.Equal(7, _las.Minimumsbeholdning);
        Assert.Equal(4, (await _db.VareLagerplasser.SingleAsync(p => p.LagerId == _en.Id)).Minimum);

        // Kristiansand har nok. Mandal har én i bilen og fylles opp til åtte.
        var f = (await Innkjop.ForslagAsync()).Single();
        Assert.Equal((_to.Id, 7), (f.LagerId, f.Antall));

        // Bestilt til Mandal teller bare der.
        var o = await Innkjop.OpprettAsync(null, "Grossist", "Test", [(_las.Id, 7)], lagerId: _to.Id);
        Assert.Equal(_to.Id, o.LagerId);
        Assert.Empty(await Innkjop.ForslagAsync());
        await _lager.RegistrerAsync(_las.Id, _en.Id, -8, LagerBevegelseType.Uttak, null, null, "Test");
        f = (await Innkjop.ForslagAsync()).Single();
        Assert.Equal((_en.Id, 6), (f.LagerId, f.Antall));
    }

    [Fact]
    public async Task Bruk_TellerUttakSisteAarOgForsteGangVarenKom()
    {
        await InnAsync(_en, 10);
        await _lager.RegistrerAsync(_las.Id, _en.Id, -3, LagerBevegelseType.Uttak, null, null, "Test");
        await _lager.RegistrerAsync(_las.Id, _en.Id, -2, LagerBevegelseType.Uttak, null, null, "Test");
        var b = (await _lager.BrukAsync())[(_las.Id, _en.Id)];
        Assert.Equal(5, b.Siste12);
        Assert.NotNull(b.Sist);
        Assert.True(b.Forst <= b.Sist);

        await _db.LagerBevegelser.Where(x => x.Antall < 0).ExecuteUpdateAsync(u => u.SetProperty(x => x.Tidspunkt, DateTime.Today.AddYears(-2)));
        b = (await _lager.BrukAsync())[(_las.Id, _en.Id)];
        Assert.Equal(0, b.Siste12);
        Assert.Equal(DateTime.Today.AddYears(-2), b.Sist);
    }
}
