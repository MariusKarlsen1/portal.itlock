using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Components.Elektro;

// Felles for sidene i Elektro: slipper bare inn brukere med tilgang, og først
// da hentes noe. Sidene viser ikke innhold før Klar er satt.
public abstract class ElektroSide : ComponentBase
{
    [CascadingParameter] private Task<AuthenticationState>? AuthStateTask { get; set; }
    [Inject] protected ElektroService Tjeneste { get; set; } = null!;
    [Inject] protected NavigationManager Nav { get; set; } = null!;
    [Inject] private ModulValg Valg { get; set; } = null!;

    protected bool Klar { get; private set; }
    protected string BrukerNavn { get; private set; } = "";
    protected int? BrukerId { get; private set; }

    protected sealed override async Task OnInitializedAsync()
    {
        ClaimsPrincipal? bruker = AuthStateTask is null ? null : (await AuthStateTask).User;
        if (!await Valg.HarElektroAsync(bruker))
        {
            Nav.NavigateTo("/", replace: true);
            return;
        }
        BrukerNavn = bruker!.Identity?.Name ?? "";
        BrukerId = int.TryParse(bruker.FindFirst("BrukerId")?.Value, out var id) ? id : null;
        await HentAsync();
        Klar = true;
    }

    protected abstract Task HentAsync();

    protected static string Initialer(string? navn) =>
        string.Concat((navn ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => char.ToUpperInvariant(s[0])));

    // Tall skrevet av brukeren: både komma og punktum, og mellomrom i tusen.
    public static decimal? LesTall(object? verdi)
    {
        var s = (verdi?.ToString() ?? "").Replace("\u00a0", "").Replace(" ", "").Replace(',', '.');
        return decimal.TryParse(s, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var d) && d is >= 0 and < 100_000_000 ? d : null;
    }

    public static string VisTall(decimal d) => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
}
