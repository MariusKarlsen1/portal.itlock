using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

// Dørplantegning som PDF: etikettene (dørnummer og funksjoner) skal ikke ligge
// oppå hverandre, selv når dørene står tett.
public class PlantegningEtikettTests
{
    private static string Svg(List<Dor> dorer, int w = 2000, int h = 1400, List<Dor>? gra = null, PlanUtskriftValg? valg = null)
    {
        var plan = new Plantegning { Navn = "Test", Filnavn = "test.png", ContentType = "image/png", Data = [1, 2, 3] };
        var metode = typeof(PlantegningDorPdfService).GetMethod("BuildSvg", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (string)metode.Invoke(null, [plan, dorer, gra ?? [], valg ?? new PlanUtskriftValg(), w, h])!;
    }

    // Utskrift med filter: bare dørene med valgt kode kommer med, og de viser
    // alle kodene sine. «Vis grå» tar med de andre uten koder.
    [Fact]
    public void Filter_PaKode_TarMedDoreneMedKoden_OgViserAlleKodene()
    {
        var akos = new DorFunksjon { Id = 1, Navn = "Automatikk", Forkortelse = "AKOS" };
        var syl = new DorFunksjon { Id = 2, Navn = "Sylinder", Forkortelse = "SYL" };
        var d1 = new Dor { Id = 1, Dornummer = "101", PosX = 20, PosY = 20, Funksjoner = [akos, syl] };
        var d2 = new Dor { Id = 2, Dornummer = "102", PosX = 70, PosY = 70, Funksjoner = [syl] };
        var valg = new PlanUtskriftValg { Funksjoner = [1] };

        Assert.True(valg.ErMed(d1));
        Assert.False(valg.ErMed(d2));
        Assert.True(new PlanUtskriftValg().ErMed(d2));

        var svg = Svg([d1], valg: valg);
        Assert.Contains(">101<", svg);
        Assert.DoesNotContain(">102<", svg);
        Assert.Contains("AKOS, SYL", svg);

        var medGra = Svg([d1], gra: [d2], valg: new PlanUtskriftValg { Funksjoner = [1], AndreGra = true });
        Assert.Contains(">102<", medGra);
        Assert.Contains("#B8BEC6", medGra);
        Assert.Single(Regex.Matches(medGra, "SYL"));

        var utenNummer = Svg([d1], valg: new PlanUtskriftValg { VisNummer = false });
        Assert.DoesNotContain(">101<", utenNummer);
        Assert.Contains("AKOS, SYL", utenNummer);
    }

    [Fact]
    public void Utskriftsvalg_TilOgFraAdresse_GirSammeValg()
    {
        var valg = new PlanUtskriftValg { Tittel = "Dører med automatikk", Funksjoner = [3, 5], DorIdMaler = [7], Status = [MontasjeStatus.Montert], AndreGra = true, VisKoder = false, MedListe = false };
        var q = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery("?" + valg.TilQuery());
        var tilbake = PlanUtskriftValg.FraQuery(new Microsoft.AspNetCore.Http.QueryCollection(q));
        Assert.Equal("Dører med automatikk", tilbake.Tittel);
        Assert.Equal([3, 5], tilbake.Funksjoner.Order());
        Assert.Equal([7], tilbake.DorIdMaler);
        Assert.Equal([MontasjeStatus.Montert], tilbake.Status);
        Assert.True(tilbake.AndreGra);
        Assert.True(tilbake.VisNummer);
        Assert.False(tilbake.VisKoder);
        Assert.True(tilbake.StatusFarge);
        Assert.False(tilbake.MedListe);
        Assert.Equal("", new PlanUtskriftValg().TilQuery());
    }

    private static List<Dor> TetteDorer()
    {
        var tilfeldig = new Random(4);
        var funk = new[] { "DL", "FG", "KO", "AK", "LL", "MOL", "PB", "RØ", "SS", "SSFG", "DA", "SY" };
        var dorer = new List<Dor>();
        var i = 0;
        // Tre klynger med mange dører tett, som på en skoletegning.
        foreach (var (kx, ky) in new[] { (30.0, 25.0), (45.0, 50.0), (60.0, 80.0) })
        {
            for (var n = 0; n < 18; n++)
            {
                var antall = tilfeldig.Next(1, 10);
                dorer.Add(new Dor
                {
                    Id = ++i,
                    Dornummer = $"B.01.{i:000}",
                    PosX = kx + tilfeldig.NextDouble() * 12,
                    PosY = ky + tilfeldig.NextDouble() * 12,
                    Funksjoner = funk.Take(antall).Select((f, j) => new DorFunksjon { Id = i * 100 + j, Forkortelse = f, Navn = f }).ToList()
                });
            }
        }
        return dorer;
    }

    [Fact]
    public void Etikettene_LiggerIkkeOppaHverandre()
    {
        var svg = Svg(TetteDorer());
        var ut = Environment.GetEnvironmentVariable("PLANTEGNING_SVG");
        if (!string.IsNullOrEmpty(ut))
        {
            File.WriteAllText(ut, svg);
        }

        // Etikettene er de hvite boksene (dørnummer); funksjonene ligger rett under.
        var rekt = Regex.Matches(svg, "<rect x='([-\\d.]+)' y='([-\\d.]+)' width='([\\d.]+)' height='([\\d.]+)' fill='white'")
            .Select(m => (X: D(m.Groups[1].Value), Y: D(m.Groups[2].Value), W: D(m.Groups[3].Value), H: D(m.Groups[4].Value)))
            .ToList();
        Assert.Equal(54, rekt.Count);
        var overlapp = 0;
        for (var a = 0; a < rekt.Count; a++)
        {
            for (var b = a + 1; b < rekt.Count; b++)
            {
                if (rekt[a].X < rekt[b].X + rekt[b].W && rekt[b].X < rekt[a].X + rekt[a].W
                    && rekt[a].Y < rekt[b].Y + rekt[b].H && rekt[b].Y < rekt[a].Y + rekt[a].H)
                {
                    overlapp++;
                }
            }
        }
        Assert.Equal(0, overlapp);
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
