namespace PortalItlock.Web.Models;

public class TilbudLinje
{
    public int Id { get; set; }
    public int TilbudId { get; set; }
    public Tilbud? Tilbud { get; set; }

    public int? ComponentId { get; set; }
    public Component? Component { get; set; }

    public required string Navn { get; set; }
    public decimal Innpris { get; set; }
    public decimal? PrisVeiledende { get; set; }
    public decimal EkstraRabattInnProsent { get; set; }
    public decimal Utpris { get; set; }
    public int Antall { get; set; } = 1;
    public string? Enhet { get; set; }
    public int? MontasjeMinutter { get; set; }
    public LevertAv LevertAv { get; set; } = LevertAv.F;

    public TilbudPrisType? PrisType { get; set; }
    public decimal? Prosentsats { get; set; }
    public decimal RabattProsent { get; set; }
    public int Rekkefolge { get; set; }
    public bool ErGruppering { get; set; }

    // Hentet med «Synk varer» fra dørene: true. Lagt til for hånd: false.
    // null = linjer fra før dette ble lagret (vet ikke), da spør Synk før de fjernes.
    public bool? FraDorer { get; set; } = false;

    // Opsjonstilbud per dør: døren linjen (eller dør-overskriften) hører til.
    public int? DorId { get; set; }
    public string? Beskrivelse { get; set; }

    public bool Plukket { get; set; }
    // Delvis plukket (når Plukket er false). Er hele antallet plukket, er Plukket true.
    public int AntallPlukket { get; set; }
    public DateTime? PlukketDato { get; set; }
    public int? PlukketAvBrukerId { get; set; }
    public Bruker? PlukketAvBruker { get; set; }
}
