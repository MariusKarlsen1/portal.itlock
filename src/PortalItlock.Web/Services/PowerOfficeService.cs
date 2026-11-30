using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PortalItlock.Web.Services;

// PowerOffice Go API v2 for én organisasjon (se PowerOffice/PowerOffice-integrasjon.md).
//
//  - Innlogging: OAuth client credentials. Applikasjonsnøkkel (Full Kontroll) og
//    klientnøkkel (organisasjonen) gir et tilgangstoken som varer i 20 minutter.
//    Alle kall har i tillegg abonnementsnøkkelen i Ocp-Apim-Subscription-Key.
//  - Testmiljøet ligger under /Demo/ på samme vert.
//  - Grensen er 10 kall i sekundet for hele Full Kontroll (alle organisasjonene),
//    så alle kall går gjennom én felles begrensning. 429 og 503 prøves igjen.
//  - Portalen fakturerer aldri selv: ferdige ordre blir salgsordre (utkast) i Go,
//    og brukeren fakturerer der.
public sealed class PowerOfficeService(HttpClient http, PowerOfficeService.Nokler? nokler)
{
    public sealed record Nokler(string ApplikasjonsNokkel, string AbonnementsNokkel, string? KlientNokkel, bool Test);

    public const string Vert = "https://goapi.poweroffice.net/";
    public static string ApiAdresse(bool test) => Vert + (test ? "Demo/v2/" : "v2/");
    private static string TokenAdresse(bool test) => Vert + (test ? "Demo/OAuth/Token" : "OAuth/Token");

    public const string IkkeSattOpp = "PowerOffice Go er ikke koblet til for denne organisasjonen ennå.";

    // Nøkler limt inn fra e-posten til PowerOffice har ofte anførselstegn rundt
    // seg, eller mellomrom. Fjernes før bruk.
    public static string Rens(string? nokkel) =>
        (nokkel ?? "").Trim().Trim('"', '\'', '“', '”', '«', '»', '`').Trim();

