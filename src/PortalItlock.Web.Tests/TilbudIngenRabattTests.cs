using PortalItlock.Web.Components.Pages;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Tests;

// Varer merket «ingen rabatt tilgjengelig» selges alltid til veiledende pris på tilbud,
// også når prisene oppdateres og tilbudet bruker påslag eller dekningsgrad.
public class TilbudIngenRabattTests
{
    [Fact]
    public void IngenRabatt_GirAlltidVeiledende()
    {
        var kabel = new Component { Navn = "Kabel", IngenRabattTilgjengelig = true, PrisVeiledende = 45 };
        Assert.Equal(45m, TilbudSkjema.FastVeiledende(kabel, 40));

        // Uten veiledende på varen brukes linjens veiledende.
        kabel.PrisVeiledende = null;
        Assert.Equal(40m, TilbudSkjema.FastVeiledende(kabel, 40));

        // Uten veiledende i det hele tatt regnes prisen som før.
        Assert.Null(TilbudSkjema.FastVeiledende(kabel, null));

        // Vanlige varer regnes som før.
        Assert.Null(TilbudSkjema.FastVeiledende(new Component { Navn = "Sylinder", PrisVeiledende = 900 }, 900));
    }
}
