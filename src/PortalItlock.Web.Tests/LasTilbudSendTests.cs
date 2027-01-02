using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

/// «Send tilbud» i Lås og beslag. Ingenting sendes: e-posttjenesten noterer bare.
public sealed class LasTilbudSendTests : IDisposable
{
    private sealed class FalskEpost() : EmailService(null!, null!, null!, null!)
    {
        public bool Virker = true;
        public List<(string Til, string Emne, string Html, string? SvarTil, int Vedlegg, string? Person)> Sendt = [];
        public override Task<bool> SendAsync(string til, string emne, string html, IEnumerable<(string Filnavn, byte[] Data)>? vedlegg = null, string? svarTil = null, int? fraOrganisasjonId = null, string? fraPerson = null)
        {
            if (Virker)
            {
                Sendt.Add((til, emne, html, svarTil, vedlegg?.Count() ?? 0, fraPerson));
            }
            return Task.FromResult(Virker);
        }
    }

    private const string Url = "https://test.invalid/";
    private static readonly string Sig = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[200]]);
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"lassend-{Guid.NewGuid():N}.db");
    private readonly ApplicationDbContext _db;
    private readonly FalskEpost _epost = new();
    private readonly TilbudSendService _s;
    private readonly Tenant _org = new() { Id = 7, Navn = "Testfirma AS", ConnectionString = "" };

    public LasTilbudSendTests()
    {
        _db = Kobling();
        _db.Database.EnsureCreated();
        _s = Tjeneste(_db);
    }

    private ApplicationDbContext Kobling() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options);

    // PDF-tjenesten er null: svikter ordrebekreftelsen, skal signeringen likevel stå.
    private TilbudSendService Tjeneste(ApplicationDbContext db)
    {
        var org = new FastTenantContext(_org);
        return new(db, _epost, org, new LagretPdfService(db), new OrdrebekreftelsePdfService(db, null!, org), NullLogger<TilbudSendService>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_fil);
    }

    private async Task<Tilbud> Nytt()
    {
        var p = new Prosjekt { Navn = "Skolen", Kunde = new Kunde { Navn = "Kari", Epost = "kari@kunde.invalid" } };
        var t = new Tilbud { Prosjekt = p, Tittel = "Nye låser", Linjer = [new() { Navn = "Sylinder", Utpris = 500, Antall = 2 }] };
        _db.Tilbud.Add(t);
        await _db.SaveChangesAsync();
        return t;
    }

    private static TilbudSendService.Utkast Utkast(string? til = "kari@kunde.invalid", bool pdf = false, DateTime? gyldig = null) => new(til, "Hei <Kari>\nSe her", gyldig ?? NorskTid.Idag.AddDays(30), 1000, pdf, null, "Ola Nes");

    private async Task<TilbudUtsending> Sendt(Tilbud t, TilbudSendService.Utkast? u = null)
    {
        Assert.Null(await _s.SendAsync(t.Id, u ?? Utkast(), [1, 2, 3], true, Url));
        t.Status = EndringsmeldingStatus.SendtTilKunde;
        t.SendtDato = DateTime.Today;
        await _db.SaveChangesAsync();
        return (await _s.SisteAsync(t.Id))!;
    }

    [Fact]
    public async Task E_posten_har_teksten_lenken_avsenderen_og_egen_svaradresse()
    {
        var u = await Sendt(await Nytt(), Utkast(pdf: true));
        var e = Assert.Single(_epost.Sendt);
        Assert.Equal(("kari@kunde.invalid", 1, "Ola Nes"), (e.Til, e.Vedlegg, e.Person));
        Assert.Contains($"https://test.invalid/t/7-{u.Token}?k=1", e.Html);
        Assert.Contains("Hei &lt;Kari&gt;<br>Se her", e.Html);
        Assert.Equal($"7-{u.Token}", ElektroEpost.FinnLasNokkel([e.SvarTil!.ToUpperInvariant()]));
        Assert.Null(ElektroEpost.FinnNokkel([e.SvarTil]));
        Assert.Equal([1, 2, 3], await _s.PdfAsync(u));
    }

    [Fact]
    public async Task Tidligere_sendte_pdf_er_beholdes_men_gammel_lenke_gir_dem_ikke_ut()
    {
        var t = await Nytt();
        var forste = await Sendt(t);
        var andre = await Sendt(t);
        Assert.Equal(2, await _db.LagredePdfer.CountAsync(p => p.EntityType == TilbudSendService.PdfType && p.EntityId == t.Id));
        var gammel = (await _s.FinnAsync(forste.Token))!.Utsending;
        Assert.False(gammel.Aktiv);
        Assert.Null(await _s.PdfAsync((await _s.FinnAsync(gammel.Token))!.Utsending));
        Assert.NotNull(await _s.PdfAsync(andre));
    }

    [Fact]
    public async Task Feil_ved_sending_etterlater_ingenting_og_den_gamle_lenken_virker()
    {
        var t = await Nytt();
        var forste = await Sendt(t);
        _epost.Virker = false;
        Assert.NotNull(await _s.SendAsync(t.Id, Utkast(), [9], true, Url));
        Assert.Equal(forste.Id, (await _s.SisteAsync(t.Id))!.Id);
        Assert.Equal(1, await _db.LagredePdfer.CountAsync());
        Assert.Contains("gyldig", await _s.SendAsync(t.Id, Utkast("tull"), [9], true, Url));
        Assert.Contains("passert", await _s.SendAsync(t.Id, Utkast(gyldig: NorskTid.Idag.AddDays(-1)), [9], true, Url));
    }

    [Fact]
    public async Task Sendes_det_paa_nytt_kan_den_gamle_lenken_ikke_signeres()
    {
        var t = await Nytt();
        var gammel = await Sendt(t);
        var ny = await Sendt(t);
        Assert.NotNull(await _s.SignerAsync(gammel.Token, new("Kari Kunde", Sig), Url));
        Assert.Null(await _s.PdfAsync((await _s.FinnAsync(gammel.Token))!.Utsending));
        Assert.Null(await _s.SignerAsync(ny.Token, new("Kari Kunde", Sig), Url));
    }

    [Fact]
    public async Task Signatur_godkjenner_tilbudet_en_gang()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        Assert.NotNull(await _s.SignerAsync(u.Token, new("K", Sig), Url));
        Assert.NotNull(await _s.SignerAsync(u.Token, new("Kari Kunde", "tull"), Url));
        await using var db = Kobling();
        Assert.Null(await Tjeneste(db).SignerAsync(u.Token, new("Kari Kunde", Sig), Url));
        Assert.NotNull(await Tjeneste(db).SignerAsync(u.Token, new("Noen Andre", Sig), Url));
        await using var les = Kobling();
        var etter = await les.Tilbud.Include(x => x.Hendelser).SingleAsync(x => x.Id == t.Id);
        Assert.Equal((EndringsmeldingStatus.Godkjent, NorskTid.Idag, 1000m), (etter.Status, etter.GodkjentDato, etter.SendtSum));
        Assert.Contains(etter.Hendelser, h => h.Beskrivelse.Contains("til \"Godkjent\"") && h.Beskrivelse.Contains("Kari Kunde"));
        Assert.Equal("Kari Kunde", (await les.TilbudUtsendinger.SingleAsync()).SignertAv);
    }

    [Fact]
    public async Task Utlopt_eller_avslatt_kan_ikke_signeres()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        t.Status = EndringsmeldingStatus.Avslatt;
        await _db.SaveChangesAsync();
        Assert.NotNull(await _s.SignerAsync(u.Token, new("Kari Kunde", Sig), Url));
        t.Status = EndringsmeldingStatus.SendtTilKunde;
        await _db.SaveChangesAsync();
        await _db.TilbudUtsendinger.ExecuteUpdateAsync(s => s.SetProperty(x => x.GyldigTil, NorskTid.Idag.AddDays(-1)));
        Assert.NotNull(await _s.SignerAsync(u.Token, new("Kari Kunde", Sig), Url));
    }

    [Fact]
    public async Task Endret_etter_sending_oppdages_og_gir_ikke_ordrebekreftelse()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        Assert.False(await _s.ErEndretAsync(u));
        t.Linjer[0].Utpris = 900;
        await _db.SaveChangesAsync();
        Assert.True(await _s.ErEndretAsync(u));
        Assert.Null(await _s.SignerAsync(u.Token, new("Kari Kunde", Sig), Url));
        Assert.Contains(await _db.TilbudHendelser.Select(h => h.Beskrivelse).ToListAsync(), b => b.Contains("endret etter at det ble sendt"));
        Assert.Equal(0, await _db.LagredePdfer.CountAsync(p => p.EntityType == OrdrebekreftelsePdfService.EntityType));
    }

    [Fact]
    public async Task Sporsmaal_havner_i_foresporsler_og_svaret_gaar_paa_epost()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        await _s.ApnetAsync(u.Token);
        await _s.ApnetAsync(u.Token);
        Assert.Equal(2, (await _s.SisteAsync(t.Id))!.AntallApnet);
        Assert.Equal(1, await _db.TilbudHendelser.CountAsync(h => h.Beskrivelse.StartsWith("Kunden åpnet")));
        Assert.NotNull(await _s.KundeMeldingAsync(u.Token, " "));
        Assert.Null(await _s.KundeMeldingAsync(u.Token, "Når kan dere komme?"));
        var f = await _db.Foresporsler.SingleAsync();
        Assert.Equal((t.Id, u.Id, t.Prosjekt!.KundeId, "kari@kunde.invalid"), (f.TilbudId, f.TilbudUtsendingId, f.KundeId, f.FraEpost));
        Assert.Null(await _s.SvarAsync(f, "På mandag", Url, "Ola Nes"));
        var e = _epost.Sendt[^1];
        Assert.StartsWith("Re: ", e.Emne);
        Assert.Contains("mandag", e.Html);
        _epost.Virker = false;
        Assert.NotNull(await _s.SvarAsync(f, "Igjen", Url));
    }

    [Fact]
    public async Task Samtalen_lagres_paa_tilbudet_og_kunden_ser_svarene()
    {
        var t = await Nytt();
        Assert.Equal("Send tilbudet til kunden først.", (await _s.SkrivAsync(t.Id, "Hei", Url, null, "Ola Nes")).Feil);
        var u = await Sendt(t);
        Assert.Null(await _s.KundeMeldingAsync(u.Token, "Når kan dere komme?"));
        var s = await _s.SamtaleAsync(t.Id);
        Assert.Equal((1, 1, "kari@kunde.invalid"), (s.Meldinger.Count, s.Ulest, s.Mottaker));
        Assert.Equal(0, (await _s.SamtaleAsync(t.Id, true)).Ulest);

        Assert.Equal((null, null), await _s.SkrivAsync(t.Id, "På mandag", Url, null, "Ola Nes"));
        Assert.Contains("chat=1", _epost.Sendt[^1].Html);
        _epost.Virker = false;
        Assert.NotNull((await _s.SkrivAsync(t.Id, "Går ikke", Url, null, "Ola Nes")).Feil);
        _epost.Virker = true;
        _db.ChangeTracker.Clear();
        var f = await _db.Foresporsler.Include(x => x.Notater).SingleAsync();
        Assert.True(f.Lest);
        Assert.Equal(ForesporselStatus.UnderBehandling, f.Status);
        Assert.Contains(f.Notater, n => n.Tekst.Contains("På mandag"));

        string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        var ser = Json(await _s.KundeMeldingerAsync(u));
        Assert.Contains("På mandag", ser);
        Assert.Contains("\"ny\":true", ser);
        Assert.DoesNotContain("Går ikke", ser);
        await _s.KundeLestAsync(u);
        Assert.DoesNotContain("\"ny\":true", Json(await _s.KundeMeldingerAsync(u)));

        // Sendt på nytt til samme kunde: samtalen følger med. Til en annen kunde: den gjør ikke det.
        var u2 = await Sendt(t);
        Assert.Contains("På mandag", Json(await _s.KundeMeldingerAsync(u2)));
        (await _db.Kunder.SingleAsync()).Navn = "Per";
        await _db.SaveChangesAsync();
        var u3 = await Sendt(t, Utkast("per@kunde.invalid"));
        Assert.Equal("[]", Json(await _s.KundeMeldingerAsync(u3)));
        Assert.Equal("per@kunde.invalid", (await _s.SamtaleAsync(t.Id)).Mottaker);

        // Slettes forespørselen, står meldingene fortsatt på tilbudet.
        _db.Foresporsler.Remove(f);
        await _db.SaveChangesAsync();
        Assert.Equal(2, (await _s.SamtaleAsync(t.Id)).Meldinger.Count);
    }

    [Fact]
    public async Task Filer_i_meldingen_kan_bare_aapnes_av_kunden_i_samtalen()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        var pdf = ElektroVedlegg.Klargjor("tegning.pdf", "%PDF-1.4 test"u8.ToArray()).Fil!;
        Assert.Equal((null, null), await _s.SkrivAsync(t.Id, "", Url, null, "Ola Nes", [pdf]));
        Assert.Contains("tegning.pdf", _epost.Sendt[^1].Html);
        var s = await _s.SamtaleAsync(t.Id);
        var m = Assert.Single(s.Meldinger);
        Assert.Equal("Sendte en fil", m.Tekst);
        Assert.Equal("tegning.pdf", Assert.Single(s.Filer[m.Id]).Navn);
        var id = (await _db.TilbudMeldingFiler.SingleAsync()).Id;
        Assert.NotNull(await _s.KundeFilAsync(u, id));
        Assert.NotNull(await _s.FilAsync(id));
        var annet = await Sendt(await Nytt());
        Assert.Null(await _s.KundeFilAsync(annet, id));
    }

    [Fact]
    public async Task Svar_paa_epost_legges_i_samtalen_uten_sitatet()
    {
        var t = await Nytt();
        var u = await Sendt(t);
        var f = new Foresporsel { FraEpost = "kari@kunde.invalid", FraNavn = "Kari", Emne = "Re: Tilbud", Innhold = "Det er greit.\n> Hei Kari" };
        await _s.KnyttAsync(f, u.Token);
        _db.Foresporsler.Add(f);
        await _db.SaveChangesAsync();
        var m = Assert.Single((await _s.SamtaleAsync(t.Id)).Meldinger);
        Assert.Equal(("Det er greit.", "Kari", true, f.Id), (m.Tekst, m.Avsender, m.PaEpost, m.ForesporselId));
        Assert.Null(await _s.SvarAsync(f, "Fint", Url, "Ola Nes"));
        Assert.Equal("Fint", (await _s.SamtaleAsync(t.Id)).Meldinger[^1].Tekst);
    }

    [Fact]
    public void Kundesiden_escaper_og_har_bare_godta_naar_det_kan_signeres()
    {
        var u = new TilbudUtsending { Tittel = "<script>x", KundeNavn = "Kari", Sum = 1000, Aktiv = true };
        var apen = TilbudKundeSide.Lag(_org, new(u, "T-1", EndringsmeldingStatus.SendtTilKunde, null), "/t/x", "/t/x/pdf", false);
        Assert.DoesNotContain("<script>x", apen);
        Assert.Contains("id=\"godta\"", apen);
        Assert.DoesNotContain("id=\"godta\"", TilbudKundeSide.Lag(_org, new(u, "T-1", EndringsmeldingStatus.Avslatt, null), "/t/x", "/t/x/pdf", false));
    }

    [Fact]
    public async Task Moderne_side_har_samme_sum_som_tilbudet_og_krever_oppstart()
    {
        var t = await Nytt();
        t.Forside = "<p>Gjelder ikke maling</p><p>Strøm er klar</p>";
        t.Montasjekost = 250;
        await _db.SaveChangesAsync();
        var v = (await new TilbudPdfService(_db, null!, new FastTenantContext(_org)).KundeVisningAsync(t.Id))!;
        Assert.Equal(TilbudBeregningHelper.BeregnTotaltUtenMva(t), v.Deler.Sum(d => d.Sum));
        Assert.Equal(["Gjelder ikke maling", "Strøm er klar"], v.Forbehold);
        Assert.Equal("2 stk", v.Deler[0].Linjer[0].AntallTekst);

        Assert.False(await _s.SistModerneAsync());
        var u = await Sendt(t, Utkast() with { Visning = v });
        Assert.True(await _s.SistModerneAsync());
        var side = (await _s.FinnAsync(u.Token))!;
        var html = TilbudKundeSide.Lag(_org, side, "/t/x", "/t/x/pdf", false);
        Assert.Contains("class=\"papir mod\"", html);
        Assert.Contains("href=\"/t/x/pdf\"", html);
        Assert.Equal("Velg når jobben skal gjøres.", await _s.SignerAsync(u.Token, new("Kari Kunde", Sig), Url));
        Assert.Null(await _s.SignerAsync(u.Token, new("Kari Kunde", Sig, "Så snart som mulig"), Url));
        side = (await _s.FinnAsync(u.Token))!;
        Assert.Equal("Så snart som mulig", side.Utsending.Oppstart);
        Assert.Contains("Signert", TilbudKundeSide.Lag(_org, side, "/t/x", "/t/x/pdf", false));
        // En gammel lenke viser ikke innholdet.
        side.Utsending.Aktiv = false;
        Assert.DoesNotContain("Sylinder", TilbudKundeSide.Lag(_org, side, "/t/x", "/t/x/pdf", false));
    }
}
