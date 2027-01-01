using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// E-post skrudd av for én organisasjon. Oppsett og HttpClient er null, så testen
// stopper med NullReferenceException idet tjenesten prøver å gå videre med å sende.
public sealed class EpostAvTests : IDisposable
{
    private sealed class Org(Tenant? t) : ITenantContext
    {
        public Tenant? Current => t;
    }

    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"epostav-{Guid.NewGuid():N}.db");
    private readonly PlatformDbContext _db;
    private readonly Tenant _av = new() { Navn = "Av AS", ConnectionString = "a" };
    private readonly Tenant _pa = new() { Navn = "På AS", ConnectionString = "b" };

    public EpostAvTests()
    {
        _db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSqlite($"Data Source={_fil};Pooling=False").Options);
        _db.Database.EnsureCreated();
        _db.Tenants.AddRange(_av, _pa);
        _db.SaveChanges();
        _db.TenantInnstillinger.AddRange(new TenantInnstillinger { TenantId = _av.Id, EpostAv = true }, new TenantInnstillinger { TenantId = _pa.Id });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_fil);
    }

    private EmailService Epost(Tenant? t) => new(null!, null!, new Org(t), _db);

    [Fact]
    public async Task Av_stopper_all_epost_og_gir_riktig_tekst()
    {
        var e = Epost(_av);
        Assert.False(await e.SendAsync("kari@kunde.invalid", "Emne", "Tekst"));
        Assert.True(e.Stoppet);
        Assert.Equal(EmailService.AvTekst, e.Feil("Annet"));

        // Bakgrunnsjobber oppgir organisasjonen selv.
        var bakgrunn = Epost(_pa);
        Assert.False(await bakgrunn.SendAsync("kari@kunde.invalid", "Emne", "Tekst", fraOrganisasjonId: _av.Id));
        Assert.True(bakgrunn.Stoppet);
    }

    [Fact]
    public async Task Andre_organisasjoner_og_glemt_passord_sendes_som_foer()
    {
        var pa = Epost(_pa);
        await Assert.ThrowsAsync<NullReferenceException>(() => pa.SendAsync("kari@kunde.invalid", "Emne", "Tekst"));
        Assert.Equal("Annet", pa.Feil("Annet"));
        var av = Epost(_av);
        await Assert.ThrowsAsync<NullReferenceException>(() => av.SendAlltidAsync("kari@kunde.invalid", "Emne", "Tekst"));
        Assert.False(await av.SendAsync("kari@kunde.invalid", "Emne", "Tekst"));
    }
}
