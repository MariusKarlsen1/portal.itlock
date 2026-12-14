using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Plukk på arbeidsordren telles på prosjektets plukkliste, og det som er bestilt
// til prosjektet bestilles ikke på nytt.
public class PlukkBestillingTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Prosjekt _prosjekt = new() { Navn = "Testbygget" };
    private readonly Component _las = new() { Navn = "Låskasse 565" };
    private readonly Component _sylinder = new() { Navn = "Sylinder" };
    private readonly Lager _hoved = new() { Navn = "Hovedlager", Type = LagerType.Hovedlager };

    public PlukkBestillingTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.AddRange(_prosjekt, _las, _sylinder, _hoved);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    private PlukkBestilling Svc() => new(_db, null!, new ReservasjonService(_db, new LagerService(_db)));

    [Fact]
    public async Task PlukkPaOrdrenTellesPaProsjektet()
    {
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _las.Id, 8);
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _las.Id, -3);
        await PlukkBestilling.EndrePlukketAsync(_db, _prosjekt.Id, _sylinder.Id, -2);
        Assert.Equal(5, (await _db.PlukklisteLinjer.SingleAsync(l => l.ComponentId == _las.Id)).AntallPlukket);
        Assert.False(await _db.PlukklisteLinjer.AnyAsync(l => l.ComponentId == _sylinder.Id));
        await PlukkBestilling.EndrePlukketAsync(_db, null, _las.Id, 4);
        Assert.Equal(5, (await _db.PlukklisteLinjer.SingleAsync(l => l.ComponentId == _las.Id)).AntallPlukket);
    }

    [Theory]
    [InlineData(true, 0, 5, 5)]
    [InlineData(false, 3, 5, 3)]
    [InlineData(false, 7, 5, 0)]
    public void PlukketAntall(bool plukket, int delvis, int antall, int forventet) =>
        Assert.Equal(forventet, PlukkBestilling.Plukket(plukket, antall, delvis));

    [Fact]
    public async Task BestiltTilProsjektetBestillesIkkePaNytt()
    {
        var io = new Innkjopsordre { Nummer = 1188, LeverandorNavn = "Testgrossisten AS", LagerId = _hoved.Id, ProsjektId = _prosjekt.Id, Status = InnkjopStatus.Sendt };
        io.Linjer.Add(new InnkjopsordreLinje { ComponentId = _las.Id, Navn = "Låskasse 565", Antall = 4 });
        var annet = new Innkjopsordre { Nummer = 1189, LeverandorNavn = "Testgrossisten AS", LagerId = _hoved.Id, Status = InnkjopStatus.Sendt };
        annet.Linjer.Add(new InnkjopsordreLinje { ComponentId = _sylinder.Id, Navn = "Sylinder", Antall = 10 });
        _db.AddRange(io, annet);
        await _db.SaveChangesAsync();

        var svc = Svc();
        var bestilt = await svc.BestiltAsync(_prosjekt.Id);
        Assert.Equal(4, bestilt[_las.Id].Antall);
        Assert.Equal("IO-1188", bestilt[_las.Id].Nummer);
        Assert.False(bestilt.ContainsKey(_sylinder.Id));

        var mangler = await svc.ManglerAsync(_prosjekt.Id, null, new Dictionary<int, int> { [_las.Id] = 6, [_sylinder.Id] = 2 });
        Assert.Equal(2, mangler[_las.Id]);
        Assert.Equal(2, mangler[_sylinder.Id]);
    }

    [Fact]
    public async Task LagerDekkerFoerBestilling()
    {
        _db.LagerBevegelser.Add(new LagerBevegelse { LagerId = _hoved.Id, ComponentId = _sylinder.Id, Antall = 5 });
        await _db.SaveChangesAsync();
        var mangler = await Svc().ManglerAsync(_prosjekt.Id, null, new Dictionary<int, int> { [_sylinder.Id] = 7 });
        Assert.Equal(2, mangler[_sylinder.Id]);
    }
}
