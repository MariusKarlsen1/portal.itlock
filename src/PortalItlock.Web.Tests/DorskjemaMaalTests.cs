using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Mål og tekst fra dørtypeskjema: «1» skal aldri bli en dørbredde.
public class DorskjemaMaalTests
{
    [Theory]
    [InlineData("990", 990)]
    [InlineData("1 090", 1090)]
    [InlineData("1090", 1090)]
    [InlineData("1.090", 1090)]
    [InlineData("1090mm", 1090)]
    [InlineData("1 1 090", 1090)]
    [InlineData("1 1 90", 1190)]
    [InlineData("1 090 1 090", 1090)]
    [InlineData("1", null)]
    [InlineData("1 -", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Leser_maal(string? tekst, int? forventet) => Assert.Equal(forventet, DorTypeSkjemaLeser.Maal(tekst));

    [Theory]
    [InlineData("- -", null)]
    [InlineData("-", null)]
    [InlineData("EI-30-S -", "EI-30-S")]
    [InlineData("- Kikkehull", "Kikkehull")]
    [InlineData("Sidehengslet Sidehengslet", "Sidehengslet")]
    [InlineData("Dobbel Pocket", "Dobbel Pocket")]
    public void Renser_tekst(string tekst, string? forventet) => Assert.Equal(forventet, DorTypeSkjemaLeser.Rens(tekst));

    [Fact]
    public void Tall_uten_mellomrom_kuttes_ikke() => Assert.Equal(2090, DorTypeSkjemaLeser.Tall("2090"));
}
