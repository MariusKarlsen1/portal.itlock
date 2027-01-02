using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Components;
using PortalItlock.Web.Data;
using PortalItlock.Web.Services;
using Microsoft.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using PortalItlock.Web.Models;

// Gjør interne typer (f.eks. FilSikkerhet, som filtrerer Content-Type ved
// filserving - se sikkerhetsgjennomgangen 2026-10-08) synlige for
// regresjonstestene uten å måtte gjøre dem public.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PortalItlock.Web.Tests")]

PortalItlock.Web.Services.PdfOppsett.Init();

var builder = WebApplication.CreateBuilder(args);

var railwayPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(railwayPort))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{railwayPort}");
}

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 200_000_000;
});

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// SignalR sin standardgrense for én enkelt JS<->.NET-melding er 32 KB - et
// base64-innlimt bilde fra utklippstavlen (se vareBilde.js) sprenger den
// grensen med det samme, og kretsen kobler da bare fra/til igjen uten noen
// synlig feilmelding. Økes derfor til 10 MB, likt grensen for filopplasting
// via InputFile andre steder i appen.
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(options =>
{
    options.MaximumReceiveMessageSize = 10_000_000;
});

var dataProtectionKeysPath = Environment.GetEnvironmentVariable("DATA_PROTECTION_KEYS_PATH");
if (string.IsNullOrEmpty(dataProtectionKeysPath) && builder.Environment.IsDevelopment())
{
    // Uten dette genereres en ny nøkkel for hver "dotnet run" i lokal dev, som
    // gjør alle innloggingscookies ugyldige med en gang serveren restartes -
    // upraktisk når man tester etter hver kodeendring. Påvirker ikke prod,
    // som alltid har DATA_PROTECTION_KEYS_PATH satt via miljøvariabel.
    dataProtectionKeysPath = Path.Combine(builder.Environment.ContentRootPath, ".dataprotection-keys");
}
if (!string.IsNullOrEmpty(dataProtectionKeysPath))
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));
}

// Flerkunde-oppsett (steg 1): ApplicationDbContext peker på én SQLite-fil
// per kunde (tenant), valgt av TenantContext i stedet for en fast
// connection string. PlatformDbContext er katalogen over hvilke kunder som
// finnes og hvilken fil hver av dem eier - lever i en egen liten SQLite-fil
// ved siden av den vanlige databasen (samme mappe/volum, ingen ny
// Railway-konfigurasjon nødvendig). I dag finnes det kun én kunde (itlock AS
// selv, markert ErStandard), som fortsatt peker på nøyaktig samme fil som før
// - ingen data er flyttet.
var defaultConnectionString = builder.Configuration.GetConnectionString("DefaultConnection")!;
var platformConnectionString = PlatformConnectionStringHelper.AvledFra(defaultConnectionString);

builder.Services.AddDbContext<PlatformDbContext>(options =>
    options.UseSqlite(platformConnectionString));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, TenantContext>();

// Brukes av VarselTellerService (se kommentar der) til å korte ned hvor ofte
// de ~13 varseltallene regnes ut på nytt - uten denne gjøres de på nytt ved
// HVER sidenavigasjon i hele appen.
builder.Services.AddMemoryCache();

builder.Services.AddDbContext<ApplicationDbContext>((sp, options) =>
{
    var tenantContext = sp.GetRequiredService<ITenantContext>();
    // Innlogget i en organisasjon som er stengt (pause, oppsagt, slettet):
    // en tom database i minnet, aldri standard-organisasjonens data.
    var stengt = tenantContext.Current is null
        && sp.GetService<IHttpContextAccessor>()?.HttpContext?.User?.FindFirst("TenantId") is not null;
    // SplitQuery: Include av flere lister (f.eks. prosjekt med plantegninger,
    // vedlegg, tilbud og montering) hentes som egne spørringer i stedet for
    // ett kryssprodukt der hver rad (og hvert vedlegg) gjentas for hver
    // kombinasjon - det gjorde enkelte sider svært trege med mye data.
    options.UseSqlite(stengt ? "Data Source=:memory:" : tenantContext.Current?.ConnectionString ?? defaultConnectionString,
        o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
    // Se SqliteUnicodeFunctionsInterceptor - lar tekstsøk (f.eks.
    // SokResultat.razor) filtreres i databasen med korrekt æøå-håndtering,
    // i stedet for å måtte hente hele tabellen til minnet.
    options.AddInterceptors(new SqliteUnicodeFunctionsInterceptor());
});

builder.Services.AddScoped<TenantProvisioningService>();
builder.Services.AddSingleton<TenantStatistikkService>();
builder.Services.AddScoped<TenantOppslagService>();

builder.Services.AddScoped<PackageMatchingService>();
builder.Services.AddScoped<MobilVerktoylinjeService>();
builder.Services.AddScoped<VisningPreferanseService>();
builder.Services.AddScoped<SletteService>();
builder.Services.AddScoped<TilbudPdfService>();
builder.Services.AddScoped<OrdrebekreftelsePdfService>();
builder.Services.AddScoped<TimeoversiktService>();
builder.Services.AddScoped<FdvPdfService>();
builder.Services.AddScoped<DorBeslagslistePdfService>();
builder.Services.AddScoped<DorskjemaPdfService>();
builder.Services.AddScoped<DorSkisser>();
builder.Services.AddScoped<PrinsippskissePdf>();
builder.Services.AddScoped<VareimportMal>();
builder.Services.AddScoped<PlukklistePdfService>();
builder.Services.AddScoped<TicketRapportPdfService>();
builder.Services.AddScoped<ProduktsammendragPdfService>();
builder.Services.AddScoped<ProsjektRevisjonService>();
builder.Services.AddScoped<RevisjonPdfService>();
builder.Services.AddScoped<DorpakkePdfService>();
builder.Services.AddScoped<LasplanPdfService>();
builder.Services.AddScoped<LasplanGodkjenningService>();
builder.Services.AddScoped<ElektroService>();
builder.Services.AddScoped<TilbudSendService>();
builder.Services.AddScoped<MinProfilService>();
builder.Services.AddScoped<MeldingSvarService>();
builder.Services.AddScoped<ElektroTegningService>();
builder.Services.AddScoped<ModulValg>();
builder.Services.AddScoped<ServiceavtaleTilbudPdfService>();
builder.Services.AddScoped<TripletexOrdreCsvService>();
builder.Services.AddScoped<PrisimportService>();
builder.Services.AddScoped<PrisoppdateringService>();
builder.Services.AddScoped<PrisendringUtforerService>();
builder.Services.AddHostedService<PrisendringBackgroundService>();
builder.Services.AddScoped<AvvikPdfService>();
builder.Services.AddScoped<PlanUtstyrPdfService>();
builder.Services.AddScoped<EtikettPdfService>();
builder.Services.AddScoped<LagerlistePdfService>();
builder.Services.AddScoped<DorEtikettPdfService>();
builder.Services.AddScoped<KoblingsSkjemaPdfService>();
builder.Services.AddScoped<PlantegningDorPdfService>();
builder.Services.AddScoped<ServicerapportPdfService>();
builder.Services.AddScoped<ArbeidsordrePdfService>();
builder.Services.AddScoped<BefaringPdfService>();
builder.Services.AddScoped<SjekklistePdfService>();
builder.Services.AddScoped<LasUtskiftingPdfService>();
builder.Services.AddScoped<LagretPdfService>();
builder.Services.AddScoped<TilbudSyncService>();
builder.Services.AddScoped<CeGodkjenningPdfService>();
builder.Services.AddScoped<KassaService>();
builder.Services.AddSingleton<KassaParkering>();
builder.Services.AddSingleton<PdfFremdrift>();
builder.Services.AddSingleton<KoblingsUtklipp>();
// Bakgrunnsjobbene kjører for hver organisasjon (se OrganisasjonKjorer), og
// påminnelsene går til mottakerne som er satt opp i adminportalen.
builder.Services.AddSingleton<OrganisasjonKjorer>();
builder.Services.AddSingleton<BrukerTilgang>();
builder.Services.AddSingleton<HemmelighetService>();
builder.Services.AddSingleton<PlattformOppsettService>();
builder.Services.AddScoped<VarselMottakerService>();
builder.Services.AddScoped<LisensService>();
builder.Services.AddScoped<InvitasjonService>();
builder.Services.AddScoped<PlattformPdfService>();
builder.Services.AddScoped<OrganisasjonStatusService>();
builder.Services.AddScoped<AbonnementService>();
builder.Services.AddScoped<PlattformFakturaService>();
builder.Services.AddHostedService<PlattformFakturaBackgroundService>();
builder.Services.AddScoped<OrganisasjonBackupService>();
builder.Services.AddScoped<OrganisasjonKopiService>();
builder.Services.AddHostedService<OrganisasjonBackupBackgroundService>();
builder.Services.AddScoped<ServiceVarselService>();
builder.Services.AddHostedService<ServiceVarselBackgroundService>();
builder.Services.AddHostedService<LagerSynkBackgroundService>();
builder.Services.AddScoped<LisensVarselService>();
builder.Services.AddHostedService<LisensVarselBackgroundService>();
builder.Services.AddScoped<KundeOppfolgingVarselService>();
builder.Services.AddHostedService<KundeOppfolgingVarselBackgroundService>();
builder.Services.AddScoped<EpostVarselTjeneste>();
builder.Services.AddHostedService<EpostVarselSender>();
builder.Services.AddScoped<TicketEskaleringService>();
builder.Services.AddScoped<TilleggsmodulService>();
builder.Services.AddScoped<LagerService>();
builder.Services.AddScoped<KrediteringService>();
builder.Services.AddScoped<ReservasjonService>();
builder.Services.AddScoped<PlukkService>();
builder.Services.AddScoped<MontorKjopService>();
builder.Services.AddScoped<PlukkBestilling>();
builder.Services.AddScoped<ArbeidsordrePlukklistePdf>();
builder.Services.AddScoped<ProsjektOkonomiService>();
builder.Services.AddScoped<ProsjektOppfolgingService>();
builder.Services.AddScoped<PrisKodeService>();
builder.Services.AddScoped<UkeplanService>();
builder.Services.AddScoped<ProsjektokonomiVarselService>();
builder.Services.AddHostedService<ProsjektokonomiVarselBackgroundService>();
builder.Services.AddScoped<EtterkalkylePdfService>();
builder.Services.AddScoped<LagerRapportService>();
builder.Services.AddScoped<InnkjopService>();
builder.Services.AddScoped<InnkjopsordrePdfService>();
builder.Services.AddScoped<VarselTellerService>();
if (Funksjonsbrytere.Tickets)
{
    builder.Services.AddHostedService<TicketEskaleringBackgroundService>();
}
builder.Services.AddHostedService<BlobKolonneOmorganisering>();
// Flytter filene på varene ut av databasen og over på disk (KomponentFilLager).
builder.Services.AddHostedService<KomponentFilFlytting>();
builder.Services.AddSingleton<PdfLogo>();
builder.Services.AddSingleton<PostnummerService>();
builder.Services.AddSingleton<PresenceService>();
builder.Services.AddHttpClient<EmailService>(client =>
{
    client.BaseAddress = new Uri("https://api.resend.com/");
});
builder.Services.AddHttpClient<ResendReceivingClient>(client =>
{
    client.BaseAddress = new Uri("https://api.resend.com/");
});
// Adresseforslag (Kartverket, åpent API uten nøkkel).
builder.Services.AddHttpClient<AdresseSokService>(client =>
{
    client.BaseAddress = new Uri("https://ws.geonorge.no/");
    client.Timeout = TimeSpan.FromSeconds(4);
});
builder.Services.AddHttpClient<GeocodingService>(client =>
{
    client.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    client.Timeout = TimeSpan.FromSeconds(5);
});
// Km tur/retur langs vei (OpenRouteService hos HeiGIT, nøkkel under Plattform → Integrasjoner).
// api.openrouteservice.org er faset ut; ny adresse er api.heigit.org/openrouteservice/.
builder.Services.AddHttpClient<AvstandService>(client =>
{
    client.BaseAddress = new Uri("https://api.heigit.org/openrouteservice/");
    client.Timeout = TimeSpan.FromSeconds(8);
});
// Været på forsiden (Meteorologisk institutt). MET krever en User-Agent som sier hvem som spør.
builder.Services.AddHttpClient<VaerService>(client =>
{
    client.BaseAddress = new Uri("https://api.met.no/");
    client.Timeout = TimeSpan.FromSeconds(5);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("FullKontroll/1.0 (+https://full-kontroll.no)");
});
builder.Services.AddHttpClient<BronnoysundClient>(client =>
{
    client.BaseAddress = new Uri("https://data.brreg.no/enhetsregisteret/api/");
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddHttpClient<AiKall>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Anthropic:BaseUrl"] ?? "https://api.anthropic.com/");
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddScoped<AiTekstService>();
builder.Services.AddScoped<AiAssistentService>();
builder.Services.AddScoped<DokumentTolkService>();
builder.Services.AddScoped<InnkjopBilagService>();
builder.Services.AddScoped<DorImportService>();
builder.Services.Configure<TripletexOptions>(builder.Configuration.GetSection("Tripletex"));
// Navngitt (ikke typet) HttpClient. TripletexService er scoped, siden den må
// vite hvilken organisasjon som spør (bare itlock har Tripletex inntil hver
// organisasjon får sin egen kobling). Session-tokenet er statisk i klassen, så
// det deles fortsatt på tvers av forespørsler.
builder.Services.AddHttpClient(nameof(TripletexService), (sp, client) =>
{
    var baseUrl = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TripletexOptions>>().Value.BaseUrl;
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(20);
})
    // Venter og prøver igjen når Tripletex svarer 429 (for mange kall).
    .AddHttpMessageHandler(() => new TripletexBegrensningHandler());
builder.Services.AddSingleton<TripletexNokkelOppslag>();
builder.Services.AddScoped<TripletexService>(sp =>
    sp.GetRequiredService<TripletexNokkelOppslag>().Lag(sp.GetRequiredService<ITenantContext>().Current));
builder.Services.AddScoped<TripletexSyncService>();
builder.Services.AddScoped<OkonomisystemService>();
// PowerOffice Go: samme mønster som Tripletex. Nøklene slås opp per organisasjon.
builder.Services.AddHttpClient(nameof(PowerOfficeService), client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddSingleton<PowerOfficeNokkelOppslag>();
builder.Services.AddScoped<PowerOfficeService>(sp =>
    sp.GetRequiredService<PowerOfficeNokkelOppslag>().Lag(sp.GetRequiredService<ITenantContext>().Current));
builder.Services.AddScoped<PowerOfficeSyncService>();
builder.Services.AddScoped<OkonomiOverforing>();
builder.Services.AddHostedService<PowerOfficeSynkBackgroundService>();
// Kundene holdes like i portalen og Tripletex begge veier, også når ingen har
// kundelisten åpen. Arbeidsordre sendes fortsatt bare ved ferdigmelding.
builder.Services.AddHostedService<TripletexKundeSynkBackgroundService>();

// To helt adskilte innloggings-cookies: den vanlige (kundenes egne brukere,
// per tenant-database) og "Plattform" (kun deg - gir tilgang til /plattform
// for å opprette/administrere kunder). Ingen Admin-rolle hos noen kunde, selv
// itlock AS sin egen, gir noensinne tilgang til Plattform-cookien - det er en
// helt egen konto (PlattformBruker) i PlatformDbContext.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        // Deaktiverte og slettede brukere mister tilgangen med en gang (se
        // BrukerTilgang). Ved «Vis som» er det administratoren som sjekkes.
        options.Events.OnValidatePrincipal = async ctx =>
        {
            var bruker = ctx.Principal?.FindFirst("AdminBrukerId")?.Value ?? ctx.Principal?.FindFirst("BrukerId")?.Value;
            var tenant = ctx.Principal?.FindFirst("TenantId")?.Value;
            if (int.TryParse(bruker, out var brukerId) && int.TryParse(tenant, out var tenantId)
                && !await ctx.HttpContext.RequestServices.GetRequiredService<BrukerTilgang>().ErAktivAsync(tenantId, brukerId))
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    })
    .AddCookie("Plattform", options =>
    {
        options.Cookie.Name = "PlattformAuth";
        options.LoginPath = "/plattform/logg-inn";
        options.AccessDeniedPath = "/plattform/logg-inn";
        // Kortere levetid enn den vanlige brukercookien (30 dager) med vilje -
        // denne gir tilgang til å opprette/administrere/slette organisasjoner,
        // så konsekvensen av en stjålet cookie er mye høyere, mens gjeninn-
        // logging her koster lite (lite trafikkert, kun én bruker). Se
        // sikkerhetsgjennomgangen 2026-10-08.
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization(options =>
{
    // Må godta BEGGE cookie-schemaene her - ikke bare standard-schemaet - ellers
    // mister en innlogget plattform-admin (egen "Plattform"-cookie, se over)
    // automatisk tilgang til Blazors egen interaktive krets (SignalR-hub/
    // rammeverksfiler går via denne fallback-policyen når de ikke har noen egen
    // [Authorize]), og sidene faller stille tilbake til ikke-interaktiv
    // sideinnlasting ved hvert klikk uten noen synlig feil.
    //
    // Rekkefølgen her er IKKE kosmetisk: når INGEN av de to er innlogget,
    // utfordres (redirectes) begge schemaene i rekkefølgen de står oppført i
    // - og siden begge skriver til samme Response.Redirect, er det det SISTE
    // schemaet i lista som faktisk vinner. Sto tidligere som
    // (standard, "Plattform"), som betyd at en helt uinnlogget besøkende på
    // EN HVILKEN SOM HELST vanlig side (de aller fleste sider har ingen egen
    // @attribute [Authorize] og bruker derfor nettopp denne fallback-
    // policyen) ble sendt til plattform-adminens innloggingsside
    // (/plattform/logg-inn) i stedet for den vanlige (/login) - en reell bug,
    // oppdaget 2026-10-08. "Plattform"-sidene selv (Plattform.razor m.fl.)
    // er upåvirket av denne rekkefølgen uansett, siden de har sin EGEN
    // eksplisitte @attribute [Authorize(Policy = "Plattform")] og dermed
    // aldri bruker denne fallback-policyen i utgangspunktet.
    options.FallbackPolicy = new AuthorizationPolicyBuilder(
            "Plattform", CookieAuthenticationDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .Build();
    options.AddPolicy("Plattform", policy => policy
        .AddAuthenticationSchemes("Plattform")
        .RequireAuthenticatedUser());
    // Admin, eller bruker som har fått modulen (Bruker.TildelteModuler).
    options.AddPolicy(ModulTildeling.KomponentPrisPolicy, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new ModulKrav(ModulTildeling.KomponentPris)));
});
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, ModulKravHandler>();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddRateLimiter(options =>
{
    // Begrenser innloggings- og passord-tilbakestillingsforsøk PER IP (via
    // AddPolicy + partisjonsnøkkel), slik at én klient ikke kan tømme en
    // delt/global kvote og dermed sperre innlogging for alle andre brukere -
    // AddFixedWindowLimiter alene (slik dette sto før) lager én delt teller
    // for ALLE klienter samlet, uansett IP, og var dermed selv en DoS-vei.
    static string KlientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "ukjent";

    options.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(KlientIp(http), _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 8,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    }));
    // Kundens side for elektrotilbud: meldinger hentes jevnlig mens samtalen er åpen.
    options.AddPolicy("kundelenke", http => RateLimitPartition.GetFixedWindowLimiter(KlientIp(http), _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 60,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    }));
    // Bildene på tilbudet og i samtalen hentes mange om gangen.
    options.AddPolicy("kundefil", http => RateLimitPartition.GetFixedWindowLimiter(KlientIp(http), _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 300,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    }));
    options.AddPolicy("passord-reset", http => RateLimitPartition.GetFixedWindowLimiter(KlientIp(http), _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 3,
        Window = TimeSpan.FromMinutes(5),
        QueueLimit = 0
    }));
    options.OnRejected = (context, _) =>
    {
        var path = context.HttpContext.Request.Path;
        var malTilbake = path.StartsWithSegments("/account/glemt-passord")
            ? "/glemt-passord?forMange=1"
            : "/login?forMange=1";
        context.HttpContext.Response.Redirect(malTilbake);
        return ValueTask.CompletedTask;
    };
});

var app = builder.Build();

