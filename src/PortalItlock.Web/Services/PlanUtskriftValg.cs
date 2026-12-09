using Microsoft.AspNetCore.Http;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Hva som skal med når dørplantegningen skrives ut (se PlantegningDorPdfService).
// Tomme sett = ingen filtrering. Uten valg blir PDF-en som før: alle dørene,
// dørnummer, koder, statusfarger og dørliste.
public sealed class PlanUtskriftValg
{
    public string? Tittel { get; set; }
    public HashSet<int> Funksjoner { get; set; } = [];
    public HashSet<int> DorIdMaler { get; set; } = [];
    // «Egendefinerte dører»: bare disse dørene. Tomt = alle.
    public HashSet<int> Dorer { get; set; } = [];
    public HashSet<MontasjeStatus> Status { get; set; } = [];
    public bool AndreGra { get; set; }
    public bool VisNummer { get; set; } = true;
    public bool VisKoder { get; set; } = true;
    public bool StatusFarge { get; set; } = true;
    public bool MedListe { get; set; } = true;

    public bool ErFiltrert => Funksjoner.Count > 0 || DorIdMaler.Count > 0 || Dorer.Count > 0 || Status.Count > 0;

    // Døren er med når den har minst én av de valgte kodene (og passer Dør ID og status).
    public bool ErMed(Dor d) =>
        (Dorer.Count == 0 || Dorer.Contains(d.Id))
        && (Funksjoner.Count == 0 || d.Funksjoner.Any(f => Funksjoner.Contains(f.Id)))
        && (DorIdMaler.Count == 0 || (d.DorIdMalId is int m && DorIdMaler.Contains(m)))
        && (Status.Count == 0 || Status.Contains(d.Status));

    public string TilQuery()
    {
        var deler = new List<string>();
        if (!string.IsNullOrWhiteSpace(Tittel)) deler.Add("tittel=" + Uri.EscapeDataString(Tittel.Trim()));
        if (Funksjoner.Count > 0) deler.Add("funk=" + string.Join(",", Funksjoner));
        if (DorIdMaler.Count > 0) deler.Add("dorid=" + string.Join(",", DorIdMaler));
        if (Dorer.Count > 0) deler.Add("dorer=" + string.Join(",", Dorer));
        if (Status.Count > 0) deler.Add("status=" + string.Join(",", Status.Select(s => (int)s)));
        if (AndreGra) deler.Add("andre=gra");
        if (!VisNummer) deler.Add("nr=0");
        if (!VisKoder) deler.Add("koder=0");
        if (!StatusFarge) deler.Add("farge=0");
        if (!MedListe) deler.Add("liste=0");
        return string.Join("&", deler);
    }

    public static PlanUtskriftValg FraQuery(IQueryCollection q)
    {
        static HashSet<int> Tall(string? v) =>
            (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).ToHashSet();
        return new PlanUtskriftValg
        {
            Tittel = string.IsNullOrWhiteSpace(q["tittel"]) ? null : q["tittel"].ToString().Trim(),
            Funksjoner = Tall(q["funk"]),
            DorIdMaler = Tall(q["dorid"]),
            Dorer = Tall(q["dorer"]),
            Status = (q["status"].ToString()).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out var i) && Enum.IsDefined(typeof(MontasjeStatus), i) ? (MontasjeStatus?)i : null)
                .Where(s => s is not null).Select(s => s!.Value).ToHashSet(),
            AndreGra = q["andre"] == "gra",
            VisNummer = q["nr"] != "0",
            VisKoder = q["koder"] != "0",
            StatusFarge = q["farge"] != "0",
            MedListe = q["liste"] != "0"
        };
    }
}
