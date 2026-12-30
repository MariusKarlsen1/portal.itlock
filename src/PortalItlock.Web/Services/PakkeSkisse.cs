using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Prinsippskissen til en dørpakke. Tegnes med de samme reglene som på en dør, ut fra komponentene i pakken.
public static class PakkeSkisse
{
    public sealed record Vare(string Navn, ComponentType? Type, int Antall, ComponentType? VanligType = null);

    /// En dør som bare finnes i minnet, med komponentene fra pakken som beslag.
    public static Dor SomDor(string navn, string? antallFloyer, IEnumerable<Vare> varer, IEnumerable<DorFunksjon> funksjoner) => new()
    {
        Dornummer = navn,
        ToFloyet = antallFloyer?.TrimStart().StartsWith('2') == true,
        Komponenter = [.. varer.Select((v, i) => new DorKomponent
        {
            ComponentId = i + 1, Antall = v.Antall, ValgtType = v.Type,
            Component = new Component { Navn = v.Navn, Type = v.VanligType ?? v.Type }
        })],
        Funksjoner = [.. funksjoner]
    };

    public static bool ErSkyvedor(string? antallFloyer) => antallFloyer?.Contains("skyvedør", StringComparison.CurrentCultureIgnoreCase) == true;

    /// Merknadene er skrevet for en dør. Her gjelder de pakken.
    public static List<string> Merknader(IEnumerable<string> merknader) => [.. merknader.Select(m => m
        .Replace("ligger ikke blant beslagene på døra", "ligger ikke i pakken")
        .Replace("de ligger ikke på døra", "de ligger ikke i pakken")
        .Replace("Døra har", "Pakken har")
        .Replace("men døra har", "men pakken har"))];
}
