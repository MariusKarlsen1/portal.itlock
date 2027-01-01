using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

public sealed record AiResultat(JsonNode? Svar, string? Feil);

public sealed record AiStatus(bool Pa, int MaksKroner, double Brukt)
{
    public bool Full => Brukt >= MaksKroner;
    public int Prosent => MaksKroner <= 0 ? 100 : (int)Math.Min(100, Brukt / MaksKroner * 100);
    public bool NaerGrensen => Pa && Prosent >= 80;
}

// Dollar per million tokens, inn og ut.
public static class AiPris
{
    public static (double Inn, double Ut) For(string modell, long tokensInn) => modell switch
    {
        _ when modell.StartsWith("claude-haiku-5", StringComparison.Ordinal) => tokensInn > 100_000 ? (0.5, 2.5) : (0.1, 0.5),
        _ when modell.StartsWith("claude-haiku-4", StringComparison.Ordinal) => (1, 5),
        _ when modell.StartsWith("claude-sonnet-5", StringComparison.Ordinal) => (2, 10),
        _ when modell.StartsWith("claude-sonnet-4", StringComparison.Ordinal) => (3, 15),
        _ when modell.StartsWith("claude-opus-5-5", StringComparison.Ordinal) || modell.StartsWith("claude-opus-5-6", StringComparison.Ordinal) => (4, 20),
        // Ukjent modell regnes dyrt, så grensen aldri undervurderer.
        _ => (10, 50)
    };

    /// Prisen på ett svar. Har flere modeller svart (reserve), står hver av dem i «iterations».
    public static (long Inn, long Ut, double Dollar) Regn(JsonNode? svar, string modell)
    {
        var standard = Tekst(svar?["model"]) ?? modell;
        var bruk = svar?["usage"];
        var deler = bruk?["iterations"] is JsonArray { Count: > 0 } a ? a.ToList() : [bruk];
        long inn = 0, ut = 0;
        double dollar = 0;
        foreach (var d in deler)
        {
            var i = Tall(d, "input_tokens") + Tall(d, "cache_creation_input_tokens") + Tall(d, "cache_read_input_tokens");
            var u = Tall(d, "output_tokens");
            var pris = For(Tekst(d?["model"]) ?? standard, i);
            (inn, ut, dollar) = (inn + i, ut + u, dollar + (i * pris.Inn + u * pris.Ut) / 1_000_000);
        }
        return (inn, ut, dollar);
    }

    private static string? Tekst(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static long Tall(JsonNode? n, string felt) => n?[felt] is JsonValue v && v.TryGetValue<long>(out var t) ? t : 0;
}

// All bruk av Claude går gjennom her, så av/på og månedsgrensen per
// organisasjon gjelder overalt, og forbruket blir ført.
public class AiKall(HttpClient http, IConfiguration config, ITenantContext tenant, IServiceScopeFactory scopes, ILogger<AiKall> logg)
{
    public const string Assistent = "AI-assistenten";
    public const string Dokument = "Ordrebekreftelser og pakksedler";
    public const string Dorskjema = "Import av dører";
    public const string Svarforslag = "Svar til kunder";
    public const string Tilbudstekst = "Tekst i tilbud";

    public const string AvTekst = "AI er ikke slått på for dere. Ta kontakt med leverandøren av portalen hvis dere vil ha det.";
    public const string FullTekst = "Dere har brukt opp AI for denne måneden. Den virker igjen fra den første i neste måned, eller når grensen økes.";

    public static int Maaned(DateTime d) => d.Year * 100 + d.Month;

    public static (bool Pa, int MaksKroner) Standard(Tenant t) => t.ErStandard ? (true, 100) : (false, 50);

    public static async Task<AiStatus> StatusAsync(PlatformDbContext db, Tenant t)
    {
        var (pa, maks) = await db.TenantAi.AsNoTracking().FirstOrDefaultAsync(a => a.TenantId == t.Id) is { } rad ? (rad.Pa, rad.MaksKroner) : Standard(t);
        var maaned = Maaned(NorskTid.Idag);
        return new AiStatus(pa, maks, await db.AiForbruk.Where(f => f.TenantId == t.Id && f.Maaned == maaned).SumAsync(f => f.Kroner));
    }