using (var seedScope = app.Services.CreateScope())
{
    var platformDb = seedScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    platformDb.Database.Migrate();
    // WAL lar lesere fortsette uforstyrret mens noe skrives, i stedet for at
    // skriving låser hele filen - se CODE_REVIEW.md 2026-10-08, funn A3.
    // Idempotent: SQLite lagrer journalmodus i selve fila, så dette er kun en
    // no-op etter første oppstart. Backup tas med VACUUM INTO, som
    // også får med det som ligger i WAL-fila.
    platformDb.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");

    // Steg 1 av flerkunde-oppsettet: sørger for at itlock AS finnes som
    // "standard"-kunde, pekende på nøyaktig samme fil som appen alltid har
    // brukt - ingen data flyttes. Nye kunder legges til her senere via en
    // egen admin-side, ikke ved å redigere dette.
    if (!platformDb.Tenants.Any())
    {
        platformDb.Tenants.Add(new Tenant
        {
            Navn = "itlock AS",
            ConnectionString = defaultConnectionString,
            ErStandard = true
        });
        platformDb.SaveChanges();
    }

    // Backfyller vertsnavnet til standard-kunden (itlock) med Railways
    // offentlige domene, slik at den fortsatt resolves korrekt nå som et
    // ukjent vertsnavn ikke lenger faller tilbake til den automatisk (se
    // ITenantContext). Gjøres kun når Railway faktisk oppgir domenet (altså
    // aldri lokalt), og kun én gang - overskriver ikke et senere satt egendefinert domene.
    var produksjonsVertsnavn = Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN");
    if (!string.IsNullOrEmpty(produksjonsVertsnavn))
    {
        var standardTenant = platformDb.Tenants.FirstOrDefault(t => t.ErStandard && t.Subdomene == null);
        if (standardTenant is not null)
        {
            standardTenant.Subdomene = produksjonsVertsnavn;
            platformDb.SaveChanges();
        }
    }

    if (!platformDb.PlattformBrukere.Any())
    {
        platformDb.PlattformBrukere.Add(new PlattformBruker
        {
            Navn = "Marius Karlsen",
            Epost = PortalItlock.Web.Services.FirmaInfo.EierEpost
        });
        platformDb.SaveChanges();
    }

    // Adminportalen: innloggingen flyttes fra marius@itlock.no til eier-e-posten
    // (samme passord - bare e-posten byttes). marius@itlock.no har ikke lenger tilgang.
    {
        var eier = PortalItlock.Web.Services.FirmaInfo.EierEpost;
        var plattformBrukere = platformDb.PlattformBrukere.ToList();
        var gammel = plattformBrukere.FirstOrDefault(b => string.Equals(b.Epost?.Trim(), "marius@itlock.no", StringComparison.OrdinalIgnoreCase));
        if (gammel is not null)
        {
            if (plattformBrukere.Any(b => string.Equals(b.Epost?.Trim(), eier, StringComparison.OrdinalIgnoreCase)))
            {
                platformDb.PlattformBrukere.Remove(gammel);
            }
            else
            {
                gammel.Epost = eier;
            }
            platformDb.SaveChanges();
        }
    }

    var aktiveTenants = platformDb.Tenants.Where(t => t.Status == TenantStatus.Aktiv).ToList();

    // Innstillinger og e-postadresse for organisasjoner som fantes før de kom.
    // Standard-organisasjonen (itlock) beholder marius@itlock.no som mottaker av
    // alle påminnelser, slik det var før mottakerne kunne velges.
    foreach (var tenant in aktiveTenants)
    {
        PortalItlock.Web.Services.OrganisasjonOppsett.SikreInnstillinger(platformDb, tenant);
        if (tenant.ErStandard && !platformDb.TenantVarselMottakere.Any(m => m.TenantId == tenant.Id))
        {
            platformDb.TenantVarselMottakere.Add(new PortalItlock.Web.Models.TenantVarselMottaker { TenantId = tenant.Id, Epost = "marius@itlock.no", Beskrivelse = "Marius Karlsen" });
        }
        platformDb.SaveChanges();
    }
    foreach (var tenant in aktiveTenants)
    {
        // Én leietakers database som feiler under migrering (f.eks. et
        // avbrutt tidligere migreringsforsøk, se 2026-10-08-krasjet) skal
        // aldri ta ned hele appen for alle andre kunder - logg og fortsett
        // til neste leietaker i stedet for å la unntaket boble opp og
        // krasje prosessen.
        try
        {
            var tenantOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(tenant.ConnectionString)
                .Options;
            using var seedDb = new ApplicationDbContext(tenantOptions);
            seedDb.Database.Migrate();
            // Se tilsvarende kommentar ved platformDb over - samme idempotente WAL-aktivering per tenant-fil.
            seedDb.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
            PortalItlock.Web.Services.TenantSeedHelper.SeedNyheter(seedDb);
            PortalItlock.Web.Services.TenantSeedHelper.SeedTestbrukere(seedDb);
            // Feiler nummereringen, skal resten av oppstarten for organisasjonen gå som før.
            try { PortalItlock.Web.Services.Ordrenummer.GiGamleNummer(seedDb); }
            catch (Exception ex) { app.Logger.LogError(ex, "Nummer på gamle tilbud og ordre feilet for tenant {TenantId}", tenant.Id); }
            PortalItlock.Web.Services.LisensOmlegging.Kjor(platformDb, seedDb, tenant);
            // Alle organisasjoner skal ha e-postadresse og innstillinger fra start, ikke
            // først når noen åpner siden deres i adminportalen. Innkommende e-post
            // finner organisasjonen ut fra adressen.
            PortalItlock.Web.Services.OrganisasjonOppsett.SikreInnstillinger(platformDb, tenant);
            platformDb.SaveChanges();

            // CE ble tilleggsmodul 2026-10-21: organisasjoner som fantes fra før, beholder den.
            // Timer og fravær og Prosjektøkonomi ble tilleggsmoduler 2026-10-22, på samme måte.
            foreach (var modul in new[] { PortalItlock.Web.Models.TilleggsModuler.Ce, PortalItlock.Web.Models.TilleggsModuler.Timer, PortalItlock.Web.Models.TilleggsModuler.Okonomi })
            {
                if (!platformDb.TenantModuler.Any(m => m.TenantId == tenant.Id && m.Modul == modul))
                {
                    platformDb.TenantModuler.Add(new PortalItlock.Web.Models.TenantModul { TenantId = tenant.Id, Modul = modul, Aktiv = true, AktivertDato = DateTime.Now });
                    platformDb.SaveChanges();
                }
            }

            // Elektro er bare for itlock foreløpig. Slås på én gang; blir den slått av i
            // adminportalen, blir den stående av.
            if (tenant.ErStandard && !platformDb.TenantModuler.Any(m => m.TenantId == tenant.Id && m.Modul == PortalItlock.Web.Models.TilleggsModuler.Elektro))
            {
                platformDb.TenantModuler.Add(new PortalItlock.Web.Models.TenantModul { TenantId = tenant.Id, Modul = PortalItlock.Web.Models.TilleggsModuler.Elektro, Aktiv = true, AktivertDato = DateTime.Now });
                platformDb.SaveChanges();
            }

            // Eieren er skjult i alle organisasjoner (kan logge inn ved behov, men
            // vises ikke for kundene - bare i adminportalen).
            var eierEpost = PortalItlock.Web.Services.FirmaInfo.EierEpost.ToLower();
            seedDb.Brukere.Where(b => b.Epost != null && b.Epost.Trim().ToLower() == eierEpost && !b.ErSkjult)
                .ExecuteUpdate(s => s.SetProperty(b => b.ErSkjult, true));

            if (!seedDb.Brukere.Any(b => b.Rolle == PortalItlock.Web.Models.BrukerRolle.Admin))
            {
                seedDb.Brukere.Add(new PortalItlock.Web.Models.Bruker
                {
                    Navn = "Marius Karlsen",
                    Epost = "marius@itlock.no",
                    Rolle = PortalItlock.Web.Models.BrukerRolle.Admin
                });
                seedDb.SaveChanges();
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Migrering/seeding feilet for leietaker {TenantId} ({TenantNavn}) - hopper over og fortsetter med neste leietaker.", tenant.Id, tenant.Navn);
        }
    }
}

// Configure the HTTP request pipeline.
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeadersOptions.KnownNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

// Grunnleggende sikkerhets-headere på alt - trygt å sette globalt siden
// ingen av dem endrer hvordan siden faktisk fungerer, kun hvordan
// nettleseren håndterer den (hindrer f.eks. at innloggingssiden eller
// den autentiserte appen legges i en skjult iframe på et annet nettsted
// for clickjacking, se sikkerhetsgjennomgangen 2026-10-08).
app.Use(async (context, next) =>
{
    // SAMEORIGIN/'self', ikke DENY/'none' - appen bruker selv <iframe> for
    // PDF-forhåndsvisning (PdfPreviewModal.razor m.fl., samme-opphav), som
    // DENY/'none' ville blokkert.
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
    await next();
});

app.UseStaticFiles();
app.UseAntiforgery();

// UseAuthentication() MÅ kjøre før begge de egendefinerte middlewarene under
// - ITenantContext leser nå en "TenantId"-claim fra innloggingscookien
// (se Services/ITenantContext.cs), og den claimen finnes først etter at
// UseAuthentication() har bygget context.User fra cookien.
app.UseAuthentication();

// De to offentlige, kunde-uavhengige inngangsdørene til tjenesten - selve
// produktdomenet og admin-subdomenet - skal lande på sin faste side når en
// UINNLOGGET besøker roten. Ekte kunder bruker sin egen
// <kunde>.full-kontroll.no-adresse, som er upåvirket av dette; itlock AS
// selv er derimot "standard"-leietakeren uten eget subdomene (Subdomene er
// null, ErStandard er true) og bor nettopp på det bare produktdomenet - en
// vellykket innlogging her må derfor faktisk slippe gjennom til "/" i
// stedet for å bli sendt rett tilbake til /login. Reell produksjonsbug
// 2026-10-09: denne sjekken var tidligere UBETINGET (kjørte FØR
// UseAuthentication, uten noen innlogget-sjekk i det hele tatt), så ENHVER
// innlogging på full-kontroll.no - uansett riktig passord - endte rett
// tilbake på /login igjen med en gang, helt uten feilmelding, fordi
// /account/login sin vellykkede omdirigering går nettopp til "/".
// Ligger derfor nå EFTER UseAuthentication() (slik at context.User faktisk
// er bygget fra cookien), men fortsatt FØR UseAuthorization() - en helt
// uinnlogget forespørsel til "/" (som ikke har noen egen @attribute
// [Authorize]) ville ellers blitt fanget opp og omdirigert av
// FallbackPolicy-utfordringen INNE i UseAuthorization() selv, FØR den i det
// hele tatt når frem til noen av de senere app.Use(...)-blokkene.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method)
        && context.Request.Path == "/"
        && !(context.User.Identity?.IsAuthenticated ?? false))
    {
        var host = context.Request.Host.Host;
        if (string.Equals(host, "admin.full-kontroll.no", StringComparison.OrdinalIgnoreCase))
        {
            // Rett til plattform-innlogging med itlock sin egen organisasjon
            // (standardorganisasjonen) som retur-mål via /plattform/egen-organisasjon -
            // ikke en fast id, som brakk da organisasjon 3 ikke fantes lenger - på eksplisitt
            // ønske fra bruker, i stedet for den generelle /plattform-
            // forsiden (som uansett ville sendt uinnloggede dit). Plattform-
            // innlogging bruker et eget schema/cookie (se "Plattform"-policy
            // lenger opp) og egen landingsside (ikke "/"), så den er ikke
            // berørt av bugen over - trenger derfor ingen tilsvarende
            // schema-spesifikk innlogget-sjekk her.
            context.Response.Redirect("/plattform/logg-inn?ReturnUrl=%2Fplattform%2Fegen-organisasjon");
            return;
        }
        if (string.Equals(host, "full-kontroll.no", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "www.full-kontroll.no", StringComparison.OrdinalIgnoreCase)
            || (app.Environment.IsDevelopment() && string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)))
        {
            // Uinnloggede besøkende på produktdomenet får markedsføringssiden
            // (wwwroot/nettside/index.html). "Logg inn" der går til /login.
            var nettside = Path.Combine(app.Environment.WebRootPath, "nettside", "index.html");
            if (File.Exists(nettside))
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers.CacheControl = "no-cache";
                await context.Response.SendFileAsync(nettside);
                return;
            }
            context.Response.Redirect("/login");
            return;
        }
    }

    await next();
});

// QR-merkene på dørene peker på "/dor/{id}" (se /dor/{id}/qr.png). Skanner en
// vaktmester med driftslisens merket med telefonkameraet, sendes de til
// dørsiden i driftsportalen i stedet for den interne dørsiden de ikke har
// tilgang til. Må ligge FØR UseAuthorization() - ellers avvises de på
// rollekravet til /dor/{id} før omdirigeringen rekker å skje.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method)
        && context.User.IsInRole("Driftslisens")
        && context.Request.Path.StartsWithSegments("/dor", out var rest)
        && int.TryParse(rest.Value?.Trim('/'), out var dorId))
    {
        context.Response.Redirect($"/drift/dor/{dorId}");
        return;
    }

    await next();
});

app.UseAuthorization();

// Første gang på forsiden etter innlogging: velg mellom Lås og beslag og Elektro.
// Gjelder bare brukere med tilgang til Elektro. Sist valgte modul styrer forsiden etterpå.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) 
        // Appen på mobilen starter på /app. Der skal valget også komme først.
        && (context.Request.Path == "/" || (context.Request.Path == "/app" && MobilDeteksjon.GjettFraUserAgent(context.Request.Headers.UserAgent.ToString())))
        && ModulValg.Les(context) != ModulValg.Las
        && !context.Request.Query.ContainsKey("fullversjon")
        && context.User.Identity?.IsAuthenticated == true && context.User.FindFirst(TofaktorInnlogging.KravClaim) is null
        && await context.RequestServices.GetRequiredService<ModulValg>().HarElektroAsync(context.User))
    {
        context.Response.Redirect(ModulValg.Les(context) == ModulValg.Elektro ? ModulValg.ElektroForside(context) : "/velg-modul");
        return;
    }
    await next();
});

// Mobil skal alltid starte på montørforsiden ("/app"), ikke skrivebordets
// prosjektoversikt på "/". Dette var tidligere en klientside-omdirigering
// (window.location.replace i App.razor), men det ga et kaldstart-tilfelle
// med TO fulle sidelastinger etter hverandre (først "/", så "/min-dag") som
// viste seg å utløse en iOS-kvirk i hjemskjerm-app-modus: den faste
// bunn-fanen (position: fixed) ble stående på feil posisjon til man byttet
// fane. Gjøres nå i stedet som en ren server-omdirigering FØR noe HTML i det
// hele tatt sendes, slik at nettleseren bare gjør ÉN navigasjon på kaldstart.
// Kjører fortsatt FØR Blazors egen AuthorizeRouteView-omdirigering til
// /login rekker å skje (den skjer inne i MapRazorComponents, lenger ned) -
// trenger bare å ligge etter UseAuthentication/UseAuthorization, ikke aller først.
app.Use(async (context, next) =>
{
    var erGet = HttpMethods.IsGet(context.Request.Method);

    // Unntak: "Gå til fullversjon" (TopBar.razor) navigerer bevisst til "/"
    // for å vise modul-oversikten - ?fullversjon=1 markerer at dette IKKE
    // skal fanges opp av mobil-omdirigeringen under. Det samme gjelder når
    // fullversjon er valgt (informasjonskapselen settes av settFullversjon).
    if (erGet
        && context.Request.Path == "/"
        && !context.Request.Query.ContainsKey("fullversjon")
        && context.Request.Cookies["itlock-fullversjon"] != "1"
        && MobilDeteksjon.GjettFraUserAgent(context.Request.Headers.UserAgent.ToString()))
    {
        // Driftslisens og kunde har egne portaler - /app er bare for
        // ansatte, og sendte dem rett tilbake til innloggingen på mobil.
        var mal = context.User.IsInRole(nameof(BrukerRolle.Driftslisens)) ? "/drift" : "/app";
        context.Response.Redirect(mal);
        return;
    }

    await next();
});

// Flerkunde-oppsett: et vertsnavn som ikke tilhører noen kunde (f.eks. det
// bare produkt-domenet uten subdomene, "fullkontroll.no") OG som ikke er
// innlogget (se ITenantContext - innlogget bruker resolves nå via
// TenantId-claimen uansett vertsnavn) skal IKKE lenger vise itlock sine data
// - i stedet sendes brukeren til vanlig innlogging ("Finn min side" er
// fjernet på brukerens ønske 2026-10-08; full-kontroll.no/admin.full-
// kontroll.no har nå egne faste mål, se middlewaren lenger opp - dette er
// kun en siste fallback for andre, ukjente vertsnavn). Unntar
// plattform-sidene (helt egen innlogging, ikke kundeknyttet),
// konto-endepunktene, de anonyme innloggings-/passord-sidene (/login m.fl. -
// MÅ være unntatt siden "/login" er nettopp dit denne middlewaren selv
// sender uinnloggede, ukjente vertsnavn: uten unntaket ville "/login" blitt
// sendt til "/login" i det uendelige - oppdaget som reell produksjonsbug på
// full-kontroll.no 2026-10-08, siden det er et helt nytt vertsnavn uten
// tilhørende organisasjon), og statiske filer (kjennetegnet ved filendelse).
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "/";
    var erUnntatt = path.StartsWith("/plattform", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/account", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/e/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/t/", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/login", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/glemt-passord", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/sett-passord", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/tilbakestill-passord", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)
        || Path.HasExtension(path);

    if (!erUnntatt && HttpMethods.IsGet(context.Request.Method))
    {
        var tenantContext = context.RequestServices.GetRequiredService<ITenantContext>();
        if (tenantContext.Current is null)
        {
            // Innlogget i en organisasjon som er satt på pause eller sagt opp:
            // logg ut, og vis hvorfor.
            if (context.User.FindFirst("TenantId") is not null)
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Response.Redirect("/login?stengt=1");
                return;
            }

            context.Response.Redirect("/login");
            return;
        }
    }

    await next();
});

// Organisasjonen krever tofaktor for rollen, og brukeren har ikke satt det opp:
// alle sider sender til /tofaktor til det er gjort (innlogging og Blazor-koblingen
// er unntatt, ellers kan siden ikke vises).
app.Use(async (context, next) =>
{
    if (context.User.FindFirst(TofaktorInnlogging.KravClaim) is not null && HttpMethods.IsGet(context.Request.Method))
    {
        var sti = context.Request.Path.Value ?? "/";
        // Driftsbrukere setter det opp på Min konto i driftsportalen.
        var drift = context.User.IsInRole(nameof(BrukerRolle.Driftslisens));
        var unntatt = sti.StartsWith("/tofaktor", StringComparison.OrdinalIgnoreCase)
            || (drift && sti.StartsWith("/drift/konto", StringComparison.OrdinalIgnoreCase))
            || sti.StartsWith("/account", StringComparison.OrdinalIgnoreCase)
            || sti.StartsWith("/login", StringComparison.OrdinalIgnoreCase)
            || sti.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase)
            || sti.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)
            || sti.StartsWith("/_content", StringComparison.OrdinalIgnoreCase)
            || Path.HasExtension(sti);
        if (!unntatt)
        {
            context.Response.Redirect(drift ? "/drift/konto?krav=1" : "/tofaktor?krav=1");
            return;
        }
    }
    await next();
});

// ?versjon=prosjekt-nr: siden, tegningen eller PDF-en viser den låste versjonen av prosjektet.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) && context.Request.Query.ContainsKey(LaastVersjon.Parameter)
        && LaastVersjon.FraUrl(context.Request.QueryString.Value ?? "") is { } v
        && (context.User.IsInRole(nameof(BrukerRolle.Admin)) || context.User.IsInRole(nameof(BrukerRolle.Prosjektleder))))
    {
        await LaastVersjon.AapneAsync(context.RequestServices.GetRequiredService<ApplicationDbContext>(), v.ProsjektId, v.Nr);
    }
    await next();
});

app.UseRateLimiter();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapPost("/account/login", async (HttpContext http, TenantOppslagService oppslag, IDataProtectionProvider vern) =>
{
    var form = await http.Request.ReadFormAsync();
    var epost = form["username"].ToString().Trim();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();
    var huskMeg = form["huskMeg"].ToString() is "on" or "true" or "1";

    var safeReturnUrl = !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
        ? returnUrl
        : "/";

    // Slår opp hvilken organisasjon e-posten hører til FØR passordsjekk - de
    // kan dele samme adresse med andre organisasjoner (se TenantOppslagService),
    // så dette er ikke nødvendigvis organisasjonen vertsnavnet i seg selv peker til.
    var tenant = await oppslag.FinnTenantForEpostAsync(epost);

    Bruker? bruker = null;
    if (tenant is not null)
    {
        var tenantOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(tenant.ConnectionString)
            .Options;
        await using var db = new ApplicationDbContext(tenantOptions);
        var brukerKandidater = await db.Brukere.ToListAsync();
        bruker = brukerKandidater.FirstOrDefault(b => EpostHjelper.ErLik(b.Epost, epost));
    }

    // Kjøres alltid - også når organisasjonen/brukeren ikke finnes, mot en
    // fast "dummy"-hash - slik at svartiden ikke avslører om kontoen
    // finnes (tidsbasert sidekanal, se sikkerhetsgjennomgangen 2026-10-08).
    var passwordOk = PasswordHasher.Verify(password, bruker?.PasswordHash ?? PasswordHasher.DummyHash);

    // Kundeportalen er lagt ned, så kundebrukere kan ikke logge inn lenger.
    if (tenant is null || bruker is null || !passwordOk || !bruker.Aktiv || bruker.Rolle == BrukerRolle.Kunde)
    {
        return Results.Redirect($"/login?returnUrl={Uri.EscapeDataString(safeReturnUrl)}&feil=1");
    }

    // Tofaktor: riktig passord er ikke nok. Brukeren får en kortvarig, kryptert
    // «venter på kode»-cookie og må skrive koden fra appen (/account/tofaktor),
    // med mindre denne enheten er husket for brukeren de siste 30 dagene.
    if (bruker.TofaktorPa && !TofaktorInnlogging.ErHusket(http, vern, tenant.Id, bruker))
    {
        TofaktorInnlogging.SettVenter(http, vern, tenant.Id, bruker.Id, safeReturnUrl, 0);
        // «Husk meg» tas med til kodesteget i en kortvarig kapsel.
        if (huskMeg)
        {
            http.Response.Cookies.Append("fk_huskmeg", "1", new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, MaxAge = TimeSpan.FromMinutes(15) });
        }
        return Results.Redirect("/login?tofaktor=1");
    }

    var maaSetteOppTofaktor = !bruker.TofaktorPa
        && bruker.Rolle != BrukerRolle.Kunde
        && await TofaktorInnlogging.ErKrevdAsync(tenant.ConnectionString, bruker.Rolle);

    // Eieren skjules i organisasjonen hver gang han logger inn - virker også for
    // organisasjoner som ikke ble gjennomgått ved oppstart (f.eks. prøveperiode).
    if (EpostHjelper.ErLik(bruker.Epost, PortalItlock.Web.Services.FirmaInfo.EierEpost) && !bruker.ErSkjult)
    {
        try
        {
            await using var eierDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options);
            await eierDb.Brukere.Where(b => b.Id == bruker.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.ErSkjult, true));
        }
        catch (Exception)
        {
            // Skal aldri stoppe innloggingen.
        }
    }

    // Sist innlogget, vist i adminportalen. Skal aldri stoppe innloggingen.
    try
    {
        await using var sistDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options);
        await sistDb.Brukere.Where(b => b.Id == bruker.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.SistInnlogget, DateTime.Now));
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Kunne ikke lagre sist innlogget for bruker {BrukerId}", bruker.Id);
    }

    ModulValg.Nullstill(http);
    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, bruker.Navn),
        new(ClaimTypes.Role, bruker.Rolle.ToString()),
        new("BrukerId", bruker.Id.ToString()),
        new("TenantId", tenant.Id.ToString())
    };
    if (maaSetteOppTofaktor)
    {
        // Organisasjonen krever tofaktor for rollen: brukeren sendes til oppsettet
        // til det er gjort (se mellomvaren TofaktorKrav lenger ned).
        claims.Add(new Claim(TofaktorInnlogging.KravClaim, "1"));
    }
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = huskMeg });

    return Results.Redirect(maaSetteOppTofaktor
        ? (bruker.Rolle == BrukerRolle.Driftslisens ? "/drift/konto?krav=1" : "/tofaktor?krav=1")
        : safeReturnUrl);
}).AllowAnonymous().RequireRateLimiting("login");

