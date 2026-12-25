namespace PortalItlock.Web.Models;

/// <summary>
/// En versjon av dørene og beslagene på et prosjekt. Nr 0 = Original. Den nyeste er
/// åpen og er det som ligger i dør-tabellene; de eldre er låst og ligger som JSON i Innhold.
/// Et prosjekt uten rader har bare Original (se Services/ProsjektRevisjonService).
/// </summary>
public class ProsjektRevisjon
{
    public int Id { get; set; }
    public int ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    public int Nr { get; set; }
    public string? Notat { get; set; }
    public DateTime OpprettetDato { get; set; } = DateTime.Now;
    public string? LagetAv { get; set; }

    /// JSON (List&lt;RevDor&gt;) når versjonen er låst. Null = åpen.
    public string? Innhold { get; set; }

    /// JSON (RevGrunnlag): tegningene og Dør ID-ene da versjonen ble låst. Null i åpen og i eldre versjoner.
    public string? Grunnlag { get; set; }

    /// Versjonen montørene jobber etter. Nøyaktig én per prosjekt.
    public bool ForMontorer { get; set; }

    public string Navn => NavnFor(Nr);
    public static string NavnFor(int nr) => nr == 0 ? "Original" : $"Revisjon {nr}";
}
