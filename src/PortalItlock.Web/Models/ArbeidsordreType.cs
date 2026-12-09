namespace PortalItlock.Web.Models;

public enum ArbeidsordreType
{
    Fastpris,
    TidMedgatt,
    // Salgsordre: varene leveres til kunden eller hentes av kunden.
    Leveres,
    Hentes
}

public static class ArbeidsordreTypeExtensions
{
    public static string Visningsnavn(this ArbeidsordreType type) => type switch
    {
        ArbeidsordreType.Fastpris => "Fastpris",
        ArbeidsordreType.TidMedgatt => "Tid medgått",
        ArbeidsordreType.Leveres => "Leveres",
        ArbeidsordreType.Hentes => "Hentes",
        _ => type.ToString()
    };

    public static readonly ArbeidsordreType[] ForArbeidsordre = [ArbeidsordreType.Fastpris, ArbeidsordreType.TidMedgatt];
    public static readonly ArbeidsordreType[] ForSalgsordre = [ArbeidsordreType.Leveres, ArbeidsordreType.Hentes];

    public static bool ErSalgstype(this ArbeidsordreType type) =>
        type is ArbeidsordreType.Leveres or ArbeidsordreType.Hentes;
}
