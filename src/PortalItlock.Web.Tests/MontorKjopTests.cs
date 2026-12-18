using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// «Kjøpt selv»: kjøpet føres på arbeidsordren først når det er godkjent,
// og påvirker ikke lagerbeholdningen.
public class MontorKjopTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Arbeidsordre _ao = new() { Tittel = "Bytte låskasse" };
    private readonly Component _las = new() { Navn = "Låskasse 565", PrisVeiledende = 900m };

    public MontorKjopTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_ao, _las);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task GodkjentKjopForesPaOrdrenUtenALaageBevegelse()
    {
        var svc = new MontorKjopService(_db);
        var kjop = await svc.RegistrerAsync(_ao.Id, _las.Id, "", 2, 400m, "Testgrossisten", null, null, "Ola Nordmann");
        Assert.False(await _db.ArbeidsordreVarer.AnyAsync());

        Assert.Equal(1, await svc.GodkjennAsync(kjop.Id, "Kari Nordmann"));
        var vare = await _db.ArbeidsordreVarer.SingleAsync();
        Assert.Equal(2, vare.Antall);
        Assert.Equal(400m, vare.Kostpris);
        Assert.Equal(900m, vare.Utpris);
        Assert.True(vare.Plukket);
        Assert.Null(vare.FraLagerId);
        Assert.False(await _db.LagerBevegelser.AnyAsync());

        // Et godkjent kjøp kan ikke godkjennes to ganger.
        Assert.Equal(0, await svc.GodkjennAsync(kjop.Id, "Kari Nordmann"));
        Assert.Equal(1, await _db.ArbeidsordreVarer.CountAsync());
    }

    [Fact]
    public async Task AvvistKjopForesIkkePaOrdren()
    {
        var svc = new MontorKjopService(_db);
        var kjop = await svc.RegistrerAsync(_ao.Id, null, "Skruer", 1, 50m, null, null, null, "Ola Nordmann");
        await svc.AvvisAsync(kjop.Id, "Kari Nordmann");
        Assert.Equal(0, await svc.GodkjennAsync(kjop.Id, "Kari Nordmann"));
        Assert.False(await _db.ArbeidsordreVarer.AnyAsync());
        Assert.Equal(MontorKjopStatus.Avvist, (await _db.MontorKjop.SingleAsync()).Status);
    }
}
