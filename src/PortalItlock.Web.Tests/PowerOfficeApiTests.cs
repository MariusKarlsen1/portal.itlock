using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Kallene mot PowerOffice Go API v2, sjekket mot API-beskrivelsene (Swagger):
// innlogging med applikasjons- og klientnøkkel, testmiljøet under /Demo/,
// salgsordre som utkast med ekstern referanse, ingen dobbel sending, og 429 prøves igjen.
public class PowerOfficeApiTests
{
    private sealed class FalskPowerOffice(Func<HttpRequestMessage, string?, HttpResponseMessage> svar) : HttpMessageHandler
    {
        public List<(HttpMethod Metode, string Sti, string? Body, HttpRequestMessage Req)> Kall { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Kall.Add((request.Method, request.RequestUri!.PathAndQuery, body, request));
            return svar(request, body);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode kode = HttpStatusCode.OK) =>
        new(kode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Token() => Json("""{"access_token":"tok","expires_in":1200}""");

    // Ny klientnøkkel per test, så tokenlageret ikke deles mellom testene.
    private static PowerOfficeService Lag(HttpMessageHandler handler, string? klient = null) =>
        new(new HttpClient(handler), new PowerOfficeService.Nokler("app-nokkel", "abo-nokkel", klient ?? "klient-" + Guid.NewGuid(), true));

    [Fact]
    public async Task Innlogging_bruker_basic_auth_med_app_og_klientnokkel_og_testmiljoet()
    {
        var falsk = new FalskPowerOffice((req, _) =>
            req.RequestUri!.AbsolutePath.EndsWith("/OAuth/Token") ? Token() : Json("""{"ClientName":"Testfirma AS","InvalidPrivileges":[]}"""));

        var svar = await Lag(falsk, "klient-1").TestAsync();

        Assert.True(svar.Ok);
        Assert.Equal("Testfirma AS", svar.Firma);
        var token = falsk.Kall[0];
        Assert.Equal("/Demo/OAuth/Token", token.Sti);
        Assert.Equal("Basic", token.Req.Headers.Authorization!.Scheme);
        Assert.Equal("app-nokkel:klient-1", Encoding.UTF8.GetString(Convert.FromBase64String(token.Req.Headers.Authorization.Parameter!)));
        Assert.Equal("abo-nokkel", token.Req.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
        Assert.Equal("grant_type=client_credentials", token.Body);
        var kall = falsk.Kall[1];
        Assert.Equal("/Demo/v2/ClientIntegrationInformation", kall.Sti);
        Assert.Equal("Bearer tok", kall.Req.Headers.Authorization!.ToString());
        Assert.Equal("abo-nokkel", kall.Req.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
    }

    [Fact]
    public async Task Tokenet_gjenbrukes_til_det_snart_gaar_ut()
    {
        var falsk = new FalskPowerOffice((req, _) =>
            req.RequestUri!.AbsolutePath.EndsWith("/OAuth/Token") ? Token() : Json("""{"ClientName":"A"}"""));
        var po = Lag(falsk);

        await po.TestAsync();
        await po.TestAsync();

        Assert.Single(falsk.Kall, k => k.Sti.EndsWith("/OAuth/Token"));
    }

    [Fact]
    public async Task Salgsordre_sendes_som_utkast_med_ekstern_referanse_pris_og_rabatt()
    {
        var falsk = new FalskPowerOffice((req, _) =>
        {
            var sti = req.RequestUri!.PathAndQuery;
            if (sti.EndsWith("/OAuth/Token")) return Token();
            if (req.Method == HttpMethod.Get && sti.Contains("/SalesOrders")) return Json("[]");
            return Json("""{"Id":"6f1c2c0e-1111-4c4c-9a9a-123456789abc","SalesOrderNo":10042}""", HttpStatusCode.Created);
        });

        var (ordre, feil) = await Lag(falsk).OpprettOrdreAsync(new PowerOfficeService.Ordre(55, "fk-ao-7", "Ola Nordmann", "Arbeidsordre 7",
        [
            new("Husk å låse bakdøren", 0, 0, Tekst: true),
            new("Sylinder", 2, 450.5m, "SYL-1", 200, 10),
            new("Arbeid", 1.5m, 900, "ARB")
        ]));

        Assert.Null(feil);
        Assert.Equal(10042, ordre!.Nummer);
        var post = falsk.Kall.Single(k => k.Metode == HttpMethod.Post && k.Sti == "/Demo/v2/SalesOrders/Complete");
        using var doc = JsonDocument.Parse(post.Body!);
        var r = doc.RootElement;
        Assert.Equal(55, r.GetProperty("CustomerId").GetInt64());
        Assert.Equal("fk-ao-7", r.GetProperty("ExternalImportReference").GetString());
        Assert.Equal("Draft", r.GetProperty("SalesOrderStatus").GetString());
        Assert.Equal("Ola Nordmann", r.GetProperty("CustomerReference").GetString());
        var linjer = r.GetProperty("SalesOrderLines").EnumerateArray().ToList();
        Assert.Equal("Text", linjer[0].GetProperty("LineType").GetString());
        Assert.False(linjer[0].TryGetProperty("ProductCode", out _));
        Assert.Equal("SYL-1", linjer[1].GetProperty("ProductCode").GetString());
        Assert.Equal(450.5m, linjer[1].GetProperty("ProductUnitPrice").GetDecimal());
        Assert.Equal(10m, linjer[1].GetProperty("Allowance").GetDecimal());
        Assert.Equal(200m, linjer[1].GetProperty("ProductUnitCost").GetDecimal());
        Assert.False(linjer[2].TryGetProperty("Allowance", out _));
        Assert.Equal(3, linjer[2].GetProperty("SortOrder").GetInt32());
    }

    [Fact]
    public async Task Finnes_ordren_fra_for_lages_ingen_ny()
    {
        var falsk = new FalskPowerOffice((req, _) =>
        {
            var sti = req.RequestUri!.PathAndQuery;
            if (sti.EndsWith("/OAuth/Token")) return Token();
            return Json("""[{"Id":"6f1c2c0e-1111-4c4c-9a9a-123456789abc","SalesOrderNo":10001}]""");
        });

        var (ordre, feil) = await Lag(falsk).OpprettOrdreAsync(new PowerOfficeService.Ordre(1, "fk-ao-1", null, null, [new("Arbeid", 1, 100, "ARB")]));

        Assert.Null(feil);
        Assert.Equal(10001, ordre!.Nummer);
        Assert.Contains(falsk.Kall, k => k.Sti.Contains("externalImportReferences=fk-ao-1"));
        Assert.DoesNotContain(falsk.Kall, k => k.Metode == HttpMethod.Post && k.Sti.Contains("SalesOrders"));
    }

    [Fact]
    public async Task For_mange_kall_venter_og_prover_igjen()
    {
        var forsok = 0;
        var falsk = new FalskPowerOffice((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/OAuth/Token")) return Token();
            return ++forsok == 1 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : Json("""{"ClientName":"A"}""");
        });

        var svar = await Lag(falsk).TestAsync();

        Assert.True(svar.Ok);
        Assert.Equal(2, forsok);
    }

    [Fact]
    public async Task Feil_klientnokkel_gir_forstaelig_melding()
    {
        var falsk = new FalskPowerOffice((_, _) => Json("""{"error":"invalid_client"}""", HttpStatusCode.BadRequest));

        var svar = await Lag(falsk).TestAsync();

        Assert.False(svar.Ok);
        Assert.Contains("godtok ikke applikasjonsnøkkelen eller klientnøkkelen", svar.Feil);
    }

    [Theory]
    [InlineData("https://full-kontroll.no/login", "https://full-kontroll.no/poweroffice/tilkoblet")]
    [InlineData("https://full-kontroll.no/", "https://full-kontroll.no/poweroffice/tilkoblet")]
    [InlineData(null, "https://full-kontroll.no/poweroffice/tilkoblet")]
    public void Tilbake_adressen_bruker_bare_domenet(string? portal, string forventet) =>
        Assert.Equal(forventet, PowerOfficeService.TilbakeAdresse(portal));

    [Fact]
    public async Task Anforselstegn_rundt_nokler_fjernes()
    {
        Assert.Equal("abc-123", PowerOfficeService.Rens("  \"abc-123\" "));
        Assert.Equal("abc-123", PowerOfficeService.Rens("“abc-123”"));
        var falsk = new FalskPowerOffice((req, _) =>
            req.RequestUri!.AbsolutePath.EndsWith("/OAuth/Token") ? Token() : Json("""{"ClientName":"A"}"""));
        var nokler = new PowerOfficeService.Nokler(PowerOfficeService.Rens("\"app\""), PowerOfficeService.Rens("\"abo\""), PowerOfficeService.Rens("\"klient-" + Guid.NewGuid() + "\""), true);

        await new PowerOfficeService(new HttpClient(falsk), nokler).TestAsync();

        Assert.Equal("abo", falsk.Kall[0].Req.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
    }

    [Fact]
    public async Task Feil_abonnementsnokkel_sies_tydelig()
    {
        var falsk = new FalskPowerOffice((_, _) => Json("""{ "statusCode": 401, "message": "Access denied due to invalid subscription key." }""", HttpStatusCode.Unauthorized));

        var svar = await Lag(falsk).TestAsync();

        Assert.False(svar.Ok);
        Assert.Contains("abonnementsnøkkelen", svar.Feil);
    }

    [Fact]
    public async Task Tilkobling_sender_applikasjonsnokkel_og_tilbake_adresse_uten_token()
    {
        var falsk = new FalskPowerOffice((_, _) => Json("""{"TemporaryUrl":"https://go.poweroffice.net/onboarding/abc"}"""));
        var po = new PowerOfficeService(new HttpClient(falsk), new PowerOfficeService.Nokler("app-nokkel", "abo-nokkel", null, true));

        var start = await po.StartTilkoblingAsync("https://full-kontroll.no/poweroffice/tilkoblet", "912 345 678");

        Assert.Equal("https://go.poweroffice.net/onboarding/abc", start.Adresse);
        var kall = Assert.Single(falsk.Kall);
        Assert.Equal("/Demo/v2/Onboarding/Initiate", kall.Sti);
        Assert.Null(kall.Req.Headers.Authorization);
        using var doc = JsonDocument.Parse(kall.Body!);
        Assert.Equal("app-nokkel", doc.RootElement.GetProperty("ApplicationKey").GetString());
        Assert.Equal("https://full-kontroll.no/poweroffice/tilkoblet", doc.RootElement.GetProperty("RedirectUri").GetString());
        Assert.Equal("912345678", doc.RootElement.GetProperty("ClientOrganizationNo").GetString());
    }

    // ---------- Akonto hele veien: kunde, vare og salgsordre ----------

    private static ApplicationDbContext LagDb(out SqliteConnection connection)
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        return db;
    }

    [Fact]
    public async Task Akonto_oppretter_kunde_og_diverse_vare_og_sendes_bare_en_gang()
    {
        using var db = LagDb(out var con);
        using var _ = con;
        var kunde = new Kunde { Navn = "Birkelia borettslag (test)", OrgNr = "999 888 777", Postnr = "4400", Sted = "Flekkefjord" };
        var prosjekt = new Prosjekt { Navn = "Blokk C", Kunde = kunde };
        var akonto = new ProsjektAkonto { Prosjekt = prosjekt, Nr = 1, Milepael = "Oppstart" };
        db.ProsjektAkontoer.Add(akonto);
        await db.SaveChangesAsync();

        var falsk = new FalskPowerOffice((req, body) =>
        {
            var sti = req.RequestUri!.PathAndQuery;
            if (sti.EndsWith("/OAuth/Token")) return Token();
            if (req.Method == HttpMethod.Get) return Json("[]");
            if (sti.EndsWith("/Customers")) return Json("""{"Id":501,"Number":10001,"Name":"Birkelia borettslag (test)"}""", HttpStatusCode.Created);
            if (sti.EndsWith("/Products")) return Json("""{"Id":77,"Code":"FK-DIV","Name":"Diverse fra Full Kontroll"}""", HttpStatusCode.Created);
            return Json("""{"Id":"6f1c2c0e-1111-4c4c-9a9a-123456789abc","SalesOrderNo":20001}""", HttpStatusCode.Created);
        });
        var synk = new PowerOfficeSyncService(db, Lag(falsk));

        var (ok, feil) = await synk.SendAkontoAsync(akonto.Id, 25000);
        var (ok2, _) = await synk.SendAkontoAsync(akonto.Id, 25000);

        Assert.True(ok, feil);
        Assert.True(ok2);
        Assert.Equal(501, kunde.PowerOfficeKundeId);
        Assert.Equal(AkontoStatus.Sendt, akonto.Status);
        Assert.Equal("20001", akonto.TripletexOrdreNummer);
        Assert.NotNull(akonto.PowerOfficeOrdreId);
        Assert.Single(falsk.Kall, k => k.Metode == HttpMethod.Post && k.Sti.EndsWith("/SalesOrders/Complete"));

        var nyKunde = falsk.Kall.Single(k => k.Metode == HttpMethod.Post && k.Sti.EndsWith("/Customers"));
        using var kdoc = JsonDocument.Parse(nyKunde.Body!);
        Assert.Equal("999888777", kdoc.RootElement.GetProperty("OrganizationNumber").GetString());
        Assert.Equal($"fk-kunde-{kunde.Id}", kdoc.RootElement.GetProperty("ExternalImportReference").GetString());
        Assert.Equal("4400", kdoc.RootElement.GetProperty("MailAddress").GetProperty("ZipCode").GetString());

        var ordre = falsk.Kall.Single(k => k.Sti.EndsWith("/SalesOrders/Complete"));
        using var odoc = JsonDocument.Parse(ordre.Body!);
        Assert.Equal(501, odoc.RootElement.GetProperty("CustomerId").GetInt64());
        Assert.Equal($"fk-akonto-{akonto.Id}", odoc.RootElement.GetProperty("ExternalImportReference").GetString());
        Assert.Equal("FK-DIV", odoc.RootElement.GetProperty("SalesOrderLines")[0].GetProperty("ProductCode").GetString());
    }
}
