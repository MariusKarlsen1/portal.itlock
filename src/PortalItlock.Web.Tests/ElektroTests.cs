using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using static PortalItlock.Web.Services.ElektroBeregning;

namespace PortalItlock.Web.Tests;

public sealed class ElektroTests : IDisposable
{
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"elektro-{Guid.NewGuid():N}.db");
    private readonly ApplicationDbContext _db;
    private readonly ElektroService _s;
    private const string Url = "https://test.invalid";
    // Et lite, gyldig PNG-hode med fyll. Bare formatet kontrolleres.
    private static readonly string Png = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[200]]);

    public ElektroTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options);
        _db.Database.EnsureCreated();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        _s = new ElektroService(_db, null!, new FastTenantContext(null), NullLogger<ElektroService>.Instance);
    }

    private sealed class Miljo : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PortalItlock.Web", "wwwroot"));
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_fil);
    }

    private static ElektroInnhold Innhold() => new()
    {
        Timepris = 1000, Timekost = 600, Paslag = 50,
        Deler = [new() { Navn = "Bad", Linjer = [new() { Navn = "Vifte", Antall = 2, Materiell = 100, Timer = 1 }], Rom = [new() { Navn = "Gang", Linjer = [new() { Navn = "Bryter", Materiell = 200 }] }] }],
        Tillegg = [new() { Navn = "Lader", Linjer = [new() { Id = "a", Navn = "22 kW", Materiell = 1000 }, new() { Id = "b", Navn = "7 kW", Materiell = 500 }] }]
    };

    [Fact]
    public async Task Kunden_kan_opprettes_og_rettes_uten_at_resten_av_kundekortet_endres()
    {
        var id = await _s.LagreKundeAsync(new Kunde { Navn = " Kari ", Telefon = " ", Type = KundeType.Privatperson });
        await _db.Kunder.Where(k => k.Id == id).ExecuteUpdateAsync(s => s.SetProperty(k => k.Notater, "Ring før 10").SetProperty(k => k.TripletexKundenummer, "77"));
        var k = (await _s.KundeAsync(id))!;
        Assert.Equal(("Kari", null), (k.Navn, k.Telefon));
        Assert.Equal(id, await _s.LagreKundeAsync(k));
        Assert.False((await _s.KundeAsync(id))!.TripletexMaSendes);
        k.Telefon = "99887766";
        await _s.LagreKundeAsync(k);
        k = (await _s.KundeAsync(id))!;
        Assert.Equal(("99887766", "Ring før 10", "77", true), (k.Telefon, k.Notater, k.TripletexKundenummer, k.TripletexMaSendes));
        Assert.Equal(1, await _db.Kunder.CountAsync());
    }

    private async Task<ElektroTilbud> Sendt(KundeType type = KundeType.Privatperson)
    {
        var kunde = new Kunde { Navn = "Kari", Type = type };
        _db.Kunder.Add(kunde);
        await _db.SaveChangesAsync();
        await _s.LagreOppsettAsync(new ElektroOppsett { Timepris = 1000, Timekost = 600, Paslag = 50, Forbehold = "Tilgang til strøm" });
        var t = (await _s.HentAsync(await _s.OpprettAsync(kunde, null)))!;
        t.Navn = "Nytt bad";
        Assert.True(await _s.LagreAsync(t, Innhold()));
        Assert.Null(await _s.SendAsync(t.Id));
        return (await _s.HentAsync(t.Id))!;
    }

    private static ElektroService.Signering Signatur(ElektroTilbud t, params string[] tillegg) => new("Kari Nordmann", "Så snart som mulig", Png, false, [.. tillegg], ElektroService.Versjon(t));

    [Fact]
    public void Regner_pris_kost_rabatt_og_valgte_tillegg()
    {
        var i = Innhold();
        Assert.Equal(2300 + 300, Total(i));
        Assert.Equal(1400 + 200, TotalKost(i));
        i.Tillegg[0].Linjer[0].Valgt = true;
        i.Rabatt = 10;
        Assert.Equal(Math.Round((2600 + 1500) * 0.9m), Total(i));
    }

    [Fact]
    public async Task Kunden_faar_aldri_kost_timer_eller_paslag()
    {
        var t = await Sendt();
        foreach (var ord in new[] { "Materiell", "Timer", "Paslag", "Timepris", "Timekost" })
        {
            Assert.DoesNotContain(ord, t.KundeVisning);
        }
        var html = ElektroKundeSide.Side(null, t, LesVisning(t.KundeVisning)!, null, "/e/x", false);
        Assert.DoesNotContain("timekost", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("paslag", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Forste_apning_gir_nytt_under_meldinger_til_den_er_sett()
    {
        var t = await Sendt();
        Assert.Equal(0, await _s.AntallUlesteAsync());
        await _s.ApnetAsync(t.Token!);
        Assert.Equal(1, await _s.AntallUlesteAsync());
        Assert.True(ElektroOversikt.HarNytt((await _s.AlleAsync()).Single(x => x.Id == t.Id)));
        await _s.MarkerLestAsync(t.Id);
        await _s.ApnetAsync(t.Token!);
        Assert.Equal(0, await _s.AntallUlesteAsync());
        Assert.Null(await _s.SendAsync(t.Id));
        await _s.ApnetAsync(t.Token!);
        Assert.Equal(1, await _s.AntallUlesteAsync());
    }

    [Fact]
    public async Task Valgene_i_send_tilbud_styrer_det_kunden_ser()
    {
        var t = await Sendt();
        var i = Innhold();
        Assert.True(TilKunde(t, i).Valg.Belop == t.VisPriser);
        i.Rabatt = 7;
        i.Vis = new ElektroVis { Delsum = true };
        var v = LesVisning(Skriv(TilKunde(t, i)))!;
        Assert.True(v.Valg is { Delsum: true, Belop: false, Enhetspris: false, Rabatt: true });
        Assert.Equal(t.ErPrivat, v.Valg.Mva);
        // Linjene blir alltid lik summen, også med rabatt.
        var alle = v.Tillegg.SelectMany(AlleLinjer).Select(l => l.Id).ToHashSet();
        Assert.Equal(KundeSum(v, alle), KundeBelop(v, alle).Values.Sum());
        foreach (var vis in new[] { new ElektroVis(), new ElektroVis { Enhetspris = true, Belop = true }, ElektroVis.Standard(true) })
        {
            Assert.True(ElektroPdf.Lag(t, v with { Vis = vis }, null, new PdfLogo(new Miljo())).Length > 1000);
        }
    }

    [Fact]
    public async Task Tekst_fra_tilbudet_kan_ikke_kjore_skript_hos_kunden()
    {
        var t = await Sendt();
        t.Navn = "</script><script>alert(1)</script>";
        t.Meldinger.Add(new() { Tekst = "</script><img src=x onerror=alert(1)>" });
        var html = ElektroKundeSide.Side(null, t, TilKunde(t, Innhold()), "<b>x</b>", "/e/x", false);
        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("<img src=x", html);
    }

    [Fact]
    public async Task Antallet_kunden_velger_regnes_paa_nytt_hos_oss()
    {
        var kunde = new Kunde { Navn = "Kari", Type = KundeType.Bedriftskunde };
        _db.Kunder.Add(kunde);
        await _db.SaveChangesAsync();
        var t = (await _s.HentAsync(await _s.OpprettAsync(kunde, null)))!;
        t.Navn = "Lys";
        var i = Innhold();
        i.Tillegg[0].Linjer[0].VelgAntall = true;
        Assert.True(await _s.LagreAsync(t, i));
        Assert.Null(await _s.SendAsync(t.Id));
        t = (await _s.HentAsync(t.Id))!;
        // b har ikke valg av antall, så antallet der overses.
        Assert.Null(await _s.SignerAsync(t.Token!, Signatur(t, "a", "b") with { Antall = new() { ["a"] = 3, ["b"] = 9 } }, Url));
        var s = (await _s.HentAsync(t.Id))!;
        Assert.Equal(2600 + 3 * 1500 + 750, s.Sum);
        var v = LesVisning(s.KundeVisning)!;
        Assert.Equal((3m, 4500m), (v.Tillegg[0].Linjer[0].Antall, v.Tillegg[0].Linjer[0].Pris));
        Assert.Equal(s.Sum, KundeSum(v, new HashSet<string> { "a", "b" }));
        Assert.Equal(s.Sum, Total(Les<ElektroInnhold>(s.Innhold)));
    }

    [Fact]
    public async Task Kunden_ser_bare_bilder_av_produkter_paa_sitt_eget_tilbud()
    {
        using var bmp = new SkiaSharp.SKBitmap(40, 30);
        using var bilde = SkiaSharp.SKImage.FromBitmap(bmp);
        var png = bilde.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
        var (en, _) = await _s.LagreProduktbildeAsync(new("a.png", "image/png", png));
        var (to, _) = await _s.LagreProduktbildeAsync(new("b.png", "image/png", png));
        var t = await Sendt();
        var i = Innhold();
        i.Deler[0].Linjer[0].BildeId = en;
        await _s.LagreAsync(t, i);
        await _s.SendAsync(t.Id);
        t = (await _s.HentAsync(t.Id))!;
        var v = LesVisning(t.KundeVisning)!;
        Assert.NotNull(await _s.KundeFilAsync(t, v, en!.Value));
        Assert.Null(await _s.KundeFilAsync(t, v, to!.Value));
    }

    [Fact]
    public async Task Bilde_og_telefon_paa_brukeren_vises_paa_moderne_tilbud()
    {
        var b = new Bruker { Navn = "Ola Nes", Epost = "ola@firma.invalid" };
        _db.Brukere.Add(b);
        await _db.SaveChangesAsync();
        var profil = new MinProfilService(_db);
        Assert.NotNull(await profil.LagreBildeAsync(b.Id, "x.jpg", [1, 2, 3]));
        using var bmp = new SkiaSharp.SKBitmap(600, 900);
        using var bilde = SkiaSharp.SKImage.FromBitmap(bmp);
        Assert.Null(await profil.LagreBildeAsync(b.Id, "x.png", bilde.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray()));
        await profil.LagreAsync(b.Id, " 99 88 77 66 ", "Prosjektleder");
        var k = (await profil.KontaktAsync(b.Id, "Ola Nes", null))!;
        Assert.Equal(("99 88 77 66", "Prosjektleder", "ola@firma.invalid"), (k.Telefon, k.Stilling, k.Epost));
        Assert.StartsWith("data:image/jpeg;base64,", k.Bilde);
        var t = await Sendt();
        var v = TilKunde(t, Innhold()) with { Vis = new ElektroVis { Belop = true, Moderne = true } };
        var html = ElektroKundeSide.Side(null, t, v, null, "/e/x", false, null, k);
        Assert.Contains(k.Bilde!, html);
        Assert.Contains("Prosjektleder", html);
        Assert.Contains("href=\"/e/x/pdf\"", html);
        // Klassisk side er som før.
        Assert.DoesNotContain(k.Bilde!, ElektroKundeSide.Side(null, t, TilKunde(t, Innhold()), null, "/e/x", false, null, k));
        await profil.FjernBildeAsync(b.Id);
        Assert.Null((await profil.KontaktAsync(b.Id, null, null))!.Bilde);
        Assert.Equal("Kari", (await profil.KontaktAsync(null, "Kari", null))!.Navn);
    }

    [Fact]
    public async Task Signering_laaser_tilbudet_med_valgte_tillegg()
    {
        var t = await Sendt();
        Assert.Null(await _s.SignerAsync(t.Token!, Signatur(t, "b", "finnes-ikke"), Url));
        var s = (await _s.HentAsync(t.Id))!;
        Assert.Equal(ElektroStatus.Signert, s.Status);
        Assert.Equal(2600 + 750, s.Sum);
        Assert.Equal(s.Sum, Total(Les<ElektroInnhold>(s.Innhold)));
        Assert.NotNull(await _s.SignerAsync(t.Token!, Signatur(t), Url));
        Assert.False(await _s.LagreAsync(s, new ElektroInnhold()));
        Assert.NotNull(await _s.SendAsync(t.Id));
        Assert.True(ElektroPdf.Lag(s, LesVisning(s.KundeVisning)!, null, new PdfLogo(new Miljo())).Length > 1000);
        var p = await _s.OpprettProsjektAsync(t.Id);
        Assert.NotNull(p);
        Assert.Equal(p, await _s.OpprettProsjektAsync(t.Id));
        Assert.Contains("7 kW", (await _db.Prosjekter.SingleAsync()).Notater);
    }

    [Fact]
    public async Task Kunden_godtar_det_som_ble_sendt_ikke_endringer_etterpaa()
    {
        var t = await Sendt();
        var nytt = Innhold();
        nytt.Deler[0].Linjer[0].Antall = 10;
        await _s.LagreAsync(t, nytt);
        Assert.Null(await _s.SignerAsync(t.Token!, Signatur(t), Url));
        Assert.Equal(2600, (await _s.HentAsync(t.Id))!.Sum);
    }

    [Fact]
    public async Task Gammel_side_utlopt_og_tilbaketrukket_kan_ikke_signeres()
    {
        var t = await Sendt();
        Assert.NotNull(await _s.SignerAsync(t.Token!, Signatur(t) with { Versjon = "1" }, Url));
        Assert.NotNull(await _s.SignerAsync(t.Token!, Signatur(t) with { Signatur = "data:image/png;base64,AAAA" }, Url));
        await _s.ForlengAsync(t.Id, -1);
        Assert.NotNull(await _s.SignerAsync(t.Token!, Signatur(t), Url));
        await _s.ForlengAsync(t.Id);
        await _s.TrekkTilbakeAsync(t.Id);
        Assert.Null(await _s.FinnAsync(t.Token!));
        Assert.False(await _s.SlettKladdAsync(t.Id));
    }

    [Fact]
    public async Task Meldinger_blir_uleste_til_noen_aapner_dem()
    {
        var t = await Sendt();
        Assert.NotNull(await _s.KundeMeldingAsync(t.Token!, "  ", Url));
        Assert.Null(await _s.KundeMeldingAsync(t.Token!, "Når kan dere starte?", Url));
        Assert.Equal(1, await _s.AntallUlesteAsync());
        await _s.MarkerLestAsync(t.Id);
        Assert.Equal(0, await _s.AntallUlesteAsync());
    }

    [Fact]
    public async Task Pakker_faar_dagens_pris_og_eksempler_legges_bare_inn_en_gang()
    {
        Assert.True(await _s.LeggInnEksemplerAsync());
        Assert.False(await _s.LeggInnEksemplerAsync());
        var p = (await _s.ProdukterAsync()).Single(x => x.Navn == "Downlight");
        p.Timer = 9;
        await _s.LagreProduktAsync(p);
        var i = ElektroService.MedDagensPriser((await _s.PakkerAsync()).Single(x => x.Navn == "Bad"), await _s.ProdukterAsync());
        Assert.Equal(9, i.Deler[0].Linjer.Single(l => l.Navn == "Downlight").Timer);
    }

    [Theory]
    [InlineData("3-0123456789abcdef0123456789abcdef0123456789abcdef", 3)]
    [InlineData("3-0123456789ABCDEF0123456789abcdef0123456789abcdef", null)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef", null)]
    [InlineData("3-kort", null)]
    [InlineData(null, null)]
    public void Leser_lenken(string? nokkel, int? org) => Assert.Equal(org, ElektroService.LesNokkel(nokkel)?.TenantId);

    [Fact]
    public void Oppfolging_viser_det_viktigste_forst()
    {
        var na = new DateTime(2026, 6, 15);
        ElektroTilbud T(ElektroStatus s, Action<ElektroTilbud>? x = null) { var t = new ElektroTilbud { Status = s, SendtDato = na.AddDays(-4), EndretDato = na, GyldigTil = na.AddDays(9) }; x?.Invoke(t); return t; }
        var ut = ElektroOversikt.TrengerOppfolging([T(ElektroStatus.Sendt), T(ElektroStatus.Sendt, t => t.GyldigTil = na.AddDays(-1)), T(ElektroStatus.Signert, t => t.ProsjektId = 1), T(ElektroStatus.Signert), T(ElektroStatus.Sendt, t => t.Meldinger.Add(new() { FraKunde = true }))], na);
        Assert.Equal([ElektroOversikt.Handling.Svar, ElektroOversikt.Handling.Prosjekt, ElektroOversikt.Handling.SendLenke, ElektroOversikt.Handling.Forleng], ut.Select(o => o.Handling));
    }

    [Theory]
    [InlineData("1 250,50", 1250.5)]
    [InlineData("0.8", 0.8)]
    [InlineData("-5", null)]
    [InlineData("abc", null)]
    public void Leser_tall_med_komma_og_punktum(string inn, double? ut) => Assert.Equal((decimal?)ut, PortalItlock.Web.Components.Elektro.ElektroSide.LesTall(inn));
}