// Steg 2 i innloggingen: koden fra autentiseringsappen (eller en reservekode).
// Bare den som nettopp har skrevet riktig passord har «venter»-cookien, og den
// varer i 10 minutter og tåler 5 feil før man må begynne på nytt.
app.MapPost("/account/tofaktor", async (HttpContext http, PlatformDbContext platformDb, IDataProtectionProvider vern, HemmelighetService hemmeligheter) =>
{
    var form = await http.Request.ReadFormAsync();
    var venter = TofaktorInnlogging.LesVenter(http, vern);
    if (venter is null)
    {
        return Results.Redirect("/login?tofaktorUtlopt=1");
    }

    var tenant = await platformDb.Tenants.FirstOrDefaultAsync(t => t.Id == venter.TenantId && t.Status == TenantStatus.Aktiv);
    if (tenant is null)
    {
        TofaktorInnlogging.FjernVenter(http);
        return Results.Redirect("/login?stengt=1");
    }

    await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options);
    var bruker = await db.Brukere.FirstOrDefaultAsync(b => b.Id == venter.BrukerId && b.Aktiv);
    if (bruker is null || !bruker.TofaktorPa)
    {
        TofaktorInnlogging.FjernVenter(http);
        return Results.Redirect("/login?tofaktorUtlopt=1");
    }

    var reserve = form["modus"].ToString() == "reserve";
    var ok = false;
    if (reserve)
    {
        ok = Tofaktor.BrukReservekode(bruker, form["kode"].ToString());
    }
    else if (hemmeligheter.Dekrypter(bruker.TofaktorHemmelighet) is { } hemmelighet
             && Tofaktor.Sjekk(hemmelighet, form["kode"].ToString(), bruker.TofaktorSisteSteg, out var steg))
    {
        bruker.TofaktorSisteSteg = steg;
        ok = true;
    }

    if (!ok)
    {
        if (venter.Feil + 1 >= 5)
        {
            TofaktorInnlogging.FjernVenter(http);
            return Results.Redirect("/login?tofaktorForMange=1");
        }
        TofaktorInnlogging.SettVenter(http, vern, venter.TenantId, venter.BrukerId, venter.ReturnUrl, venter.Feil + 1);
        return Results.Redirect($"/login?tofaktor=1&feil=1{(reserve ? "&reserve=1" : "")}");
    }

    bruker.SistInnlogget = DateTime.Now;
    await db.SaveChangesAsync();
    TofaktorInnlogging.FjernVenter(http);
    if (form["husk"].ToString() is "on" or "true" or "1")
    {
        TofaktorInnlogging.Husk(http, vern, tenant.Id, bruker);
    }

    ModulValg.Nullstill(http);
    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, bruker.Navn),
        new(ClaimTypes.Role, bruker.Rolle.ToString()),
        new("BrukerId", bruker.Id.ToString()),
        new("TenantId", tenant.Id.ToString())
    };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    var huskMegTofaktor = http.Request.Cookies["fk_huskmeg"] == "1";
    http.Response.Cookies.Delete("fk_huskmeg");
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = huskMegTofaktor });
    return Results.Redirect(venter.ReturnUrl);
}).AllowAnonymous().RequireRateLimiting("login");

// Etter at brukeren har satt opp tofaktor (krevd av organisasjonen): ny
// innloggings-cookie uten kravet, så man slipper ut av oppsettsiden.
app.MapGet("/account/tofaktor-ferdig", async (HttpContext http, ApplicationDbContext db) =>
{
    if (!int.TryParse(http.User.FindFirst("BrukerId")?.Value, out var brukerId))
    {
        return Results.Redirect("/login");
    }
    var bruker = await db.Brukere.AsNoTracking().FirstOrDefaultAsync(b => b.Id == brukerId);
    if (bruker is null || !bruker.TofaktorPa || http.User.FindFirst(TofaktorInnlogging.KravClaim) is null)
    {
        return Results.Redirect("/");
    }
    var claims = http.User.Claims.Where(c => c.Type != TofaktorInnlogging.KravClaim).ToList();
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    // Behold «Husk meg» fra innloggingen.
    var forrige = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = forrige.Properties?.IsPersistent == true });
    return Results.Redirect("/");
}).RequireAuthorization();

app.MapPost("/account/glemt-passord", async (HttpContext http, TenantOppslagService oppslag, EmailService epost) =>
{
    var form = await http.Request.ReadFormAsync();
    var epostAdresse = form["epost"].ToString().Trim();

    // "Sett passord første gang" (/sett-passord) og "Glemt passord"
    // (/glemt-passord) er nå samme sikre, token-baserte flyt - det finnes
    // ingen reell forskjell mellom de to (begge ender med å sette
    // PasswordHash via et e-postet, tidsbegrenset token), så de deler dette
    // endepunktet. redirectTil styrer kun hvilken side den vennlige
    // "lenke sendt"-meldingen vises på, og er begrenset til disse to kjente,
    // trygge sidene - ikke en åpen omdirigering.
    var redirectTil = form["redirectTil"].ToString() == "sett-passord" ? "sett-passord" : "glemt-passord";

    var tenant = await oppslag.FinnTenantForEpostAsync(epostAdresse);
    if (tenant is not null)
    {
        var tenantOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options;
        await using var db = new ApplicationDbContext(tenantOptions);

        var glemtKandidater = await db.Brukere.ToListAsync();
        var bruker = glemtKandidater.FirstOrDefault(b => EpostHjelper.ErLik(b.Epost, epostAdresse));
        if (bruker is not null && bruker.Aktiv)
        {
            var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            db.BrukerPasswordResetTokener.Add(new BrukerPasswordResetToken
            {
                BrukerId = bruker.Id,
                Token = token,
                UtlopsDato = DateTime.Now.AddHours(1)
            });
            await db.SaveChangesAsync();

            var lenke = $"{http.Request.Scheme}://{http.Request.Host}/tilbakestill-passord?token={token}";
            var html = "<p>Hei,</p>" +
                $"<p>Du (eller noen andre) har bedt om å sette eller tilbakestille passordet for kontoen din i Full Kontroll hos {System.Net.WebUtility.HtmlEncode(tenant.PortalVisningsnavn ?? tenant.Navn)}.</p>" +
                $"<p><a href=\"{lenke}\">Trykk her for å velge nytt passord</a></p>" +
                "<p>Lenken er gyldig i 1 time. Har du ikke bedt om dette, kan du se bort fra denne e-posten.</p>";
            await epost.SendAlltidAsync(bruker.Epost, "Sett nytt passord – Full Kontroll", html, fraOrganisasjonId: tenant.Id);
        }
    }

    // Samme melding uansett om e-posten finnes hos oss eller ikke,
    // slik at man ikke kan bruke skjemaet til å sjekke hvem som er registrert.
    return Results.Redirect($"/{redirectTil}?sendt=1");
}).AllowAnonymous().RequireRateLimiting("passord-reset");

app.MapPost("/account/tilbakestill-passord", async (HttpContext http, PlatformDbContext platformDb) =>
{
    var form = await http.Request.ReadFormAsync();
    var token = form["token"].ToString();
    var passord = form["passord"].ToString();
    var bekreft = form["bekreft"].ToString();

    // Tokenet finnes i organisasjonens EGEN database, og vertsnavnet man
    // trykket lenken på er ikke nødvendigvis den organisasjonen (delt
    // adresse) - søker derfor på tvers av aktive organisasjoner, samme
    // mønster som i TenantOppslagService.
    var aktive = await platformDb.Tenants.Where(t => t.Status == TenantStatus.Aktiv).ToListAsync();
    foreach (var tenant in aktive)
    {
        var tenantOptions = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options;
        await using var db = new ApplicationDbContext(tenantOptions);

        var resetToken = await db.BrukerPasswordResetTokener
            .Include(t => t.Bruker)
            .FirstOrDefaultAsync(t => t.Token == token);

        if (resetToken is null)
        {
            continue;
        }

        if (resetToken.Bruker is null || resetToken.Brukt || resetToken.UtlopsDato < DateTime.Now)
        {
            return Results.Redirect("/tilbakestill-passord?feil=ugyldig-token");
        }
        if (passord.Length < 8 || passord != bekreft)
        {
            return Results.Redirect($"/tilbakestill-passord?token={Uri.EscapeDataString(token)}&feil=ugyldig-passord");
        }

        resetToken.Bruker.PasswordHash = PasswordHasher.Hash(passord);
        resetToken.Brukt = true;
        await db.SaveChangesAsync();

        return Results.Redirect("/login?satt=1");
    }

    return Results.Redirect("/tilbakestill-passord?feil=ugyldig-token");
}).AllowAnonymous().RequireRateLimiting("passord-reset");

app.MapPost("/account/logout", async (HttpContext http) =>
{
    TofaktorInnlogging.FjernVenter(http);
    ModulValg.Nullstill(http);
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).RequireAuthorization();

// "Vis som" - logger administratoren inn SOM en ekte bruker med en valgt
// rolle, slik at portalen oppfører seg nøyaktig som den gjør for den brukeren.
// Brukes til utvikling og testing: Min dag viser den montørens jobber, timene
// er den montørens timer, og kundeportalen viser den kundens prosjekter.
//
// MERK at dette er ekte impersonering: alt man gjør mens man ser portalen som
// en annen, lagres på DEN brukeren. En henvendelse opprettet mens man ser
// portalen som en kunde, er kundens henvendelse. Banneret øverst (se
// TilbakeTilAdmin) står derfor synlig hele tiden.
//
// Rollen det sjekkes mot er administratorens EKTE rolle, lest fra databasen -
// ikke rollen som står i cookien. Hadde vi stolt på cookien, kunne en montør
// kalt dette endepunktet én gang for å "vise som Admin", og dermed gitt seg
// selv admin-tilgang for resten av økten. Bare en faktisk Admin kan bytte.
// Når man allerede ser portalen som en annen, finnes administratorens egen id
// i AdminBrukerId-claimen, og det er DEN som sjekkes - ellers ville man ikke
// kommet tilbake.
app.MapPost("/account/vis-som", async (HttpContext http, ApplicationDbContext db) =>
{
    var form = await http.Request.ReadFormAsync();
    var onsketRolle = form["rolle"].ToString();
    var returUrl = form["returUrl"].ToString();
    var trygReturUrl = !string.IsNullOrWhiteSpace(returUrl) && returUrl.StartsWith('/') && !returUrl.StartsWith("//")
        ? returUrl
        : "/";

    var brukerIdClaim = http.User.FindFirst("BrukerId")?.Value;
    if (!int.TryParse(brukerIdClaim, out var brukerId))
    {
        return Results.Redirect(trygReturUrl);
    }

    // Hvem er den EKTE administratoren? Når man allerede ser portalen som en
    // annen bruker, er BrukerId-claimen den andre brukerens - da ligger
    // administratorens egen id i AdminBrukerId, satt da byttet skjedde.
    var adminIdClaim = http.User.FindFirst("AdminBrukerId")?.Value;
    if (int.TryParse(adminIdClaim, out var fraTidligere))
    {
        brukerId = fraTidligere;
    }

    var bruker = await db.Brukere.FirstOrDefaultAsync(b => b.Id == brukerId && b.Aktiv);
    if (bruker is null || bruker.Rolle != BrukerRolle.Admin)
    {
        return Results.Redirect(trygReturUrl);
    }

    // Alle de fem rollene kan velges. Kunde og Driftslisens har sine egne
    // portaler (/kunde og /drift), og tas med her slik at en admin kan se
    // nøyaktig hva de to ser uten å logge inn som noen andre.
    if (!Enum.TryParse<BrukerRolle>(onsketRolle, out var rolle)
        || rolle is not (BrukerRolle.Admin or BrukerRolle.Prosjektleder or BrukerRolle.Montor
            or BrukerRolle.Driftslisens))
    {
        return Results.Redirect(trygReturUrl);
    }

    // Velger man Admin, er man seg selv igjen - all impersonering opphører.
    // Velger man en annen rolle, logges man inn SOM en ekte bruker med den
    // rollen: hele portalen oppfører seg da som om den brukeren var innlogget,
    // slik at man faktisk ser det de ser (Min dag, egne timer, kundeportalen
    // med kundens prosjekter, og så videre).
    //
    // Hvilken bruker: den som er valgt i feltet øverst, ellers den første
    // aktive med rollen. Finnes det ingen, blir man stående som admin - da er
    // det ingenting å vise.
    var målbruker = bruker;

    if (rolle != BrukerRolle.Admin)
    {
        var onsketId = form["visSomBrukerId"].ToString();
        var valgt = int.TryParse(onsketId, out var valgtId)
            ? await db.Brukere.FirstOrDefaultAsync(b => b.Id == valgtId && b.Aktiv && b.Rolle == rolle)
            : await db.Brukere.Where(b => b.Aktiv && b.Rolle == rolle).OrderBy(b => b.Navn).FirstOrDefaultAsync();

        if (valgt is null)
        {
            return Results.Redirect(trygReturUrl);
        }

        målbruker = valgt;
    }

    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, målbruker.Navn),
        new(ClaimTypes.Role, målbruker.Rolle.ToString()),
        new("BrukerId", målbruker.Id.ToString()),
        new("EkteRolle", bruker.Rolle.ToString())
    };

    // Administratorens egen id tas vare på, slik at "Tilbake til admin" vet
    // hvem den skal gå tilbake til - BrukerId over er nå målbrukerens.
    if (målbruker.Id != bruker.Id)
    {
        claims.Add(new Claim("AdminBrukerId", bruker.Id.ToString()));
    }

    var tenantIdClaim = http.User.FindFirst("TenantId")?.Value;
    if (tenantIdClaim is not null)
    {
        claims.Add(new Claim("TenantId", tenantIdClaim));
    }

    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

    // Går man ned til en lavere rolle, kan siden man står på være stengt for
    // den rollen - og AccessDeniedPath er /login, så man ville sett ut som
    // utlogget. Da er startsiden riktigere. Tilbake til Admin er alltid
    // trygt, og da lander man der man var.
    //
    // Kunde og Driftslisens har egne startsider; "/" sender dem dit uansett
    // (se Home.razor), men vi hopper rett dit for å spare en omdirigering.
    return rolle switch
    {
        BrukerRolle.Admin => Results.Redirect(trygReturUrl),
        BrukerRolle.Driftslisens => Results.Redirect("/drift"),
        _ => Results.Redirect("/")
    };
}).RequireAuthorization();


// Itlocks egen organisasjon (standardorganisasjonen) i plattform-admin -
// brukes som landingsside etter innlogging på admin.full-kontroll.no.
// Finnes den ikke, går man til oversikten med alle organisasjonene.
app.MapGet("/plattform/egen-organisasjon", async (PlatformDbContext db) =>
{
    var id = await db.Tenants.Where(t => t.ErStandard).OrderBy(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();
    return Results.Redirect(id is { } i ? $"/plattform/organisasjoner/{i}" : "/plattform");
}).RequireAuthorization("Plattform");

// Plattform-innlogging: helt egen cookie ("Plattform"-schemaet) og helt egen
// konto-tabell (PlattformBruker i PlatformDbContext) - se kommentaren ved
// AddAuthentication lenger opp for hvorfor dette er adskilt fra /account/*.
app.MapPost("/plattform/konto/login", async (HttpContext http, PlatformDbContext db) =>
{
    var form = await http.Request.ReadFormAsync();
    var epost = form["username"].ToString().Trim();
    var password = form["password"].ToString();
    var returnUrl = form["returnUrl"].ToString();

    // Samme trygge mønster som /account/login - kun relative stier, aldri
    // "//" (protokoll-relativ åpen omdirigering). Brukes bl.a. av
    // admin.full-kontroll.no (se Program.cs sin vertsnavn-omdirigering) til å
    // sende brukeren rett til en bestemt organisasjonsside etter innlogging.
    var safeReturnUrl = !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//")
        ? returnUrl
        : "/plattform";

    var plattformKandidater = await db.PlattformBrukere.ToListAsync();
    var bruker = plattformKandidater.FirstOrDefault(b => EpostHjelper.ErLik(b.Epost, epost));
    var passwordOk = bruker?.PasswordHash is not null && PasswordHasher.Verify(password, bruker.PasswordHash);

    if (bruker is null || !passwordOk)
    {
        return Results.Redirect($"/plattform/logg-inn?returnUrl={Uri.EscapeDataString(safeReturnUrl)}&feil=1");
    }

    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, bruker.Navn),
        new("PlattformBrukerId", bruker.Id.ToString())
    };
    var identity = new ClaimsIdentity(claims, "Plattform");
    await http.SignInAsync("Plattform", new ClaimsPrincipal(identity));

    return Results.Redirect(safeReturnUrl);
}).AllowAnonymous().RequireRateLimiting("login");

app.MapPost("/plattform/konto/glemt-passord", async (HttpContext http, PlatformDbContext db, EmailService epost) =>
{
    var form = await http.Request.ReadFormAsync();
    var epostAdresse = form["epost"].ToString().Trim();

    // Se tilsvarende kommentar i /account/glemt-passord - "sett passord
    // første gang" og "glemt passord" er samme sikre, token-baserte flyt.
    var redirectTil = form["redirectTil"].ToString() == "sett-passord" ? "plattform/sett-passord" : "plattform/glemt-passord";

    var plattformGlemtKandidater = await db.PlattformBrukere.ToListAsync();
    var bruker = plattformGlemtKandidater.FirstOrDefault(b => EpostHjelper.ErLik(b.Epost, epostAdresse));
    if (bruker is not null)
    {
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        db.PlattformBrukerPasswordResetTokener.Add(new PlattformBrukerPasswordResetToken
        {
            PlattformBrukerId = bruker.Id,
            Token = token,
            UtlopsDato = DateTime.Now.AddHours(1)
        });
        await db.SaveChangesAsync();

        var lenke = $"{http.Request.Scheme}://{http.Request.Host}/plattform/tilbakestill-passord?token={token}";
        var html = "<p>Hei,</p>" +
            "<p>Du (eller noen andre) har bedt om å sette eller tilbakestille passordet for plattform-kontoen din.</p>" +
            $"<p><a href=\"{lenke}\">Trykk her for å velge nytt passord</a></p>" +
            "<p>Lenken er gyldig i 1 time. Har du ikke bedt om dette, kan du se bort fra denne e-posten.</p>";
        await epost.SendAlltidAsync(bruker.Epost, "Sett/tilbakestill plattform-passord - itlock", html);
    }

    return Results.Redirect($"/{redirectTil}?sendt=1");
}).AllowAnonymous().RequireRateLimiting("passord-reset");

app.MapPost("/plattform/konto/tilbakestill-passord", async (HttpContext http, PlatformDbContext db) =>
{
    var form = await http.Request.ReadFormAsync();
    var token = form["token"].ToString();
    var passord = form["passord"].ToString();
    var bekreft = form["bekreft"].ToString();

    var resetToken = await db.PlattformBrukerPasswordResetTokener
        .Include(t => t.PlattformBruker)
        .FirstOrDefaultAsync(t => t.Token == token);

    if (resetToken?.PlattformBruker is null || resetToken.Brukt || resetToken.UtlopsDato < DateTime.Now)
    {
        return Results.Redirect("/plattform/tilbakestill-passord?feil=ugyldig-token");
    }
    if (passord.Length < 8 || passord != bekreft)
    {
        return Results.Redirect($"/plattform/tilbakestill-passord?token={Uri.EscapeDataString(token)}&feil=ugyldig-passord");
    }

    resetToken.PlattformBruker.PasswordHash = PasswordHasher.Hash(passord);
    resetToken.Brukt = true;
    await db.SaveChangesAsync();

    return Results.Redirect("/plattform/logg-inn?satt=1");
}).AllowAnonymous().RequireRateLimiting("passord-reset");

app.MapPost("/plattform/konto/logout", async (HttpContext http) =>
{
    await http.SignOutAsync("Plattform");
    return Results.Redirect("/plattform/logg-inn");
}).RequireAuthorization("Plattform");

app.MapGet("/bilder/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var bilde = await db.BefaringDorfeltBilder.FindAsync(id);
    return bilde is null ? Results.NotFound() : Results.File(bilde.Data, FilSikkerhet.TryggContentType(bilde.ContentType));
}).RequireAuthorization();

