using PortalItlock.Web.Components;
using PortalItlock.Web.Models;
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
    [InlineData("Plukkliste - Skolen (Godkjente tilbud) - 01.01.2027 20.15.pdf", "Godkjente tilbud")]
    [InlineData("Plukkliste - Skolen (Tilbud 1001) - 01.01.2027 20.15.pdf", "Tilbud 1001")]
    [InlineData("gammel.pdf", null)]
    public void Gjelder_LesesFraFilnavnet(string navn, string? forventet) => Assert.Equal(forventet, LagredeVersjoner.Gjelder(navn));

    [Fact]
    public void ErUendret_SammenlignerBareMedSammeUtvalg()
    {
        List<LagretPdfLinje> linjer = [new("Låskasse", 2, null), new("Vrider", 1, null)];
        LagretPdf Pdf(string navn, int dag, string? json) => new() { EntityType = "Plukkliste", EntityId = 1, Navn = navn, Data = [], DataJson = json, OpprettetDato = new(2027, 1, dag) };
        var json = System.Text.Json.JsonSerializer.Serialize(linjer);
        List<LagretPdf> lagrede = [Pdf("Plukkliste - Skolen (ny) - 01.01.2027 10.00.pdf", 1, json), Pdf("Plukkliste - Skolen (ny) (byggetrinn 1) - 02.01.2027 10.00.pdf", 2, "[]")];

        Assert.True(LagredeVersjoner.ErUendret(lagrede, "Plukkliste - Skolen (ny)", [linjer[1], linjer[0]]));
        Assert.False(LagredeVersjoner.ErUendret(lagrede, "Plukkliste - Skolen (ny)", [new("Låskasse", 3, null), linjer[1]]));
        Assert.False(LagredeVersjoner.ErUendret(lagrede, "Plukkliste - Skolen (ny) (byggetrinn 1)", linjer));
        Assert.False(LagredeVersjoner.ErUendret(lagrede, "Plukkliste - Skolen (ny) (Tilbud 1001)", linjer));
        Assert.False(LagredeVersjoner.ErUendret([Pdf("Plukkliste - Skolen (ny) - 01.01.2027 10.00.pdf", 1, null)], "Plukkliste - Skolen (ny)", linjer));
    }
}
