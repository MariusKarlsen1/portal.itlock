namespace PortalItlock.Web.Models;

// Filen til en slettet plantegning som en låst revisjon av prosjektet fortsatt viser.
// Uten denne ville tegningen forsvunnet også fra de eldre versjonene.
public class PlantegningArkiv
{
    public int Id { get; set; }
    public int ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    // Id-en og revisjonen tegningen hadde. Ingen fremmednøkkel: tegningen er slettet.
    public int PlantegningId { get; set; }
    public int Revisjon { get; set; }

    public required string Filnavn { get; set; }
    public required string ContentType { get; set; }
    public required byte[] Data { get; set; }
}
