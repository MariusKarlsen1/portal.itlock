namespace PortalItlock.Web.Models;

/// Ikke i bruk lenger: prosjekter starter uten mapper på Vedlegg. Tabellen blir liggende, så ingen data slettes.
public class VedleggOppsett
{
    public int Id { get; set; }

    public string Mapper { get; set; } = "";
}
