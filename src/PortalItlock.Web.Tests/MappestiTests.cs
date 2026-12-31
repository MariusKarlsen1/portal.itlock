using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class MappestiTests
{
    [Theory]
    [InlineData(@"C:\Users\Ola\Firma AS - Dokumenter\01 Prosjekter\ARX gata 2", @"C:\Users\Ola\Firma AS - Dokumenter\01 Prosjekter\ARX gata 2", "ARX gata 2")]
    [InlineData("  \"C:\\Prosjekter\\Skolen\\\" ", @"C:\Prosjekter\Skolen\", "Skolen")]
    [InlineData("file:///C:/Prosjekter/Nye%20bygg", @"C:\Prosjekter\Nye bygg", "Nye bygg")]
    [InlineData(@"\\server\felles\Prosjekter", @"\\server\felles\Prosjekter", "Prosjekter")]
    public void Leser_mapper(string inn, string sti, string navn)
    {
        Assert.Equal(sti, Mappesti.Les(inn));
        Assert.Equal(navn, Mappesti.Navn(sti));
    }

    [Theory]
    [InlineData("https://firma.sharepoint.com/sites/x")]
    [InlineData("firma.no/mappe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("C:")]
    [InlineData("/etc")]
    [InlineData("")]
    [InlineData(null)]
    public void Annet_er_ikke_mapper(string? inn) => Assert.Null(Mappesti.Les(inn));
}
