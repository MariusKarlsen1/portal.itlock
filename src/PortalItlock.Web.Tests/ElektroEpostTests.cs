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

    private static byte[] Bilde(int b = 3000, int h = 1500)
    {
        using var bm = new SkiaSharp.SKBitmap(b, h);
        bm.Erase(SkiaSharp.SKColors.Teal);
        return bm.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
    }

    [Fact]
    public void Vedlegg_sjekkes_paa_innholdet_og_bilder_gjores_mindre()
    {
        var (fil, feil) = ElektroVedlegg.Klargjor("C:\\x\\skap.png", Bilde());
        Assert.Null(feil);
        Assert.Equal(("skap.jpg", "image/jpeg"), (fil!.Navn, fil.ContentType));
        using var b = SkiaSharp.SKBitmap.Decode(fil.Data);
        Assert.True(Math.Max(b.Width, b.Height) <= 2400);
        Assert.Equal("application/pdf", ElektroVedlegg.Klargjor("ark.exe", "%PDF-1.7 x"u8.ToArray()).Fil!.ContentType);
        Assert.Null(ElektroVedlegg.Klargjor("ark.pdf", "<script>"u8.ToArray()).Fil);
        Assert.Null(ElektroVedlegg.Klargjor("ark.pdf", "%PDF-1.7 x"u8.ToArray(), true).Fil);
        Assert.Null(ElektroVedlegg.Klargjor("tom.png", []).Fil);
    }

    [Fact]
    public async Task Svar_med_fil_aapner_samtalen_og_er_nytt_til_kunden_har_sett_det()
    {
        var t = await Klart();
        var fil = ElektroVedlegg.Klargjor("skap.png", Bilde(40, 30)).Fil!;
        Assert.Null(await _s.SvarAsync(t.Id, "Se her", "Ola", Url, [fil]));
        var html = _epost.Sendt[^1].Html;
        Assert.Contains("Se svaret", html);
        Assert.Contains("chat=1", html);
        Assert.Contains("skap.jpg", html);
        var m = (await _s.FinnAsync(t.Token!))!.Meldinger[^1];
        Assert.False(m.Lest);
        Assert.Null(m.KundeLest);
        Assert.Equal("skap.jpg", Assert.Single(m.Filer).Navn);
        await _s.KundeLestAsync(t.Token!);
        m = (await _s.HentAsync(t.Id))!.Meldinger[^1];
        Assert.True(m.Lest);
        Assert.NotNull(m.KundeLest);
    }

    [Fact]
    public async Task Kunden_ser_bare_filer_fra_sitt_eget_tilbud_og_bilder_som_er_sendt()
    {
        var (a, b) = (await Klart(), await Klart());
        var fil = ElektroVedlegg.Klargjor("skap.png", Bilde(40, 30)).Fil!;
        Assert.Null(await _s.KundeMeldingAsync(a.Token!, "", Url, [fil]));
        var vedlegg = (await _s.HentAsync(a.Id))!.Meldinger[^1].Filer[0].Id;
        ElektroKundeTilbud V(ElektroTilbud t) => ElektroBeregning.LesVisning(t.KundeVisning)!;
        Assert.NotNull(await _s.KundeFilAsync(a, V(a), vedlegg));
        Assert.Null(await _s.KundeFilAsync(b, V(b), vedlegg));

        Assert.Null(await _s.LeggTilBildeAsync(a.Id, fil));
        var bilde = Assert.Single(await _s.BilderAsync(a.Id)).Id;
        Assert.Null(await _s.KundeFilAsync(a, V(a), bilde));
        Assert.Null(await _s.SendAsync(a.Id, true));
        a = (await _s.HentAsync(a.Id))!;
        Assert.Equal([bilde], V(a).Bilder!);
        Assert.NotNull(await _s.KundeFilAsync(a, V(a), bilde));
        Assert.Null(await _s.KundeFilAsync(b, V(b) with { Bilder = [bilde] }, bilde));
        await _s.ForlengAsync(a.Id, -1);
        a = (await _s.HentAsync(a.Id))!;
        Assert.Null(await _s.KundeFilAsync(a, V(a), bilde));
        await _s.SlettBildeAsync(b.Id, bilde);
        Assert.Single(await _s.BilderAsync(a.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Utlopt_lenke_viser_ikke_innholdet_og_oppsettet_kan_velges(bool moderne)
    {
        var t = await Klart();
        var i = ElektroBeregning.Les<ElektroInnhold>(t.Innhold)!;
        i.Vis = new() { Moderne = moderne, Belop = true };
        await _s.LagreAsync(t, i);
        Assert.Null(await _s.SendAsync(t.Id, true));
        string Side(ElektroTilbud x) => ElektroKundeSide.Side(null, x, ElektroBeregning.LesVisning(x.KundeVisning)!, null, "/e/x", false);
        var html = Side((await _s.HentAsync(t.Id))!);
        Assert.Contains("Vifte", html);
        Assert.Equal(moderne, html.Contains("papir mod"));
        await _s.ForlengAsync(t.Id, -1);
        html = Side((await _s.HentAsync(t.Id))!);
        Assert.DoesNotContain("Vifte", html);
        Assert.Contains("Still spørsmål", html);
        await _s.ForlengAsync(t.Id);
        Assert.Contains("Vifte", Side((await _s.HentAsync(t.Id))!));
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
