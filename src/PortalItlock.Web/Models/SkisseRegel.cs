namespace PortalItlock.Web.Models;

/// Egen rad på Koble komponenttyper: en tegning som bare brukes når alle typene ligger på døra samtidig.
/// Skjult = raden for tegningen er fjernet fra listen.
public class SkisseRegel
{
    public int Id { get; set; }
    // Kjenner igjen regelen når oppsettet kopieres til en annen organisasjon flere ganger.
    public string Nokkel { get; set; } = Guid.NewGuid().ToString("N");
    // Koden i PrinsippskisseRegler.Koblinger.
    public required string Del { get; set; }
    public bool Skjult { get; set; }
    public List<SkisseRegelType> Typer { get; set; } = [];
}

public class SkisseRegelType
{
    public int Id { get; set; }
    public int SkisseRegelId { get; set; }
    public SkisseRegel? SkisseRegel { get; set; }
    public int ComponentTypeId { get; set; }
    public ComponentType? ComponentType { get; set; }
    // Så mange av typen døra må ha.
    public int Antall { get; set; } = 1;
}