    public async Task<AiStatus> StatusAsync()
    {
        if (tenant.Current is not { } t)
        {
            return new AiStatus(false, 0, 0);
        }
        await using var scope = scopes.CreateAsyncScope();
        return await StatusAsync(scope.ServiceProvider.GetRequiredService<PlatformDbContext>(), t);
    }

    public async Task<AiResultat> SendAsync(string formaal, JsonObject foresporsel, CancellationToken ct = default)
    {
        var status = await StatusAsync();
        if (!status.Pa || tenant.Current is not { } t)
        {
            return new AiResultat(null, AvTekst);
        }
        if (status.Full)
        {
            return new AiResultat(null, FullTekst);
        }
        var nokkel = config["Anthropic:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(nokkel))
        {
            return new AiResultat(null, "AI er ikke satt opp i portalen ennå.");
        }

        JsonNode? svar;
        try
        {
            using var melding = new HttpRequestMessage(HttpMethod.Post, "v1/messages");
            melding.Headers.Add("x-api-key", nokkel);
            melding.Headers.Add("anthropic-version", "2023-06-01");
            if (foresporsel.ContainsKey("fallbacks"))
            {
                melding.Headers.Add("anthropic-beta", "server-side-fallback-2026-07-01");
            }
            melding.Content = new StringContent(foresporsel.ToJsonString(), Encoding.UTF8, "application/json");
            using var respons = await http.SendAsync(melding, ct);
            var tekst = await respons.Content.ReadAsStringAsync(ct);
            if (!respons.IsSuccessStatusCode)
            {
                logg.LogError("AI-kall ({Formaal}) feilet med {Status}: {Svar}", formaal, (int)respons.StatusCode, tekst.Length > 500 ? tekst[..500] : tekst);
                return new AiResultat(null, (int)respons.StatusCode switch
                {
                    401 or 403 => "AI-en slipper ikke til, fordi API-nøkkelen er feil eller har gått ut. Gi beskjed til den som drifter portalen.",
                    429 or 529 => "AI-en er opptatt akkurat nå. Prøv igjen om litt.",
                    _ when tekst.Contains("credit balance", StringComparison.OrdinalIgnoreCase) => "Det er tomt på AI-kontoen. Gi beskjed til den som drifter portalen.",
                    var s => $"AI-en svarte ikke som den skulle ({s}). Prøv igjen."
                });
            }
            svar = JsonNode.Parse(tekst);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logg.LogWarning(e, "Fikk ikke svar på AI-kall ({Formaal})", formaal);
            return new AiResultat(null, "Fikk ikke kontakt med AI-en. Prøv igjen.");
        }

        await ForAsync(t.Id, formaal, svar, foresporsel["model"]!.GetValue<string>());
        return svar?["stop_reason"]?.GetValue<string>() == "refusal"
            ? new AiResultat(null, "AI-en ville ikke svare på dette. Prøv å skrive det på en annen måte.")
            : new AiResultat(svar, null);
    }

    private async Task ForAsync(int tenantId, string formaal, JsonNode? svar, string modell)
    {
        var (inn, ut, dollar) = AiPris.Regn(svar, modell);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var kurs = (double)(await db.PlattformInnstillinger.Select(p => (decimal?)p.AiDollarkurs).FirstOrDefaultAsync() is { } k and > 0 ? k : 11m);
        var kroner = dollar * kurs;
        var maaned = Maaned(NorskTid.Idag);
        Task<int> LeggTil() => db.AiForbruk.Where(f => f.TenantId == tenantId && f.Maaned == maaned && f.Formaal == formaal).ExecuteUpdateAsync(s => s
            .SetProperty(f => f.Antall, f => f.Antall + 1)
            .SetProperty(f => f.TokensInn, f => f.TokensInn + inn)
            .SetProperty(f => f.TokensUt, f => f.TokensUt + ut)
            .SetProperty(f => f.Kroner, f => f.Kroner + kroner));
        if (await LeggTil() > 0)
        {
            return;
        }
        db.AiForbruk.Add(new AiForbruk { TenantId = tenantId, Maaned = maaned, Formaal = formaal, Antall = 1, TokensInn = inn, TokensUt = ut, Kroner = kroner });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // En annen forespørsel rakk å lage raden først.
            await LeggTil();
        }
    }
}
