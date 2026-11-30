using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Finner PowerOffice-nøklene for en organisasjon og lager en PowerOfficeService
// for den. Applikasjons- og abonnementsnøkkelen er Full Kontroll sine
// (Plattform → Innstillinger → PowerOffice), klientnøkkelen er organisasjonens.
public class PowerOfficeNokkelOppslag(
    IServiceScopeFactory scopeFactory,
    HemmelighetService hemmelig,
    IHttpClientFactory httpFactory)
{
    // Full Kontroll sine nøkler for miljøet, uten klientnøkkel (til tilkobling).
    public PowerOfficeService.Nokler? Plattform(bool test)
    {
        using var scope = scopeFactory.CreateScope();
        var platformDb = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var inn = platformDb.PlattformInnstillinger.AsNoTracking()
            .Select(i => new { i.PowerOfficeAppKeyKryptert, i.PowerOfficeAbonnementKryptert, i.PowerOfficeTestAppKeyKryptert, i.PowerOfficeTestAbonnementKryptert })
            .FirstOrDefault();
        var app = hemmelig.Dekrypter(test ? inn?.PowerOfficeTestAppKeyKryptert : inn?.PowerOfficeAppKeyKryptert);
        var abo = hemmelig.Dekrypter(test ? inn?.PowerOfficeTestAbonnementKryptert : inn?.PowerOfficeAbonnementKryptert);
        return string.IsNullOrWhiteSpace(app) || string.IsNullOrWhiteSpace(abo)
            ? null
            : new PowerOfficeService.Nokler(PowerOfficeService.Rens(app), PowerOfficeService.Rens(abo), null, test);
    }

    // Nøklene for organisasjonen. Null når PowerOffice ikke er valgt som
    // økonomisystem, eller når Full Kontroll sine nøkler mangler.
    public PowerOfficeService.Nokler? For(Tenant? tenant)
    {
        if (tenant is null)
        {
            return null;
        }

        using var scope = scopeFactory.CreateScope();
        var platformDb = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var inn = platformDb.TenantInnstillinger.AsNoTracking()
            .Where(i => i.TenantId == tenant.Id)
            .Select(i => new { i.Okonomisystem, i.PowerOfficeBrukTest, i.PowerOfficeKlientnokkelKryptert, i.PowerOfficeTestKlientnokkelKryptert })
            .FirstOrDefault();
        if (inn?.Okonomisystem != OkonomisystemType.PowerOffice)
        {
            return null;
        }

        var plattform = Plattform(inn.PowerOfficeBrukTest);
        if (plattform is null)
        {
            return null;
        }
        var klient = hemmelig.Dekrypter(inn.PowerOfficeBrukTest ? inn.PowerOfficeTestKlientnokkelKryptert : inn.PowerOfficeKlientnokkelKryptert);
        return plattform with { KlientNokkel = string.IsNullOrWhiteSpace(klient) ? null : PowerOfficeService.Rens(klient) };
    }

    public PowerOfficeService Lag(Tenant? tenant) => Lag(For(tenant));

    public PowerOfficeService Lag(PowerOfficeService.Nokler? nokler) =>
        new(httpFactory.CreateClient(nameof(PowerOfficeService)), nokler);
}
