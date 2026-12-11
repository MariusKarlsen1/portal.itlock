namespace PortalItlock.Web.Models;

// Nye statuser legges sist fordi statusen lagres som tall; visningsrekkefølgen står i Rekkefolge.
public enum ArbeidsordreStatus { Ny, Klar, Pagaende, Ferdig, Fakturert, Planlagt, Bestilt, Pakket, KlarTilHenting }

public static class ArbeidsordreStatusExtensions
{
    /// Rekkefølgen statusene vises i (nedtrekkslister, filtre).
    public static readonly ArbeidsordreStatus[] Rekkefolge =
        [ArbeidsordreStatus.Ny, ArbeidsordreStatus.Planlagt, ArbeidsordreStatus.Klar, ArbeidsordreStatus.Pagaende, ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert];

    /// Salgsordre: varer som bestilles, pakkes og hentes eller leveres.
    public static readonly ArbeidsordreStatus[] ForSalgsordre =
        [ArbeidsordreStatus.Ny, ArbeidsordreStatus.Bestilt, ArbeidsordreStatus.Pakket, ArbeidsordreStatus.KlarTilHenting, ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert];

    /// Alle, til filtrene i listen der begge typer står.
    public static readonly ArbeidsordreStatus[] Alle =
        [ArbeidsordreStatus.Ny, ArbeidsordreStatus.Planlagt, ArbeidsordreStatus.Klar, ArbeidsordreStatus.Pagaende, ArbeidsordreStatus.Bestilt, ArbeidsordreStatus.Pakket, ArbeidsordreStatus.KlarTilHenting, ArbeidsordreStatus.Ferdig, ArbeidsordreStatus.Fakturert];

    /// Bestilt, pakket eller klar: salgsordre som er i gang.
    public static bool ErSalgIGang(this ArbeidsordreStatus status) =>
        status is ArbeidsordreStatus.Bestilt or ArbeidsordreStatus.Pakket or ArbeidsordreStatus.KlarTilHenting;

    /// «Klar til levering» når varene skal leveres.
    public static string Visningsnavn(this ArbeidsordreStatus status, ArbeidsordreType? type) =>
        status == ArbeidsordreStatus.KlarTilHenting && type == ArbeidsordreType.Leveres ? "Klar til levering" : status.Visningsnavn();

    public static string Visningsnavn(this ArbeidsordreStatus status) => status switch
    {
        ArbeidsordreStatus.Ny => "Ny",
        ArbeidsordreStatus.Planlagt => "Planlagt",
        ArbeidsordreStatus.Klar => "Klar",
        ArbeidsordreStatus.Pagaende => "Pågående",
        ArbeidsordreStatus.Bestilt => "Bestilt",
        ArbeidsordreStatus.Pakket => "Pakket",
        ArbeidsordreStatus.KlarTilHenting => "Klar til henting",
        ArbeidsordreStatus.Ferdig => "Ferdig",
        ArbeidsordreStatus.Fakturert => "Fakturert",
        _ => status.ToString()
    };

    public static string PillIkon(this ArbeidsordreStatus status) => status switch
    {
        ArbeidsordreStatus.Ny => "bell",
        ArbeidsordreStatus.Planlagt => "calendar",
        ArbeidsordreStatus.Klar => "check-circle",
        ArbeidsordreStatus.Pagaende => "tool",
        ArbeidsordreStatus.Bestilt => "clock",
        ArbeidsordreStatus.Pakket => "box",
        ArbeidsordreStatus.KlarTilHenting => "check-circle",
        ArbeidsordreStatus.Ferdig => "check-circle",
        ArbeidsordreStatus.Fakturert => "receipt",
        _ => "bell"
    };

    public static string PillFarge(this ArbeidsordreStatus status) => status switch
    {
        ArbeidsordreStatus.Ny => "blaa",
        ArbeidsordreStatus.Planlagt => "noytral",
        ArbeidsordreStatus.Klar => "lilla",
        ArbeidsordreStatus.Pagaende => "gul",
        ArbeidsordreStatus.Bestilt => "gul",
        ArbeidsordreStatus.Pakket => "lilla",
        ArbeidsordreStatus.KlarTilHenting => "gronn",
        ArbeidsordreStatus.Ferdig => "gronn",
        ArbeidsordreStatus.Fakturert => "noytral",
        _ => "noytral"
    };
}
