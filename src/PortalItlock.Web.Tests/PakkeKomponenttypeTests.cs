using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Komponenttypen som er valgt på en vare i dørpakken, lagres og følger med til døren.
public class PakkeKomponenttypeTests : IDisposable
{
    private readonly SqliteConnection _cn = new("Data Source=:memory:");
    public PakkeKomponenttypeTests() => _cn.Open();
    public void Dispose() => _cn.Dispose();

    private ApplicationDbContext Db() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_cn).Options);

    private async Task<(int Pakke, int Dor, int L1, int L2, int L3)> LagAsync(bool valgtIPakke, int? paDoren = null)
    {
        await using var db = Db();
        await db.Database.EnsureCreatedAsync();
        ComponentType l1 = new() { Navn = "T-kasse 1" }, l2 = new() { Navn = "T-kasse 2" }, l3 = new() { Navn = "T-kasse 3" };
        db.AddRange(l1, l2, l3);
        await db.SaveChangesAsync();
        var lk = new Component { Navn = "LK411", Type = l1, AndreTyper = [l2.Id, l3.Id] };
        var pakke = new Package { Navn = "P", Komponenter = [new PackageComponent { Component = lk, Antall = 1, ComponentTypeId = valgtIPakke ? l2.Id : null }] };
        var dor = new Dor { Dornummer = "D1", Prosjekt = new Prosjekt { Navn = "X" } };
        if (paDoren is not null)
        {
            dor.Komponenter.Add(new DorKomponent { Component = lk, Antall = 1, ComponentTypeId = l3.Id });
        }
        db.AddRange(pakke, dor);
        await db.SaveChangesAsync();
        return (pakke.Id, dor.Id, l1.Id, l2.Id, l3.Id);
    }

    private async Task<string?> BrukAsync(int pakkeId, int dorId)
    {
        await using (var db = Db())
        {
            var pakke = await db.Packages.Include(p => p.Komponenter).ThenInclude(k => k.Component).Include(p => p.DorFunksjoner).SingleAsync(p => p.Id == pakkeId);
            var dor = await db.Dorer.Include(d => d.Komponenter).ThenInclude(k => k.Component).Include(d => d.Funksjoner).SingleAsync(d => d.Id == dorId);
            DorPakkeService.Bruk(db, dor, pakke, []);
            await db.SaveChangesAsync();
        }
        await using var sjekk = Db();
        return (await sjekk.DorKomponenter.Include(k => k.Component).ThenInclude(c => c!.Type).SingleAsync(k => k.DorId == dorId)).Type?.Navn;
    }

    [Fact]
    public async Task Valgt_type_i_pakken_folger_med_til_ny_vare_paa_doren()
    {
        var x = await LagAsync(true);
        Assert.Equal("T-kasse 2", await BrukAsync(x.Pakke, x.Dor));
    }

    [Fact]
    public async Task Valgt_type_i_pakken_oppdaterer_vare_som_alt_staar_paa_doren()
    {
        var x = await LagAsync(true, 1);
        Assert.Equal("T-kasse 2", await BrukAsync(x.Pakke, x.Dor));
    }

    [Fact]
    public async Task Vanlig_type_i_pakken_endrer_ikke_valget_paa_doren()
    {
        var x = await LagAsync(false, 1);
        Assert.Equal("T-kasse 3", await BrukAsync(x.Pakke, x.Dor));
    }

    [Fact]
    public async Task Slettes_typen_gaar_pakken_tilbake_til_varens_vanlige_type()
    {
        var x = await LagAsync(true);
        await using (var db = Db())
        {
            await db.ComponentTypes.Where(t => t.Id == x.L2).ExecuteDeleteAsync();
        }
        await using var sjekk = Db();
        var pk = await sjekk.PackageComponents.Include(k => k.Component).ThenInclude(c => c!.Type).SingleAsync(k => k.PackageId == x.Pakke);
        Assert.Null(pk.ComponentTypeId);
        Assert.Equal("T-kasse 1", pk.Type?.Navn);
    }
}
