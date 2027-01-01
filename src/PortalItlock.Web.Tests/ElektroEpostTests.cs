using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

/// Ingenting sendes: e-posttjenesten er byttet ut med en som bare noterer.
public sealed class ElektroEpostTests : IDisposable
{
    private sealed class FalskEpost() : EmailService(null!, null!, null!, null!)
    {
        public bool Virker = true;
        public List<(string Til, string Emne, string Html, string? SvarTil, int Vedlegg, int? Org)> Sendt = [];
        public override Task<bool> SendAsync(string til, string emne, string html, IEnumerable<(string Filnavn, byte[] Data)>? vedlegg = null, string? svarTil = null, int? fraOrganisasjonId = null, string? fraPerson = null)
        {
            if (Virker)
            {
                Sendt.Add((til, emne, html, svarTil, vedlegg?.Count() ?? 0, fraOrganisasjonId));
            }
            return Task.FromResult(Virker);
        }
    }

    private const string Url = "https://test.invalid";
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"elektroepost-{Guid.NewGuid():N}.db");
    private readonly ApplicationDbContext _db;
    private readonly FalskEpost _epost = new();
    private readonly ElektroService _s;

    public ElektroEpostTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options);
        _db.Database.EnsureCreated();
        _s = new ElektroService(_db, _epost, new FastTenantContext(new Tenant { Id = 7, Navn = "Testfirma AS", ConnectionString = "" }), NullLogger<ElektroService>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_fil);
    }

    private async Task<ElektroTilbud> Klart(string? epost = "kari@kunde.invalid")
    {
        var kunde = new Kunde { Navn = "Kari", Epost = epost };
        _db.Kunder.Add(kunde);
        await _db.SaveChangesAsync();
        await _s.LagreOppsettAsync(new ElektroOppsett { Timepris = 1000, ForsteMelding = "Hei!" });
        var t = (await _s.HentAsync(await _s.OpprettAsync(kunde, null)))!;
        (t.Navn, t.KundeEpost) = ("Nytt bad", epost);
        await _s.LagreAsync(t, new ElektroInnhold { Deler = [new() { Navn = "Bad", Linjer = [new() { Navn = "Vifte", Materiell = 100 }] }] });
        Assert.Null(await _s.SendAsync(t.Id, true));
        return (await _s.HentAsync(t.Id))!;
    }

    [Fact]
    public async Task Tilbudet_sendes_med_lenke_og_egen_svaradresse_og_ligger_i_samtalen()
    {
        var t = await Klart();
        Assert.Null(await _s.EpostAsync(t.Id, "Hei <Kari>\nSe her", "Ola", Url, [1, 2]));
        var e = Assert.Single(_epost.Sendt);
        Assert.Equal(("kari@kunde.invalid", 1, 7), (e.Til, e.Vedlegg, e.Org));
        Assert.Contains($"{Url}/e/7-{t.Token}?k=1", e.Html);
        Assert.Contains("Hei &lt;Kari&gt;<br>Se her", e.Html);
        Assert.Equal($"7-{t.Token}", ElektroEpost.FinnNokkel(["annen@x.invalid", e.SvarTil!.ToUpperInvariant()]));
        var m = Assert.Single((await _s.HentAsync(t.Id))!.Meldinger);
        Assert.Equal((false, true, "Ola"), (m.FraKunde, m.PaEpost, m.Avsender));
    }

    [Fact]
    public async Task Feil_ved_sending_sies_fra_om_og_noteres_ikke_som_sendt()
    {
        var t = await Klart();
        _epost.Virker = false;
        Assert.NotNull(await _s.EpostAsync(t.Id, "Hei", "Ola", Url));
        Assert.Empty((await _s.HentAsync(t.Id))!.Meldinger);
        // Svaret lagres likevel, for kunden ser det på tilbudssiden.
        Assert.NotNull(await _s.SvarAsync(t.Id, "Svar", "Ola", Url));
        Assert.False(Assert.Single((await _s.HentAsync(t.Id))!.Meldinger).PaEpost);
        var uten = await Klart(null);
        _epost.Virker = true;
        Assert.Contains("mangler", await _s.EpostAsync(uten.Id, "Hei", "Ola", Url));
        Assert.Empty(_epost.Sendt);
    }

    [Fact]
    public async Task Svar_fra_kunden_kommer_i_samtalen_en_gang_og_vi_svarer_pa_epost()
    {
        var t = await Klart();
        List<ElektroService.Vedlegg> fil = [new("bilde.jpg", "image/jpeg", [1, 2, 3])];
        for (var i = 0; i < 2; i++)
        {
            Assert.True(await _s.EpostSvarAsync(t.Token!, "e1", "Kari", "KARI@kunde.invalid", "Når kan dere?", fil, Url));
        }
        Assert.True(await _s.EpostSvarAsync(t.Token!, "e2", "Per", "per@annen.invalid", "Hei", [], Url));
        var m = (await _s.HentAsync(t.Id))!.Meldinger;
        Assert.Equal(2, m.Count);
        Assert.Equal(("Kari", "bilde.jpg"), (m[0].Avsender, Assert.Single(m[0].Filer).Navn));
        Assert.Contains("per@annen.invalid", m[1].Avsender);
        Assert.Equal(1, await _s.AntallUlesteAsync());

        Assert.Null(await _s.SvarAsync(t.Id, "Neste uke", "Ola", Url));
        Assert.StartsWith("Re: ", Assert.Single(_epost.Sendt).Emne);

        // Trukket tilbake eller feil nøkkel: ikke lagret her, så e-posten går til Forespørsler.
        await _s.TrekkTilbakeAsync(t.Id);
        Assert.False(await _s.EpostSvarAsync(t.Token!, "e3", "Kari", "kari@kunde.invalid", "Hallo", [], Url));
    }

    [Theory]
    [InlineData("Ja takk!\n\nfre. 1. jan. 2027 kl. 10:12 skrev Testfirma AS <a@b.no>:\n> Hei\n> Se her", "Ja takk!")]
    [InlineData("Ja takk!\r\n\r\nOn Fri, Jan 1, 2027 at 10:12 AM Testfirma <\r\na@b.no> wrote:\r\n> Hei", "Ja takk!")]
    [InlineData("Ja takk!\n\n________________________________\nFra: Testfirma\nSendt: fredag\nTil: Kari\nEmne: Tilbud", "Ja takk!")]
    [InlineData("Ja takk!\n\nFra: Testfirma <a@b.no>\nDato: fredag 1. januar\nTil: Kari\nEmne: Tilbud", "Ja takk!")]
    [InlineData("Hun skrev dette: vi vil ha to stikk.\nMvh Kari", "Hun skrev dette: vi vil ha to stikk.\nMvh Kari")]
    [InlineData("> bare sitat", "> bare sitat")]
    public void Sitatet_under_svaret_fjernes(string inn, string ut) => Assert.Equal(ut, ElektroEpost.Rens(inn));

    [Fact]
    public void Html_blir_ren_tekst_og_adresser_kontrolleres()
    {
        Assert.Equal("Hei & hå\nTakk", ElektroEpost.Rens(null, "<style>p{}</style><p>Hei &amp; hå</p>Takk<script>x()</script>"));
        Assert.True(ElektroEpost.Gyldig(" kari@kunde.no "));
        foreach (var feil in new[] { null, "", "kari", "kari@kunde", "a@b.no, c@d.no", "a@b.no\nBcc: x@y.no" })
        {
            Assert.False(ElektroEpost.Gyldig(feil));
        }
        Assert.Null(ElektroEpost.FinnNokkel(["tilbud-7-kort@full-kontroll.no", "testfirma@full-kontroll.no"]));
    }
}
