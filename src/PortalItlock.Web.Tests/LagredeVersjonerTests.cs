using PortalItlock.Web.Components;
using Xunit;

namespace PortalItlock.Web.Tests;

public class LagredeVersjonerTests
{
    [Theory]
    [InlineData("FDV - Skolen - 01.01.2027 20.15.pdf", "Hele prosjektet")]
    [InlineData("FDV - Skolen (byggetrinn 2) - 01.01.2027 20.15.pdf", "Byggetrinn 2")]
    [InlineData("FDV - Skolen (ny) (byggetrinn Fløy A) - 01.01.2027 20.15.pdf", "Byggetrinn Fløy A")]
    [InlineData("Beslagsliste - Skolen (byggetrinn 1, 2) - 01.01.2027 20.15.pdf", "Byggetrinn 1, 2")]
    [InlineData("Beslagsliste - Skolen (1, 2) - 01.01.2027 20.15.pdf", null)]
    [InlineData("gammel.pdf", null)]
    public void Gjelder_LesesFraFilnavnet(string navn, string? forventet) => Assert.Equal(forventet, LagredeVersjoner.Gjelder(navn));
}
