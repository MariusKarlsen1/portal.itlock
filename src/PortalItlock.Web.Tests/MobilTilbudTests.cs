using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public sealed class MobilTilbudTests : IDisposable
{
    private readonly SqliteConnection _k = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;

    public MobilTilbudTests()
    {
        _k.Open();
        _db = new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_k).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _k.Dispose();
    }

    [Fact]
    public async Task Ny_kunde_gir_serviceoppdrag_som_pa_pc()
    {
        var t = await MobilTilbud.OpprettAsync(_db, "  Ny lås ", null, new(" Kari ", " ", "99", KundeType.Privatperson), "Gata 1", null, false, null);
        _db.ChangeTracker.Clear();
        var l = await _db.Tilbud.Include(x => x.Hendelser).Include(x => x.Prosjekt!.Kunde).SingleAsync(x => x.Id == t.Id);
        Assert.Equal(("Ny lås", TilbudType.Tilbud, TilbudPrisType.Veiledende, "Kari"), (l.Tittel, l.Type, l.PrisType, l.ForKunde!.Navn));
        Assert.Equal((ProsjektStatus.Serviceavtale, true, "Gata 1"), (l.Prosjekt!.Status!.Value, l.Prosjekt.ErServiceoppdrag, l.Prosjekt.Adresse));
        Assert.Null(l.ForKunde.Epost);
        Assert.Single(l.Hendelser);
    }

    [Fact]
    public async Task Opsjoner_pa_prosjekt_far_prisene_fra_hovedtilbudet()
    {
        var p = new Prosjekt { Navn = "Skolen", Kunde = new Kunde { Navn = "Kommunen" } };
        _db.Tilbud.Add(new Tilbud { Prosjekt = p, Tittel = "Hoved", PrisType = TilbudPrisType.Paslag, Prosentsats = 30, Timepris = 950 });
        await _db.SaveChangesAsync();
        var t = await MobilTilbud.OpprettAsync(_db, "Opsjoner", p.KundeId, null, "Skal ikke brukes", p.Id, true, null);
        Assert.Equal((p.Id, TilbudType.Opsjon, true, TilbudPrisType.Paslag, 30m, 950m), (t.ProsjektId, t.Type, t.OpsjonPerDor, t.PrisType, t.Prosentsats, t.Timepris));
        Assert.Null(p.Adresse);
        Assert.Equal(1, await _db.Prosjekter.CountAsync());
    }

    [Fact]
    public async Task Teller_bare_uleste_fra_kunden()
    {
        var t = await MobilTilbud.OpprettAsync(_db, "A", null, null, null, null, false, null);
        Foresporsel F(bool lest) => new() { Emne = "x", FraEpost = "a@b.invalid", Lest = lest };
        _db.TilbudMeldinger.AddRange(
            new TilbudMelding { TilbudId = t.Id, FraKunde = true, Foresporsel = F(false) },
            new TilbudMelding { TilbudId = t.Id, FraKunde = true, Foresporsel = F(true) },
            new TilbudMelding { TilbudId = t.Id, FraKunde = false });
        await _db.SaveChangesAsync();
        Assert.Equal(1, Assert.Single(await MobilTilbud.UlesteAsync(_db)).Value);
    }
}
