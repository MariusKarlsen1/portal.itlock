using System.Text.Json;

namespace PortalItlock.Web.Models;

public enum OrdreTekstType { Gruppe, Tekst }

// En gruppeoverskrift eller tekstlinje i ordrelinjene. Ligger for seg selv
// (Arbeidsordre.TekstlinjerJson) og ikke blant varene, så den aldri kan havne
// i plukk, lager, summer eller på fakturaen.
public class OrdreTekstlinje
{
    public int Id { get; set; }
    public OrdreTekstType Type { get; set; }
    public string Tekst { get; set; } = "";
    public int Rekkefolge { get; set; }

    public static List<OrdreTekstlinje> Les(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<OrdreTekstlinje>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string? Skriv(List<OrdreTekstlinje> linjer) => linjer.Count == 0 ? null : JsonSerializer.Serialize(linjer);
}

// Montering og tillegg på en arbeidsordre direkte på ordren. Ved fastpris
// faktureres linjene slik de står. Ved tid medgått er de bare et overslag.
public class MonteringPlan
{
    public bool Montering { get; set; }
    // Montasjetid fra varene: a = arbeidsordre, p = prosjekt. e = timene er skrevet inn.
    public string Kilde { get; set; } = "a";
    public decimal Timer { get; set; }
    public decimal Timekost { get; set; }
    public decimal Timepris { get; set; }
    // Minutter per stk som er rettet på denne ordren, per varelinje.
    public Dictionary<int, int> Minutter { get; set; } = [];

    public bool Rigg { get; set; }
    public bool RiggFast { get; set; }
    public decimal RiggProsent { get; set; } = 5;
    public decimal RiggSum { get; set; }

    public bool Kjoring { get; set; }
    public decimal KjoringAntall { get; set; }
    public decimal KjoringKost { get; set; }
    public decimal KjoringPris { get; set; }

    public bool Feste { get; set; }
    public bool FesteFast { get; set; }
    public decimal FesteProsent { get; set; } = 3;
    public decimal FesteSum { get; set; }

    public bool Pl { get; set; }
    public decimal PlTimer { get; set; }
    public decimal PlKost { get; set; }
    public decimal PlPris { get; set; }

    public static MonteringPlan? Les(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<MonteringPlan>(json); }
        catch (JsonException) { return null; }
    }

    public string Skriv() => JsonSerializer.Serialize(this);
}
