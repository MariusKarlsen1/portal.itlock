using PortalItlock.Web.Models;

namespace PortalItlock.Web.Tests;

public class VedleggOppsettTests
{
    [Fact]
    public void Uten_oppsett_brukes_standardmappene_og_tom_tekst_gir_ingen()
    {
        Assert.Equal(VedleggOppsett.Standard, VedleggOppsett.Les(null));
        Assert.Empty(VedleggOppsett.Les(" \r\n "));
    }

    [Fact]
    public void Navnene_ryddes()
    {
        Assert.Equal(["Brann", "FDV"], VedleggOppsett.Les("  Brann \r\n\r\nFDV\r\nbrann\nUkategorisert"));
        Assert.Equal(60, VedleggOppsett.Les(new string('a', 80))[0].Length);
        Assert.Equal(VedleggOppsett.MaksMapper, VedleggOppsett.Les(string.Join('\n', Enumerable.Range(1, 50))).Count);
    }
}
