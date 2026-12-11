using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Kreditering av fakturerte ordrer (hele og deler), og kopiering av ordre.
public class KrediteringTests : IDisposable
{
    private sealed class Falsk(Func<HttpRequestMessage, string?, string> svar) : HttpMessageHandler
    {
        public List<(HttpMethod Metode, string Sti, string? Body)> Kall { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Kall.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            var json = request.RequestUri.PathAndQuery.Contains("token/session") ? """{"value":{"token":"t"}}""" : svar(request, body);
            var feil = json.StartsWith("FEIL");
            return new(feil ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.OK) { Content = new StringContent(feil ? """{"message":"nei"}""" : json, Encoding.UTF8, "application/json") };
        }
    }

    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly DbContextOptions<ApplicationDbContext> _opts;
    private readonly int _ordre, _kundeB, _lager, _sylinder;

    public KrediteringTests()
    {
        _conn.Open();
        _opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options;
        using var db = Ny();
        db.Database.EnsureCreated();
        var a = new Kunde { Navn = "Testkunde AS", TripletexKundenummer = "10001" };
        var b = new Kunde { Navn = "Testrør AS", Adresse = "Testveien 2" };
        var syl = new Component { Navn = "Sylinder", ILagerstyring = true };
        var lager = new Lager { Navn = "Hovedlager" };
        db.AddRange(a, b, syl, lager);
        db.SaveChanges();
        var o = new Arbeidsordre
        {
            Tittel = "Nøkler", KundeId = a.Id, ErDirekte = true, ErDirektesalg = true, Status = ArbeidsordreStatus.Fakturert,
            FakturertDato = DateTime.Today, FullfortDato = DateTime.Today, Adresse = "Gamleveien 1", Referanse = "Kari",
            TripletexOrdreId = 77, TripletexOrdreSendtDato = DateTime.Today,
            Varer = [new() { Navn = "Sylinder", ComponentId = syl.Id, Antall = 3, Utpris = 1000, Plukket = true }, new() { Navn = "Gebyr", Antall = 1, Utpris = 200 }]
        };
        db.Add(o);
        db.SaveChanges();
        db.LagerBevegelser.Add(new LagerBevegelse { ComponentId = syl.Id, LagerId = lager.Id, Antall = -3, Type = LagerBevegelseType.Forbruk, ArbeidsordreId = o.Id });
        db.SaveChanges();
        (_ordre, _kundeB, _lager, _sylinder) = (o.Id, b.Id, lager.Id, syl.Id);
    }

    private ApplicationDbContext Ny() => new(_opts);
    public void Dispose() => _conn.Dispose();

    private static TripletexService Ttx(HttpMessageHandler h) =>
        new(new HttpClient(h) { BaseAddress = new Uri("https://api-test.tripletex.tech/v2/") },
            new TripletexService.Nokler("c-" + Guid.NewGuid(), "e-" + Guid.NewGuid(), true), 1);

    private static string Fakturaer(bool kreditert = false) =>
        "{\"values\":[{\"id\":501,\"invoiceNumber\":1066,\"invoiceDate\":\"2026-12-10\",\"amountExcludingVat\":3200,\"isCreditNote\":false,\"isCredited\":"
        + (kreditert ? "true" : "false") + ",\"orders\":[{\"id\":77}]},{\"id\":502,\"invoiceNumber\":1067,\"amountExcludingVat\":9,\"isCreditNote\":false,\"orders\":[{\"id\":78}]}]}";

    private KrediteringService.Valg Valg(bool hele, KrediteringService.Grunnlag g, decimal antall = 0, string? epost = null, bool bare = false) =>
        new(hele, g.Linjer.ToDictionary(l => l.Nokkel, l => l.Navn == "Sylinder" ? antall : 0), g.Linjer.Where(l => l.KanLager).Select(l => l.Nokkel).ToHashSet(),
            _lager, DateTime.Today, epost, "feil kunde", bare, null, "Ola Nordmann");

