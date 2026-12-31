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

    /// Det tegneren trenger til pakken i listen over dørpakker. Samme regler som inne på pakken.
    public static object TilListe(Package p, IReadOnlyDictionary<int, ComponentType> typer, IReadOnlyList<PrinsippskisseRegler.Regel> regler)
    {
        var floyer = PakkeVisningHjelper.AntallFloyerVerdi(p);
        ComponentType? Type(int? id) => id is { } i ? typer.GetValueOrDefault(i) : null;
        var varer = p.Komponenter.Where(k => k.Component is not null)
            .Select(k => new Vare(k.Component!.Navn, Type(k.ComponentTypeId ?? k.Component.ComponentTypeId), k.Antall, Type(k.Component.ComponentTypeId)));
        var (t, _) = PrinsippskisseRegler.FraDor(SomDor(p.Navn, floyer, varer, p.DorFunksjoner), new PrinsippskisseValg(), regler);
        return new
        {
            t.Deler, t.Elektriske, t.Laas, t.ToFloyet, t.Hengsler, t.Slaar, t.Automatikkside, t.Panikktype, t.PanikkAktiv, t.SensorPaaBegge, t.AlleHoyder, t.Funksjoner,
            Tittel = p.Navn,
            Merknad = ErSkyvedor(floyer) ? "Pakken gjelder skyvedør. Skissen viser en vanlig slagdør." : null
        };
    }

    public static bool ErSkyvedor(string? antallFloyer) => antallFloyer?.Contains("skyvedør", StringComparison.CurrentCultureIgnoreCase) == true;

    /// Merknadene er skrevet for en dør. Her gjelder de pakken.
    public static List<string> Merknader(IEnumerable<string> merknader) => [.. merknader.Select(m => m
        .Replace("ligger ikke blant beslagene på døra", "ligger ikke i pakken")
        .Replace("de ligger ikke på døra", "de ligger ikke i pakken")
        .Replace("Døra har", "Pakken har")
        .Replace("men døra har", "men pakken har"))];
}
