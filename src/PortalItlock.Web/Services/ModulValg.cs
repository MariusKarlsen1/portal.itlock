using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Valget mellom Lås og beslag og Elektro. Vises bare når organisasjonen har
// Elektro slått på og brukeren har tilgang. Valget ligger i en kapsel som
// nullstilles ved inn- og utlogging, med mindre brukeren har bedt om å huske det.
public class ModulValg(TilleggsmodulService tilleggsmoduler, ApplicationDbContext db)
{
    public const string Kapsel = "fk_modul";
    public const string Las = "las";
    public const string Elektro = "elektro";

    /// Admin og prosjektleder har alltid tilgang. Andre må ha fått den under Brukere (Ekstra tilgang).
    public async Task<bool> HarElektroAsync(ClaimsPrincipal? bruker)
    {
        if (bruker?.Identity?.IsAuthenticated != true || bruker.IsInRole(nameof(BrukerRolle.Driftslisens)) || bruker.IsInRole(nameof(BrukerRolle.Kunde))
            || !await tilleggsmoduler.HarAsync(TilleggsModuler.Elektro))
        {
            return false;
        }
        if (bruker.IsInRole(nameof(BrukerRolle.Admin)) || bruker.IsInRole(nameof(BrukerRolle.Prosjektleder)))
        {
            return true;
        }
        if (!int.TryParse(bruker.FindFirst("BrukerId")?.Value, out var id))
        {
            return false;
        }
        // Egen kobling: menyen og siden spør samtidig.
        await using var d = db.UtenVersjon();
        var tildelte = await d.Brukere.AsNoTracking().Where(b => b.Id == id && b.Aktiv).Select(b => b.TildelteModuler).FirstOrDefaultAsync();
        return ModulTildeling.Les(tildelte).Contains(ModulTildeling.Elektro);
    }

    // Kapselen: "las", "elektro", og ":h" bak når valget skal huskes.
    public static string? Les(HttpContext http) =>
        http.Request.Cookies[Kapsel]?.Split(':')[0] is Las or Elektro ? http.Request.Cookies[Kapsel]!.Split(':')[0] : null;

    /// På mobilen er forsiden en liste nedover, som i Lås og beslag.
    public static string ElektroForside(HttpContext http) =>
        MobilDeteksjon.GjettFraUserAgent(http.Request.Headers.UserAgent.ToString()) && http.Request.Cookies["itlock-fullversjon"] != "1" ? "/elektro/app" : "/elektro";

    public static bool ErHusket(HttpContext http) => http.Request.Cookies[Kapsel]?.EndsWith(":h") == true;

    public static void Sett(HttpContext http, string modul, bool husk) =>
        http.Response.Cookies.Append(Kapsel, husk ? modul + ":h" : modul, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", IsEssential = true,
            // Mobilen lukker appen ofte. Der varer valget til neste innlogging, ikke bare til appen lukkes.
            MaxAge = husk ? TimeSpan.FromDays(365) : MobilDeteksjon.GjettFraUserAgent(http.Request.Headers.UserAgent.ToString()) ? TimeSpan.FromDays(30) : null
        });

    public static void Nullstill(HttpContext http)
    {
        if (!ErHusket(http))
        {
            http.Response.Cookies.Delete(Kapsel, new CookieOptions { Path = "/" });
        }
    }
}
