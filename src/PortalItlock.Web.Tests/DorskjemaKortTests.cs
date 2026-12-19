using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

// Revit-dørskjema med ett kort per Dør ID («ID01», Antall:, Bredde:, Slagretning:, Dørnummer ...).
public class DorskjemaKortTests
{
    private static PdfTekst.Ord O(double x, double y, string t, double h = 7.4) => new(1, x, y, x + t.Length * 4, y + h, t);

    [Fact]
    public void Leser_kort_med_dornumre_og_slag()
    {
        var ord = new List<PdfTekst.Ord>
        {
            O(0, 0, "ID01", 20),
            O(230, 40, "Antall:"), O(310, 40, "2stk"),
            O(230, 60, "Bredde:"), O(310, 60, "890mm"),
            O(230, 80, "Høyde:"), O(310, 80, "2090mm"),
            O(230, 100, "Lydklasse:"), O(310, 100, "38"), O(325, 100, "dB"),
            O(230, 120, "Brannklasse:"), O(310, 122, "-"),
            O(230, 140, "Farge:"), O(310, 140, "NCS5000-N"),
            O(230, 160, "Slagretning:"), O(310, 160, "Høyre:"), O(340, 160, "1Stk."), O(370, 160, "Venstre:"), O(410, 160, "1Stk."),
            O(0, 360, "Dørnummer"), O(75, 360, "018,175"),
            O(0, 410, "Merknader:"), O(75, 410, "-"),
            O(-80, 100, "890")
        };
        var typer = DorTypeSkjemaLeser.SlaSammen(DorTypeSkjemaLeser.LesKort(new PdfTekst.Side(1, 900, 600, ord)));

        var t = Assert.Single(typer);
        Assert.Equal("ID01", t.Kode);
        Assert.Equal(890, t.Bredde);
        Assert.Equal(2090, t.Hoyde);
        Assert.Equal("38 dB", t.Lyd);
        Assert.Null(t.Brann);
        Assert.Equal("NCS5000-N", t.Farge);
        Assert.Equal(1, t.AntallH);
        Assert.Equal(1, t.AntallV);
        Assert.Equal(["018", "175"], t.Dornumre);
    }
}
