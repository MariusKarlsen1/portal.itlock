using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class HylleTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Lager _a = new() { Navn = "Kristiansand", Type = LagerType.Hovedlager };
    private readonly Lager _b = new() { Navn = "Mandal", Type = LagerType.Hovedlager };
    private readonly Component _v1 = new() { Navn = "V1" };
    private readonly Component _v2 = new() { Navn = "V2" };

    public HylleTests()
    {
        _conn.Open();
        _db = new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_a, _b, _v1, _v2);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private string? Hylle(Component v, Lager l) => _db.VareLagerplasser.AsNoTracking().SingleOrDefault(p => p.ComponentId == v.Id && p.LagerId == l.Id)?.Hylle;

    [Fact]
    public async Task Hylla_gjelder_bare_lageret_den_er_satt_paa_og_kan_angres()
    {
        var svc = new LagerService(_db);
        await svc.SettHyllerAsync(_a.Id, new Dictionary<int, string?> { [_v1.Id] = " a-02 " });
        await svc.SettHyllerAsync(_b.Id, new Dictionary<int, string?> { [_v1.Id] = "C-1" });
        Assert.Equal(("A-02", "C-1"), (Hylle(_v1, _a), Hylle(_v1, _b)));

        var (_, gamle) = await svc.SettHyllerAsync(_a.Id, new Dictionary<int, string?> { [_v1.Id] = "G-1", [_v2.Id] = "G-1" });
        Assert.Equal(("G-1", "G-1", "C-1"), (Hylle(_v1, _a), Hylle(_v2, _a), Hylle(_v1, _b)));

        await svc.SettHyllerAsync(_a.Id, gamle);
        Assert.Equal(("A-02", null), (Hylle(_v1, _a), Hylle(_v2, _a)));
    }

    [Fact]
    public async Task Tom_hylle_beholder_fast_antall_og_lager_ikke_tomme_rader()
    {
        _db.VareLagerplasser.Add(new VareLagerplass { ComponentId = _v1.Id, LagerId = _a.Id, Hylle = "A-1", Minimum = 4 });
        await _db.SaveChangesAsync();
        await new LagerService(_db).SettHyllerAsync(_a.Id, new Dictionary<int, string?> { [_v1.Id] = "  ", [_v2.Id] = "" });
        var rad = await _db.VareLagerplasser.AsNoTracking().SingleAsync();
        Assert.Equal((null, 4), (rad.Hylle, rad.Minimum));
    }
}
