using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace PortalItlock.Web.Services;

// Km tur/retur fra organisasjonens adresse til jobben (prosjekt eller arbeidsordre).
// Kjørt vei hentes fra OpenRouteService når nøkkelen er lagt inn under
// Plattform → Integrasjoner → Kart og avstand. Uten nøkkel, eller hvis tjenesten
// ikke svarer, brukes luftlinje × 1,3 som anslag, og svaret sier fra om det.
public class AvstandService(HttpClient http, GeocodingService geo, PlattformOppsettService oppsett, IMemoryCache cache, ILogger<AvstandService> logger)
{
    public const decimal VeiFaktor = 1.3m;

    public sealed record Sted(string? Adresse, string? Postnr, string? Sted_, double? Lat = null, double? Lon = null)
    {
        public bool HarAdresse => !string.IsNullOrWhiteSpace(Adresse) || !string.IsNullOrWhiteSpace(Postnr) || !string.IsNullOrWhiteSpace(Sted_);
        public bool HarPunkt => Lat is not null && Lon is not null;
        public string Tekst => string.Join(", ", new[] { Adresse, string.Join(" ", new[] { Postnr, Sted_ }.Where(s => !string.IsNullOrWhiteSpace(s))) }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
    }

    // KmTurRetur er rundet til hele km. LangsVei = false betyr anslag (luftlinje × 1,3).
    public sealed record Svar(decimal KmTurRetur, bool LangsVei, string Fra, string Til);

    public async Task<bool> HarNokkelAsync() => !string.IsNullOrWhiteSpace(await oppsett.RuteNokkelAsync());

    public async Task<Svar?> KmTurReturAsync(Sted fra, Sted til, CancellationToken ct = default)
    {
        var a = await PunktAsync(fra);
        var b = await PunktAsync(til);
        if (a is null || b is null)
        {
            return null;
        }

        var nokkel = await oppsett.RuteNokkelAsync();
        var enVei = string.IsNullOrWhiteSpace(nokkel) ? null : await VeiKmAsync(nokkel, a.Value, b.Value, ct);
        var langsVei = enVei is not null;
        enVei ??= (decimal)Luftlinje(a.Value, b.Value) * VeiFaktor;
        return new Svar(Math.Round(enVei.Value * 2, MidpointRounding.AwayFromZero), langsVei, fra.Tekst, til.Tekst);
    }

    // Prøver nøkkelen mot en kjent strekning (Egersund–Flekkefjord). Null = virker.
    public async Task<string?> TestNokkelAsync(string nokkel, CancellationToken ct = default)
    {
        var (km, feil) = await RuteAsync(nokkel, (58.4517, 5.9997), (58.2970, 6.6605), ct);
        return km is not null ? null : feil ?? "Fikk ikke svar fra OpenRouteService.";
    }

    private async Task<(double Lat, double Lon)?> PunktAsync(Sted s)
    {
        if (s.HarPunkt)
        {
            return (s.Lat!.Value, s.Lon!.Value);
        }
        if (!s.HarAdresse)
        {
            return null;
        }
        var nokkel = "avstand:geo:" + s.Tekst.ToLowerInvariant();
        if (cache.TryGetValue(nokkel, out (double, double)? lagret))
        {
            return lagret;
        }
        var punkt = await geo.GeocodeAsync(s.Adresse ?? "", s.Postnr, s.Sted_);
        // Adresser uten treff prøves på nytt med bare postnummer og sted.
        if (punkt is null && !string.IsNullOrWhiteSpace(s.Adresse) && (!string.IsNullOrWhiteSpace(s.Postnr) || !string.IsNullOrWhiteSpace(s.Sted_)))
        {
            punkt = await geo.GeocodeAsync("", s.Postnr, s.Sted_);
        }
        cache.Set(nokkel, punkt, punkt is null ? TimeSpan.FromMinutes(5) : TimeSpan.FromDays(7));
        return punkt;
    }

    private async Task<decimal?> VeiKmAsync(string nokkel, (double Lat, double Lon) a, (double Lat, double Lon) b, CancellationToken ct)
    {
        var cacheNokkel = FormattableString.Invariant($"avstand:vei:{a.Lat:0.0000},{a.Lon:0.0000}:{b.Lat:0.0000},{b.Lon:0.0000}");
        if (cache.TryGetValue(cacheNokkel, out decimal lagret))
        {
            return lagret;
        }
        var (km, _) = await RuteAsync(nokkel, a, b, ct);
        if (km is not null)
        {
            cache.Set(cacheNokkel, km.Value, TimeSpan.FromDays(30));
        }
        return km;
    }

    // Én vei, i km, langs vei med bil.
    private async Task<(decimal? Km, string? Feil)> RuteAsync(string nokkel, (double Lat, double Lon) a, (double Lat, double Lon) b, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { coordinates = new[] { new[] { a.Lon, a.Lat }, new[] { b.Lon, b.Lat } } });
        using var req = new HttpRequestMessage(HttpMethod.Post, "v2/directions/driving-car")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        // Nøkkelen sendes i headeren, ikke i adressen, så den ikke havner i logger.
        req.Headers.TryAddWithoutValidation("Authorization", nokkel.Trim());
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                var status = (int)res.StatusCode;
                logger.LogWarning("OpenRouteService svarte {Status}", status);
                return (null, status switch
                {
                    401 or 403 => "Nøkkelen ble ikke godtatt av OpenRouteService.",
                    429 => "Dagskvoten hos OpenRouteService er brukt opp. Prøv igjen i morgen.",
                    404 => "Fant ingen kjørerute mellom adressene.",
                    _ => $"OpenRouteService svarte med feil ({status})."
                });
            }
            await using var strom = await res.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(strom, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("routes", out var ruter) && ruter.GetArrayLength() > 0
                && ruter[0].TryGetProperty("summary", out var sum) && sum.TryGetProperty("distance", out var meter))
            {
                return ((decimal)meter.GetDouble() / 1000m, null);
            }
            return (null, "Fant ingen kjørerute mellom adressene.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "OpenRouteService kunne ikke nås");
            return (null, "Fikk ikke kontakt med OpenRouteService.");
        }
    }

    private static double Luftlinje((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        const double R = 6371.0;
        static double Rad(double g) => g * Math.PI / 180.0;
        var dLat = Rad(b.Lat - a.Lat);
        var dLon = Rad(b.Lon - a.Lon);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