app.MapGet("/befaringvedlegg/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var vedlegg = await db.BefaringVedlegg.FindAsync(id);
    return vedlegg is null ? Results.NotFound() : Results.File(vedlegg.Data, FilSikkerhet.TryggContentType(vedlegg.ContentType));
}).RequireAuthorization();

app.MapGet("/systemvedlegg/{id:int}", async (int id, bool? visning, ApplicationDbContext db) =>
{
    var vedlegg = await db.SystemVedlegg.FindAsync(id);
    if (vedlegg is null)
    {
        return Results.NotFound();
    }

    // Uten filnavn vises filen i nettleseren. Det gjelder bare PDF og bilder.
    var type = FilSikkerhet.TryggContentType(vedlegg.ContentType);
    var kanVises = type.Equals("application/pdf", StringComparison.OrdinalIgnoreCase)
        || (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !type.Contains("svg", StringComparison.OrdinalIgnoreCase));
    return visning == true && kanVises
        ? Results.File(vedlegg.Data, type)
        : Results.File(vedlegg.Data, type, vedlegg.Filnavn);
}).RequireAuthorization();

app.MapGet("/nokkelsystem/{id:int}/bilde", async (int id, ApplicationDbContext db) =>
{
    var system = await db.Nokkelsystemer.FindAsync(id);
    return system?.BildeData is null
        ? Results.NotFound()
        : Results.File(system.BildeData, FilSikkerhet.TryggContentType(system.BildeContentType ?? "image/jpeg"));
}).RequireAuthorization();

app.MapGet("/plantegningbilde/{id:int}", async (int id, int? r, ApplicationDbContext db, HttpContext context) =>
{
    // ETag med revisjonen: samme tegning hentes fra hurtigbuffer, men etter at en
    // ny revisjon er lastet opp får nettleseren den nye filen med en gang.
    var rev = await db.Plantegninger.Where(p => p.Id == id).Select(p => (int?)p.Revisjon).FirstOrDefaultAsync();
    if (r is int eldre && eldre != rev)
    {
        // En låst versjon av prosjektet viser tegningen slik den var, også når den er slettet siden.
        var gammel = await db.PlantegningRevisjoner.AsNoTracking().Where(x => x.PlantegningId == id && x.Revisjon == eldre).Select(x => new { x.Data, x.ContentType }).FirstOrDefaultAsync()
            ?? await db.PlantegningArkiv.AsNoTracking().Where(x => x.PlantegningId == id && x.Revisjon == eldre).Select(x => new { x.Data, x.ContentType }).FirstOrDefaultAsync();
        if (gammel is not null)
        {
            return Results.File(gammel.Data, FilSikkerhet.TryggContentType(gammel.ContentType));
        }
    }
    if (rev is null)
    {
        return Results.NotFound();
    }
    var etag = $"\"pt{id}-r{rev}\"";
    context.Response.Headers.CacheControl = "private, no-cache";
    context.Response.Headers.ETag = etag;
    if (context.Request.Headers.IfNoneMatch.ToString() == etag)
    {
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }
    var plantegning = await db.Plantegninger.Include(p => p.Fil).FirstAsync(p => p.Id == id);
    return Results.File(plantegning.Data, FilSikkerhet.TryggContentType(plantegning.ContentType));
}).RequireAuthorization();

// Branntegningen til en plantegning (id = plantegningens id).
app.MapGet("/plantegningbrann/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var brann = await db.PlantegningBranntegninger.FirstOrDefaultAsync(b => b.PlantegningId == id);
    return brann is null
        ? Results.NotFound()
        : Results.File(brann.Data, FilSikkerhet.TryggContentType(brann.ContentType));
}).RequireAuthorization();

app.MapGet("/plantegningrevisjon/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var rev = await db.PlantegningRevisjoner.FindAsync(id);
    return rev is null
        ? Results.NotFound()
        : Results.File(rev.Data, FilSikkerhet.TryggContentType(rev.ContentType));
}).RequireAuthorization();

app.MapGet("/prosjektvedlegg/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var vedlegg = await db.ProsjektVedlegg.FindAsync(id);
    // Inline i stedet for attachment - skal åpnes som forhåndsvisning i egen
    // fane akkurat som de genererte PDF-ene (tilbud, plukkliste osv.) gjør,
    // ikke tvinge frem nedlasting slik Results.File med filnavn ellers gjør.
    return vedlegg is null
        ? Results.NotFound()
        : new InlineFileResult(vedlegg.Data, vedlegg.ContentType, vedlegg.Filnavn);
}).RequireAuthorization();

app.MapGet("/nedlastningsfil/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var fil = await db.NedlastningsFiler.FindAsync(id);
    // Inline i stedet for attachment - skal kunne åpnes som forhåndsvisning i
    // egen fane, ikke tvinge frem nedlasting.
    return fil is null
        ? Results.NotFound()
        : new InlineFileResult(fil.Data, fil.ContentType, fil.Filnavn);
}).RequireAuthorization();

app.MapGet("/dormiljofil/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var dok = await db.DoorEnvironmentDocuments.FindAsync(id);
    // Bare dokumenter som er lastet opp i portalen ligger i databasen. De
    // opprinnelige dørmiljøene serveres som statiske filer fra wwwroot.
    return dok?.Data is null or { Length: 0 }
        ? Results.NotFound()
        : new InlineFileResult(dok.Data, FilSikkerhet.TryggContentType(dok.ContentType), dok.FileName);
}).RequireAuthorization();

// Montørappen: PDF-er vises som bilder side for side, fordi mobilnettlesere
// ikke viser PDF inne i en side (Android viser ingenting, iPhone bare første side).
static IResult PdfSideSomBilde(byte[] pdf, int side)
{
    if (side < 0 || side >= PDFtoImage.Conversion.GetPageCount(pdf))
    {
        return Results.NotFound();
    }

    using var bitmap = PDFtoImage.Conversion.ToImage(pdf, page: side, options: new PDFtoImage.RenderOptions(Dpi: 140));
    using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85);
    return Results.File(data.ToArray(), "image/jpeg");
}

app.MapGet("/app/pdfside/dormiljo/{id:int}/{side:int}", async (int id, int side, ApplicationDbContext db, IWebHostEnvironment env, HttpContext ctx) =>
{
    var dok = await db.DoorEnvironmentDocuments.FindAsync(id);
    if (dok is null)
    {
        return Results.NotFound();
    }

    var data = dok.Data is { Length: > 0 } d ? d : null;
    if (data is null)
    {
        // De opprinnelige dørmiljøene ligger som filer under wwwroot/dormiljo.
        var sti = Path.Combine(env.WebRootPath, "dormiljo", Path.GetFileName(dok.FileName));
        data = File.Exists(sti) ? await File.ReadAllBytesAsync(sti) : null;
    }

    ctx.Response.Headers.CacheControl = "private, max-age=3600";
    return data is null ? Results.NotFound() : PdfSideSomBilde(data, side);
}).RequireAuthorization();

app.MapGet("/app/pdfside/nedlastning/{id:int}/{side:int}", async (int id, int side, ApplicationDbContext db, HttpContext ctx) =>
{
    var fil = await db.NedlastningsFiler.FindAsync(id);
    ctx.Response.Headers.CacheControl = "private, max-age=3600";
    return fil is null || !fil.ContentType.Contains("pdf", StringComparison.OrdinalIgnoreCase) ? Results.NotFound() : PdfSideSomBilde(fil.Data, side);
}).RequireAuthorization();

