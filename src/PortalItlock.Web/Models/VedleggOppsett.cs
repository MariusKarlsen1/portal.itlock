namespace PortalItlock.Web.Models;

/// Mappene alle prosjekter starter med på Vedlegg. Én rad per organisasjon; uten rad brukes Standard.
public class VedleggOppsett
{
    public int Id { get; set; }

    /// Ett mappenavn per linje. Tom tekst betyr ingen faste mapper.
    public string Mapper { get; set; } = "";

    public const int MaksMapper = 20;
    public static readonly IReadOnlyList<string> Standard = ["Tegninger", "Bilder", "Avtale", "Dokumentasjon"];

    public static List<string> Les(string? tekst) => tekst is null ? [.. Standard]
        : tekst.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Length > 60 ? n[..60].TrimEnd() : n)
            .Where(n => !n.Equals("Ukategorisert", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaksMapper).ToList();
}