    private async Task<KrediteringService.Resultat> Krediter(bool hele, decimal antall = 0, TripletexService? t = null, string? epost = null, bool bare = false)
    {
        await using var db = Ny();
        var s = new KrediteringService(db, new LagerService(db));
        var g = await s.HentAsync(_ordre, true, t);
        return await s.KrediterAsync(_ordre, Valg(hele, g!, antall, epost, bare), true, t);
    }

    [Fact]
    public async Task Hele_lager_kreditnota_i_tripletex_og_legger_varene_tilbake()
    {
        var f = new Falsk((r, _) => r.Method == HttpMethod.Put ? """{"value":{"id":600,"invoiceNumber":1068}}""" : Fakturaer());
        var r = await Krediter(true, t: Ttx(f), epost: "post@testkunde.no");
        Assert.True(r.Ok, r.Melding);

        var put = Assert.Single(f.Kall, k => k.Metode == HttpMethod.Put && k.Sti.Contains("createCreditNote"));
        Assert.Contains("/invoice/501/:createCreditNote", put.Sti);
        Assert.Contains("sendToCustomer=true", put.Sti);
        Assert.Contains("creditNoteEmail=post%40testkunde.no", put.Sti);

        await using var db = Ny();
        var k = await db.OrdreKrediteringer.Include(x => x.Linjer).SingleAsync();
        Assert.True(k.ErHelt);
        Assert.Equal("1068", k.KreditnotaNummer);
        Assert.Equal("1066", k.FakturaNummer);
        Assert.Equal(3200, k.Belop);
        Assert.Equal(0, await db.LagerBevegelser.Where(b => b.ComponentId == _sylinder).SumAsync(b => b.Antall));
        var (fakt, _) = await PortalFakturaer.HentAsync(db, DateTime.Today, DateTime.Today);
        Assert.Equal(0, fakt.Sum(x => x.ErKreditnota ? -x.Belop : x.Belop));
        Assert.Equal(0, (await RapportData.HentAsync(db, DateTime.Today, DateTime.Today)).Sum(x => x.Sum));

        Assert.False((await Krediter(true, t: Ttx(f))).Ok);
    }

    [Fact]
    public async Task Feil_i_tripletex_endrer_ingenting()
    {
        var f = new Falsk((r, _) => r.Method == HttpMethod.Put ? "FEIL" : Fakturaer());
        Assert.False((await Krediter(true, t: Ttx(f))).Ok);
        Assert.False((await Krediter(true, t: Ttx(new Falsk((_, _) => """{"values":[]}""")))).Ok);
        await using var db = Ny();
        Assert.Empty(db.OrdreKrediteringer);
        Assert.Equal(-3, await db.LagerBevegelser.SumAsync(b => b.Antall));
    }

    [Fact]
    public async Task Allerede_kreditert_i_tripletex_registreres_bare_her()
    {
        var f = new Falsk((_, _) => Fakturaer(true));
        Assert.True((await Krediter(true, t: Ttx(f))).Ok);
        Assert.DoesNotContain(f.Kall, k => k.Sti.Contains("createCreditNote"));
    }

