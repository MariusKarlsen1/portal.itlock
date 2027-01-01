namespace PortalItlock.Web.Models;

public enum EndringsmeldingStatus { Utkast, SendtTilKunde, Godkjent, Avslatt }

public static class EndringsmeldingStatusExtensions
{
    public static string Visningsnavn(this EndringsmeldingStatus status) => status switch
    {
        EndringsmeldingStatus.Utkast => "Tilbud under arbeid",
        EndringsmeldingStatus.SendtTilKunde => "Sendt til kunde",
        EndringsmeldingStatus.Godkjent => "Godkjent",
        EndringsmeldingStatus.Avslatt => "Avslått",
        _ => status.ToString()
    };

    public static string PillIkon(this EndringsmeldingStatus status) => status switch
    {
        EndringsmeldingStatus.Utkast => "file-text",
        EndringsmeldingStatus.SendtTilKunde => "mail",
        EndringsmeldingStatus.Godkjent => "check-circle",
        EndringsmeldingStatus.Avslatt => "x",
        _ => "file-text"
    };

    public static string PillFarge(this EndringsmeldingStatus status) => status switch
    {
        EndringsmeldingStatus.Utkast => "gul",
        EndringsmeldingStatus.SendtTilKunde => "blaa",
        EndringsmeldingStatus.Godkjent => "gronn",
        EndringsmeldingStatus.Avslatt => "rod",
        _ => "noytral"
    };
}
