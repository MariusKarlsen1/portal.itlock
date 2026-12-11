using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Flere kunder får tilbud på samme prosjekt.
public class TilbudKunderTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly DbContextOptions<ApplicationDbContext> _opts;
    private readonly int _pid, _kundeA, _kundeB, _tilbudA, _tilbudB;

    public TilbudKunderTests()
    {
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options;
        using var db = Ny();
        db.Database.EnsureCreated();
        var a = new Kunde { Navn = "Testkunde AS" };
        var b = new Kunde { Navn = "Testbygg AS" };
        var p = new Prosjekt { Navn = "Testbygg", Kunde = a };
        db.AddRange(a, b, p);
        db.SaveChanges();
        var ta = new Tilbud { ProsjektId = p.Id, Tittel = "A", Status = EndringsmeldingStatus.SendtTilKunde, SendtDato = DateTime.Today, SendtSum = 100 };
        var tb = new Tilbud { ProsjektId = p.Id, Tittel = "B", KundeId = b.Id };
        db.AddRange(ta, tb);
        db.SaveChanges();
        (_pid, _kundeA, _kundeB, _tilbudA, _tilbudB) = (p.Id, a.Id, b.Id, ta.Id, tb.Id);
    }

    private ApplicationDbContext Ny() => new(_opts);
    public void Dispose() => _conn.Dispose();

    private async Task GodkjennB()
    {
        await using var db = Ny();
        var t = await db.Tilbud.Include(x => x.Prosjekt).ThenInclude(p => p!.Kunde).FirstAsync(x => x.Id == _tilbudB);
        t.Status = EndringsmeldingStatus.Godkjent;
        await TilbudKunder.GodkjentAsync(db, t, null);
        Assert.Equal("Testbygg AS", t.Prosjekt!.Kunde!.Navn);
    }

    [Fact]
    public async Task Godkjent_kunde_blir_prosjektets_og_de_andre_ikke_valgt()
    {
        await GodkjennB();
        await using var db = Ny();
        Assert.Equal(_kundeB, (await db.Prosjekter.FindAsync(_pid))!.KundeId);
        var a = await db.Tilbud.Include(t => t.Prosjekt).FirstAsync(t => t.Id == _tilbudA);
        Assert.Equal((EndringsmeldingStatus.Avslatt, true, "Ikke valgt"), (a.Status, a.IkkeValgt, a.StatusNavn));
        // Tilbudet til den første kunden skifter ikke kunde.
        Assert.Equal("Testkunde AS", a.ForKunde!.Navn);
        Assert.Contains(_tilbudA, await TilbudKunder.IkkeTellendeAsync(db));
    }

    [Fact]
    public async Task Angret_godkjenning_apner_de_andre_igjen()
    {
        await GodkjennB();
        await using var db = Ny();
        var b = await db.Tilbud.FirstAsync(t => t.Id == _tilbudB);
        b.Status = EndringsmeldingStatus.Utkast;
        await db.SaveChangesAsync();
        await TilbudKunder.GjenapneAsync(db, b, null);
        var a = await db.Tilbud.AsNoTracking().FirstAsync(t => t.Id == _tilbudA);
        Assert.Equal((EndringsmeldingStatus.SendtTilKunde, false, (DateTime?)null), (a.Status, a.IkkeValgt, a.AvslattDato));
    }

    [Fact]
    public async Task Godkjent_endringsmelding_endrer_ikke_kunden()
    {
        await using var db = Ny();
        var e = new Tilbud { ProsjektId = _pid, KundeId = _kundeB, Tittel = "Tillegg", Type = TilbudType.Endringsmelding, Status = EndringsmeldingStatus.Godkjent };
        db.Add(e);
        await db.SaveChangesAsync();
        await TilbudKunder.GodkjentAsync(db, e, null);
        Assert.Equal(_kundeA, (await db.Prosjekter.FindAsync(_pid))!.KundeId);
        Assert.False((await db.Tilbud.FindAsync(_tilbudA))!.IkkeValgt);
    }

    [Fact]
    public async Task Godkjent_med_bare_en_kunde_endrer_ingenting()
    {
        await using var db = Ny();
        db.Remove((await db.Tilbud.FindAsync(_tilbudB))!);
        var ekstra = new Tilbud { ProsjektId = _pid, Tittel = "A2" };
        db.Add(ekstra);
        var a = await db.Tilbud.FirstAsync(t => t.Id == _tilbudA);
        a.Status = EndringsmeldingStatus.Godkjent;
        await db.SaveChangesAsync();
        await TilbudKunder.GodkjentAsync(db, a, null);
        Assert.Equal(_kundeA, (await db.Prosjekter.FindAsync(_pid))!.KundeId);
        Assert.Equal(EndringsmeldingStatus.Utkast, ekstra.Status);
        Assert.Null(ekstra.KundeId);
        Assert.Empty(await TilbudKunder.IkkeTellendeAsync(db));
    }

    [Fact]
    public void Samme_jobb_teller_en_gang()
    {
        TilbudKunder.Rad R(int id, int kunde, EndringsmeldingStatus s) => new(id, 1, kunde, 10, s, false);
        var sendt = EndringsmeldingStatus.SendtTilKunde;
        // Prosjektets kunde (10) teller når begge er sendt; to tilbud til samme kunde teller begge.
        Assert.Equal([2], TilbudKunder.IkkeTellende([R(1, 10, sendt), R(2, 20, sendt), R(3, 10, sendt)]));
        // Et avslag teller ikke som tapt når en annen kunde fortsatt er med.
        Assert.Equal([1], TilbudKunder.IkkeTellende([R(1, 10, EndringsmeldingStatus.Avslatt), R(2, 20, sendt)]));
        Assert.Empty(TilbudKunder.IkkeTellende([R(1, 10, sendt), R(2, 10, sendt)]));
    }

    [Fact]
    public async Task Samme_dorer_kan_ligge_i_tilbud_til_hver_kunde()
    {
        await using var db = Ny();
        db.Dorer.AddRange(new Dor { ProsjektId = _pid, Dornummer = "101" }, new Dor { ProsjektId = _pid, Dornummer = "102" });
        await db.SaveChangesAsync();
        var dorer = await db.Dorer.Select(d => d.Id).ToListAsync();
        (await db.Tilbud.FindAsync(_tilbudA))!.EgendefinerteDorer = dorer[0].ToString();
        await db.SaveChangesAsync();
        var alle = await TilbudDorFordeling.HentTilbudAsync(db, _pid);
        var b = alle.Single(t => t.Id == _tilbudB);
        Assert.Equal(dorer.ToHashSet(), TilbudDorFordeling.Effektive(b, alle, dorer));
        Assert.Empty(TilbudDorFordeling.Opptatt(b, alle, dorer));
        // Et tilbud til samme kunde deler dørene som før.
        var a2 = new TilbudDorFordeling.TilbudInfo(99, EndringsmeldingStatus.Utkast, null, _kundeA);
        Assert.Equal([dorer[1]], TilbudDorFordeling.Effektive(a2, [.. alle, a2], dorer));
    }
}