    [Fact]
    public async Task Deler_sendes_som_minusordre_og_resten_kan_krediteres_etterpa()
    {
        var f = new Falsk((r, b) =>
        {
            var s = r.RequestUri!.PathAndQuery;
            return s.Contains("/invoice") ? Fakturaer()
                : s.Contains("orderline/list") ? """{"values":[]}"""
                : s.Contains("/order") && r.Method == HttpMethod.Post ? """{"value":{"id":90,"number":"90"}}"""
                : s.Contains("/customer") ? """{"values":[{"id":5,"name":"Testkunde AS","customerNumber":10001}],"value":{"id":5,"name":"Testkunde AS","customerNumber":10001}}"""
                : """{"values":[]}""";
        });
        var r = await Krediter(false, 1, Ttx(f));
        Assert.True(r.Ok, r.Melding);
        var linjer = Assert.Single(f.Kall, k => k.Sti.Contains("orderline/list")).Body!;
        Assert.Contains("\"count\":-1", linjer);
        Assert.Contains("\"unitPriceExcludingVatCurrency\":1000", linjer);
        Assert.DoesNotContain(f.Kall, k => k.Sti.Contains("createCreditNote"));

        await using (var db = Ny())
        {
            var k = await db.OrdreKrediteringer.SingleAsync();
            Assert.False(k.ErHelt);
            Assert.Equal(1000, k.Belop);
            Assert.Equal("90", k.MinusordreNummer);
            Assert.Equal(-2, await db.LagerBevegelser.SumAsync(b => b.Antall));
        }
        // Hele går ikke etter en delvis, og aldri mer enn det som er igjen.
        Assert.False((await Krediter(true, bare: true)).Ok);
        Assert.True((await Krediter(false, 50, bare: true)).Ok);
        await using var db2 = Ny();
        Assert.Equal(3000, (await db2.OrdreKrediteringer.ToListAsync()).Sum(k => k.Belop));
        Assert.False(await db2.OrdreKrediteringer.AnyAsync(k => k.ErHelt));
    }

    [Fact]
    public async Task Bare_fakturerte_ordrer_kan_krediteres()
    {
        await using (var db = Ny())
        {
            (await db.Arbeidsordre.FirstAsync()).Status = ArbeidsordreStatus.Ferdig;
            await db.SaveChangesAsync();
        }
        Assert.False((await Krediter(true)).Ok);
    }

    [Fact]
    public async Task Kopi_til_ny_kunde_har_varer_og_priser_men_ikke_gammel_faktura()
    {
        await using var db = Ny();
        var (id, feil) = await new KrediteringService(db, new LagerService(db)).KopierAsync(_ordre, _kundeB);
        Assert.Null(feil);
        await using var db2 = Ny();
        var n = await db2.Arbeidsordre.Include(a => a.Varer).FirstAsync(a => a.Id == id);
        Assert.Equal(_kundeB, n.KundeId);
        Assert.Equal(_ordre, n.KopiertFraId);
        Assert.Equal("Testveien 2", n.Adresse);
        Assert.Null(n.Referanse);
        Assert.Null(n.TripletexOrdreId);
        Assert.Null(n.FakturertDato);
        Assert.Equal(ArbeidsordreStatus.Ny, n.Status);
        Assert.Equal(3200, ArbeidsordreOkonomiBeregner.BeregnLinjer(n).Sum(l => l.Belop));
        Assert.All(n.Varer, v => Assert.False(v.Plukket));
    }

    [Fact]
    public async Task Kopi_av_ordre_fra_tilbud_far_samme_sum_uten_tilbudet()
    {
        await using var db = Ny();
        var p = new Prosjekt { Navn = "Testbygg" };
        var t = new Tilbud { Prosjekt = p, Tittel = "T", Montasjekost = 1333.33m, Linjer = [new() { Navn = "Sylinder", ComponentId = _sylinder, Antall = 2, Utpris = 999.90m }] };
        db.AddRange(p, t);
        await db.SaveChangesAsync();
        var o = new Arbeidsordre { Tittel = "Fra tilbud", TilbudId = t.Id, ProsjektId = p.Id, Varer = [new() { Navn = "Ekstra", Antall = -1, Utpris = 100 }] };
        db.Add(o);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var (id, _) = await new KrediteringService(db, new LagerService(db)).KopierAsync(o.Id, _kundeB);
        var n = await db.Arbeidsordre.Include(a => a.Varer).FirstAsync(a => a.Id == id);
        Assert.Null(n.TilbudId);
        Assert.Null(n.ProsjektId);
        Assert.Equal(2 * 999.90m + 1333.33m - 100, ArbeidsordreOkonomiBeregner.BeregnLinjer(n).Sum(l => l.Belop));
    }
}
