using System.ComponentModel.DataAnnotations.Schema;

namespace PortalItlock.Web.Models;

public class PackageComponent
{
    public int PackageId { get; set; }
    public Package? Package { get; set; }

    public int ComponentId { get; set; }
    public Component? Component { get; set; }

    // Komponenttypen som er valgt i pakken (f.eks. Låskasse 2). Null = varens vanlige type. Følger med til døren.
    public int? ComponentTypeId { get; set; }
    public ComponentType? ValgtType { get; set; }

    [NotMapped] public ComponentType? Type => ValgtType ?? Component?.Type;

    public int Antall { get; set; } = 1;
    public LevertAv? LevertAv { get; set; }
}