    // Tilbake-adressen etter tilkoblingen. Bare domenet fra portaladressen brukes
    // (portaladressen kan ha en sti, som /login), siden PowerOffice sjekker
    // domene og sti mot adressen de har godkjent.
    public static string TilbakeAdresse(string? portalAdresse)
    {
        var domene = Uri.TryCreate(portalAdresse?.Trim(), UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : "https://full-kontroll.no";
        return domene + "/poweroffice/tilkoblet";
    }

    public bool HarPlattformNokler => nokler is not null;
    public bool ErKonfigurert => nokler is { KlientNokkel.Length: > 0 };
    public bool Test => nokler?.Test ?? true;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    // ---------- Innlogging og kall ----------

    // Tokenet gjelder én klient (organisasjon), og nøkkelen i lageret er en hash
    // av klientnøkkelen, så to organisasjoner aldri kan få hverandres token.
    private static readonly ConcurrentDictionary<string, (string Token, DateTime UtlopUtc)> Tokener = new();
    private static readonly SemaphoreSlim TokenLas = new(1, 1);

    private string TokenNokkel => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        Encoding.UTF8.GetBytes($"{nokler!.Test}|{nokler.ApplikasjonsNokkel}|{nokler.KlientNokkel}")));

    private async Task<(string? Token, string? Feil)> TokenAsync(CancellationToken ct)
    {
        if (!ErKonfigurert)
        {
            return (null, IkkeSattOpp);
        }

        var nokkel = TokenNokkel;
        // Fornyes i god tid før det går ut, ikke først når et kall får 401.
        if (Tokener.TryGetValue(nokkel, out var t) && t.UtlopUtc > DateTime.UtcNow.AddMinutes(2))
        {
            return (t.Token, null);
        }

        await TokenLas.WaitAsync(ct);
        try
        {
            if (Tokener.TryGetValue(nokkel, out t) && t.UtlopUtc > DateTime.UtcNow.AddMinutes(2))
            {
                return (t.Token, null);
            }

            await Begrensning.VentAsync(ct);
            using var req = new HttpRequestMessage(HttpMethod.Post, TokenAdresse(nokler!.Test));
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{nokler.ApplikasjonsNokkel.Trim()}:{nokler.KlientNokkel!.Trim()}")));
            req.Headers.Add("Ocp-Apim-Subscription-Key", nokler.AbonnementsNokkel.Trim());
            req.Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]);
            using var resp = await http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var miljo = nokler.Test ? "testmiljøet" : "produksjon";
                return (null, raw.Contains("subscription key", StringComparison.OrdinalIgnoreCase)
                    ? $"PowerOffice godtok ikke abonnementsnøkkelen for {miljo} ({(int)resp.StatusCode}). Lim inn «Subscription key Primary» på nytt under Innstillinger → PowerOffice, uten anførselstegn. Nøkkelen må høre til et aktivt abonnement for {miljo}."
                    : resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest
                        ? $"PowerOffice godtok ikke applikasjonsnøkkelen eller klientnøkkelen ({(int)resp.StatusCode}). Sjekk at begge hører til {miljo}, og at de er limt inn uten anførselstegn. {Kort(raw)}"
                        : $"PowerOffice svarte {(int)resp.StatusCode} ved innlogging. {Kort(raw)}");
            }

            using var doc = JsonDocument.Parse(raw);
            var token = doc.RootElement.GetProperty("access_token").GetString();
            var sek = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 1200;
            if (string.IsNullOrEmpty(token))
            {
                return (null, "PowerOffice svarte uten tilgangstoken.");
            }

            Tokener[nokkel] = (token, DateTime.UtcNow.AddSeconds(sek));
            return (token, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, $"Fikk ikke kontakt med PowerOffice: {ex.Message}");
        }
        finally
        {
            TokenLas.Release();
        }
    }

    private sealed record Svar(HttpStatusCode Status, string Innhold, HttpResponseHeaders? Hoder)
    {
        public bool Ok => (int)Status is >= 200 and < 300;
    }

    // Sender et kall med token og abonnementsnøkkel. 429 og 503 (for mange kall)
    // venter og prøver igjen, inntil fire ganger med økende ventetid.
    private async Task<Svar> KallAsync(HttpMethod metode, string sti, object? body, CancellationToken ct, bool medToken = true)
    {
        string? token = null;
        if (medToken)
        {
            var (tok, feil) = await TokenAsync(ct);
            if (tok is null)
            {
                return new Svar(HttpStatusCode.Unauthorized, feil ?? IkkeSattOpp, null);
            }
            token = tok;
        }

        var innhold = body is null ? null : JsonSerializer.Serialize(body, Json);
        for (var forsok = 1; ; forsok++)
        {
            await Begrensning.VentAsync(ct);
            using var req = new HttpRequestMessage(metode, ApiAdresse(nokler!.Test) + sti.TrimStart('/'));
            req.Headers.Add("Ocp-Apim-Subscription-Key", nokler.AbonnementsNokkel.Trim());
            req.Headers.UserAgent.ParseAdd("FullKontroll/1.0");
            if (token is not null)
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            if (innhold is not null)
            {
                req.Content = new StringContent(innhold, Encoding.UTF8, "application/json");
            }

            using var resp = await http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (resp.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && forsok < 4)
            {
                var vent = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(forsok * 2);
                await Task.Delay(vent < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : vent > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : vent, ct);
                continue;
            }
            if (resp.StatusCode == HttpStatusCode.Unauthorized && medToken)
            {
                // Tokenet kan være trukket tilbake (for eksempel når kunden fjerner integrasjonen).
                Tokener.TryRemove(TokenNokkel, out _);
            }
            return new Svar(resp.StatusCode, raw, resp.Headers);
        }
    }

    private static string Feil(string hva, Svar s)
    {
        var melding = s.Innhold;
        try
        {
            using var doc = JsonDocument.Parse(s.Innhold);
            var r = doc.RootElement;
            // ProblemDetails fra PowerOffice: title/detail og eventuelt errors per felt.
            var deler = new List<string>();
            foreach (var navn in new[] { "title", "detail", "Title", "Detail", "message", "Message" })
            {
                if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty(navn, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } tekst && !deler.Contains(tekst))
                {
                    deler.Add(tekst);
                }
            }
            if (r.ValueKind == JsonValueKind.Object && (r.TryGetProperty("errors", out var errs) || r.TryGetProperty("Errors", out errs)))
            {
                deler.Add(errs.ToString());
            }
            if (deler.Count > 0)
            {
                melding = string.Join(" ", deler);
            }
        }
        catch (JsonException)
        {
        }

        return s.Status == HttpStatusCode.Unauthorized && !s.Innhold.TrimStart().StartsWith('{')
            ? s.Innhold
            : $"PowerOffice svarte {(int)s.Status} ved {hva}: {Kort(melding)}";
    }

    private static string Kort(string? tekst) => tekst is null ? "" : tekst.Length > 400 ? tekst[..400] + " …" : tekst;

    private static T? Les<T>(string raw) => string.IsNullOrWhiteSpace(raw) ? default : JsonSerializer.Deserialize<T>(raw, Json);

    // Henter alle sider av en liste (sidestørrelse 1000).
    private async Task<(List<T> Verdier, string? Feil)> HentAlleAsync<T>(string sti, string hva, CancellationToken ct, int maksSider = 50)
    {
        var alle = new List<T>();
        const int side = 1000;
        for (var nr = 1; nr <= maksSider; nr++)
        {
            var skille = sti.Contains('?') ? "&" : "?";
            var s = await KallAsync(HttpMethod.Get, $"{sti}{skille}PageSize={side}&PageNumber={nr}", null, ct);
            if (!s.Ok)
            {
                return (alle, Feil(hva, s));
            }
            var verdier = Les<List<T>>(s.Innhold) ?? [];
            alle.AddRange(verdier);
            if (verdier.Count < side)
            {
                break;
            }
        }
        return (alle, null);
    }

    private static string Q(string verdi) => Uri.EscapeDataString(verdi);

    // ---------- Tilkobling (onboarding) ----------

    public sealed record TilkoblingStart(string? Adresse, string? Feil);

    // Første steg: PowerOffice gir en midlertidig adresse som kunden sendes til.
    // Krever bare applikasjons- og abonnementsnøkkelen, ikke klientnøkkel.
    public async Task<TilkoblingStart> StartTilkoblingAsync(string tilbakeAdresse, string? orgNr, CancellationToken ct = default)
    {
        if (nokler is null)
        {
            return new(null, "PowerOffice-nøklene til Full Kontroll mangler. De legges inn under Plattform → Innstillinger → PowerOffice.");
        }

        var body = new Dictionary<string, object?>
        {
            ["ApplicationKey"] = nokler.ApplikasjonsNokkel.Trim(),
            ["RedirectUri"] = tilbakeAdresse
        };
        var org = new string((orgNr ?? "").Where(char.IsDigit).ToArray());
        if (org.Length == 9)
        {
            body["ClientOrganizationNo"] = org;
        }

        var s = await KallAsync(HttpMethod.Post, "Onboarding/Initiate", body, ct, medToken: false);
        if (!s.Ok)
        {
            return new(null, Feil("start av tilkoblingen", s));
        }
        var svar = Les<InitiateSvar>(s.Innhold);
        return string.IsNullOrWhiteSpace(svar?.TemporaryUrl)
            ? new(null, "PowerOffice svarte uten adresse for tilkoblingen.")
            : new(svar.TemporaryUrl, null);
    }

    public sealed record TilkobletKlient(string KlientNokkel, string? Navn, string? OrgNr);

    // Siste steg: tokenet fra tilbake-adressen byttes i klientnøkler, én per firma
    // brukeren valgte hos PowerOffice.
    public async Task<(List<TilkobletKlient> Klienter, string? Epost, string? Feil)> FullforTilkoblingAsync(string onboardingToken, CancellationToken ct = default)
    {
        if (nokler is null)
        {
            return ([], null, "PowerOffice-nøklene til Full Kontroll mangler.");
        }

        var s = await KallAsync(HttpMethod.Post, "Onboarding/Finalize", new { OnboardingToken = onboardingToken }, ct, medToken: false);
        if (!s.Ok)
        {
            return ([], null, Feil("fullføring av tilkoblingen", s));
        }
        var svar = Les<FinalizeSvar>(s.Innhold);
        var klienter = (svar?.OnboardedClientsInformation ?? [])
            .Where(k => !string.IsNullOrWhiteSpace(k.ClientKey))
            .Select(k => new TilkobletKlient(k.ClientKey!, k.ClientName, k.ClientOrganizationNumber))
            .ToList();
        return (klienter, svar?.UserEmail, klienter.Count == 0 ? "PowerOffice sendte ingen klientnøkkel tilbake." : null);
    }

    // Fjerner integrasjonen hos kunden. Klientnøkkelen slutter å virke innen 20 minutter.
    public async Task<string?> FjernIntegrasjonAsync(CancellationToken ct = default)
    {
        var s = await KallAsync(HttpMethod.Delete, "Offboarding/RemoveIntegration", null, ct);
        if (ErKonfigurert)
        {
            Tokener.TryRemove(TokenNokkel, out _);
        }
        return s.Ok ? null : Feil("fjerning av integrasjonen", s);
    }

    // ---------- Test ----------

    public sealed record TestResultat(bool Ok, string? Feil, string? Firma, bool KanSendeFaktura, List<string> Mangler);

    // Leser hvilket firma nøkkelen hører til og hvilke rettigheter som mangler.
    // Endrer ingenting.
    public async Task<TestResultat> TestAsync(CancellationToken ct = default)
    {
        if (!ErKonfigurert)
        {
            return new(false, nokler is null ? "PowerOffice-nøklene til Full Kontroll mangler." : IkkeSattOpp, null, false, []);
        }

        var s = await KallAsync(HttpMethod.Get, "ClientIntegrationInformation", null, ct);
        if (!s.Ok)
        {
            return new(false, Feil("test av tilkoblingen", s), null, false, []);
        }
        var info = Les<IntegrasjonInfo>(s.Innhold);
        var trengs = new[] { "Customer_Full", "Product_Full", "SalesOrders_Full" };
        var mangler = (info?.InvalidPrivileges ?? []).Where(p => trengs.Any(t => p.StartsWith(t.Split('_')[0], StringComparison.OrdinalIgnoreCase))).ToList();
        return new(true, null, info?.ClientName, info?.AllowSendInvoice == true, mangler);
    }

    // ---------- Kunder ----------

    public sealed record PoKunde(long Id, long? Nummer, string Navn, string? OrgNr, string? Epost, string? Telefon,
        string? Adresse, string? Postnr, string? Sted, bool ErPerson, bool Arkivert, DateTimeOffset? Endret);

    private static PoKunde TilKunde(KundeSvar k) => new(
        k.Id, k.Number,
        !string.IsNullOrWhiteSpace(k.Name) ? k.Name!.Trim() : $"{k.FirstName} {k.LastName}".Trim(),
        k.OrganizationNumber, k.EmailAddress, k.PhoneNumber,
        k.MailAddress?.AddressLine1, k.MailAddress?.ZipCode, k.MailAddress?.City,
        k.IsPerson == true, k.IsArchived == true, k.LastChangedDateTimeOffset);

    public async Task<(PoKunde? Kunde, string? Feil)> HentKundeAsync(long id, CancellationToken ct = default)
    {
        var s = await KallAsync(HttpMethod.Get, $"Customers/{id}", null, ct);
        if (s.Status == HttpStatusCode.NotFound)
        {
            return (null, null);
        }
        return s.Ok && Les<KundeSvar>(s.Innhold) is { } k ? (TilKunde(k), null) : (null, Feil("henting av kunde", s));
    }

    public async Task<(List<PoKunde> Kunder, string? Feil)> FinnKunderAsync(string? orgNr = null, string? ekstern = null, CancellationToken ct = default)
    {
        var filter = !string.IsNullOrWhiteSpace(orgNr) ? $"organizationNumbers={Q(orgNr)}"
            : !string.IsNullOrWhiteSpace(ekstern) ? $"externalImportReference={Q(ekstern)}" : null;
        if (filter is null)
        {
            return ([], null);
        }
        var (liste, feil) = await HentAlleAsync<KundeSvar>($"Customers?{filter}", "søk etter kunde", ct, 1);
        return (liste.Select(TilKunde).ToList(), feil);
    }

    // Kunder endret etter et tidspunkt (null = alle).
    public async Task<(List<PoKunde> Kunder, string? Feil)> HentEndredeKunderAsync(DateTime? sidenUtc, CancellationToken ct = default)
    {
        var sti = sidenUtc is { } siden
            ? $"Customers?lastChangedDateTimeOffsetGreaterThan={Q(new DateTimeOffset(DateTime.SpecifyKind(siden, DateTimeKind.Utc)).ToString("o"))}"
            : "Customers";
        var (liste, feil) = await HentAlleAsync<KundeSvar>(sti, "henting av kunder", ct);
        return (liste.Select(TilKunde).ToList(), feil);
    }

    public sealed record KundeInput(string Navn, string? OrgNr, string? Epost, string? Telefon, string? Adresse, string? Postnr, string? Sted, string EksternReferanse);

    private static Dictionary<string, object?> KundeBody(KundeInput k)
    {
        var org = new string((k.OrgNr ?? "").Where(char.IsDigit).ToArray());
        var body = new Dictionary<string, object?>
        {
            ["Name"] = k.Navn.Trim(),
            ["EmailAddress"] = TripletexService.GyldigEpost(k.Epost),
            ["PhoneNumber"] = string.IsNullOrWhiteSpace(k.Telefon) ? null : k.Telefon.Trim(),
            ["ExternalImportReference"] = k.EksternReferanse
        };
        if (org.Length == 9)
        {
            body["OrganizationNumber"] = org;
        }
        // Adressen krever både postnummer og sted hos PowerOffice.
        if (!string.IsNullOrWhiteSpace(k.Postnr) && !string.IsNullOrWhiteSpace(k.Sted))
        {
            body["MailAddress"] = new Dictionary<string, object?>
            {
                ["AddressLine1"] = string.IsNullOrWhiteSpace(k.Adresse) ? null : k.Adresse.Trim(),
                ["ZipCode"] = k.Postnr.Trim(),
                ["City"] = k.Sted.Trim(),
                ["CountryCode"] = "NO"
            };
        }
        return body;
    }

    public async Task<(PoKunde? Kunde, string? Feil)> OpprettKundeAsync(KundeInput k, CancellationToken ct = default)
    {
        var s = await KallAsync(HttpMethod.Post, "Customers", KundeBody(k), ct);
        return s.Ok && Les<KundeSvar>(s.Innhold) is { } ny ? (TilKunde(ny), null) : (null, Feil("oppretting av kunde", s));
    }

    // ---------- Varer ----------

    public sealed record PoVare(long Id, string Kode, string Navn, decimal? Pris, decimal? Kost);

    public async Task<(List<PoVare> Varer, string? Feil)> HentVarerAsync(IEnumerable<string> koder, CancellationToken ct = default)
    {
        var liste = koder.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var alle = new List<PoVare>();
        // Noen få koder per kall, så adressen ikke blir for lang.
        foreach (var bit in liste.Chunk(40))
        {
            var (varer, feil) = await HentAlleAsync<VareSvar>($"Products?codes={string.Join(",", bit.Select(Q))}", "henting av varer", ct, 1);
            if (feil is not null)
            {
                return (alle, feil);
            }
            alle.AddRange(varer.Where(v => v.Code is not null).Select(v => new PoVare(v.Id, v.Code!, v.Name ?? v.Code!, v.UnitPrice, v.UnitCost)));
        }
        return (alle, null);
    }

    public sealed record VareInput(string Kode, string Navn, decimal? Pris, decimal? Kost, bool Tjeneste = false);

    public async Task<(PoVare? Vare, string? Feil)> OpprettVareAsync(VareInput v, CancellationToken ct = default)
    {
        var navn = v.Navn.Trim();
        var body = new Dictionary<string, object?>
        {
            ["Code"] = v.Kode.Trim(),
            ["Name"] = navn.Length > 200 ? navn[..200] : navn,
            ["UnitPrice"] = v.Pris,
            ["UnitCost"] = v.Kost is > 0 ? v.Kost : null,
            ["ProductType"] = v.Tjeneste ? "Service" : "Product"
        };
        var s = await KallAsync(HttpMethod.Post, "Products", body, ct);
        return s.Ok && Les<VareSvar>(s.Innhold) is { } ny
            ? (new PoVare(ny.Id, ny.Code ?? v.Kode, ny.Name ?? navn, ny.UnitPrice, ny.UnitCost), null)
            : (null, Feil($"oppretting av varen {v.Kode}", s));
    }

    // ---------- Salgsordre ----------

    public sealed record OrdreLinje(string Beskrivelse, decimal Antall, decimal Enhetspris, string? Varekode = null,
        decimal? Kost = null, decimal RabattProsent = 0, bool Tekst = false);

    public sealed record Ordre(long KundeId, string EksternReferanse, string? DeresReferanse, string? Bestillingsnummer, List<OrdreLinje> Linjer);

    public sealed record OpprettetOrdre(Guid Id, long? Nummer);

    // Finnes ordren fra før (samme eksterne referanse, for eksempel etter et
    // brutt kall), brukes den i stedet for å lage en ny.
    public async Task<(OpprettetOrdre? Ordre, string? Feil)> FinnOrdreAsync(string eksternReferanse, CancellationToken ct = default)
    {
        var (liste, feil) = await HentAlleAsync<OrdreSvar>($"SalesOrders?externalImportReferences={Q(eksternReferanse)}", "søk etter ordre", ct, 1);
        var o = liste.FirstOrDefault(x => x.Id != Guid.Empty);
        return (o is null ? null : new OpprettetOrdre(o.Id, o.SalesOrderNo), feil);
    }

    public async Task<(OpprettetOrdre? Ordre, string? Feil)> OpprettOrdreAsync(Ordre ordre, CancellationToken ct = default)
    {
        if (ordre.Linjer.Count == 0)
        {
            return (null, "Ingen ordrelinjer å sende - ordren har ingen varer eller timer.");
        }

        var (finnes, _) = await FinnOrdreAsync(ordre.EksternReferanse, ct);
        if (finnes is not null)
        {
            return (finnes, null);
        }

        var iDag = DateTime.Today.ToString("yyyy-MM-dd");
        var body = new Dictionary<string, object?>
        {
            ["CustomerId"] = ordre.KundeId,
            ["ExternalImportReference"] = ordre.EksternReferanse,
            ["CustomerReference"] = Klipp(ordre.DeresReferanse, 100),
            ["PurchaseOrderReference"] = Klipp(ordre.Bestillingsnummer, 100),
            ["SalesOrderDate"] = iDag,
            ["DeliveryDate"] = iDag,
            // Utkast: kan endres i PowerOffice før det faktureres.
            ["SalesOrderStatus"] = "Draft",
            ["SalesOrderLines"] = ordre.Linjer.Select((l, i) =>
            {
                var linje = new Dictionary<string, object?>
                {
                    ["SortOrder"] = i + 1,
                    ["Description"] = Klipp(l.Beskrivelse, 400)
                };
                if (l.Tekst)
                {
                    linje["LineType"] = "Text";
                    return linje;
                }
                linje["LineType"] = "Normal";
                linje["ProductCode"] = l.Varekode;
                linje["Quantity"] = l.Antall;
                // Prisen settes alltid, så PowerOffice ikke bruker sin egen prismatrise.
                linje["ProductUnitPrice"] = Math.Round(l.Enhetspris, 2);
                if (l.Kost is > 0)
                {
                    linje["ProductUnitCost"] = Math.Round(l.Kost.Value, 2);
                }
                if (l.RabattProsent != 0)
                {
                    linje["Allowance"] = Math.Clamp(l.RabattProsent, -1000, 100);
                }
                return linje;
            }).ToList()
        };

        var s = await KallAsync(HttpMethod.Post, "SalesOrders/Complete", body, ct);
        if (!s.Ok)
        {
            return (null, Feil("oppretting av salgsordre", s));
        }
        var ny = Les<OrdreSvar>(s.Innhold);
        return ny is null || ny.Id == Guid.Empty
            ? (null, "PowerOffice svarte uten ordre-id.")
            : (new OpprettetOrdre(ny.Id, ny.SalesOrderNo), null);
    }

    private static string? Klipp(string? tekst, int maks) =>
        string.IsNullOrWhiteSpace(tekst) ? null : tekst.Trim().Length > maks ? tekst.Trim()[..maks] : tekst.Trim();

    // ---------- Fakturaer ----------

    public sealed record PoFaktura(long? Nummer, long? OrdreNummer, DateTime? Dato, decimal? Saldo, bool ErKreditnota, string? EksternReferanse);

    // Fakturaer laget fra salgsordrene med disse nummerne.
    public async Task<(List<PoFaktura> Fakturaer, string? Feil)> HentFakturaerForOrdreAsync(IEnumerable<long> ordreNumre, CancellationToken ct = default)
    {
        var alle = new List<PoFaktura>();
        foreach (var bit in ordreNumre.Distinct().Chunk(50))
        {
            var (liste, feil) = await HentAlleAsync<FakturaSvar>($"OutgoingInvoices?orderNos={string.Join(",", bit)}", "henting av fakturaer", ct, 5);
            if (feil is not null)
            {
                return (alle, feil);
            }
            alle.AddRange(liste.Select(f => new PoFaktura(f.InvoiceNo, f.OrderNo, f.VoucherDate ?? f.OrderDate, f.Balance,
                f.VoucherType == "OutgoingCreditNote" || f.TotalAmount < 0, f.ExternalImportReference)));
        }
        return (alle, null);
    }

    // ---------- Svarobjekter ----------

    private sealed class InitiateSvar
    {
        public string? TemporaryUrl { get; set; }
    }

    private sealed class FinalizeSvar
    {
        public List<KlientSvar>? OnboardedClientsInformation { get; set; }
        public string? UserEmail { get; set; }
    }

    private sealed class KlientSvar
    {
        public string? ClientKey { get; set; }
        public string? ClientName { get; set; }
        public string? ClientOrganizationNumber { get; set; }
    }

    private sealed class IntegrasjonInfo
    {
        public string? ClientName { get; set; }
        public bool? AllowSendInvoice { get; set; }
        public List<string>? InvalidPrivileges { get; set; }
        public List<string>? ValidPrivileges { get; set; }
    }

    private sealed class AdresseSvar
    {
        public string? AddressLine1 { get; set; }
        public string? ZipCode { get; set; }
        public string? City { get; set; }
    }

    private sealed class KundeSvar
    {
        public long Id { get; set; }
        public long? Number { get; set; }
        public string? Name { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public string? OrganizationNumber { get; set; }
        public string? EmailAddress { get; set; }
        public string? PhoneNumber { get; set; }
        public bool? IsPerson { get; set; }
        public bool? IsArchived { get; set; }
        public AdresseSvar? MailAddress { get; set; }
        public DateTimeOffset? LastChangedDateTimeOffset { get; set; }
    }

    private sealed class VareSvar
    {
        public long Id { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? UnitCost { get; set; }
    }

    private sealed class OrdreSvar
    {
        public Guid Id { get; set; }
        public long? SalesOrderNo { get; set; }
    }

    private sealed class FakturaSvar
    {
        public long? InvoiceNo { get; set; }
        public long? OrderNo { get; set; }
        public DateTime? VoucherDate { get; set; }
        public DateTime? OrderDate { get; set; }
        public decimal? Balance { get; set; }
        public decimal? TotalAmount { get; set; }
        public string? VoucherType { get; set; }
        public string? ExternalImportReference { get; set; }
    }

    // ---------- Felles grense på 10 kall i sekundet ----------

    // PowerOffice teller kall per abonnementsnøkkel, altså for alle
    // organisasjonene til sammen. Vi holder oss på 8 i sekundet for å ha margin.
    internal static class Begrensning
    {
        private static readonly SemaphoreSlim Las = new(1, 1);
        private static readonly Queue<DateTime> Siste = new();
        private const int MaksPerSekund = 8;

        public static async Task VentAsync(CancellationToken ct)
        {
            while (true)
            {
                TimeSpan vent;
                await Las.WaitAsync(ct);
                try
                {
                    var na = DateTime.UtcNow;
                    while (Siste.Count > 0 && na - Siste.Peek() >= TimeSpan.FromSeconds(1))
                    {
                        Siste.Dequeue();
                    }
                    if (Siste.Count < MaksPerSekund)
                    {
                        Siste.Enqueue(na);
                        return;
                    }
                    vent = TimeSpan.FromSeconds(1) - (na - Siste.Peek());
                }
                finally
                {
                    Las.Release();
                }
                await Task.Delay(vent > TimeSpan.Zero ? vent : TimeSpan.FromMilliseconds(20), ct);
            }
        }
    }
}
