using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Tallene på forsiden i Elektro. Regnes av listen fra ElektroService.AlleAsync.
public static class ElektroOversikt
{
    public enum Handling { Svar, SendLenke, Prosjekt, Forleng, Fullfor, Meld }
    public sealed record Oppfolging(ElektroTilbud Tilbud, string Tekst, string Knapp, Handling Handling);
    public sealed record Tall(int Antall, decimal Sum);
    public sealed record Maned(DateTime Start, Tall Sendt, Tall Signert);

    public static bool HarUlest(ElektroTilbud t) => t.Meldinger.Any(m => m.FraKunde && !m.Lest);

    /// Noe nytt under Meldinger: kunden har skrevet, eller åpnet tilbudet for første gang siden det ble sendt.
    public static bool HarNytt(ElektroTilbud t) => HarUlest(t) || (t.UsettApning && t.Status != ElektroStatus.Kladd);

    public static bool Utlopt(ElektroTilbud t, DateTime idag) => ElektroBeregning.ErUtlopt(t.Status, t.GyldigTil, idag);

    public static (string Tekst, string Klasse) Status(ElektroTilbud t, DateTime idag) => t.Status switch
    {
        ElektroStatus.Signert => ("Signert", "signert"),
        ElektroStatus.Kladd => ("Tilbud under arbeid", "kladd"),
        _ when Utlopt(t, idag) => ("Utløpt", "utlopt"),
        _ when t.AntallApnet > 0 => ($"Åpnet {t.AntallApnet} g.", "apnet"),
        _ => ("Sendt til kunde", "sendt")
    };

    public static (DateTime Fra, DateTime Til) Periode(string valg, DateTime idag)
    {
        var maned = new DateTime(idag.Year, idag.Month, 1);
        return (valg switch { "mnd" => maned, "tre" => maned.AddMonths(-2), "tolv" => maned.AddMonths(-11), _ => new DateTime(idag.Year, 1, 1) }, idag.Date.AddDays(1));
    }

    private static bool I(DateTime? d, DateTime fra, DateTime til) => d is { } x && x >= fra && x < til;

    public static List<ElektroTilbud> Sendte(IEnumerable<ElektroTilbud> alle, DateTime fra, DateTime til) =>
        alle.Where(t => t.Status != ElektroStatus.Kladd && I(t.SendtDato, fra, til)).ToList();

    public static List<ElektroTilbud> Signerte(IEnumerable<ElektroTilbud> alle, DateTime fra, DateTime til) =>
        alle.Where(t => t.Status == ElektroStatus.Signert && I(t.SignertDato, fra, til)).ToList();

    public static Tall Sum(IReadOnlyCollection<ElektroTilbud> t) => new(t.Count, t.Sum(x => x.Sum));

    /// Andel av de sendte tilbudene i perioden som er signert.
    public static decimal Vinnandel(IReadOnlyCollection<ElektroTilbud> sendte, bool belop)
    {
        var vunnet = Sum(sendte.Where(t => t.Status == ElektroStatus.Signert).ToList());
        var alt = Sum(sendte);
        return belop ? alt.Sum == 0 ? 0 : vunnet.Sum / alt.Sum : alt.Antall == 0 ? 0 : (decimal)vunnet.Antall / alt.Antall;
    }

    public static List<Maned> Maneder(IReadOnlyCollection<ElektroTilbud> alle, DateTime fra, DateTime til)
    {
        var ut = new List<Maned>();
        for (var m = new DateTime(fra.Year, fra.Month, 1); m < til; m = m.AddMonths(1))
        {
            ut.Add(new Maned(m, Sum(Sendte(alle, m, m.AddMonths(1))), Sum(Signerte(alle, m, m.AddMonths(1)))));
        }
        return ut;
    }

    public static List<Oppfolging> TrengerOppfolging(IEnumerable<ElektroTilbud> alle, DateTime na)
    {
        var ut = new List<(int Vekt, Oppfolging O)>();
        foreach (var t in alle)
        {
            var dager = t.SendtDato is { } s ? (na.Date - s.Date).Days : 0;
            if (HarUlest(t))
            {
                ut.Add((0, new(t, $"{t.KundeNavn} har skrevet til deg", "Svar", Handling.Svar)));
            }
            else if (t.Status == ElektroStatus.Signert && t.ProsjektId is null)
            {
                ut.Add((1, new(t, $"Signert av {t.SignertAv}", "Opprett prosjekt", Handling.Prosjekt)));
            }
            else if (Utlopt(t, na))
            {
                ut.Add((3, new(t, $"Gikk ut {t.GyldigTil:dd.MM}", "Forleng 30 dager", Handling.Forleng)));
            }
            else if (t.Status == ElektroStatus.Sendt && t.AntallApnet == 0 && dager >= 2)
            {
                ut.Add((2, new(t, $"Ikke åpnet, sendt for {dager} dager siden", "Send lenken igjen", Handling.SendLenke)));
            }
            else if (t.Status == ElektroStatus.Sendt && t.SistApnet is { } a && (na.Date - a.Date).Days >= 5)
            {
                ut.Add((2, new(t, $"Åpnet, men ikke svart. Sist sett {a:dd.MM}", "Ta kontakt", Handling.Meld)));
            }
            else if (t.Status == ElektroStatus.Kladd && t.EndretDato < na.AddDays(-1))
            {
                ut.Add((4, new(t, "Ligger som kladd", "Fullfør", Handling.Fullfor)));
            }
        }
        return ut.OrderBy(x => x.Vekt).ThenByDescending(x => x.O.Tilbud.EndretDato).Select(x => x.O).ToList();
    }
}
