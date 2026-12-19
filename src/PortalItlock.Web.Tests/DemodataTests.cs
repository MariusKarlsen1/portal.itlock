using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Demodata fyller en organisasjon med kunder, tilbud, ordre og lager, og kan slettes igjen
// uten å røre det som fantes fra før.
public class DemodataTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;

    public DemodataTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        var type = new ComponentType { Navn = "Låskasse" };
        for (var i = 1; i <= 40; i++)
        {
            _db.Components.Add(new Component { Navn = $"Testvare {i}", Type = type, PrisNetto = 100 + i * 10, PrisVeiledende = 200 + i * 15, Produktkode = $"T{i}" });
        }
        _db.Kunder.Add(new Kunde { Navn = "Ekte kunde AS" });
        _db.Brukere.Add(new Bruker { Navn = "Admin", Epost = "admin@test.invalid", Rolle = BrukerRolle.Admin });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task FyllerOgSletterDemodata()
    {
        var svc = new DemodataService(_db);
        var r = await svc.FyllAsync();

        Assert.Equal(16, r.Kunder);
        Assert.True(r.Tilbud >= 20);
        Assert.Equal(30, r.Arbeidsordre);
        Assert.True(r.Timer > 0);
        Assert.Equal(5, r.Bestillinger);
        Assert.True(await svc.HarDemodataAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(svc.FyllAsync);

        // Alle statuser er representert.
        foreach (var s in Enum.GetValues<EndringsmeldingStatus>())
        {
            Assert.True(await _db.Tilbud.AnyAsync(t => t.Status == s), $"Mangler tilbud med status {s}");
        }
        foreach (var s in new[] { ArbeidsordreStatus.Ny, ArbeidsordreStatus.Planlagt, ArbeidsordreStatus.Klar, ArbeidsordreStatus.Pagaende, ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert })
        {
            Assert.True(await _db.Arbeidsordre.AnyAsync(o => o.Status == s), $"Mangler ordre med status {s}");
        }
        Assert.True(await _db.Dorer.CountAsync() > 50);
        Assert.Equal(3, await _db.ProsjektTilbudKunder.CountAsync());
        Assert.True(await _db.MontorKjop.AnyAsync(m => m.Status == MontorKjopStatus.Venter));
        Assert.True(await _db.LagerBevegelser.AnyAsync());
        Assert.All(await _db.Kunder.Where(k => k.Notater == DemodataService.Merke).ToListAsync(), k =>
        {
            Assert.EndsWith(".invalid", k.Epost);
            Assert.False(k.TripletexMaSendes);
        });
        Assert.False(await _db.Arbeidsordre.AnyAsync(o => o.TripletexOrdreId != null || o.PowerOfficeOrdreId != null));
        Assert.True(await _db.Arbeidsordre.AnyAsync(o => o.Nummer != null && o.TilbudId != null));

        await svc.SlettAsync();
        Assert.False(await svc.HarDemodataAsync());
        Assert.Equal(1, await _db.Kunder.CountAsync());
        Assert.Equal(0, await _db.Prosjekter.CountAsync());
        Assert.Equal(0, await _db.Tilbud.CountAsync());
        Assert.Equal(0, await _db.Arbeidsordre.CountAsync());
        Assert.Equal(0, await _db.Dorer.CountAsync());
        Assert.Equal(0, await _db.Innkjopsordrer.CountAsync());
        Assert.Equal(0, await _db.LagerBevegelser.CountAsync());
        Assert.Equal(1, await _db.Brukere.CountAsync());
        Assert.Equal(40, await _db.Components.CountAsync());
        Assert.All(await _db.Components.ToListAsync(), c => Assert.Equal(0, c.Lagerantall));

        // Kan fylles på nytt etter sletting.
        var igjen = await svc.FyllAsync();
        Assert.Equal(30, igjen.Arbeidsordre);
    }
}
