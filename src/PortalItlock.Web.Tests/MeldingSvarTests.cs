using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

/// Samtaler og svar på Meldinger. Ingenting sendes: e-posttjenesten noterer bare.
public sealed class MeldingSvarTests : IDisposable
{
    private sealed class FalskEpost() : EmailService(null!, null!, null!, null!)
    {
        public bool Virker = true;
        public List<(string Til, string Emne, string Html, int Vedlegg)> Sendt = [];
        public override Task<bool> SendAsync(string til, string emne, string html, IEnumerable<(string Filnavn, byte[] Data)>? vedlegg = null, string? svarTil = null, int? fraOrganisasjonId = null, string? fraPerson = null)
        {
            if (Virker)
            {
                Sendt.Add((til, emne, html, vedlegg?.Count() ?? 0));
            }
            return Task.FromResult(Virker);
        }
    }

    private const string Url = "https://test.invalid/";
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"meldingsvar-{Guid.NewGuid():N}.db");
    private readonly ApplicationDbContext _db;
    private readonly FalskEpost _epost = new();
    private readonly MeldingSvarService _s;

    public MeldingSvarTests()
    {
        _db = new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options);
        _db.Database.EnsureCreated();
        _s = new(_db, _epost, new FastTenantContext(new Tenant { Id = 7, Navn = "Testfirma AS", ConnectionString = "" }), NullLogger<MeldingSvarService>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_fil);
    }

    private async Task<Foresporsel> Ny(string epost, int? drift = null)
    {
        var f = new Foresporsel { FraEpost = epost, Emne = "Re: Ny <lås>", Innhold = "Hei", DriftsmeldingId = drift };
        _db.Foresporsler.Add(f);
        await _db.SaveChangesAsync();
        return f;
    }

    [Fact]
    public void Svar_samles_i_samme_samtale_og_nye_henvendelser_staar_for_seg()
    {
        static Foresporsel F(int id, string fra, string emne, int? tilbud = null, ForesporselKanal kanal = ForesporselKanal.Epost) =>
            new() { Id = id, FraEpost = fra, Emne = emne, TilbudId = tilbud, TilbudUtsendingId = tilbud, Kanal = kanal, MottattDato = new DateTime(2026, 1, 1).AddDays(id) };
        var s = MeldingSvarService.Samtaler([
            F(1, "kari@kunde.invalid", "Nøkler"), F(2, "KARI@kunde.invalid", "SV: Re: nøkler"), F(3, "ola@kunde.invalid", "Re: Nøkler"),
            F(4, "kari@kunde.invalid", "Nøkler"), F(5, "kari@kunde.invalid", "Re: Nøkler"),
            F(6, "a@kunde.invalid", "Tilbud", 9), F(7, "b@kunde.invalid", "Noe annet", 9),
            F(8, "", "Re: Lås", null, ForesporselKanal.Driftsportal), F(9, "", "Re: Lås", null, ForesporselKanal.Driftsportal)]);
        Assert.Equal([1, 1, 3, 4, 4, 6, 6, 8, 9], Enumerable.Range(1, 9).Select(i => s[i]));
    }

    [Fact]
    public async Task Svaret_sendes_og_lagres_med_filer()
    {
        var f = await Ny("kari@kunde.invalid");
        var pdf = ElektroVedlegg.Klargjor("ark.pdf", "%PDF-1.4 test"u8.ToArray()).Fil!;
        Assert.Null(await _s.SendAsync(f.Id, " Vi kommer <b>snart</b> ", Url, null, "Ola", [pdf]));
        var e = Assert.Single(_epost.Sendt);
        Assert.Equal(("kari@kunde.invalid", "Re: Ny <lås>", 1), (e.Til, e.Emne, e.Vedlegg));
        Assert.Contains("&lt;b&gt;snart", e.Html);
        Assert.DoesNotContain("<b>snart", e.Html);
        Assert.DoesNotContain("href=\"\"", e.Html);
        var n = await _db.ForesporselNotater.SingleAsync();
        Assert.True(n.ErSvar && n.ErSystem);
        Assert.Equal(n.Id, (await _db.ForesporselMedia.SingleAsync()).NotatId);
    }

    [Fact]
    public async Task Ingenting_lagres_naar_e_posten_ikke_gaar()
    {
        var f = await Ny("kari@kunde.invalid");
        _epost.Virker = false;
        Assert.NotNull(await _s.SendAsync(f.Id, "Hei", Url, null, null, []));
        Assert.NotNull(await _s.SendAsync((await Ny("900 12 345")).Id, "Hei", Url, null, null, []));
        Assert.NotNull(await _s.SendAsync(f.Id, "  ", Url, null, null, []));
        Assert.Empty(await _db.ForesporselNotater.ToListAsync());
    }

    [Fact]
    public async Task Driftsmelding_kan_besvares_uten_e_post_og_faar_lenke_med_e_post()
    {
        Assert.Null(await _s.SendAsync((await Ny("", 31)).Id, "Vi kommer", Url, null, null, []));
        Assert.Empty(_epost.Sendt);
        // Slik driftsportalen henter svarene.
        Assert.Single(await _db.ForesporselNotater.Where(n => n.ErSvar && n.Foresporsel!.DriftsmeldingId == 31).ToListAsync());
        Assert.Null(await _s.SendAsync((await Ny("per@drift.invalid", 32)).Id, "Vi kommer", Url, null, null, []));
        Assert.Contains("https://test.invalid/drift/melding/32", Assert.Single(_epost.Sendt).Html);
    }
}