// Kassa: kontantfaktura/kreditnota og dagsrapport til utskrift, og
// månedens salg som CSV til regnskapet.
app.MapGet("/kassa/salg/{id:int}/kvittering", async (int id, ApplicationDbContext db, KassaService kassa, ITenantContext tenant) =>
{
    var s = await db.KasseSalg.AsNoTracking().Include(x => x.Linjer).FirstOrDefaultAsync(x => x.Id == id);
    if (s is null)
    {
        return Results.NotFound();
    }

    var gjelder = s.KrediterSalgId is { } kid ? await db.KasseSalg.AsNoTracking().FirstOrDefaultAsync(x => x.Id == kid) : null;
    var firma = KassaDokument.FraTenant(tenant.Current, await kassa.OppsettAsync());
    var tittel = (s.Type == KasseSalgType.Kreditnota ? "Kreditnota " : "Kontantfaktura ") + s.Nummer;
    return Results.Content(KassaDokument.UtskriftSide(tittel, KassaDokument.Lapp(s, firma, gjelder)), "text/html; charset=utf-8");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/kassa/dagsoppgjor/{id:int}/rapport", async (int id, ApplicationDbContext db, KassaService kassa, ITenantContext tenant) =>
{
    var o = await db.KasseDagsoppgjor.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
    if (o is null)
    {
        return Results.NotFound();
    }

    var linjer = await db.KasseSalgLinjer.AsNoTracking().Where(l => l.KasseSalg!.DagsoppgjorId == id).ToListAsync();
    var firma = KassaDokument.FraTenant(tenant.Current, await kassa.OppsettAsync());
    return Results.Content(KassaDokument.UtskriftSide($"Dagsrapport {o.Lukket:dd.MM.yyyy}", KassaDokument.Dagsrapport(o, firma, KassaService.MvaFordeling(linjer))), "text/html; charset=utf-8");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/kassa/salg.csv", async (int ar, int mnd, ApplicationDbContext db) =>
{
    var fra = new DateTime(ar, Math.Clamp(mnd, 1, 12), 1);
    var til = fra.AddMonths(1);
    var linjer = await db.KasseSalgLinjer.AsNoTracking().Include(l => l.KasseSalg)
        .Where(l => l.KasseSalg!.Tidspunkt >= fra && l.KasseSalg.Tidspunkt < til)
        .OrderBy(l => l.KasseSalg!.Nummer).ThenBy(l => l.Id).ToListAsync();
    var nb = System.Globalization.CultureInfo.GetCultureInfo("nb-NO");
    static string F(string? t) => "\"" + (t ?? "").Replace("\"", "\"\"") + "\"";
    var sb = new System.Text.StringBuilder("Nummer;Dato;Type;Betaling;Vare;Kategori;Antall;Beløp inkl. mva;Mva-sats;Mva;Kunde;Krediterer\r\n");
    foreach (var l in linjer)
    {
        var s = l.KasseSalg!;
        var type = s.Type == KasseSalgType.Kreditnota ? "Kreditnota" : "Kontantfaktura";
        var betaling = (s.Type == KasseSalgType.Kreditnota ? s.BetaltTilbakeMed : s.Type) == KasseSalgType.Kort ? "Kort" : "Kontant";
        sb.Append(string.Join(";", s.Nummer, s.Tidspunkt.ToString("dd.MM.yyyy HH:mm", nb), type, betaling, F(l.Navn), F(l.Kategori), l.Antall,
            l.Belop.ToString("0.00", nb), l.MvaSats.ToString("0.##", nb), l.Mva.ToString("0.00", nb), F(s.KundeNavn), s.KrediterSalgId is null ? "" : "ja")).Append("\r\n");
    }

    var bytes = new System.Text.UTF8Encoding(true).GetBytes(sb.ToString());
    return Results.File(bytes, "text/csv; charset=utf-8", $"kassa-{ar}-{mnd:00}.csv");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/app/pdfside/komponent/{type}/{kilde}/{id:int}/{side:int}", async (string type, string kilde, int id, int side, ApplicationDbContext db, HttpContext ctx) =>
{
    var fil = await KomponentDokumenter.HentAsync(db, type, kilde, id);
    ctx.Response.Headers.CacheControl = "private, max-age=3600";
    return fil is not { ErPdf: true } ? Results.NotFound() : PdfSideSomBilde(fil.Data, side);
}).RequireAuthorization();

app.MapGet("/koblingsbibliotek/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var symbol = await db.KoblingsSymbolBibliotek.FindAsync(id);
    return symbol is null
        ? Results.NotFound()
        : Results.File(symbol.BildeData, FilSikkerhet.TryggContentType(symbol.BildeContentType));
}).RequireAuthorization();

app.MapGet("/tilbud/{id:int}/pdf", async (int id, HttpContext context, ApplicationDbContext db, TilbudPdfService pdfService, ITenantContext tenantContext, ILogger<TilbudPdfService> logger) =>
{
    byte[]? pdf;
    try
    {
        // GenerateAsync prøver selv på nytt med trygge sideskift hvis PDF-motoren feiler.
        pdf = await pdfService.GenerateAsync(id);
    }
    catch (Exception ex)
    {
        // Feilen vises for admin og prosjektleder i stedet for den generelle feilsiden,
        // så den kan meldes inn og rettes. Andre får en kort melding.
        logger.LogError(ex, "Tilbud-PDF feilet for tilbud {TilbudId}", id);
        var visDetaljer = context.User.IsInRole("Admin") || context.User.IsInRole("Prosjektleder");
        var info = new List<string>();
        if (visDetaljer)
        {
            var gc = GC.GetGCMemoryInfo();
            using var prosess = System.Diagnostics.Process.GetCurrentProcess();
            info.Add($"Minne: prosess {prosess.WorkingSet64 / 1048576} MB, .NET {GC.GetTotalMemory(false) / 1048576} MB, grense {gc.TotalAvailableMemoryBytes / 1048576} MB, maskin i bruk {gc.MemoryLoadBytes / 1048576} MB");
            try
            {
                info.AddRange(await pdfService.FinnFeilendeDorerAsync(id));
            }
            catch (Exception sjekkFeil)
            {
                info.Add("Dørsjekk feilet: " + sjekkFeil.Message);
            }
        }
        var detaljer = visDetaljer
            ? System.Net.WebUtility.HtmlEncode(string.Join(Environment.NewLine, info) + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine + Environment.NewLine, FeilKjede(ex)))
            : "Kontakt administrator.";
        return Results.Content(
            "<!DOCTYPE html><html lang=\"no\"><meta charset=\"utf-8\"><body style=\"font-family:system-ui,sans-serif;padding:24px;color:#292927\">" +
            "<h2 style=\"margin:0 0 8px\">PDF-en kunne ikke lages</h2>" +
            "<p style=\"color:#5C6270;margin:0 0 14px\">Ta et skjermbilde av teksten under og send det, så kan feilen rettes.</p>" +
            $"<pre style=\"white-space:pre-wrap;font-size:12px;background:#F4F5F7;border:1px solid #E0E3E8;border-radius:8px;padding:12px\">{detaljer}</pre></body></html>",
            "text/html; charset=utf-8", statusCode: 500);
    }

    static IEnumerable<string> FeilKjede(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            var linjer = (e.StackTrace ?? "").Split(Environment.NewLine).Where(l => l.Contains("PortalItlock") || l.Contains("QuestPDF")).Take(8);
            yield return e.GetType().Name + ": " + e.Message + Environment.NewLine + string.Join(Environment.NewLine, linjer.Select(l => l.Trim()));
        }
    }

    if (pdf is null)
    {
        return Results.NotFound();
    }

    var tilbud = await db.Tilbud.Include(t => t.Prosjekt).FirstAsync(t => t.Id == id);
    var prosjektNavn = tilbud.Prosjekt?.Navn ?? "";
    // Organisasjonen man er innlogget i, ikke itlock (var hardkodet før).
    var firmanavn = RapportProfil.Fra(tenantContext.Current).Navn;
    var filnavn = $"Tilbud - {tilbud.Tittel} - {prosjektNavn} - {firmanavn} - {tilbud.OpprettetDato:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    // Vises i nettleseren først, slik at tilbudet kan leses gjennom før det evt. lastes ned.
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/tilbud/{id:int}/forsidebilde", async (int id, ApplicationDbContext db) =>
{
    var bilde = await db.TilbudBilder.AsNoTracking().Where(b => b.TilbudId == id)
        .Select(b => new { b.Data, b.ContentType }).FirstOrDefaultAsync();
    return bilde is null ? Results.NotFound() : Results.File(bilde.Data, bilde.ContentType);
}).RequireAuthorization();

app.MapGet("/tilbud/{id:int}/tripletex-csv", async (int id, ApplicationDbContext db, TripletexOrdreCsvService csvService) =>
{
    var (data, feil) = await csvService.GenerateAsync(id);
    if (data is null)
    {
        return Results.BadRequest(feil);
    }

    var tilbud = await db.Tilbud.FirstAsync(t => t.Id == id);
    var filnavn = $"Tripletex-ordre - {tilbud.Tittel} - {DateTime.Now:dd.MM.yyyy}.csv";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    return Results.File(data, "text/csv", filnavn);
}).RequireAuthorization();

app.MapGet("/prosjekt/{id:int}/beslagsliste/pdf", async (int id, string? byggetrinn, string? oppsett, string? skisser, HttpContext context, ApplicationDbContext db, DorBeslagslistePdfService beslagslisteService, DorSkisser dorSkisser) =>
{
    var prosjekt = await db.Prosjekter.FindAsync(id);
    if (prosjekt is null)
    {
        return Results.NotFound();
    }

    var tegnet = dorSkisser.Hent(skisser);
    if (skisser is not null && tegnet is null)
    {
        return SkisserUtlopt();
    }

    var pdf = await beslagslisteService.GenerateAsync(id, byggetrinn, oppsett == "tabell", tegnet);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Beslagsliste - {prosjekt.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// Beslagslisten (tabell) som Excel-fil.
app.MapGet("/prosjekt/{id:int}/beslagsliste/excel", async (int id, string? byggetrinn, ApplicationDbContext db, DorBeslagslistePdfService beslagslisteService) =>
{
    if (await beslagslisteService.ExcelAsync(id, byggetrinn) is not { } fil)
    {
        return Results.NotFound();
    }

    var navn = await db.Prosjekter.Where(p => p.Id == id).Select(p => p.Navn).FirstOrDefaultAsync();
    var filnavn = string.Concat($"Beslagsliste - {navn} - {DateTime.Now:dd.MM.yyyy}.xlsx".Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '-' : c));
    return Results.File(fil, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", filnavn);
}).RequireAuthorization();

// Mal for vareimport: PDF til utskrift og Excel-fil å fylle ut (Varer → Importer varer).
app.MapGet("/komponenter/importmal.pdf", async (VareimportMal mal) =>
    Results.File(await mal.PdfAsync(), "application/pdf"))
    .RequireAuthorization(ModulTildeling.KomponentPrisPolicy);

app.MapGet("/komponenter/importmal.xlsx", () =>
    Results.File(VareimportMal.Excel(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Mal for vareimport.xlsx"))
    .RequireAuthorization(ModulTildeling.KomponentPrisPolicy);

// Skissene ligger bare i minnet en kort stund. Er de borte, sies det fra i stedet for å utelate dem.
static IResult SkisserUtlopt() =>
    Results.Text("Prinsippskissene er ikke lenger tilgjengelige. Lukk vinduet og trykk Generer på nytt.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status410Gone);

// Dørskjema: én dør per side, for hele prosjektet (valgfritt byggetrinn) eller én dør.
static IResult DorskjemaFil(HttpContext context, byte[] pdf, string navn)
{
    var filnavn = $"Dørskjema - {navn} - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}

app.MapGet("/prosjekt/{id:int}/dorskjema/pdf", async (int id, string? byggetrinn, string? skisser, HttpContext context, ApplicationDbContext db, DorskjemaPdfService service, DorSkisser dorSkisser) =>
{
    var tegnet = dorSkisser.Hent(skisser);
    if (skisser is not null && tegnet is null)
    {
        return SkisserUtlopt();
    }
    var prosjekt = await db.Prosjekter.FindAsync(id);
    var pdf = prosjekt is null ? null : await service.GenerateAsync(id, $"{context.Request.Scheme}://{context.Request.Host}", byggetrinn, skisser: tegnet);
    return pdf is null ? Results.NotFound() : DorskjemaFil(context, pdf, prosjekt!.Navn);
}).RequireAuthorization();

app.MapGet("/dor/{id:int}/dorskjema.pdf", async (int id, HttpContext context, ApplicationDbContext db, DorskjemaPdfService service) =>
{
    var dor = await db.Dorer.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
    var pdf = dor is null ? null : await service.GenerateAsync(dor.ProsjektId, $"{context.Request.Scheme}://{context.Request.Host}", dorId: id);
    return pdf is null ? Results.NotFound() : DorskjemaFil(context, pdf, dor!.Dornummer);
}).RequireAuthorization();

// Forhåndsvisning under Maler → Dørskjema, med en eksempeldør og fargen som er valgt på siden.
app.MapGet("/maler/dorskjema/eksempel.pdf", (string? farge, ITenantContext tenant) =>
{
    var org = RapportProfil.Fra(tenant.Current, string.IsNullOrWhiteSpace(farge) ? null : "#" + farge.TrimStart('#'));
    var pdf = DorskjemaPdfService.Lag("Testbygget – bygg F", [DorskjemaEksempel.Dor()], org, _ => "https://eksempel.invalid/dor/1");
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(p => p.RequireRole("Admin"));

app.MapGet("/prosjekt/{id:int}/plukkliste/pdf", async (int id, string? byggetrinn, string? kilde, HttpContext context, ApplicationDbContext db, PlukklistePdfService plukklisteService) =>
{
    var pdf = await plukklisteService.GenerateAsync(id, byggetrinn, kilde, $"{context.Request.Scheme}://{context.Request.Host}");
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var prosjekt = await db.Prosjekter.FindAsync(id);
    var filnavn = $"Plukkliste - {prosjekt?.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/prosjekt/{id:int}/produktsammendrag/pdf", async (int id, string? byggetrinn, HttpContext context, ApplicationDbContext db, ProduktsammendragPdfService sammendragService) =>
{
    var pdf = await sammendragService.GenerateAsync(id, byggetrinn);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var prosjekt = await db.Prosjekter.FindAsync(id);
    var filnavn = $"Produktsammendrag - {prosjekt?.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/prosjekt/{id:int}/endringsliste/pdf", async (int id, int fra, int til, HttpContext context, RevisjonPdfService tjeneste) =>
{
    var pdf = await tjeneste.GenerateAsync(id, fra, til);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Endringsliste - {PortalItlock.Web.Models.ProsjektRevisjon.NavnFor(fra)} til {PortalItlock.Web.Models.ProsjektRevisjon.NavnFor(til)}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(policy => policy.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/dorpakke/{id:int}/pdf", async (int id, HttpContext context, ApplicationDbContext db, DorpakkePdfService dorpakkePdfService) =>
{
    var pdf = await dorpakkePdfService.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var pakke = await db.Packages.FindAsync(id);
    var filnavn = $"Dorpakke - {pakke?.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/prosjekt/{id:int}/lasplan/pdf", async (int id, HttpContext context, ApplicationDbContext db, LasplanPdfService lasplanService) =>
{
    var pdf = await lasplanService.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var prosjekt = await db.Prosjekter.FindAsync(id);
    var filnavn = $"Låsplan - {prosjekt?.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/servicehenvendelse/bilde/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var bilde = await db.ServicehenvendelseBilder.FindAsync(id);
    return bilde is null
        ? Results.NotFound()
        : Results.File(bilde.Data, FilSikkerhet.TryggContentType(bilde.ContentType), bilde.Filnavn);
}).RequireAuthorization();

app.MapGet("/tilvalgalternativ/{id:int}/bilde", async (int id, ApplicationDbContext db) =>
{
    var alternativ = await db.TilvalgAlternativer.FindAsync(id);
    return alternativ?.BildeData is null
        ? Results.NotFound()
        : Results.File(alternativ.BildeData, FilSikkerhet.TryggContentType(alternativ.BildeContentType ?? "application/octet-stream"));
}).RequireAuthorization();

app.MapGet("/tilvalgmalalternativ/{id:int}/bilde", async (int id, ApplicationDbContext db) =>
{
    var alternativ = await db.TilvalgMalAlternativer.FindAsync(id);
    return alternativ?.BildeData is null
        ? Results.NotFound()
        : Results.File(alternativ.BildeData, FilSikkerhet.TryggContentType(alternativ.BildeContentType ?? "application/octet-stream"));
}).RequireAuthorization();

app.MapGet("/tilvalg/{id:int}/kundebilde", async (int id, ApplicationDbContext db) =>
{
    var tilvalg = await db.Tilvalg.FindAsync(id);
    return tilvalg?.KundeOnskeBildeData is null
        ? Results.NotFound()
        : Results.File(tilvalg.KundeOnskeBildeData, FilSikkerhet.TryggContentType(tilvalg.KundeOnskeBildeContentType ?? "application/octet-stream"));
}).RequireAuthorization();

app.MapGet("/driftsmeldingmedia/{id:int}/fil", async (int id, ApplicationDbContext db) =>
{
    var media = await db.DriftsmeldingMedia.FindAsync(id);
    return media is null
        ? Results.NotFound()
        : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), enableRangeProcessing: true);
}).RequireAuthorization();

app.MapGet("/ticketmedia/{id:int}/fil", async (int id, ApplicationDbContext db) =>
{
    var media = await db.TicketMedia.FindAsync(id);
    return media is null
        ? Results.NotFound()
        : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), enableRangeProcessing: true);
}).RequireAuthorization();

app.MapGet("/avvikmedia/{id:int}/fil", async (int id, ApplicationDbContext db) =>
{
    var media = await db.AvvikMedia.FindAsync(id);
    return media is null
        ? Results.NotFound()
        : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), enableRangeProcessing: true);
}).RequireAuthorization();

app.MapGet("/foresporselmedia/{id:int}/fil", async (int id, ApplicationDbContext db) =>
{
    var media = await db.ForesporselMedia.FindAsync(id);
    return media is null
        ? Results.NotFound()
        : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), enableRangeProcessing: true);
}).RequireAuthorization();

// Omfargede stilark for temaer med Omfarging (se TemaCss og App.razor).
app.MapGet("/tema/{tema}/{fil}", (string tema, string fil, IWebHostEnvironment env, HttpContext ctx) =>
{
    var t = PortalItlock.Web.Models.OrganisasjonTema.Alle.FirstOrDefault(x => x.Id == tema);
    var css = t is null ? null : PortalItlock.Web.Services.TemaCss.HentOmfarget(env.WebRootFileProvider, t, fil);
    if (css is null)
    {
        return Results.NotFound();
    }

    ctx.Response.Headers.CacheControl = "public, max-age=604800";
    return Results.Text(css, "text/css; charset=utf-8");
}).AllowAnonymous();

app.MapGet("/komponent/{id:int}/fdv", async (int id, ApplicationDbContext db) =>
{
    var komponent = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
    return komponent?.FdvData is null
        ? Results.NotFound()
        : Results.File(komponent.FdvData, FilSikkerhet.TryggContentType(komponent.FdvContentType ?? "application/pdf"), komponent.FdvFilnavn);
}).RequireAuthorization();

app.MapGet("/komponent/fdvdokument/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var dokument = await db.ComponentFdvDokumenter.FindAsync(id);
    return dokument is null
        ? Results.NotFound()
        : Results.File(dokument.Data, FilSikkerhet.TryggContentType(dokument.ContentType), dokument.Filnavn);
}).RequireAuthorization();

// Kundens side for å se, endre og godkjenne låsplanen. Kunden er ikke innlogget -
// lenken (token) er tilgangen, og organisasjonen finnes fra vertsnavnet.
app.MapGet("/lasplan/g/{token}", async (string token, LasplanGodkjenningService tjeneste, ITenantContext tenantContext) =>
{
    var org = tenantContext.Current is { } t ? t.PortalVisningsnavn ?? t.Navn : "Full Kontroll";
    var p = await tjeneste.FinnForTokenAsync(token);
    var html = p is null
        ? LasplanKundeSide.Melding(org, "Fant ikke låsplanen", "Lenken er ugyldig eller ikke lenger i bruk. Ta kontakt med den som sendte deg låsplanen.")
        : LasplanKundeSide.Side(org, p, await tjeneste.HentMatriseAsync(p.Id), token);
    return Results.Content(html, "text/html; charset=utf-8");
}).AllowAnonymous().RequireRateLimiting("login");

app.MapPost("/lasplan/g/{token}/godkjenn", async (string token, LasplanGodkjenningBody body, HttpContext http, LasplanGodkjenningService tjeneste) =>
{
    var baseUrl = $"{http.Request.Scheme}://{http.Request.Host}";
    var feil = await tjeneste.GodkjennFraKundeAsync(token, body.Navn ?? "", body.Firma, body.Signatur ?? "", body.Kryss ?? [], baseUrl);
    return Results.Json(new { ok = feil is null, melding = feil });
}).AllowAnonymous().RequireRateLimiting("login");

// Bildet av en bruker. Adressen har datoen bildet ble byttet, så nettleseren kan beholde det.
app.MapGet("/bruker/{id:int}/bilde", async (int id, HttpContext http, MinProfilService profil) =>
{
    if (await profil.BildeAsync(id) is not { } bilde)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "private, max-age=86400";
    return Results.File(bilde, "image/jpeg");
}).RequireAuthorization();

// ---------- Elektro ----------
// Valget mellom modulene. Bare en forside og en kapsel, så en vanlig lenke holder.
app.MapGet("/modul/{modul}", async (string modul, string? husk, int? prosjekt, HttpContext http, ModulValg valg) =>
{
    if (!await valg.HarElektroAsync(http.User))
    {
        return Results.Redirect("/");
    }
    var elektro = modul == ModulValg.Elektro;
    ModulValg.Sett(http, elektro ? ModulValg.Elektro : ModulValg.Las, husk is null ? ModulValg.ErHusket(http) : husk.EndsWith('1'));
    return Results.Redirect(elektro ? ModulValg.ElektroForside(http) : prosjekt is { } p ? $"/prosjekter/{p}" : "/");
}).RequireAuthorization();

app.MapGet("/elektro/tilbud/{id:int}/forhandsvis", async (int id, HttpContext http, ModulValg valg, ElektroService tjeneste, ITenantContext tenant) =>
{
    if (!await valg.HarElektroAsync(http.User) || await tjeneste.HentAsync(id) is not { } t)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "no-store";
    // Signerte tilbud vises slik kunden godtok dem, resten slik de blir hvis de sendes nå.
    var v = t.Status == ElektroStatus.Signert && ElektroBeregning.LesVisning(t.KundeVisning) is { } sendt ? sendt
        : ElektroBeregning.TilKunde(t, ElektroBeregning.Les<ElektroInnhold>(t.Innhold)) with { GyldigTil = NorskTid.Idag.AddDays(t.GyldigDager) };
    return Results.Content(ElektroKundeSide.Side(tenant.Current, t, v, (await tjeneste.OppsettAsync()).Svartid, "", true, http.RequestServices.GetRequiredService<PdfLogo>(), await http.RequestServices.GetRequiredService<MinProfilService>().KontaktAsync(t.KontaktId, t.KontaktNavn, t.KontaktEpost)), "text/html; charset=utf-8");
}).RequireAuthorization();

app.MapGet("/elektro/tilbud/{id:int}/pdf", async (int id, HttpContext http, ModulValg valg, ElektroService tjeneste, ITenantContext tenant, PdfLogo logo) =>
    !await valg.HarElektroAsync(http.User) || await tjeneste.HentAsync(id) is not { } t
        ? Results.NotFound()
        : Results.File(ElektroPdf.Lag(t, ElektroBeregning.LesVisning(t.KundeVisning) ?? ElektroBeregning.TilKunde(t, ElektroBeregning.Les<ElektroInnhold>(t.Innhold)), tenant.Current, logo), "application/pdf"))
    .RequireAuthorization();

// Filer til tegningene. Endres aldri under samme id, så nettleseren kan beholde dem.
app.MapGet("/elektro/fil/{id:int}", async (int id, HttpContext http, ModulValg valg, ElektroTegningService tegninger) =>
{
    if (!await valg.HarElektroAsync(http.User) || await tegninger.FilAsync(id) is not { } f)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "private, max-age=86400";
    return ElektroFilSvar(http, f);
}).RequireAuthorization();

app.MapGet("/tilbud/meldingfil/{id:int}", async (int id, HttpContext http, TilbudSendService tjeneste) =>
    await tjeneste.FilAsync(id) is { } f ? ElektroFilSvar(http, new ElektroFil { Navn = f.Navn, ContentType = f.ContentType, Data = f.Data }) : Results.NotFound()).RequireAuthorization();

static IResult ElektroFilSvar(HttpContext http, ElektroFil f)
{
    http.Response.Headers["X-Content-Type-Options"] = "nosniff";
    // Bare bilder og PDF vises i nettleseren. Alt annet lastes ned.
    var vises = f.ContentType is "application/pdf" or "image/png" or "image/jpeg" or "image/webp";
    return vises ? Results.File(f.Data, f.ContentType) : Results.File(f.Data, "application/octet-stream", f.Navn);
}

// Bildet til tegningskortene: lite, så listen er rask selv med store tegninger.
app.MapGet("/elektro/tegninger/{id:int}/bilde", async (int id, HttpContext http, ModulValg valg, ElektroTegningService tegninger) =>
{
    if (!await valg.HarElektroAsync(http.User) || await tegninger.BildeIdAsync(id) is not { } fil || await tegninger.FilAsync(fil) is not { } f)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "private, max-age=86400";
    return ElektroTegningPdf.Miniatyr(f.Data) is { } liten ? Results.File(liten, "image/jpeg") : Results.NotFound();
}).RequireAuthorization();

app.MapGet("/elektro/tegninger/{id:int}/pdf", async (int id, HttpContext http, ModulValg valg, ElektroTegningService tegninger, ITenantContext tenant, PdfLogo logo) =>
    !await valg.HarElektroAsync(http.User) || await tegninger.PdfAsync(id, tenant.Current, logo) is not { } pdf
        ? Results.NotFound()
        : Results.File(pdf, "application/pdf"))
    .RequireAuthorization();

// Kundens side. Kunden er ikke innlogget - lenken er tilgangen, og organisasjonen ligger i
// den. Organisasjonen settes før databasen åpnes, derfor hentes tjenesten først etterpå.
static async Task<(ElektroService Tjeneste, ElektroTilbud Tilbud, ElektroKundeTilbud Visning, Tenant Org, string Token)?> ElektroLenkeAsync(HttpContext http, string nokkel, IServiceProvider? tjenester = null)
{
    tjenester ??= http.RequestServices;
    http.Response.Headers.CacheControl = "no-store";
    if (ElektroService.LesNokkel(nokkel) is not { } n)
    {
        return null;
    }
    var platform = tjenester.GetRequiredService<PlatformDbContext>();
    var org = await platform.Tenants.FirstOrDefaultAsync(t => t.Id == n.TenantId && t.Status == TenantStatus.Aktiv);
    if (org is null || !await platform.TenantModuler.AnyAsync(m => m.TenantId == org.Id && m.Modul == TilleggsModuler.Elektro && m.Aktiv))
    {
        return null;
    }
    tjenester.GetRequiredService<ITenantContext>().Bruk(org);
    var tjeneste = tjenester.GetRequiredService<ElektroService>();
    return await tjeneste.FinnAsync(n.Token) is { } t && ElektroBeregning.LesVisning(t.KundeVisning) is { } v ? (tjeneste, t, v, org, n.Token) : null;
}
static IResult ElektroSvar(string? feil) => Results.Json(new { ok = feil is null, melding = feil });
const string ElektroBorte = "Lenken er ikke lenger i bruk.";

app.MapGet("/e/{nokkel}", async (string nokkel, HttpContext http) =>
    Results.Content(await ElektroLenkeAsync(http, nokkel) is { } x
        ? ElektroKundeSide.Side(x.Org, x.Tilbud, x.Visning, (await x.Tjeneste.OppsettAsync()).Svartid, $"/e/{nokkel}", false, http.RequestServices.GetRequiredService<PdfLogo>(), await http.RequestServices.GetRequiredService<MinProfilService>().KontaktAsync(x.Tilbud.KontaktId, x.Visning.Kontakt, x.Visning.KontaktEpost))
        : ElektroKundeSide.Melding("Full Kontroll", "Fant ikke tilbudet", "Lenken er ugyldig eller ikke lenger i bruk. Ta kontakt med den som sendte deg tilbudet."), "text/html; charset=utf-8"))
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapGet("/e/{nokkel}/pdf", async (string nokkel, HttpContext http, PdfLogo logo) =>
    await ElektroLenkeAsync(http, nokkel) is { } x && !ElektroBeregning.ErUtlopt(x.Tilbud.Status, x.Visning.GyldigTil, NorskTid.Idag) ? Results.File(ElektroPdf.Lag(x.Tilbud, x.Visning, x.Org, logo), "application/pdf", $"Tilbud {x.Tilbud.Nummer}.pdf") : Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapGet("/e/{nokkel}/meldinger", async (string nokkel, HttpContext http) =>
    await ElektroLenkeAsync(http, nokkel) is { } x ? Results.Json(ElektroKundeSide.Meldinger(x.Tilbud)) : Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapPost("/e/{nokkel}/apnet", async (string nokkel, HttpContext http) =>
{
    // Lenken kunden fikk (?k=1) teller alltid. Ellers telles ikke våre egne.
    if ((http.User.Identity?.IsAuthenticated != true || http.Request.Query.ContainsKey("k")) && await ElektroLenkeAsync(http, nokkel) is { } x)
    {
        await x.Tjeneste.ApnetAsync(x.Token);
    }
    return ElektroSvar(null);
}).AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapPost("/e/{nokkel}/melding", async (string nokkel, ElektroMeldingBody body, HttpContext http) =>
    ElektroSvar(await ElektroLenkeAsync(http, nokkel) is { } x ? await x.Tjeneste.KundeMeldingAsync(x.Token, body.Tekst, $"{http.Request.Scheme}://{http.Request.Host}") : ElektroBorte))
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapPost("/e/{nokkel}/lest", async (string nokkel, HttpContext http) =>
{
    if ((http.User.Identity?.IsAuthenticated != true || http.Request.Query.ContainsKey("k")) && await ElektroLenkeAsync(http, nokkel) is { } x)
    {
        await x.Tjeneste.KundeLestAsync(x.Token);
    }
    return ElektroSvar(null);
}).AllowAnonymous().RequireRateLimiting("kundelenke");

// Melding med bilder eller PDF. Lenken sjekkes før filene leses.
app.MapPost("/e/{nokkel}/vedlegg", async (string nokkel, HttpContext http) =>
{
    if (await ElektroLenkeAsync(http, nokkel) is not { } x)
    {
        return ElektroSvar(ElektroBorte);
    }
    if (!http.Request.HasFormContentType || http.Request.ContentLength is null or > ElektroVedlegg.MaksFiler * ElektroVedlegg.MaksStorrelse + 100_000)
    {
        return ElektroSvar("Filene er for store.");
    }
    var skjema = await http.Request.ReadFormAsync();
    if (skjema.Files.Count > ElektroVedlegg.MaksFiler)
    {
        return ElektroSvar($"Du kan sende {ElektroVedlegg.MaksFiler} filer om gangen.");
    }
    var filer = new List<ElektroService.Vedlegg>();
    foreach (var f in skjema.Files)
    {
        using var minne = new MemoryStream();
        await f.CopyToAsync(minne);
        var (fil, feil) = ElektroVedlegg.Klargjor(f.FileName, minne.ToArray());
        if (fil is null)
        {
            return ElektroSvar(feil);
        }
        filer.Add(fil);
    }
    return ElektroSvar(await x.Tjeneste.KundeMeldingAsync(x.Token, skjema["tekst"], $"{http.Request.Scheme}://{http.Request.Host}", filer));
}).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("login");

app.MapGet("/e/{nokkel}/fil/{id:int}", async (string nokkel, int id, HttpContext http) =>
{
    if (await ElektroLenkeAsync(http, nokkel) is not { } x || await x.Tjeneste.KundeFilAsync(x.Tilbud, x.Visning, id) is not { } f)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "private, max-age=86400";
    return ElektroFilSvar(http, f);
}).AllowAnonymous().RequireRateLimiting("kundefil");

app.MapPost("/e/{nokkel}/signer", async (string nokkel, ElektroService.Signering body, HttpContext http) =>
    ElektroSvar(await ElektroLenkeAsync(http, nokkel) is { } x ? await x.Tjeneste.SignerAsync(x.Token, body, $"{http.Request.Scheme}://{http.Request.Host}") : ElektroBorte))
    .AllowAnonymous().RequireRateLimiting("login");

// ---------- Tilbud i Lås og beslag: kundens side ----------
// Som /e/ over: lenken er tilgangen, og organisasjonen settes før databasen åpnes.
static async Task<(TilbudSendService Tjeneste, TilbudSendService.Side Side, Tenant Org)?> TilbudLenkeAsync(HttpContext http, string nokkel)
{
    http.Response.Headers.CacheControl = "no-store";
    if (ElektroService.LesNokkel(nokkel) is not { } n
        || await http.RequestServices.GetRequiredService<PlatformDbContext>().Tenants.FirstOrDefaultAsync(t => t.Id == n.TenantId && t.Status == TenantStatus.Aktiv) is not { } org)
    {
        return null;
    }
    http.RequestServices.GetRequiredService<ITenantContext>().Bruk(org);
    var tjeneste = http.RequestServices.GetRequiredService<TilbudSendService>();
    return await tjeneste.FinnAsync(n.Token) is { } s ? (tjeneste, s, org) : null;
}

app.MapGet("/t/{nokkel}", async (string nokkel, HttpContext http) =>
    Results.Content(await TilbudLenkeAsync(http, nokkel) is { } x
        ? TilbudKundeSide.Lag(x.Org, x.Side, $"/t/{nokkel}", $"/t/{nokkel}/pdf", false, http.RequestServices.GetRequiredService<PdfLogo>(), await http.RequestServices.GetRequiredService<MinProfilService>().KontaktAsync(x.Side.Utsending.SendtAvBrukerId, x.Side.Utsending.SendtAvNavn, x.Side.KontaktEpost))
        : ElektroKundeSide.Melding("Full Kontroll", "Fant ikke tilbudet", "Lenken er ugyldig eller ikke lenger i bruk. Ta kontakt med den som sendte deg tilbudet."), "text/html; charset=utf-8"))
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapGet("/t/{nokkel}/pdf", async (string nokkel, HttpContext http) =>
    await TilbudLenkeAsync(http, nokkel) is { } x && await x.Tjeneste.PdfAsync(x.Side.Utsending) is { } pdf ? Results.File(pdf, "application/pdf") : Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapPost("/t/{nokkel}/apnet", async (string nokkel, HttpContext http) =>
{
    // Lenken kunden fikk (?k=1) teller alltid. Ellers telles ikke våre egne.
    if ((http.User.Identity?.IsAuthenticated != true || http.Request.Query.ContainsKey("k")) && await TilbudLenkeAsync(http, nokkel) is { } x)
    {
        await x.Tjeneste.ApnetAsync(x.Side.Utsending.Token);
    }
    return ElektroSvar(null);
}).AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapGet("/t/{nokkel}/meldinger", async (string nokkel, HttpContext http) =>
    await TilbudLenkeAsync(http, nokkel) is { } x ? Results.Json(await x.Tjeneste.KundeMeldingerAsync(x.Side.Utsending)) : Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapGet("/t/{nokkel}/fil/{id:int}", async (string nokkel, int id, HttpContext http) =>
    await TilbudLenkeAsync(http, nokkel) is { } x && await x.Tjeneste.KundeFilAsync(x.Side.Utsending, id) is { } f
        ? ElektroFilSvar(http, new ElektroFil { Navn = f.Navn, ContentType = f.ContentType, Data = f.Data }) : Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("kundefil");

app.MapPost("/t/{nokkel}/lest", async (string nokkel, HttpContext http) =>
{
    if ((http.User.Identity?.IsAuthenticated != true || http.Request.Query.ContainsKey("k")) && await TilbudLenkeAsync(http, nokkel) is { } x)
    {
        await x.Tjeneste.KundeLestAsync(x.Side.Utsending);
    }
    return ElektroSvar(null);
}).AllowAnonymous().RequireRateLimiting("kundelenke");

app.MapPost("/t/{nokkel}/melding", async (string nokkel, ElektroMeldingBody body, HttpContext http) =>
    ElektroSvar(await TilbudLenkeAsync(http, nokkel) is { } x ? await x.Tjeneste.KundeMeldingAsync(x.Side.Utsending.Token, body.Tekst) : ElektroBorte))
    .AllowAnonymous().RequireRateLimiting("login");

app.MapPost("/t/{nokkel}/signer", async (string nokkel, TilbudSendService.Signering body, HttpContext http) =>
    ElektroSvar(await TilbudLenkeAsync(http, nokkel) is { } x ? await x.Tjeneste.SignerAsync(x.Side.Utsending.Token, body, $"{http.Request.Scheme}://{http.Request.Host}") : ElektroBorte))
    .AllowAnonymous().RequireRateLimiting("login");

// Slik kunden ser tilbudet hvis det sendes nå.
app.MapGet("/tilbud/{id:int}/kundeside", async (int id, bool? moderne, HttpContext http, ApplicationDbContext db, ITenantContext tenant) =>
{
    if (await db.Tilbud.AsNoTracking().Include(t => t.Linjer).Include(t => t.KodeLinjer).Include(t => t.Kunde).Include(t => t.Prosjekt!.Kunde).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id) is not { } t)
    {
        return Results.NotFound();
    }
    _ = int.TryParse(http.User.FindFirst("BrukerId")?.Value, out var brukerId);
    var b = await db.Brukere.AsNoTracking().FirstOrDefaultAsync(x => x.Id == brukerId);
    http.Response.Headers.CacheControl = "no-store";
    var u = new TilbudUtsending { Tittel = t.Tittel, KundeNavn = t.ForKunde?.Navn ?? "", Sum = TilbudBeregningHelper.BeregnTotaltUtenMva(t), GyldigTil = t.GyldigTil, SendtDato = NorskTid.Na, SendtAvNavn = b?.Navn };
    if (moderne == true && await http.RequestServices.GetRequiredService<TilbudPdfService>().KundeVisningAsync(id) is { } v)
    {
        u.KundeVisning = ElektroBeregning.Skriv(v with { KundeNavn = u.KundeNavn, Kontakt = b?.Navn });
    }
    return Results.Content(TilbudKundeSide.Lag(tenant.Current, new TilbudSendService.Side(u, t.Nr, EndringsmeldingStatus.SendtTilKunde, b?.Epost), "", $"/tilbud/{id}/pdf", true, http.RequestServices.GetRequiredService<PdfLogo>(), await http.RequestServices.GetRequiredService<MinProfilService>().KontaktAsync(b?.Id, b?.Navn, b?.Epost)), "text/html; charset=utf-8");
}).RequireAuthorization();

// «Be om demo» på nettsiden (wwwroot/nettside/be-om-demo.html): sendes som
// e-post til eieren. Svar går rett til den som spurte. Feltet «nettsted» er
// skjult for mennesker og fanger roboter.
app.MapPost("/nettside/be-om-demo", async (DemoForesporselBody body, EmailService epost) =>
{
    static string Rens(string? s, int maks) => (s ?? "").Trim() is var t && t.Length > maks ? t[..maks] : (s ?? "").Trim();
    if (!string.IsNullOrWhiteSpace(body.Nettsted))
    {
        return Results.Json(new { ok = true });
    }
    var bedrift = Rens(body.Bedrift, 120);
    var navn = Rens(body.Navn, 120);
    var fra = Rens(body.Epost, 200);
    var telefon = Rens(body.Telefon, 40);
    var melding = Rens(body.Melding, 4000);
    if (bedrift.Length < 2 || navn.Length < 2 || !System.Net.Mail.MailAddress.TryCreate(fra, out var adresse) || adresse.Address != fra)
    {
        return Results.Json(new { ok = false, melding = "Fyll inn bedriftsnavn, navn og en gyldig e-post." });
    }
    static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
    var html = $"""
<div style="font-family:Arial,sans-serif;font-size:15px;color:#14213D">
  <h2 style="margin:0 0 12px">Ny forespørsel om demo</h2>
  <table cellpadding="6" style="border-collapse:collapse">
    <tr><td><b>Bedrift</b></td><td>{E(bedrift)}</td></tr>
    <tr><td><b>Navn</b></td><td>{E(navn)}</td></tr>
    <tr><td><b>E-post</b></td><td><a href="mailto:{E(fra)}">{E(fra)}</a></td></tr>
    <tr><td><b>Telefon</b></td><td>{(telefon.Length == 0 ? "–" : "+47 " + E(telefon))}</td></tr>
  </table>
  {(melding.Length == 0 ? "" : $"<p style=\"margin-top:14px;white-space:pre-line\"><b>Melding</b><br>{E(melding)}</p>")}
  <p style="color:#6B7488;font-size:13px">Sendt fra «Be om demo» på full-kontroll.no. Svar på denne e-posten for å svare {E(navn)}.</p>
</div>
""";
    var sendt = await epost.SendAlltidAsync("marius@itlock.no", $"Demo av Full Kontroll – {bedrift}", html, svarTil: fra);
    return Results.Json(sendt
        ? new { ok = true, melding = (string?)null }
        : new { ok = false, melding = (string?)"Kunne ikke sende akkurat nå. Send en e-post til marius@itlock.no, så tar vi kontakt." });
}).AllowAnonymous().RequireRateLimiting("login");

app.MapGet("/fdvvedlegg/{id:int}/fil", async (int id, ApplicationDbContext db) =>
{
    var vedlegg = await db.FdvVedlegg.FindAsync(id);
    return vedlegg is null
        ? Results.NotFound()
        : Results.File(vedlegg.Data, FilSikkerhet.TryggContentType(vedlegg.ContentType), vedlegg.Filnavn);
}).RequireAuthorization();

app.MapGet("/komponent/{id:int}/montasjeblad", async (int id, ApplicationDbContext db) =>
{
    var komponent = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
    return komponent?.MontasjebladData is null
        ? Results.NotFound()
        : Results.File(komponent.MontasjebladData, FilSikkerhet.TryggContentType(komponent.MontasjebladContentType ?? "application/pdf"), komponent.MontasjebladFilnavn);
}).RequireAuthorization();

app.MapGet("/komponent/montasjebladdokument/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var dokument = await db.ComponentMontasjebladDokumenter.FindAsync(id);
    return dokument is null
        ? Results.NotFound()
        : Results.File(dokument.Data, FilSikkerhet.TryggContentType(dokument.ContentType), dokument.Filnavn);
}).RequireAuthorization();

app.MapGet("/komponent/{id:int}/datablad", async (int id, ApplicationDbContext db) =>
{
    var komponent = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
    return komponent?.DatabladData is null
        ? Results.NotFound()
        : Results.File(komponent.DatabladData, FilSikkerhet.TryggContentType(komponent.DatabladContentType ?? "application/pdf"), komponent.DatabladFilnavn);
}).RequireAuthorization();

app.MapGet("/komponent/databladdokument/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var dokument = await db.ComponentDatabladDokumenter.FindAsync(id);
    return dokument is null
        ? Results.NotFound()
        : Results.File(dokument.Data, FilSikkerhet.TryggContentType(dokument.ContentType), dokument.Filnavn);
}).RequireAuthorization();

app.MapGet("/komponent/{id:int}/bilde", async (int id, int? w, ApplicationDbContext db) =>
{
    var komponent = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
    if (komponent?.BildeData is null)
    {
        return Results.NotFound();
    }

    // ?w=... gir et forminsket bilde (tomme kanter skåret bort) til varepanelet,
    // varekortet og tilbudet, så varen fyller rammen og originalen (ofte flere MB)
    // ikke lastes ned for hver vare.
    if (w is int maks && BildeMiniatyr.Lag(komponent.BildeData, Math.Clamp(maks, 32, 1200), trimKanter: true) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }

    return Results.File(komponent.BildeData, FilSikkerhet.TryggContentType(komponent.BildeContentType ?? "image/jpeg"), komponent.BildeFilnavn);
}).RequireAuthorization();

// Serviceavtale som PDF (Prising-fanen): malen «Sandbånd» med avtaleteksten, uten priser og signaturer.
app.MapGet("/serviceavtale/{id:int}/tilbud/pdf", async (int id, HttpContext context, ApplicationDbContext db, ServiceavtaleTilbudPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var prosjekt = await db.Prosjekter.FindAsync(id);
    var filnavn = $"Tilbud serviceavtale - {prosjekt?.Navn} - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/prosjekt/{id:int}/fdv/pdf", async (int id, string? byggetrinn, string? fremdrift, HttpContext context, ApplicationDbContext db, FdvPdfService fdvService) =>
{
    var pdf = await fdvService.GenerateAsync(id, byggetrinn, fremdrift);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var prosjekt = await db.Prosjekter.FindAsync(id);
    var filnavn = $"FDV - {prosjekt?.Navn} - itlock AS - {DateTime.Now:dd.MM.yyyy}.pdf";
    foreach (var ugyldig in Path.GetInvalidFileNameChars())
    {
        filnavn = filnavn.Replace(ugyldig, '-');
    }

    // Vises i nettleseren først, slik at FDV-samlingen kan leses gjennom før den evt. lastes ned.
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// QR-etikett (70 × 40 mm) for én dør - QR-kode-fanen i dørkortet.
app.MapGet("/dor/{id:int}/etikett.pdf", async (int id, HttpContext context, DorEtikettPdfService service) =>
{
    var pdf = await service.GenerateAsync(id, $"{context.Request.Scheme}://{context.Request.Host}");
    return pdf is null ? Results.NotFound() : Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/dor/{id:int}/qr.png", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    var finnes = await db.Dorer.AnyAsync(d => d.Id == id);
    if (!finnes)
    {
        return Results.NotFound();
    }

    var url = $"{context.Request.Scheme}://{context.Request.Host}/dor/{id}";
    var png = QrCodeService.GeneratePng(url);
    return Results.File(png, "image/png");
}).RequireAuthorization();

app.MapGet("/nokkelkvittering/{id:int}/signatur.png", async (int id, ApplicationDbContext db) =>
{
    var kvittering = await db.NokkelKvitteringer.FindAsync(id);
    return kvittering?.Signatur is null
        ? Results.NotFound()
        : Results.File(kvittering.Signatur, "image/png");
}).RequireAuthorization();

app.MapGet("/avvik/{id:int}/pdf", async (int id, HttpContext context, AvvikPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Avvik-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// Avviksrapport med alle avvik på et prosjekt.
app.MapGet("/prosjekter/{id:int}/avvik/pdf", async (int id, HttpContext context, AvvikPdfService service) =>
{
    var pdf = await service.GenerateForProsjektAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Avviksrapport-prosjekt-{id}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/innkjop/{id:int}/pdf", async (int id, HttpContext context, ApplicationDbContext db, InnkjopsordrePdfService service) =>
{
    var nummer = await db.Innkjopsordrer.Where(o => o.Id == id).Select(o => (int?)o.Nummer).FirstOrDefaultAsync();
    var pdf = nummer is null ? null : await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Innkjopsordre-IO-{nummer}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/innkjop/{id:int}/ordrebekreftelse", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    var fil = await db.InnkjopsordreFiler.AsNoTracking().Where(f => f.InnkjopsordreId == id && f.Type == "ordrebekreftelse")
        .OrderByDescending(f => f.Id).FirstOrDefaultAsync();
    if (fil is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(fil.Filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(fil.Data, fil.ContentType ?? "application/octet-stream");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/innkjop/bilag/{id:int}", async (int id, ApplicationDbContext db) =>
    await db.InnkjopBilag.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id) is { Data.Length: > 0 } b ? Results.File(b.Data, "application/pdf") : Results.NotFound())
    .RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/innkjop/fil/{id:int}", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    var fil = await db.InnkjopsordreFiler.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
    if (fil is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(fil.Filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(fil.Data, fil.ContentType ?? "application/octet-stream");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/prosjekt/{id:int}/etterkalkyle/pdf", async (int id, HttpContext context, EtterkalkylePdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Etterkalkyle-P{id}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/lager/eksport/beholdning.csv", async (TilleggsmodulService moduler, LagerRapportService rapport) =>
{
    if (!await moduler.HarAsync(TilleggsModuler.Lager))
    {
        return Results.NotFound();
    }

    return Results.File(await rapport.BeholdningCsvAsync(), "text/csv; charset=utf-8", $"Lagerbeholdning-{DateTime.Today:yyyy-MM-dd}.csv");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/lager/eksport/bevegelser.csv", async (DateTime? fra, DateTime? til, TilleggsmodulService moduler, LagerRapportService rapport) =>
{
    if (!await moduler.HarAsync(TilleggsModuler.Lager))
    {
        return Results.NotFound();
    }

    var start = fra ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    var slutt = til ?? DateTime.Today;
    return Results.File(await rapport.BevegelserCsvAsync(start, slutt), "text/csv; charset=utf-8", $"Lagerbevegelser-{start:yyyy-MM-dd}-{slutt:yyyy-MM-dd}.csv");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

app.MapGet("/ce/{id:int}/pdf", async (int id, HttpContext context, ApplicationDbContext db, CeGodkjenningPdfService service) =>
{
    var pdf = await service.GenerateAsync(id, $"{context.Request.Scheme}://{context.Request.Host}");
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var nummer = await db.CeGodkjenninger.Where(c => c.Id == id).Select(c => c.Sertifiseringsnummer).FirstOrDefaultAsync();
    var filnavn = $"CE-sertifikat-{string.Concat((nummer ?? id.ToString()).Select(t => Path.GetInvalidFileNameChars().Contains(t) ? '-' : t))}.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// CE-merket: utskrift av det runde merket med QR, og QR-bildet. QR-en peker
// på den åpne statussiden /ce/m/{kode} (se CeMerkeSide).
static async Task<CeGodkjenning?> CeMedMerkeAsync(ApplicationDbContext db, int id)
{
    var ce = await db.CeGodkjenninger.FirstOrDefaultAsync(c => c.Id == id);
    if (ce is { MerkeToken: null })
    {
        ce.MerkeToken = CeGodkjenningFabrikk.NyttMerkeToken();
        await db.SaveChangesAsync();
    }

    return ce;
}

app.MapGet("/ce/{id:int}/merke", async (int id, ApplicationDbContext db) =>
{
    var ce = await CeMedMerkeAsync(db, id);
    return ce is null ? Results.NotFound() : Results.Content(CeMerkeSide.Utskrift(ce, $"/ce/{id}/merke.png"), "text/html; charset=utf-8");
}).RequireAuthorization();

app.MapGet("/ce/{id:int}/merke.png", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    var ce = await CeMedMerkeAsync(db, id);
    return ce is null
        ? Results.NotFound()
        : Results.File(QrCodeService.GeneratePng(CeMerkeSide.Url($"{context.Request.Scheme}://{context.Request.Host}", ce.MerkeToken!)), "image/png");
}).RequireAuthorization();

// Statussiden man kommer til når CE-merket på døra skannes. Åpen uten
// innlogging: koden i lenken er tilgangen, og organisasjonen finnes fra vertsnavnet.
app.MapGet("/ce/m/{token}", async (string token, ApplicationDbContext db, ITenantContext tenantContext) =>
{
    var org = tenantContext.Current is { } t ? t.PortalVisningsnavn ?? t.Navn : "Full Kontroll";
    var ce = string.IsNullOrWhiteSpace(token) ? null : await db.CeGodkjenninger.AsNoTracking().FirstOrDefaultAsync(c => c.MerkeToken == token);
    if (ce is null)
    {
        return Results.Content(CeMerkeSide.Melding(org, "Fant ikke CE-merket", "Koden er ugyldig. Ta kontakt med firmaet som har ansvar for døra."), "text/html; charset=utf-8");
    }

    var historikk = await db.CeGodkjenninger.AsNoTracking().Where(c => c.DorId == ce.DorId).ToListAsync();
    return Results.Content(CeMerkeSide.Status(org, ce, historikk), "text/html; charset=utf-8");
}).AllowAnonymous().RequireRateLimiting("login");

// "Last ned PDF-er" for valgte rader på /ce-godkjenninger: én PDF per
// CE-godkjenning, samlet i en zip-fil (navngitt etter sertifikatnummeret).
app.MapGet("/ce/pdf-samlet", async (string? ider, HttpContext context, ApplicationDbContext db, CeGodkjenningPdfService service) =>
{
    var idListe = (ider ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(s => int.TryParse(s, out var n) ? n : 0)
        .Where(n => n > 0)
        .Distinct()
        .Take(200)
        .ToList();
    if (idListe.Count == 0)
    {
        return Results.BadRequest();
    }

    var numre = await db.CeGodkjenninger
        .Where(c => idListe.Contains(c.Id))
        .ToDictionaryAsync(c => c.Id, c => c.Sertifiseringsnummer);

    using var minne = new MemoryStream();
    using (var zip = new System.IO.Compression.ZipArchive(minne, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    {
        var brukteNavn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in idListe.Where(numre.ContainsKey))
        {
            var pdf = await service.GenerateAsync(id, $"{context.Request.Scheme}://{context.Request.Host}");
            if (pdf is null)
            {
                continue;
            }

            var navn = string.Concat(numre[id].Select(t => Path.GetInvalidFileNameChars().Contains(t) ? '-' : t));
            if (string.IsNullOrWhiteSpace(navn) || !brukteNavn.Add(navn))
            {
                navn = $"{navn}-{id}";
                brukteNavn.Add(navn);
            }

            var oppforing = zip.CreateEntry($"CE-{navn}.pdf", System.IO.Compression.CompressionLevel.Fastest);
            await using var strom = oppforing.Open();
            await strom.WriteAsync(pdf);
        }
    }

    return Results.File(minne.ToArray(), "application/zip", $"CE-godkjenninger-{DateTime.Today:yyyy-MM-dd}.zip");
}).RequireAuthorization();

app.MapGet("/cegodkjenningmedia/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var media = await db.CeGodkjenningMedia.FindAsync(id);
    return media is null
        ? Results.NotFound()
        : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), enableRangeProcessing: true);
}).RequireAuthorization();

app.MapGet("/komponenttype/{id:int}/ce-dokument", async (int id, ApplicationDbContext db) =>
{
    var type = await db.ComponentTypes.FindAsync(id);
    return type?.CeDokumentData is null
        ? Results.NotFound()
        : Results.File(type.CeDokumentData, FilSikkerhet.TryggContentType(type.CeDokumentContentType ?? "application/pdf"), type.CeDokumentFilnavn);
}).RequireAuthorization();

app.MapGet("/befaring/{id:int}/pdf", async (int id, HttpContext context, BefaringPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Befaring-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/befaringpdf/{id:int}", async (int id, bool? visning, ApplicationDbContext db) =>
{
    var pdf = await db.BefaringPdfer.FindAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    // Uten filnavn åpnes PDF-en i nettleseren i stedet for å lastes ned.
    return visning == true
        ? Results.File(pdf.Data, "application/pdf")
        : Results.File(pdf.Data, "application/pdf", pdf.Navn);
}).RequireAuthorization();

app.MapGet("/lasutskifting/{id:int}/pdf", async (int id, HttpContext context, LasUtskiftingPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Utskiftning-av-las-{id}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// Plukkliste for arbeidsordren (Dørbeslag → Skriv ut).
app.MapGet("/arbeidsordre/{id:int}/plukkliste/pdf", async (int id, HttpContext context, ArbeidsordrePlukklistePdf service) =>
{
    var pdf = await service.GenerateAsync(id, $"{context.Request.Scheme}://{context.Request.Host}");
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Plukkliste-{id}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/arbeidsordre/{id:int}/sjekkliste/pdf", async (int id, HttpContext context, SjekklistePdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Sjekkliste-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/sjekklistepdf/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var pdf = await db.SjekklistePdfer.FindAsync(id);
    return pdf is null
        ? Results.NotFound()
        : Results.File(pdf.Data, "application/pdf", pdf.Navn);
}).RequireAuthorization();

// Eksempel på ordrebekreftelse med malen slik den er lagret (Oppsett og maler → Ordrebekreftelse).
app.MapGet("/ordrebekreftelse-mal/eksempel", async (HttpContext context, OrdrebekreftelsePdfService ob) =>
    Results.File(await ob.LagEksempelAsync(context.Request.Query["privat"] == "1"), "application/pdf"))
    .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles = "Admin" });

// Bilde av en tilbudsforside med organisasjonens logo og valgt farge (Maler → Tilbudsforsider).
var forsideKo = new SemaphoreSlim(2);
app.MapGet("/maler/tilbudsforside/{id}", async (string id, HttpContext context, ITenantContext tenant, PdfLogo logo) =>
{
    if (TilbudForsider.Finn(id) is not { } mal)
    {
        return Results.NotFound();
    }
    var q = context.Request.Query;
    var valgt = "#" + q["farge"];
    var egen = ForsideFarger.ErFarge(valgt);
    var felt = q["felt"].ToString();
    if (ForsideFarger.ErFarge("#" + felt))
    {
        felt = "#" + felt;
    }
    var farger = ForsideFarger.Lag(egen ? valgt : OrganisasjonTema.FraId(tenant.Current?.Tema).Primaer, felt);
    var org = RapportProfil.Fra(tenant.Current, egen ? farger.Tekst : null);
    await forsideKo.WaitAsync(context.RequestAborted);
    try
    {
        var dpi = q["stor"] == "1" ? 144 : 72;
        var bilde = await Task.Run(() => q["dok"].ToString() switch
        {
            "fdv" => TilbudForsider.EksempelFdv(mal, farger, org, logo, q["bilde"] == "1", dpi),
            "servicerapport" => TilbudForsider.EksempelServicerapport(mal, farger, org, logo, q["bilde"] == "1", dpi),
            _ => TilbudForsider.Eksempel(mal, farger, org, logo, q["bilde"] == "1", dpi)
        });
        context.Response.Headers.CacheControl = "private, max-age=300";
        return Results.File(bilde, "image/jpeg");
    }
    finally
    {
        forsideKo.Release();
    }
}).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles = "Admin" });

app.MapGet("/lagretpdf/{id:int}", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    var pdf = await db.LagredePdfer.FindAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    // ?vis=1 viser PDF-en i nettleseren (forhåndsvisning), ellers lastes den ned med filnavnet.
    return context.Request.Query["vis"] == "1"
        ? Results.File(pdf.Data, "application/pdf")
        : Results.File(pdf.Data, "application/pdf", pdf.Navn);
}).RequireAuthorization();

// Førstesiden av en lagret PDF som et lite bilde. En lagret PDF endres aldri, så bildet kan ligge i nettleseren.
app.MapGet("/lagretpdf/{id:int}/forside", async (int id, HttpContext context, ApplicationDbContext db) =>
{
    if (await db.LagredePdfer.AsNoTracking().Where(p => p.Id == id).Select(p => p.Data).FirstOrDefaultAsync() is not { Length: > 0 } pdf)
    {
        return Results.NotFound();
    }
    try
    {
        using var bilde = PDFtoImage.Conversion.ToImage(pdf, page: 0, options: new PDFtoImage.RenderOptions(Dpi: 55));
        using var data = bilde.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 82);
        context.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.File(data.ToArray(), "image/jpeg");
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        return Results.NotFound();
    }
}).RequireAuthorization();

app.MapGet("/servicerunde/{id:int}/pdf", async (int id, HttpContext context, ServicerapportPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Servicerapport-{id}.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/plantegning/{id:int}/utstyr/pdf", async (int id, HttpContext context, PlanUtstyrPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Utstyr-og-kabeltrekk-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/koblingsskjema/{id:int}/pdf", async (int id, HttpContext context, KoblingsSkjemaPdfService service) =>
{
    var pdf = await service.GenerateAsync(id);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Koblingsskjema-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

// Lagerlisten med antall, nettopris og sum per lager. ider = bare disse varene (søk eller filter på Lager-siden).
app.MapGet("/lager/liste/pdf", async (int? lager, int? bilde, string? ider, HttpContext context, LagerlistePdfService service) =>
{
    var bare = ider?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out var id) ? id : 0).ToHashSet();
    var pdf = await service.GenerateAsync(bilde != 0, lager, bare);
    if (pdf is null)
    {
        return Results.Text("Ingen varer på lager i dette utvalget.", "text/plain; charset=utf-8");
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Lagerliste-{DateTime.Now:yyyy-MM-dd}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

// Lagerlisten som Excel-fil med filter på leverandør, lager osv.
app.MapGet("/lager/liste/excel", async (int? lager, string? ider, LagerlistePdfService service) =>
{
    var bare = ider?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, out var id) ? id : 0).ToHashSet();
    return await service.ExcelAsync(lager, bare) is { } fil
        ? Results.File(fil, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Lagerliste {DateTime.Now:dd.MM.yyyy}.xlsx")
        : Results.Text("Ingen varer på lager i dette utvalget.", "text/plain; charset=utf-8");
}).RequireAuthorization(p => p.RequireRole("Admin", "Prosjektleder"));

// Etiketter for valgte varer i komponentregisteret (som "Lag etikett" i Tripletex).
app.MapGet("/komponenter/etiketter/pdf", async (HttpContext context, EtikettPdfService service) =>
{
    var q = context.Request.Query;
    var ider = q["ider"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(s => int.TryParse(s, out var id) ? id : 0).Where(id => id > 0).Take(1000).ToList();
    if (ider.Count == 0)
    {
        return Results.BadRequest();
    }

    bool Flagg(string navn, bool standard) => q.ContainsKey(navn) ? q[navn] == "1" : standard;
    var valg = new EtikettPdfService.Valg
    {
        Format = q["format"].ToString(),
        Navn = Flagg("navn", true),
        Produktkode = Flagg("kode", true),
        Leverandor = Flagg("lev", false),
        PrisInklMva = Flagg("inkl", false),
        PrisEksMva = Flagg("eks", false),
        Strekkode = Flagg("strek", true),
        AntallPerVare = int.TryParse(q["antall"], out var antall) ? antall : 1,
        Start = int.TryParse(q["start"], out var start) ? start : 1
    };

    var pdf = await service.GenerateAsync(ider, valg);
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName($"Etiketter-{DateTime.Now:yyyy-MM-dd}.pdf");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization(new AuthorizeAttribute { Roles = "Admin,Prosjektleder" });

// Ressursplan som Excel, i samme oppsett som regnearket.
app.MapGet("/ressursplan/excel", async (int? uker, HttpContext context, UkeplanService service) =>
{
    var antall = Math.Clamp(uker ?? 18, 4, 60);
    var fil = await service.ExcelAsync(antall);
    var disposisjon = new ContentDispositionHeaderValue("attachment");
    disposisjon.SetHttpFileName($"Ressursplan-{DateTime.Now:yyyy-MM-dd}.xlsx");
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(fil, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
}).RequireAuthorization(new AuthorizeAttribute { Roles = "Admin,Prosjektleder" });

app.MapGet("/plantegning/{id:int}/pdf", async (int id, HttpContext context, PlantegningDorPdfService service) =>
{
    var pdf = await service.GenerateAsync(id, PlanUtskriftValg.FraQuery(context.Request.Query));
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Dorplantegning-{id}-itlock-AS.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/dormedia/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var media = await db.DorMedia.FindAsync(id);
    return media is null ? Results.NotFound() : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), media.Filnavn);
}).RequireAuthorization();

app.MapGet("/servicerundemedia/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var media = await db.ServicerundeMedia.FindAsync(id);
    return media is null ? Results.NotFound() : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), media.Filnavn);
}).RequireAuthorization();

app.MapGet("/arbeidsordremedia/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var media = await db.ArbeidsordreMedia.FindAsync(id);
    return media is null ? Results.NotFound() : Results.File(media.Data, FilSikkerhet.TryggContentType(media.ContentType), media.Filnavn);
}).RequireAuthorization();

app.MapGet("/kunngjoringbilde/{id:int}", async (int id, int? w, ApplicationDbContext db) =>
{
    var kunngjoring = await db.Kunngjoringer.FindAsync(id);
    if (kunngjoring?.BildeData is null)
    {
        return Results.NotFound();
    }

    // ?w=... gir en forminsket WebP (riktig rotert) til feeden og bildefanen,
    // så et mobilbilde på flere MB ikke lastes ned i full størrelse.
    if (w is int maks && BildeMiniatyr.Lag(kunngjoring.BildeData, Math.Clamp(maks, 64, 2000)) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }

    return Results.File(kunngjoring.BildeData, FilSikkerhet.TryggContentType(kunngjoring.BildeContentType ?? "application/octet-stream"), kunngjoring.BildeFilnavn);
}).RequireAuthorization();

app.MapGet("/fellesskapbilde/{id:int}", async (int id, int? w, ApplicationDbContext db) =>
{
    var fellesskap = await db.Fellesskap.FindAsync(id);
    if (fellesskap?.OmslagData is null)
    {
        return Results.NotFound();
    }

    if (w is int maks && BildeMiniatyr.Lag(fellesskap.OmslagData, Math.Clamp(maks, 64, 2000)) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }

    return Results.File(fellesskap.OmslagData, FilSikkerhet.TryggContentType(fellesskap.OmslagContentType ?? "application/octet-stream"));
}).RequireAuthorization();

app.MapGet("/leverandorlogo/{id:int}", async (int id, int? w, ApplicationDbContext db) =>
{
    var leverandor = await db.Leverandorer.FindAsync(id);
    if (leverandor?.LogoData is null)
    {
        return Results.NotFound();
    }

    // ?w=... gir et forminsket miniatyrbilde til listene (som kundebildene).
    if (w is int maks && BildeMiniatyr.Lag(leverandor.LogoData, Math.Clamp(maks, 32, 800)) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }

    return Results.File(leverandor.LogoData, FilSikkerhet.TryggContentType(leverandor.LogoContentType ?? "application/octet-stream"), leverandor.LogoFilnavn);
}).RequireAuthorization();

// Logo på en snarvei (forsiden). Egen opplastet logo, ellers den innebygde.
app.MapGet("/snarveilogo/{id:int}", async (int id, int? w, ApplicationDbContext db) =>
{
    var s = await db.Snarveier.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
    if (s is null) return Results.NotFound();
    if (s.LogoData is null)
    {
        return string.IsNullOrWhiteSpace(s.StandardLogo) ? Results.NotFound() : Results.Redirect($"/img/snarveier/{s.StandardLogo}");
    }
    if (w is int maks && BildeMiniatyr.Lag(s.LogoData, Math.Clamp(maks, 32, 400)) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }
    return Results.File(s.LogoData, FilSikkerhet.TryggContentType(s.LogoContentType ?? "image/png"));
}).RequireAuthorization();

// Organisasjonens eget merkevare-bilde (satt av plattformeier på /plattform)
// - vises i sidemenyen, innloggingssiden osv. for akkurat denne organisasjonen.
// Ingen RequireAuthorization: må kunne vises på innloggingssiden før man er
// logget inn. Faller tilbake til 404 (layoutene bruker da sin vanlige
// fk-logo-mark.png) når organisasjonen ikke har satt et eget.
app.MapGet("/organisasjon/logo", (ITenantContext tenantCtx) =>
{
    var tenant = tenantCtx.Current;
    return tenant?.LogoData is null
        ? Results.NotFound()
        : Results.File(tenant.LogoData, FilSikkerhet.TryggContentType(tenant.LogoContentType ?? "image/png"));
});

// Samme som over, men for forhåndsvisning på /plattform - der admin ser på en
// ANNEN organisasjon enn den han selv tilhører, så ITenantContext (som alltid
// peker på organisasjonen til den innloggede forespørselen) duger ikke her.
app.MapGet("/plattform/organisasjon/{id:int}/logo", async (int id, PlatformDbContext platformDb) =>
{
    var tenant = await platformDb.Tenants.FindAsync(id);
    return tenant?.LogoData is null
        ? Results.NotFound()
        : Results.File(tenant.LogoData, FilSikkerhet.TryggContentType(tenant.LogoContentType ?? "image/png"));
}).RequireAuthorization("Plattform");

// PDF-ene fra adminportalen (bare plattformadmin).
app.MapGet("/plattform/organisasjoner/{id:int}/tilbud.pdf", async (int id, PlattformPdfService pdf) =>
    await pdf.TilbudAsync(id) is { } fil ? Results.File(fil, "application/pdf", $"tilbud-full-kontroll-{id}.pdf") : Results.NotFound())
    .RequireAuthorization("Plattform");
app.MapGet("/plattform/prisliste.pdf", async (bool? vis, PlattformPdfService pdf) =>
    Results.File(await pdf.PrislisteAsync(), "application/pdf", vis == true ? null : "prisliste-full-kontroll.pdf")).RequireAuthorization("Plattform");
app.MapGet("/plattform/vilkar.pdf", async (bool? vis, PlattformPdfService pdf) =>
    Results.File(await pdf.VilkarAsync(), "application/pdf", vis == true ? null : "vilkar-full-kontroll.pdf")).RequireAuthorization("Plattform");
// Neste faktura før den er lagret, vist i forhåndsvisningen.
app.MapGet("/plattform/organisasjoner/{id:int}/neste-faktura.pdf", async (int id, PlattformPdfService pdf) =>
    await pdf.NesteFakturaAsync(id) is { } fil ? Results.File(fil, "application/pdf") : Results.NotFound())
    .RequireAuthorization("Plattform");
// ?vis=1 viser PDF-en i nettleseren (forhåndsvisning) i stedet for å laste den ned.
app.MapGet("/plattform/faktura/{id:int}.pdf", async (int id, bool? vis, PlattformPdfService pdf) =>
    await pdf.FakturaAsync(id) is { } fil
        ? vis == true ? Results.File(fil, "application/pdf") : Results.File(fil, "application/pdf", $"fakturagrunnlag-{id}.pdf")
        : Results.NotFound())
    .RequireAuthorization("Plattform");

// Last ned en backup som vanlig SQLite-fil (dekryptert og pakket ut). Bare
// plattformadmin. Filen åpnes med f.eks. DB Browser for SQLite.
app.MapGet("/plattform/backup/{id:int}/last-ned", async (int id, HttpContext http, PlatformDbContext platformDb, OrganisasjonBackupService backupSvc) =>
{
    var backup = await platformDb.TenantBackuper.FirstOrDefaultAsync(b => b.Id == id);
    if (backup is null || backup.Feil is not null)
    {
        return Results.NotFound();
    }

    var fil = await backupSvc.HentDatabaseAsync(backup, http.RequestAborted);
    http.Response.OnCompleted(() =>
    {
        try { Directory.Delete(Path.GetDirectoryName(fil)!, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    });
    var navn = $"{OrganisasjonOppsett.Slug(backup.Navn ?? "plattform")}-{backup.Tidspunkt:yyyy-MM-dd_HHmm}.db";
    platformDb.TenantHendelser.Add(new TenantHendelse { TenantId = backup.TenantId ?? 0, Tekst = $"Backup {backup.Tidspunkt:dd.MM.yyyy HH:mm} lastet ned", Ikon = "download", Av = http.User.Identity?.Name });
    if (backup.TenantId is not null)
    {
        await platformDb.SaveChangesAsync();
    }
    else
    {
        platformDb.ChangeTracker.Clear();
    }

    return Results.File(File.OpenRead(fil), "application/vnd.sqlite3", navn);
}).RequireAuthorization("Plattform");

app.MapGet("/kundebilde/{id:int}", async (int id, int? w, ApplicationDbContext db) =>
{
    var kunde = await db.Kunder.FindAsync(id);
    if (kunde is not null)
    {
        await db.LastBildeAsync(kunde);
    }

    if (kunde?.BildeData is null)
    {
        return Results.NotFound();
    }

    // ?w=... gir et lite miniatyrbilde til liste- og sidepanelvisningen.
    if (w is int maks && BildeMiniatyr.Lag(kunde.BildeData, Math.Clamp(maks, 32, 800)) is { } miniatyr)
    {
        return Results.File(miniatyr.Data, miniatyr.ContentType);
    }

    return Results.File(kunde.BildeData, FilSikkerhet.TryggContentType(kunde.BildeContentType ?? "application/octet-stream"), kunde.BildeFilnavn);
}).RequireAuthorization();

app.MapGet("/kundedokument/{id:int}", async (int id, ApplicationDbContext db) =>
{
    var dokument = await db.KundeDokumenter.FindAsync(id);
    return dokument is null
        ? Results.NotFound()
        : Results.File(dokument.Data, FilSikkerhet.TryggContentType(dokument.ContentType), dokument.Filnavn);
}).RequireAuthorization();

app.MapGet("/arbeidsordre/{id:int}/rapport/pdf", async (int id, string? sjekkliste, string? bilder, HttpContext context, ArbeidsordrePdfService service) =>
{
    var pdf = await service.GenerateAsync(id, sjekkliste != "0", bilder != "0");
    if (pdf is null)
    {
        return Results.NotFound();
    }

    var filnavn = $"Arbeidsrapport-{id}.pdf";
    var disposisjon = new ContentDispositionHeaderValue("inline");
    disposisjon.SetHttpFileName(filnavn);
    context.Response.Headers["Content-Disposition"] = disposisjon.ToString();
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapGet("/timeoversikt/eksport-csv", async (DateTime fra, DateTime til, int? montorId, TimeoversiktService service) =>
{
    var registreringer = await service.HentRegistreringerAsync(fra, til, montorId, kunGodkjent: true);
    var csv = service.GenererCsv(registreringer);
    var filnavn = $"timeoversikt-{fra:yyyy-MM-dd}-{til:yyyy-MM-dd}.csv";
    return Results.File(csv, "text/csv", filnavn);
}).RequireAuthorization();

app.MapGet("/timeoversikt/eksport-pdf", async (DateTime fra, DateTime til, int? montorId, ApplicationDbContext db, TimeoversiktService service) =>
{
    var registreringer = await service.HentRegistreringerAsync(fra, til, montorId, kunGodkjent: true);
    var montorNavn = montorId.HasValue
        ? (await db.Brukere.FindAsync(montorId.Value))?.Navn
        : null;
    var fravar = await service.HentFravarAsync(fra, til, montorId);
    var venterTimer = await service.HentVenterTimerAsync(fra, til, montorId);
    var pdf = service.GenererPdf(registreringer, fravar, venterTimer, fra, til, montorNavn);
    return Results.File(pdf, "application/pdf");
}).RequireAuthorization();

app.MapPost("/api/webhooks/resend-inbound", async (HttpContext http, ApplicationDbContext standardDb, PlatformDbContext platformDb, IConfiguration config, ILogger<Program> logger, ResendReceivingClient receivingClient) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();

    var hemmelighet = config["Resend:InboundWebhookSecret"];
    if (string.IsNullOrWhiteSpace(hemmelighet) || !ResendWebhookVerifier.ErGyldig(http.Request.Headers, body, hemmelighet))
    {
        logger.LogWarning("Avviste innkommende Resend-webhook: ugyldig eller manglende signatur.");
        return Results.Unauthorized();
    }

    var tolket = ResendInboundParser.Tolk(body);
    logger.LogInformation("Innkommende e-post mottatt til {Mottakere}", string.Join(", ", ResendInboundParser.HentMottakere(body)));
    var innhold = tolket.Innhold;
    string? innholdHtml = null;
    var vedlegg = new List<ResendReceivingClient.VedleggData>();

    if (!string.IsNullOrEmpty(tolket.EmailId))
    {
        var fullInnhold = await receivingClient.HentFullInnholdAsync(tolket.EmailId);
        if (fullInnhold is not null)
        {
            if (!string.IsNullOrWhiteSpace(fullInnhold.Tekst))
            {
                innhold = fullInnhold.Tekst;
            }
            innholdHtml = fullInnhold.Html;
            vedlegg = fullInnhold.Vedlegg;
        }
    }

    innholdHtml ??= ResendInboundParser.HentHtml(body);

    // Svar på et tilbud i Elektro: adressen sier hvilket, og svaret legges i samtalen. Egen
    // tjenesteramme, fordi databasen i denne forespørselen alt er åpnet for standard-organisasjonen.
    var elektroNokkel = PortalItlock.Web.Services.ElektroEpost.FinnNokkel(ResendInboundParser.HentMottakere(body));
    if (elektroNokkel is not null && !PortalItlock.Web.Services.ForesporselInn.ErAutosvar(tolket.Emne, body))
    {
        await using var ramme = http.RequestServices.CreateAsyncScope();
        var fra = PortalItlock.Web.Services.ForesporselInn.TolkAvsender(tolket.FraEpost);
        if (await ElektroLenkeAsync(http, elektroNokkel, ramme.ServiceProvider) is { } x
            && await x.Tjeneste.EpostSvarAsync(x.Token, tolket.EmailId, tolket.FraNavn ?? fra?.Navn, fra?.Epost ?? tolket.FraEpost, PortalItlock.Web.Services.ElektroEpost.Rens(innhold, innholdHtml),
                vedlegg.Where(v => !v.ErInline).Select(v => new ElektroService.Vedlegg(v.Filnavn, v.ContentType, v.Data)).ToList(), $"{http.Request.Scheme}://{http.Request.Host}"))
        {
            return Results.Ok();
        }
    }

    // Ordrebekreftelse til innkjøpsadressen: blir en bestilling under Innkjøp. Uten PDF, eller uten
    // lagermodulen, havner e-posten i Meldinger hos samme organisasjon.
    if (InnkjopBilagService.FinnNavn(ResendInboundParser.HentMottakere(body)) is { } innkjopNavn && !PortalItlock.Web.Services.ForesporselInn.ErAutosvar(tolket.Emne, body))
    {
        var innkjopOrg = await platformDb.TenantInnstillinger.AsNoTracking().Where(i => i.EpostNavn != null && i.EpostNavn.ToLower() == innkjopNavn)
            .Join(platformDb.Tenants.Where(t => t.Status == TenantStatus.Aktiv), i => i.TenantId, t => t.Id, (i, t) => t).FirstOrDefaultAsync();
        if (innkjopOrg is not null && await platformDb.TenantModuler.AnyAsync(m => m.TenantId == innkjopOrg.Id && m.Modul == TilleggsModuler.Lager && m.Aktiv))
        {
            await using var ramme = http.RequestServices.CreateAsyncScope();
            ramme.ServiceProvider.GetRequiredService<ITenantContext>().Bruk(innkjopOrg);
            var fra = PortalItlock.Web.Services.ForesporselInn.TolkAvsender(tolket.FraEpost);
            if (await ramme.ServiceProvider.GetRequiredService<InnkjopBilagService>().TaImotAsync(tolket.EmailId, fra?.Epost ?? tolket.FraEpost, tolket.FraNavn ?? fra?.Navn, vedlegg.Select(v => (v.Filnavn, v.Data))))
            {
                return Results.Ok();
            }
        }
    }

    // Svar på et tilbud i Lås og beslag: adressen sier hvilket. Svaret legges i Forespørsler.
    var lasNokkel = PortalItlock.Web.Services.ElektroEpost.FinnLasNokkel(ResendInboundParser.HentMottakere(body));

    // Hvilken organisasjon? Adressen den ble sendt til (navn@full-kontroll.no)
    // avgjør, uansett store og små bokstaver. E-post til full-kontroll.no som
    // ikke passer en aktiv organisasjon, leveres ikke til noen, så ingen ser
    // e-post som var ment for en annen. Bare e-post til den gamle adressen
    // (fullkontroll.itlock.no) går til standard-organisasjonen, som før.
    ApplicationDbContext db = standardDb;
    ApplicationDbContext? egenDb = null;
    var domene = "@" + PortalItlock.Web.Services.OrganisasjonOppsett.EpostDomene;
    var navn = ResendInboundParser.HentMottakere(body)
        .Where(a => a.EndsWith(domene, StringComparison.OrdinalIgnoreCase))
        .Select(a => InnkjopBilagService.UtenPrefiks(a[..^domene.Length].Trim().ToLowerInvariant()))
        .Distinct()
        .ToList();
    if (navn.Count > 0)
    {
        var treff = await platformDb.TenantInnstillinger.AsNoTracking()
            .Where(i => i.EpostNavn != null && navn.Contains(i.EpostNavn.ToLower()))
            .Join(platformDb.Tenants.Where(t => t.Status == TenantStatus.Aktiv), i => i.TenantId, t => t.Id, (i, t) => t)
            .FirstOrDefaultAsync();
        // Tilbudet i Elektro er borte eller trukket tilbake: e-posten legges i Forespørsler hos samme organisasjon.
        if (treff is null && ElektroService.LesNokkel(elektroNokkel ?? lasNokkel) is { } nokkel)
        {
            treff = await platformDb.Tenants.FirstOrDefaultAsync(t => t.Id == nokkel.TenantId && t.Status == TenantStatus.Aktiv);
        }
        if (treff is null)
        {
            logger.LogWarning("Innkommende e-post til {Adresser} passer ingen aktiv organisasjon og er ikke levert", string.Join(", ", navn.Select(n => n + domene)));
            return Results.Ok();
        }

        if (!treff.ErStandard)
        {
            egenDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(treff.ConnectionString).Options);
            db = egenDb;
        }
    }

    // Fraværsmeldinger og andre automatiske svar blir ikke forespørsler.
    if (PortalItlock.Web.Services.ForesporselInn.ErAutosvar(tolket.Emne, body))
    {
        logger.LogInformation("Innkommende e-post til {Mottakere} er et automatisk svar og er ikke lagret", string.Join(", ", ResendInboundParser.HentMottakere(body)));
        if (egenDb is not null)
        {
            await egenDb.DisposeAsync();
        }
        return Results.Ok();
    }

    // Videresendt fra en vanlig innboks: den opprinnelige avsenderen blir avsender,
    // og den som videresendte lagres for seg. Kunden finnes fra avsenderens adresse.
    var fraEpost = tolket.FraEpost;
    var fraNavn = tolket.FraNavn;
    var emne = tolket.Emne;
    string? videresendtAv = null;
    var videresender = PortalItlock.Web.Services.ForesporselInn.TolkAvsender(tolket.FraEpost);
    // Et svar til tilbudsadressen er fra kunden selv, selv om e-posten vår er sitert under.
    var opprinnelig = lasNokkel is not null ? null : PortalItlock.Web.Services.ForesporselInn.FinnOpprinneligAvsender(tolket.Emne, innhold, videresender?.Epost);
    if (opprinnelig is not null)
    {
        videresendtAv = string.IsNullOrWhiteSpace(tolket.FraNavn) ? (videresender?.Epost ?? tolket.FraEpost) : tolket.FraNavn;
        fraEpost = opprinnelig.Epost;
        fraNavn = opprinnelig.Navn;
        emne = PortalItlock.Web.Services.ForesporselInn.RensEmne(tolket.Emne);
    }

    var foresporsel = new PortalItlock.Web.Models.Foresporsel
    {
        FraEpost = fraEpost,
        FraNavn = fraNavn,
        Emne = emne,
        Innhold = innhold,
        InnholdHtml = innholdHtml,
        RawJson = body,
        VideresendtAv = videresendtAv,
        KundeId = await PortalItlock.Web.Services.ForesporselInn.FinnKundeAsync(db, fraEpost)
    };
    if (ElektroService.LesNokkel(lasNokkel) is { } svarPa)
    {
        foresporsel.FraEpost = videresender?.Epost ?? fraEpost;
        foresporsel.FraNavn ??= videresender?.Navn;
        await TilbudSendService.KnyttAsync(db, foresporsel, svarPa.Token);
    }
    db.Foresporsler.Add(foresporsel);

    foreach (var v in vedlegg)
    {
        foresporsel.Media.Add(new PortalItlock.Web.Models.ForesporselMedia
        {
            Filnavn = v.Filnavn,
            ContentType = v.ContentType,
            Data = v.Data,
            ContentId = v.ContentId,
            ErInline = v.ErInline
        });
    }

    await db.SaveChangesAsync();
    logger.LogInformation("Innkommende e-post til {Mottakere} lagret som forespørsel {Id} hos {Organisasjon}", string.Join(", ", ResendInboundParser.HentMottakere(body)), foresporsel.Id, egenDb is null ? "standard-organisasjonen" : "organisasjonen med adressen");
    if (egenDb is not null)
    {
        await egenDb.DisposeAsync();
    }

    return Results.Ok();
}).AllowAnonymous();

// Nettskjema for kunder (Forespørsler → Nettskjema). Åpent for alle, kan legges inn
// på organisasjonens egen nettside i en iframe. Innsendt skjema blir en forespørsel.
static void TillatInnbygging(HttpContext http)
{
    http.Response.Headers.Remove("X-Frame-Options");
    http.Response.Headers["Content-Security-Policy"] = "frame-ancestors *";
}

// Webhooks fra Tripletex (se TripletexKundeSynkBackgroundService). Hemmeligheten
// i headeren er unik per organisasjon og satt da abonnementet ble opprettet.
// Svarer raskt med 200; selve synken tas av bakgrunnsjobben.
// ---------- PowerOffice Go: tilkobling (onboarding) ----------
// 1. Administratoren trykker «Koble til PowerOffice Go» (/poweroffice). Vi ber
//    PowerOffice om en midlertidig adresse og sender brukeren dit.
// 2. Brukeren logger inn hos PowerOffice og godkjenner. PowerOffice sender
//    brukeren tilbake til /poweroffice/tilkoblet med et engangstoken.
// 3. Tokenet byttes i klientnøkkelen, som lagres kryptert på organisasjonen.
// En tilfeldig verdi i en informasjonskapsel binder svaret til den som startet,
// så ingen kan koble en organisasjon til et annet firma med en lenke.
const string PoTilkoblingCookie = "fk_po_tilkobling";

app.MapGet("/poweroffice/koble-til", async (HttpContext http, ITenantContext tenantCtx, PlatformDbContext platformDb,
    PowerOfficeNokkelOppslag poOppslag, PlattformOppsettService oppsett, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) =>
{
    if (tenantCtx.Current is not { } tenant || !int.TryParse(http.User.FindFirst("BrukerId")?.Value, out var brukerId))
    {
        return Results.Redirect("/login");
    }
    var inn = await platformDb.TenantInnstillinger.AsNoTracking().FirstOrDefaultAsync(i => i.TenantId == tenant.Id);
    if (inn?.Okonomisystem != OkonomisystemType.PowerOffice)
    {
        return Results.Redirect("/poweroffice?status=ikke-valgt");
    }
    var nokler = poOppslag.Plattform(inn.PowerOfficeBrukTest);
    if (nokler is null)
    {
        return Results.Redirect("/poweroffice?status=mangler-nokler");
    }

    var verdi = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
    Microsoft.Extensions.Caching.Memory.CacheExtensions.Set(cache, $"po-tilkobling:{verdi}", (tenant.Id, brukerId, inn.PowerOfficeBrukTest), TimeSpan.FromMinutes(30));
    http.Response.Cookies.Append(PoTilkoblingCookie, verdi, new CookieOptions
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax,
        MaxAge = TimeSpan.FromMinutes(30),
        Path = "/poweroffice"
    });

    var tilbake = PowerOfficeService.TilbakeAdresse((await oppsett.HentAsync()).PortalAdresse);
    var start = await poOppslag.Lag(nokler).StartTilkoblingAsync(tilbake, tenant.OrgNr);
    if (start.Adresse is null)
    {
        app.Logger.LogWarning("PowerOffice-tilkobling kunne ikke startes for {Organisasjon}: {Feil}", tenant.Navn, start.Feil);
        return Results.Redirect("/poweroffice?status=feil-start");
    }
    return Results.Redirect(start.Adresse);
}).RequireAuthorization(p => p.RequireRole("Admin"));

app.MapGet("/poweroffice/tilkoblet", async (HttpContext http, ITenantContext tenantCtx, PlatformDbContext platformDb,
    PowerOfficeNokkelOppslag poOppslag, HemmelighetService hemmelig, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) =>
{
    var verdi = http.Request.Cookies[PoTilkoblingCookie];
    http.Response.Cookies.Delete(PoTilkoblingCookie, new CookieOptions { Path = "/poweroffice" });
    if (string.IsNullOrEmpty(verdi) || !Microsoft.Extensions.Caching.Memory.CacheExtensions.TryGetValue(cache, $"po-tilkobling:{verdi}", out (int TenantId, int BrukerId, bool Test) start))
    {
        return Results.Redirect("/poweroffice?status=utlopt");
    }
    cache.Remove($"po-tilkobling:{verdi}");
    if (tenantCtx.Current is not { } tenant || tenant.Id != start.TenantId
        || !int.TryParse(http.User.FindFirst("BrukerId")?.Value, out var brukerId) || brukerId != start.BrukerId)
    {
        return Results.Redirect("/poweroffice?status=utlopt");
    }

    // PowerOffice sender status når brukeren ikke fullførte.
    string? Hent(params string[] navn)
    {
        foreach (var n in navn)
        {
            if (http.Request.Query[n].FirstOrDefault() is { Length: > 0 } q) return q;
            if (http.Request.Headers[n].FirstOrDefault() is { Length: > 0 } h) return h;
        }
        return null;
    }
    var status = Hent("status", "Status");
    if (status is { Length: > 0 } && !status.Equals("Success", StringComparison.OrdinalIgnoreCase) && !status.Equals("Ok", StringComparison.OrdinalIgnoreCase))
    {
        var kode = status.ToLowerInvariant() switch
        {
            "canceled" or "cancelled" => "avbrutt",
            "clientnotfound" => "fant-ikke-firma",
            "noclientaccess" => "ingen-tilgang",
            "integrationblocked" => "blokkert",
            _ => "feil"
        };
        return Results.Redirect($"/poweroffice?status={kode}");
    }
    var token = Hent("token", "onboardingToken", "onboarding_token", "OnboardingToken", "temporaryToken");
    if (string.IsNullOrWhiteSpace(token))
    {
        app.Logger.LogWarning("PowerOffice-tilkobling for {Organisasjon}: tilbake uten token. Parametere: {Navn}",
            tenant.Navn, string.Join(", ", http.Request.Query.Keys));
        return Results.Redirect("/poweroffice?status=feil");
    }

    var nokler = poOppslag.Plattform(start.Test);
    if (nokler is null)
    {
        return Results.Redirect("/poweroffice?status=mangler-nokler");
    }
    var (klienter, _, feil) = await poOppslag.Lag(nokler).FullforTilkoblingAsync(token);
    if (feil is not null || klienter.Count == 0)
    {
        app.Logger.LogWarning("PowerOffice-tilkobling for {Organisasjon} feilet: {Feil}", tenant.Navn, feil);
        return Results.Redirect("/poweroffice?status=feil");
    }

    // Valgte brukeren flere firmaer, brukes det med samme org.nr. som organisasjonen.
    var org = new string((tenant.OrgNr ?? "").Where(char.IsDigit).ToArray());
    var klient = klienter.FirstOrDefault(k => org.Length == 9 && new string((k.OrgNr ?? "").Where(char.IsDigit).ToArray()) == org) ?? klienter[0];

    var inn = await platformDb.TenantInnstillinger.FirstOrDefaultAsync(i => i.TenantId == tenant.Id);
    if (inn is null)
    {
        inn = new TenantInnstillinger { TenantId = tenant.Id };
        platformDb.TenantInnstillinger.Add(inn);
    }
    var kryptert = hemmelig.Krypter(klient.KlientNokkel);
    if (start.Test)
    {
        inn.PowerOfficeTestKlientnokkelKryptert = kryptert;
    }
    else
    {
        inn.PowerOfficeKlientnokkelKryptert = kryptert;
    }
    inn.Okonomisystem = OkonomisystemType.PowerOffice;
    inn.PowerOfficeBrukTest = start.Test;
    inn.PowerOfficeFirma = klient.Navn;
    inn.PowerOfficeTestet = DateTime.Now;
    inn.PowerOfficeKunderHentetUtc = null;
    inn.SistEndret = DateTime.Now;
    await platformDb.SaveChangesAsync();
    app.Logger.LogInformation("PowerOffice koblet til for {Organisasjon} ({Miljo}).", tenant.Navn, start.Test ? "test" : "produksjon");
    return Results.Redirect($"/poweroffice?status=ok{(klienter.Count > 1 ? "&flere=1" : "")}");
}).RequireAuthorization(p => p.RequireRole("Admin"));

app.MapPost("/tripletex/webhook/{organisasjonId:int}", async (int organisasjonId, HttpContext http, PlatformDbContext platformDb) =>
{
    var tenant = await platformDb.Tenants.AsNoTracking()
        .FirstOrDefaultAsync(t => t.Id == organisasjonId && t.Status == TenantStatus.Aktiv);
    if (tenant is null)
    {
        return Results.NotFound();
    }

    string? hemmelighet;
    await using (var tenantDb = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options))
    {
        hemmelighet = await tenantDb.TripletexSyncTilstand.AsNoTracking()
            .Where(x => x.Id == 1).Select(x => x.WebhookHemmelighet).FirstOrDefaultAsync();
    }
    var mottatt = http.Request.Headers[PortalItlock.Web.Services.TripletexService.WebhookHeader].ToString();
    if (string.IsNullOrEmpty(hemmelighet)
        || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(mottatt), System.Text.Encoding.UTF8.GetBytes(hemmelighet)))
    {
        return Results.Unauthorized();
    }

    string? hendelse = null;
    try
    {
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(http.Request.Body);
        if (doc.RootElement.TryGetProperty("event", out var e) && e.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            hendelse = e.GetString();
        }
    }
    catch (System.Text.Json.JsonException)
    {
    }

    PortalItlock.Web.Services.TripletexWebhookKo.Meld(organisasjonId, PortalItlock.Web.Services.TripletexWebhookKo.FraHendelse(hendelse));
    return Results.Ok();
}).AllowAnonymous();

app.MapGet("/skjema/{navn}", async (string navn, HttpContext http, PlatformDbContext platformDb) =>
{
    var org = await PortalItlock.Web.Services.Nettskjema.FinnAsync(platformDb, navn);
    if (org is null)
    {
        return Results.NotFound();
    }

    TillatInnbygging(http);
    return Results.Content(PortalItlock.Web.Services.Nettskjema.Side(org.Value.Tenant, org.Value.Innstillinger), "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapPost("/skjema/{navn}", async (string navn, HttpContext http, PlatformDbContext platformDb, ILogger<Program> logger) =>
{
    var org = await PortalItlock.Web.Services.Nettskjema.FinnAsync(platformDb, navn);
    if (org is null)
    {
        return Results.NotFound();
    }

    TillatInnbygging(http);
    var (tenant, innst) = org.Value;
    if (!innst.SkjemaPa || !http.Request.HasFormContentType)
    {
        return Results.Content(PortalItlock.Web.Services.Nettskjema.Side(tenant, innst), "text/html; charset=utf-8");
    }

    var form = await http.Request.ReadFormAsync();
    string F(string felt, int maks) { var v = form[felt].ToString().Trim(); return v.Length > maks ? v[..maks] : v; }
    var utfylt = new PortalItlock.Web.Services.Nettskjema.Utfylt(
        F("navn", 120), F("telefon", 40), F("epost", 160), F("adresse", 200), F("kategori", 60), F("tekst", 4000));

    // Robotfelle: skjult felt som mennesker ikke fyller ut, og et skjema som sendes
    // under to sekunder etter at det ble åpnet. Svarer «takk» uten å lagre.
    var ferdigTakk = "Vi har fått forespørselen din og tar kontakt så snart vi kan.";
    var forFort = long.TryParse(form["t"], out var ticks) && DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc) < TimeSpan.FromSeconds(2);
    if (!string.IsNullOrEmpty(form["nettside"]) || forFort)
    {
        return Results.Content(PortalItlock.Web.Services.Nettskjema.Side(tenant, innst, melding: ferdigTakk), "text/html; charset=utf-8");
    }

    string? feil = null;
    if (utfylt.Navn.Length == 0 || utfylt.Tekst.Length == 0)
    {
        feil = "Fyll inn navn og hva det gjelder.";
    }
    else if (utfylt.Telefon.Length == 0 && utfylt.Epost.Length == 0)
    {
        feil = "Fyll inn telefon eller e-post, så vi kan nå deg.";
    }
    else if (PortalItlock.Web.Services.Nettskjema.ForMange(http.Connection.RemoteIpAddress?.ToString()))
    {
        feil = "Det er sendt mange forespørsler herfra nå. Prøv igjen om litt.";
    }

    var bilder = new List<(string, string, byte[])>();
    if (feil is null && innst.SkjemaBilder)
    {
        foreach (var fil in form.Files.Where(f => f.Name == "bilder" && f.Length > 0).Take(PortalItlock.Web.Services.Nettskjema.MaksBilder))
        {
            if (!PortalItlock.Web.Services.Nettskjema.ErBilde(fil.ContentType) || fil.Length > PortalItlock.Web.Services.Nettskjema.MaksBildeStorrelse)
            {
                feil = "Bare bilder på inntil 8 MB kan legges ved.";
                break;
            }
            using var ms = new MemoryStream();
            await fil.CopyToAsync(ms);
            bilder.Add((Path.GetFileName(fil.FileName), fil.ContentType, ms.ToArray()));
        }
    }

    if (feil is not null)
    {
        return Results.Content(PortalItlock.Web.Services.Nettskjema.Side(tenant, innst, feil: feil, utfylt: utfylt), "text/html; charset=utf-8");
    }

    await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tenant.ConnectionString).Options);
    var id = await PortalItlock.Web.Services.Nettskjema.LagreAsync(db, utfylt, bilder);
    logger.LogInformation("Nettskjema lagret som forespørsel {Id} hos organisasjon {TenantId}", id, tenant.Id);
    return Results.Content(PortalItlock.Web.Services.Nettskjema.Side(tenant, innst, melding: ferdigTakk), "text/html; charset=utf-8");
}).AllowAnonymous().DisableAntiforgery();

app.Run();

// IResult som setter Content-Disposition: inline (med bevart filnavn) i
// stedet for attachment - Results.File(...) sin filnavn-parameter tvinger
// alltid frem nedlasting, se bruk på /prosjektvedlegg/{id}.
// Opplastede/innkommende filer (vedlegg, bilder, dokumenter - inkl.
// e-postvedlegg fra den anonyme Resend-webhooken) lagres med AVSENDERENS
// egen, uvaliderte Content-Type. Uten denne sjekken kunne noen lastet opp
// (eller sendt inn via webhooken) en fil med Content-Type "text/html"
// eller "application/javascript", og fått den sendt tilbake akkurat slik
// til hvem som helst som åpnet vedlegget - som ville kjørt skript i
// mottakerens innloggede sesjon (lagret XSS, funnet i
// sikkerhetsgjennomgangen 2026-10-08). Brukes ved all serving av lagret,
// potensielt brukerkontrollert innhold - server-genererte PDF-er/bilder
// (QuestPDF/SkiaSharp) har alltid en hardkodet, trygg Content-Type og
// trenger ikke denne sjekken.
static class FilSikkerhet
{
    private static readonly string[] TrygeTyper =
    [
        "application/pdf", "application/octet-stream",
        "image/jpeg", "image/png", "image/gif", "image/webp", "image/bmp",
        "video/mp4", "video/quicktime", "video/webm",
        "text/csv", "text/plain"
    ];

    public static string TryggContentType(string? lagretContentType)
    {
        var type = string.IsNullOrWhiteSpace(lagretContentType) ? "application/octet-stream" : lagretContentType.Split(';')[0].Trim();
        return Array.Exists(TrygeTyper, t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase)) ? type : "application/octet-stream";
    }
}

sealed class InlineFileResult(byte[] data, string contentType, string filename) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        var tryggType = FilSikkerhet.TryggContentType(contentType);
        // Falt tilbake til application/octet-stream fordi den lagrede typen
        // ikke er på tillatelseslisten - da skal filen lastes ned, ikke
        // vises inline (som ellers ville kjørt den i nettleseren).
        var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(tryggType == contentType ? "inline" : "attachment");
        disposition.SetHttpFileName(filename);
        httpContext.Response.Headers.ContentDisposition = disposition.ToString();
        httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
        httpContext.Response.ContentType = tryggType;
        httpContext.Response.ContentLength = data.Length;
        return httpContext.Response.Body.WriteAsync(data).AsTask();
    }
}

record ElektroMeldingBody(string? Tekst);
record LasplanGodkjenningBody(string? Navn, string? Firma, string? Signatur, List<string>? Kryss);
record DemoForesporselBody(string? Bedrift, string? Navn, string? Epost, string? Telefon, string? Melding, string? Nettsted);
