using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using static PortalItlock.Web.Services.ElektroTegningBeregning;
using static PortalItlock.Web.Services.ElektroTegningOppsett;

namespace PortalItlock.Web.Tests;

public sealed class ElektroTegningTests : IDisposable
{
    private readonly string _fil = Path.Combine(Path.GetTempPath(), $"tegning-{Guid.NewGuid():N}.db");
    private readonly ApplicationDbContext _db;
    private readonly ElektroService _e;
    private readonly ElektroTegningService _s;

    public ElektroTegningTests()
    {
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={_fil}").Options);
        _db.Database.EnsureCreated();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        _e = new ElektroService(_db, null!, new FastTenantContext(null), NullLogger<ElektroService>.Instance);
        _s = new ElektroTegningService(_db, _e);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_fil);
    }

    private static byte[] Png(int b = 700, int h = 450)
    {
        using var bilde = new SkiaSharp.SKBitmap(b, h);
        bilde.Erase(SkiaSharp.SKColors.White);
        return SkiaSharp.SKImage.FromBitmap(bilde).Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
    }

    // 50 enheter per meter: ett kontor på 4 x 5 m og en gang.
    private static TegningInnhold Plan() => new()
    {
        M = 50, Neste = 10,
        Rom = [new() { Id = 1, Navn = "Kontor", Type = "kontor", X = 100, Y = 100, B = 200, H = 250 }, new() { Id = 2, Navn = "Gang", Type = "gang", X = 300, Y = 100, B = 500, H = 100 }]
    };

    private async Task<(ElektroTegning T, TegneOppsett O)> Klar()
    {
        await _e.LagreOppsettAsync(new ElektroOppsett { Timepris = 1000, Timekost = 600, Paslag = 50 });
        await _s.LeggInnEksemplerAsync();
        var (lest, feil) = ElektroTegningService.Klargjor("1. etasje.png", Png(), "image/png", null);
        Assert.Null(feil);
        var plan = Plan();
        plan.H = lest!.Innhold.H;
        var id = await _s.OpprettAsync("1. etasje", lest with { Innhold = plan }, null);
        return ((await _s.HentAsync(id))!, await _s.OppsettAsync());
    }

    private static TegneSymbol Sym(TegneOppsett o, string id) => Symbol(o, id)!;

    [Fact]
    public void Kabel_maales_langs_tegningen_og_opp_til_taket_med_svinn()
    {
        var (t, o) = (Plan(), Standard());
        var skap = LeggTil(t, Sym(o, "skap"), 100, 100);
        var uttak = LeggTil(t, Sym(o, "nett"), 300, 200);
        var k = Koble(t, o, uttak)!;
        Assert.Equal((uttak.Id, skap.Id, "data"), (k.A, k.B, k.T));
        // 200 + 100 enheter = 6 m, opp 2,4 m fra uttaket og 1,2 m fra skapet.
        Assert.Equal(9.6m, Math.Round(Strekk(t, o, k), 2));
        (k.Ex, k.Ant) = (2, 2);
        Assert.Equal(25.12m, Math.Round(Meter(t, o, k), 2));
        t.M = 0;
        Assert.Equal(0, Strekk(t, o, k));
    }

    [Fact]
    public void Kobles_til_naermeste_sentral_og_bare_en_gang()
    {
        var (t, o) = (Plan(), Standard());
        var leser = LeggTil(t, Sym(o, "leser"), 400, 150);
        Assert.Null(Koble(t, o, leser));
        LeggTil(t, Sym(o, "usent"), 1300, 150);
        var naer = LeggTil(t, Sym(o, "usent"), 500, 150);
        Assert.Equal(naer.Id, Koble(t, o, leser)!.B);
        Assert.Null(Koble(t, o, leser));
        Assert.Equal("US-02", naer.Kode);
    }

    [Fact]
    public void Foreslaar_etter_areal_rom_og_doer_men_ikke_det_som_staar_der()
    {
        var (t, o) = (Plan(), Standard());
        o.Regler = [new() { Rom = "kontor", Symbol = "nett", Per = "m2", Tall = 6 }, new() { Rom = "kontor", Symbol = "royk" }, new() { Rom = ElektroTegningOppsett.Dor, Symbol = "leser", Per = ElektroTegningOppsett.Dor }];
        t.Dorer = [new() { X = 300, Y = 150, Navn = "D1" }];
        LeggTil(t, Sym(o, "nett"), 150, 150);
        var f = Foresla(t, o);
        // 20 m² gir fire uttak, og ett står der allerede.
        Assert.Equal(3, f.Single(x => x.Symbol.Id == "nett").Punkter.Count);
        Assert.Single(f.Single(x => x.Symbol.Id == "royk").Punkter);
        Assert.False(f.Single(x => x.Dor).Med);
        Bruk(t, o, f);
        Assert.Equal(5, t.Utstyr.Count);
        Assert.All(t.Utstyr, u => Assert.Equal("Kontor", RomNavn(t, u)));
        Assert.DoesNotContain(Foresla(t, o), x => !x.Dor);
    }

    [Fact]
    public async Task Eksemplene_kobler_alle_symboler_og_overskriver_ikke_egne_valg()
    {
        var o = await _s.OppsettAsync();
        await _e.LagreProduktAsync(new ElektroProdukt { Navn = "Min leser", Timer = 2 });
        var min = (await _e.ProdukterAsync()).Single();
        Sym(o, "leser").Produkter = [min.Id];
        o.Kabler[0].Kost = 99;
        await _s.LagreOppsettAsync(o);
        await _s.LeggInnEksemplerAsync();
        await _s.LeggInnEksemplerAsync();
        o = await _s.OppsettAsync();
        Assert.Equal([min.Id], Sym(o, "leser").Produkter);
        Assert.Equal(99, o.Kabler[0].Kost);
        Assert.All(o.Symboler, s => Assert.Single(s.Produkter));
        Assert.Equal(o.Symboler.Count, (await _e.ProdukterAsync()).Count);
        Assert.All(o.Regler, r => Assert.NotNull(Symbol(o, r.Symbol)));
        // Hvert symbol har egen forkortelse, et ikon som finnes, og noe gyldig å kobles til.
        Assert.Equal(o.Symboler.Count, o.Symboler.Select(s => s.Kode).Distinct().Count());
        Assert.All(o.Symboler, s => Assert.True(Ikoner.ContainsKey(s.Ikon) && (s.Til is null || Symbol(o, s.Til) is not null) && o.Kabler.Any(k => k.Id == s.Kabel)));
    }

    [Fact]
    public async Task Tegningen_blir_deler_i_tilbudet_og_byttes_ut_ved_oppdatering()
    {
        var (t, o) = await Klar();
        var i = Les<TegningInnhold>(t.Innhold);
        LeggTil(i, Sym(o, "skap"), 1000, 400);
        Koble(i, o, LeggTil(i, Sym(o, "nett"), 150, 150));
        Koble(i, o, LeggTil(i, Sym(o, "nett"), 180, 150));
        LeggTil(i, Sym(o, "kuppel"), 400, 150).St = Finnes;
        LeggTil(i, Sym(o, "royk"), 400, 160).St = Fjernes;
        Assert.Equal(1, await _s.LagreAsync(t.Id, 0, i, 1));
        Assert.Equal("Velg en kunde først.", (await _s.TilTilbudAsync(t.Id, null, null)).Feil);

        var kunde = new Kunde { Navn = "Kari", Type = KundeType.Privatperson };
        _db.Kunder.Add(kunde);
        await _db.SaveChangesAsync();
        var (id, feil) = await _s.TilTilbudAsync(t.Id, kunde, null);
        Assert.Null(feil);
        var tilbud = (await _e.HentAsync(id!.Value))!;
        var innhold = ElektroBeregning.Les<ElektroInnhold>(tilbud.Innhold);
        Assert.Equal("1. etasje", tilbud.Navn);
        Assert.Equal(["Gang", "Kontor", "Utstyr utenfor rom", "Kabel og føring"], innhold.Deler.Select(d => d.Navn));
        var uttak = Assert.Single(innhold.Deler[1].Linjer);
        Assert.Equal((2, 310m, 0.8m), (uttak.Antall, uttak.Materiell, uttak.Timer));
        Assert.Equal("Demontering av røykdetektor", Assert.Single(innhold.Deler[0].Linjer).Navn);
        Assert.True(innhold.Deler[3].Linjer.Single().Antall > 30);

        innhold.Deler.Insert(0, new ElektroDel { Navn = "Egen del", Linjer = [new() { Navn = "Rigg", Timer = 1 }] });
        Assert.True(await _e.LagreAsync(tilbud, innhold));
        i.Utstyr.RemoveAll(u => u.S == "nett");
        Rydd(i, o);
        Assert.Empty(i.Kabler);
        await _s.LagreAsync(t.Id, 1, i, 1);
        Assert.Equal(id, (await _s.TilTilbudAsync(t.Id, null, null)).TilbudId);
        innhold = ElektroBeregning.Les<ElektroInnhold>((await _e.HentAsync(id.Value))!.Innhold);
        Assert.Equal(["Egen del", "Gang", "Utstyr utenfor rom"], innhold.Deler.Select(d => d.Navn));

        await _db.ElektroTilbud.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ElektroStatus.Signert));
        Assert.Contains("signert", (await _s.TilTilbudAsync(t.Id, null, null)).Feil);
    }

    [Fact]
    public async Task To_som_lagrer_samtidig_overskriver_ikke_hverandre()
    {
        var (t, _) = await Klar();
        Assert.Equal(1, await _s.LagreAsync(t.Id, 0, Plan(), 10));
        Assert.Null(await _s.LagreAsync(t.Id, 0, new TegningInnhold(), 0));
        Assert.Equal(2, Les<TegningInnhold>((await _s.HentAsync(t.Id))!.Innhold).Rom.Count);
    }

    [Fact]
    public async Task Ny_versjon_beholder_utstyret_og_sletting_tar_med_filen()
    {
        var (t, o) = await Klar();
        var i = Les<TegningInnhold>(t.Innhold);
        LeggTil(i, Sym(o, "nett"), 700, 450);
        await _s.LagreAsync(t.Id, 0, i, 1);
        var (lest, _) = ElektroTegningService.Klargjor("ny.png", Png(700, 900), "image/png", null);
        await _s.ByttFilAsync(t.Id, lest!);
        i = Les<TegningInnhold>((await _s.HentAsync(t.Id))!.Innhold);
        Assert.Equal((1800, 900, 50), (i.H, i.Utstyr[0].Y, i.M));
        Assert.Equal(1, await _db.ElektroFiler.CountAsync());
        await _s.LeggTilDokumentAsync("krav.pdf", "application/pdf", [1, 2]);
        await _s.SlettAsync(t.Id);
        Assert.Equal("krav.pdf", (await _db.ElektroFiler.SingleAsync()).Navn);
        await _s.SlettDokumentAsync((await _s.DokumenterAsync()).Single().Id);
        Assert.Empty(await _s.DokumenterAsync());
    }

    [Fact]
    public void Leser_maalestokk_rom_og_vegger_fra_pdf()
    {
        // A4 på høykant i 1:100. Rommet er 4 x 5 m, altså 113,4 x 141,7 punkter.
        static PdfPlan.P P(double x, double y) => new(x, y);
        const double m = 72 / 0.0254 / 100;
        var (x, y) = (100.0, 100.0);
        List<PdfPlan.Strek> vegger = [new(P(x, y), P(x + 4 * m, y)), new(P(x, y + 5 * m), P(x + 4 * m, y + 5 * m)), new(P(x, y), P(x, y + 5 * m)), new(P(x + 4 * m, y), P(x + 4 * m, y + 5 * m)), new(P(x, y + 90), P(x + 4 * m, y + 90))];
        var side = new PdfPlan.Side(595, 842, [new(P(150, 160), 8, "Møterom"), new(P(150, 172), 8, "20,0m²"), new(P(500, 800), 8, "1:100")], [], vegger);
        var i = new TegningInnhold();
        ElektroTegningService.LesPlan(side, i);
        Assert.Equal(100, i.Skala);
        Assert.Equal(1400 / (595 * 0.0254 / 72 * 100), i.M, 3);
        var rom = Assert.Single(i.Rom);
        Assert.Equal(("Møterom", "mote", 20.0), (rom.Navn, rom.Type, rom.M2));
        Assert.Equal(4, rom.B / i.M, 1);
        Assert.Equal(5, rom.H / i.M, 1);
        side.Ord.Add(new(P(500, 820), 8, "1:50"));
        Assert.Null(PlanDorLeser.LesSkala(side));
    }

    [Fact]
    public async Task Pdf_har_tegning_og_lister_og_tekst_fra_brukeren_er_trygg_i_svg()
    {
        var (t, o) = await Klar();
        var i = Les<TegningInnhold>(t.Innhold);
        LeggTil(i, Sym(o, "skap"), 900, 300);
        var u = LeggTil(i, Sym(o, "kuppel"), 400, 150);
        u.Kode = "<script>";
        o.Kabler[0].Farge = "\"/><script>";
        Koble(i, o, LeggTil(i, Sym(o, "nett"), 200, 200));
        Assert.DoesNotContain("<script", ElektroTegningPdf.Svg(i, o));
        var pdf = ElektroTegningPdf.Lag(t, i, await _s.OppsettAsync(), await _e.ProdukterAsync(), Png(), null, new PdfLogo(new Miljo()));
        Assert.True(pdf.Length > 3000);
        Assert.NotNull(ElektroTegningPdf.Miniatyr(Png()));
        Assert.Null(ElektroTegningPdf.Miniatyr([1, 2, 3]));
    }

    [Fact]
    public void Regelverket_kan_leses_og_sokes_i_og_alle_lenker_treffer()
    {
        Assert.Equal(12, ElektroRegelverk.Alle.Count);
        Assert.All(ElektroRegelverk.Alle, d => Assert.True(d.Deler.Length > 10 && d.Kort.Bruk != "" && d.Url.StartsWith("https://lovdata.no/")));
        Assert.Contains(ElektroRegelverk.Sok("samsvar dokumentasjon"), t => t.D.Nokkel == "1998-11-06-1060" && t.D.Deler[t.Nr].T.StartsWith("§ 12."));
        Assert.Empty(ElektroRegelverk.Sok(" "));
        var rot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../PortalItlock.Web/wwwroot"));
        Assert.All(ElektroRegelverk.Skjemaer, f => Assert.True(File.Exists(rot + f.Url), f.Url));
    }

    [Fact]
    public void Tegningen_sjekkes_mot_regelverket()
    {
        var (t, o) = (Plan(), Standard());
        Assert.Empty(ElektroRegelverk.Kontroll(t, o));
        t.Rom.Add(new TegningRom { Id = 3, Navn = "Stue", Type = "stue", X = 100, Y = 400, B = 200, H = 200 });
        t.Rom.Add(new TegningRom { Id = 4, Navn = "Kjøkken", Type = "kjokken", X = 400, Y = 400, B = 200, H = 200 });
        foreach (var s in new[] { "nett", "kuppel", "stikk", "lader", "elsl", "royk" }) { LeggTil(t, Sym(o, s), 200, 500); }
        var krav = ElektroRegelverk.Kontroll(t, o);
        Assert.All(krav.Where(k => k.Lenke.StartsWith("/elektro/regler")), k => Assert.Contains("&p=", k.Lenke));
        var royk = Assert.Single(krav, k => k.Tittel.StartsWith("Røykvarsler kan"));
        Assert.Contains("Kjøkken", royk.Tekst);
        Assert.DoesNotContain("Stue", royk.Tekst.Split('.')[0]);
        Assert.Contains(krav, k => k.Mangler && k.Tekst.Contains("ST-01"));
        t.Utstyr.ForEach(u => u.Kurs = "1");
        Assert.DoesNotContain(ElektroRegelverk.Kontroll(t, o), k => k.Tittel.StartsWith("Kurs"));
        var antall = o.Regler.Count;
        Assert.Equal(3, antall);
        Assert.Equal(0, ElektroRegelverk.LeggTil(o, ElektroRegelverk.Regler()));
    }

    [Fact]
    public async Task Tegninger_kan_hentes_for_ett_tilbud()
    {
        await Klar();
        Assert.Single(await _s.AlleAsync());
        Assert.Empty(await _s.AlleAsync(99));
    }

    [Fact]
    public void Kameraet_ser_ikke_gjennom_vegger_og_skap_og_kurs_lagres()
    {
        var u = new TegningUtstyr { Id = 1, S = "kuppel", X = 100, Y = 100, Rot = 0, V = 90, R = 8, Skap = "UF1", Kurs = "12, C16" };
        var vegg = new TegningVegg { Id = 2, X1 = 200, Y1 = 0, X2 = 200, Y2 = 120 };
        Assert.Contains(ElektroTegningPdf.Dekning(u, [], 400), p => p.X > 499);
        var flate = ElektroTegningPdf.Dekning(u, [vegg], 400);
        Assert.All(flate.Where(p => p.Y <= 119), p => Assert.True(p.X <= 200.01));
        Assert.Contains(flate, p => p.Y > 140 && p.X > 400);
        var t = Plan();
        (t.Utstyr, t.Vegger) = ([u], [vegg, new TegningVegg { Id = 3, X1 = double.NaN }]);
        Rydd(t, Standard());
        var lest = Les<TegningInnhold>(Skriv(t));
        Assert.Single(lest.Vegger);
        Assert.Equal(("UF1", "12, C16"), (lest.Utstyr[0].Skap, lest.Utstyr[0].Kurs));
        Assert.Empty(Les<TegningInnhold>("{}").Vegger);
    }

    [Fact]
    public void Ugyldige_filer_avvises_og_oedelagt_innhold_ryddes()
    {
        Assert.NotNull(ElektroTegningService.Klargjor("x.svg", "<svg/>"u8.ToArray(), "image/svg+xml", null).Feil);
        Assert.NotNull(ElektroTegningService.Klargjor("x.png", [1, 2, 3], "image/png", null).Feil);
        var (t, o) = (Plan(), Standard());
        var a = LeggTil(t, Sym(o, "nett"), 1, 1);
        t.Utstyr.Add(new TegningUtstyr { Id = 99, S = "finnes-ikke" });
        t.Kabler.Add(new TegningKabel { Id = 98, A = a.Id, B = 99, T = "data" });
        Rydd(t, o);
        Assert.Single(t.Utstyr);
        Assert.Empty(t.Kabler);
        Assert.Empty(Les<TegningInnhold>("{ikke json").Utstyr);
    }

    [Theory]
    [InlineData("Møterom 2", "mote")]
    [InlineData("Korridor", "gang")]
    [InlineData("HC-toalett", "bad")]
    [InlineData("Kontorlandskap", "kontor")]
    [InlineData("Serverrom", "teknisk")]
    [InlineData(null, "annet")]
    public void Romtype_gjettes_fra_navnet(string? navn, string type) => Assert.Equal(type, RomType(navn));

    private sealed class Miljo : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PortalItlock.Web", "wwwroot"));
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }
}
