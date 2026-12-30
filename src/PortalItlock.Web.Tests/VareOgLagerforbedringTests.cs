using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class VareOgLagerforbedringTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly ComponentType _laas1 = new() { Navn = "Låskasse 1" };
    private readonly ComponentType _laas2 = new() { Navn = "Låskasse 2" };
    private readonly Component _lk;

    public VareOgLagerforbedringTests()
    {
        _conn.Open();
        _db = Ny();
        _db.Database.EnsureCreated();
        _db.ComponentTypes.AddRange(_laas1, _laas2);
        _lk = new Component { Navn = "LK411", Type = _laas1, Produktkode = "LK411", Gtin = "0123456789012", Aktiv = true };
        _db.Components.Add(_lk);
        _db.SaveChanges();
    }

    private ApplicationDbContext Ny() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task Typen_som_er_valgt_paa_doren_gjelder_foran_varens()
    {
        var p = new Prosjekt { Navn = "Test" };
        var dor = new Dor { Dornummer = "D1", Prosjekt = p };
        dor.Komponenter.Add(new DorKomponent { Component = _lk, ComponentTypeId = _laas2.Id });
        _db.Dorer.Add(dor);
        await _db.SaveChangesAsync();

        await using var db = Ny();
        var lest = await db.Dorer.AsNoTracking().Include(d => d.Komponenter).ThenInclude(k => k.Component).ThenInclude(c => c!.Type).SingleAsync();
        Assert.Equal("Låskasse 2", lest.Komponenter[0].Type!.Navn);
        Assert.Equal("Låskasse 1", lest.Komponenter[0].Component!.Type!.Navn);

        var vare = ProsjektRevisjonService.Fra(lest).Varer.Single();
        Assert.Equal(("Låskasse 2", (int?)_laas2.Id), (vare.Type, vare.TypeId));

        // Slettes typen, går døren tilbake til varens vanlige type.
        await db.ComponentTypes.Where(t => t.Id == _laas2.Id).ExecuteDeleteAsync();
        var etter = await db.DorKomponenter.AsNoTracking().Include(k => k.Component).ThenInclude(c => c!.Type).SingleAsync();
        Assert.Equal("Låskasse 1", etter.Type!.Navn);
    }

    [Theory]
    [InlineData("Step plan stolpe for ST40/90", "ST4002-15", null, "ST4002-15")]
    [InlineData("Plan stolpe", "ST4002-15", null, "ST4002-15")]
    [InlineData("Step plan stolpe for ST40/90", null, null, "Step plan stolpe for ST40/90")]
    [InlineData("Step 110 Sol. Lås 12-24 V", "ST110", null, "Step 110 Sol. Lås 12-24 V")]
    [InlineData("Assa stolpe 1487", "448701", null, "Assa stolpe 1487")]
    [InlineData("Step plan stolpe for ST40/90", "ST4002-15", " Stolpe venstre ", "Stolpe venstre")]
    public void Beslagslistenavn(string navn, string? kode, string? eget, string ventet) =>
        Assert.Equal(ventet, new Component { Navn = navn, Produktkode = kode, Beslagslistenavn = eget }.NavnPaaBeslagsliste);

    [Theory]
    [InlineData("0123456789012")]
    [InlineData("123456789012")]
    [InlineData("00123456789012")]
    [InlineData("lk411")]
    public async Task Strekkode_finnes_uansett_nuller_foran(string kode) => Assert.Equal(_lk.Id, (await Strekkoder.FinnAsync(_db, kode))?.Id);

    [Fact]
    public async Task Ukjent_strekkode_kobles_uten_aa_overskrive()
    {
        var ny = new Component { Navn = "Uten strekkode", Aktiv = true };
        _db.Components.Add(ny);
        await _db.SaveChangesAsync();

        Assert.NotNull(await Strekkoder.KobleAsync(_db, _lk.Id, "7350030249317"));
        Assert.NotNull(await Strekkoder.KobleAsync(_db, ny.Id, "123456789012"));
        Assert.Null(await Strekkoder.KobleAsync(_db, ny.Id, "7350030249317"));
        Assert.Equal(ny.Id, (await Strekkoder.FinnAsync(_db, "7350030249317"))!.Id);
        Assert.Equal("0123456789012", (await _db.Components.AsNoTracking().SingleAsync(c => c.Id == _lk.Id)).Gtin);
    }

    [Fact]
    public async Task Hylle_per_lager()
    {
        var krs = new Lager { Navn = "Kristiansand", Type = LagerType.Hovedlager };
        _db.Lagre.Add(krs);
        await _db.SaveChangesAsync();
        await Lagerhyller.SettAsync(_db, _lk.Id, krs.Id, " a-03 ");
        await _db.SaveChangesAsync();
        Assert.Equal("A-03", (await Lagerhyller.TekstAsync(_db, [_lk.Id]))[_lk.Id]);

        var mandal = new Lager { Navn = "Mandal", Type = LagerType.Hovedlager };
        _db.Lagre.Add(mandal);
        await _db.SaveChangesAsync();
        await Lagerhyller.SettAsync(_db, _lk.Id, mandal.Id, "B-12");
        await _db.SaveChangesAsync();
        Assert.Equal("Kristiansand A-03 · Mandal B-12", (await Lagerhyller.TekstAsync(_db, [_lk.Id]))[_lk.Id]);
    }

    [Fact]
    public void Byggetrinn_flyttes_begge_veier()
    {
        List<ProsjektByggetrinn> b = [.. "ABCD".Select((c, i) => new ProsjektByggetrinn { Navn = c.ToString(), Rekkefolge = i })];
        string Rekke() => string.Concat(b.OrderBy(x => x.Rekkefolge).Select(x => x.Navn));

        Assert.True(ByggetrinnRekkefolge.FlyttTil(b, "A", "B"));
        Assert.Equal("BACD", Rekke());
        Assert.True(ByggetrinnRekkefolge.FlyttTil(b, "B", "D"));
        Assert.Equal("ACDB", Rekke());
        Assert.True(ByggetrinnRekkefolge.FlyttTil(b, "B", "A"));
        Assert.Equal("BACD", Rekke());
        Assert.True(ByggetrinnRekkefolge.Flytt(b, "C", -1));
        Assert.Equal("BCAD", Rekke());
        Assert.False(ByggetrinnRekkefolge.Flytt(b, "B", -1));
        Assert.False(ByggetrinnRekkefolge.Flytt(b, "D", 1));
    }

    [Fact]
    public async Task Masseoppdatering_endrer_bare_det_som_er_valgt()
    {
        var annen = new Component { Navn = "Annen", Aktiv = true };
        _db.Components.Add(annen);
        await _db.SaveChangesAsync();

        Assert.Equal(0, await Masseoppdatering.UtforAsync(_db, [_lk.Id], new Masseendring()));
        Assert.Equal(1, await Masseoppdatering.UtforAsync(_db, [_lk.Id], new Masseendring { Lagervare = true, Status = "komplett", EkstraTypeIder = [_laas2.Id] }));

        await using var db = Ny();
        var c = await db.Components.SingleAsync(x => x.Id == _lk.Id);
        Assert.True(c is { ILagerstyring: true, IkkePaLager: false, ErKomplett: true, TrengerDobbelsjekk: false, Aktiv: true });
        Assert.Equal([_laas2.Id], c.AndreTyper);
        Assert.Equal(_laas1.Id, c.ComponentTypeId);
        Assert.False((await db.Components.SingleAsync(x => x.Id == annen.Id)).ErKomplett);
    }

    [Fact]
    public void Masseoppdatering_legger_til_flere_typer_uten_dubletter()
    {
        var c = new Component { Navn = "LK411", ComponentTypeId = 1, AndreTyper = [2, 9] };
        Masseoppdatering.Endre(c, new Masseendring { EkstraTypeIder = [1, 2, 3, 4] });
        Assert.Equal([2, 9, 3, 4], c.AndreTyper);

        Masseoppdatering.Endre(c, new Masseendring { Aktiv = true });
        Assert.Equal([2, 9, 3, 4], c.AndreTyper);
    }

    [Fact]
    public async Task Lagerkortet_paa_organisasjonen_viser_lagre_og_foreslaar_avdelinger()
    {
        var fil = Path.Combine(Path.GetTempPath(), $"lagerkort-{Guid.NewGuid():N}.db");
        var kobling = $"Data Source={fil};Pooling=False";
        try
        {
            await using (var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(kobling).Options))
            {
                await db.Database.EnsureCreatedAsync();
                db.Lagre.Add(new Lager { Navn = "Kristiansand", Type = LagerType.Hovedlager });
                db.Avdelinger.AddRange(new Avdeling { Navn = "Kristiansand" }, new Avdeling { Navn = "Mandal" });
                await db.SaveChangesAsync();
            }
            await using var tjenester = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var tegner = new Microsoft.AspNetCore.Components.Web.HtmlRenderer(tjenester, tjenester.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>());
            var html = await tegner.Dispatcher.InvokeAsync(async () => System.Net.WebUtility.HtmlDecode((await tegner.RenderComponentAsync<PortalItlock.Web.Components.PlattformLagrePanel>(
                Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["Tenant"] = new Tenant { Navn = "Test", ConnectionString = kobling } }))).ToHtmlString()));
            Assert.Contains("value=\"Kristiansand\"", html);
            Assert.Contains("Lag lager for avdelingen Mandal", html);
            Assert.DoesNotContain("avdelingen Kristiansand", html);
        }
        finally
        {
            File.Delete(fil);
        }
    }
}
