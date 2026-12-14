using System.Collections.Concurrent;

namespace PortalItlock.Web.Services;

// Hvor langt en PDF har kommet mens den lages, så forhåndsvisningen kan vise stegene
// (Dører → FDV-dokumenter → Innhold → PDF) i stedet for et hvitt vindu.
// Nøkkelen lages av vinduet og sendes med som ?fremdrift=. Lever bare i minnet.
public class PdfFremdrift
{
    public record Status(int Steg, int? Ferdig, int? Av, DateTime Tid);

    private readonly ConcurrentDictionary<string, Status> _alle = new();

    public void Meld(string? nokkel, int steg, int? ferdig = null, int? av = null)
    {
        if (string.IsNullOrWhiteSpace(nokkel) || nokkel.Length > 64)
        {
            return;
        }
        _alle[nokkel] = new Status(steg, ferdig, av, DateTime.UtcNow);
        if (_alle.Count > 200)
        {
            foreach (var (k, v) in _alle)
            {
                if (v.Tid < DateTime.UtcNow.AddMinutes(-10))
                {
                    _alle.TryRemove(k, out _);
                }
            }
        }
    }

    public Status? Hent(string? nokkel) => nokkel is not null && _alle.TryGetValue(nokkel, out var s) ? s : null;

    public void Fjern(string? nokkel)
    {
        if (nokkel is not null)
        {
            _alle.TryRemove(nokkel, out _);
        }
    }
}
