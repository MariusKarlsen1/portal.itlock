using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Varevinduet på lageret og «Sett alle varer til 0».
public class LagerNullstillTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly LagerService _svc;
    private readonly int _a, _b, _hoved, _bil;

    public LagerNullstillTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _svc = new LagerService(_db);
        var type = new ComponentType { Navn = "Testtype" };
        var a = new Component { Navn = "Vare A", Type = type, PrisNetto = 100, ILagerstyring = true };
        var b = new Component { Navn = "Vare B", Type = type, ILagerstyring = true };
        var hoved = new Lager { Navn = "Hovedlager", Type = LagerType.Hovedlager };
        var bil = new Lager { Navn = "Bil 1", Type = LagerType.Bil };
        _db.AddRange(a, b, hoved, bil);
        _db.SaveChanges();
        (_a, _b, _hoved, _bil) = (a.Id, b.Id, hoved.Id, bil.Id);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private async Task FyllAsync()
    {
        await _svc.RegistrerAsync(_a, _hoved, 12, LagerBevegelseType.Tilgang, null, null, "Test");
        await _svc.RegistrerAsync(_a, _bil, 2, LagerBevegelseType.Tilgang, null, null, "Test");
        await _svc.RegistrerAsync(_b, _hoved, -3, LagerBevegelseType.Uttak, null, null, "Test");
    }

    private int Lagerantall(int id) => _db.Components.AsNoTracking().First(c => c.Id == id).Lagerantall;

    [Fact]
    public async Task Setter_hovedlageret_til_null_og_kan_angre()
    {
        await FyllAsync();
        var fjernet = await _svc.NullstillAsync([_hoved], null, "Test");

        Assert.Equal(0, await _svc.AntallAsync(_a, _hoved));
        Assert.Equal(0, await _svc.AntallAsync(_b, _hoved));
        Assert.Equal(2, await _svc.AntallAsync(_a, _bil));
        Assert.Equal(2, Lagerantall(_a));
        Assert.Equal(0, Lagerantall(_b));
        Assert.Equal(5, _db.LagerBevegelser.Count()); // historikken er beholdt

        await _svc.AngreNullstillingAsync(fjernet, null, "Test");
        Assert.Equal(12, await _svc.AntallAsync(_a, _hoved));
        Assert.Equal(-3, await _svc.AntallAsync(_b, _hoved));
        Assert.Equal(14, Lagerantall(_a));
    }

    [Fact]
    public async Task Kan_ta_med_bilene()
    {
        await FyllAsync();
        await _svc.NullstillAsync([_hoved, _bil], null, "Test");
        Assert.Equal(0, await _svc.AntallAsync(_a, _bil));
        Assert.Equal(0, Lagerantall(_a));
    }

    [Fact]
    public async Task Nullstiller_ikke_mens_en_telling_pagar()
    {
        await FyllAsync();
        _db.Varetellinger.Add(new Varetelling { LagerId = _hoved, Status = VaretellingStatus.Pagar });
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _svc.NullstillAsync([_hoved], null, "Test"));
        Assert.Equal(12, await _svc.AntallAsync(_a, _hoved));
    }

    [Fact]
    public async Task Riktig_antall_fores_som_korrigering()
    {
        await FyllAsync();
        await _svc.SettAntallAsync(_b, _hoved, 7, null, "Test");
        Assert.Equal(7, await _svc.AntallAsync(_b, _hoved));
        var siste = _db.LagerBevegelser.OrderBy(b => b.Id).Last();
        Assert.Equal(LagerBevegelseType.Korrigering, siste.Type);
        Assert.Equal(10, siste.Antall);
    }
}
