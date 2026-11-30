using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// PowerOffice har ingen webhooks, og ber om få kall. Derfor, for hver
// organisasjon som har PowerOffice koblet:
//  - Hver 30. minutt: fakturert-status for ordre og akontoer som er sendt
//    (bare når det finnes noen som venter, ellers ingen kall).
//  - Hver 6. time: kunder som er nye eller endret i PowerOffice siden sist.
public class PowerOfficeSynkBackgroundService(IServiceScopeFactory scopeFactory, ILogger<PowerOfficeSynkBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Tikk = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan KundeHver = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Tikk);
        while (!stoppingToken.IsCancellationRequested)
        {
            await KjorAsync(stoppingToken);
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task KjorAsync(CancellationToken ct)
    {
        List<Tenant> leietakere;
        try
        {
            using var scope = scopeFactory.CreateScope();
            var platformDb = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var ider = await platformDb.TenantInnstillinger.AsNoTracking()
                .Where(i => i.Okonomisystem == OkonomisystemType.PowerOffice)
                .Select(i => i.TenantId).ToListAsync(ct);
            if (ider.Count == 0)
            {
                return;
            }
            leietakere = await platformDb.Tenants.AsNoTracking()
                .Where(t => t.Status == TenantStatus.Aktiv && ider.Contains(t.Id)).ToListAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "PowerOffice-synk: klarte ikke å hente organisasjonene.");
            return;
        }

        foreach (var t in leietakere)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }
            try
            {
                await SynkAsync(t, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PowerOffice-synk feilet for {Organisasjon}.", t.Navn);
            }
        }
    }

    private async Task SynkAsync(Tenant t, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var po = scope.ServiceProvider.GetRequiredService<PowerOfficeNokkelOppslag>().Lag(t);
        if (!po.ErKonfigurert)
        {
            return;
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(t.ConnectionString)
            .AddInterceptors(new SqliteUnicodeFunctionsInterceptor())
            .Options;
        await using var db = new ApplicationDbContext(options);
        var synk = new PowerOfficeSyncService(db, po);

        var fakt = await synk.OppdaterFakturertStatusAsync(ct);
        if (fakt.ArbeidsordreFakturert + fakt.AkontoerBetalt > 0 || fakt.Feil is not null)
        {
            logger.LogInformation("PowerOffice-fakturastatus for {Organisasjon}: {Ao} arbeidsordre fakturert, {Akonto} akontoer betalt{Feil}.",
                t.Navn, fakt.ArbeidsordreFakturert, fakt.AkontoerBetalt, fakt.Feil is null ? "" : $", feil: {fakt.Feil}");
        }

        var platformDb = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var inn = await platformDb.TenantInnstillinger.FirstOrDefaultAsync(i => i.TenantId == t.Id, ct);
        if (inn is null || !inn.PowerOfficeHentKunder || (inn.PowerOfficeKunderHentetUtc is { } sist && DateTime.UtcNow - sist < KundeHver))
        {
            return;
        }

        var start = DateTime.UtcNow;
        var r = await synk.HentKunderAsync(inn.PowerOfficeKunderHentetUtc?.AddMinutes(-5), ct);
        if (r.Feil is null)
        {
            inn.PowerOfficeKunderHentetUtc = start;
            await platformDb.SaveChangesAsync(ct);
        }
        if (r.Nye + r.Oppdatert > 0 || r.Feil is not null)
        {
            logger.LogInformation("PowerOffice-kunder for {Organisasjon}: {Nye} nye, {Oppdatert} oppdatert{Feil}.",
                t.Navn, r.Nye, r.Oppdatert, r.Feil is null ? "" : $", feil: {r.Feil}");
        }
    }
}
