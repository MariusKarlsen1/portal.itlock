using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class PakkeSkisseTests
{
    private static readonly string[] Typer = ["Låskasse 1", "Sluttstykke 1", "Dørvrider"];

    private static Dor Pakke(string? floyer, params string[] typer) => PakkeSkisse.SomDor("Pakke", floyer,
        typer.Select(t => new PakkeSkisse.Vare("Vare", new ComponentType { Navn = t }, 1)), [new DorFunksjon { Navn = "Rømning" }]);

    [Theory]
    [InlineData("1-fløyet", false)]
    [InlineData("2-fløyet", true)]
    [InlineData("Skyvedør", false)]
    [InlineData(null, false)]
    public void Skissen_folger_komponentene_og_antall_floyer(string? floyer, bool to)
    {
        var (t, _) = PrinsippskisseRegler.FraDor(Pakke(floyer, Typer), new());
        Assert.Equal(["laas1", "slutt1", "vrider"], t.Deler.Order());
        Assert.Equal(to, t.ToFloyet);
        Assert.Contains("Rømning", t.Funksjoner);
    }

    [Fact]
    public void Merknadene_snakker_om_pakken()
    {
        var (_, m) = PrinsippskisseRegler.FraDor(Pakke("1-fløyet", "Solenoidlås", "Elektrisk sluttstykke", "Dørvrider", "Dørhåndtak"), new());
        var ut = PakkeSkisse.Merknader(m);
        Assert.Contains(ut, x => x.Contains("ligger ikke i pakken"));
        Assert.DoesNotContain(ut, x => x.Contains("blant beslagene på døra") || x.Contains("øra har"));
    }

    [Fact]
    public void Vare_uten_komponenttype_stopper_ikke_skissen()
    {
        var dor = PakkeSkisse.SomDor("P", null, [new("Ukjent", null, 1)], []);
        Assert.Empty(PrinsippskisseRegler.FraDor(dor, new()).Tegning.Deler);
    }
}
