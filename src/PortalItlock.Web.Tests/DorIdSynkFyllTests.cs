using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

public class DorIdSynkFyllTests
{
    [Fact]
    public void FyllTomme_fyller_bare_tomme_felt()
    {
        var mal = new DorIdMal { Kode = "ID04", Bredde = 1000, Hoyde = 2100, Brann = "EI30", Lyd = "35 dB", Dorkonstruksjon = "Massiv", ToFloyet = true };
        var dor = new Dor { Dornummer = "48", Bredde = 900, Brann = null };

        Assert.True(DorIdSynk.FyllTomme(mal, dor));

        Assert.Equal(900, dor.Bredde);        // satt på døren, blir stående
        Assert.Equal(2100, dor.Hoyde);
        Assert.Equal("EI30", dor.Brann);
        Assert.Equal("35 dB", dor.Lyd);
        Assert.Equal("Massiv", dor.Dortype);
        Assert.True(dor.ToFloyet);
        Assert.False(DorIdSynk.FyllTomme(mal, dor));
    }
}
