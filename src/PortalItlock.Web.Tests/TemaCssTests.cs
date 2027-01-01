using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

public class TemaCssTests
{
    [Fact]
    public void Omfarg_FlytterBruntTilBlaatOgBeholderStatusOgGraa()
    {
        var css = Omfarg(".a{color:#835e41;background:rgba(131, 94, 65, .12)}.w{color:#c98a1e}.g{color:#777777}.r{color:#c0392b}");

        Assert.DoesNotContain("#835e41", css);
        Assert.DoesNotContain("131, 94, 65", css);
        Assert.Contains(", .12)", css);
        Assert.Contains("#c98a1e", css);
        Assert.Contains("#777777", css);
        Assert.Contains("#c0392b", css);
    }

    [Fact]
    public void Flytt_GirBlaaFargeMedOmtrentSammeLyshet()
    {
        var (r, g, b) = TemaCss.Flytt(0x83, 0x5e, 0x41, 214)!.Value;

        Assert.True(b > r && b > g);
        Assert.InRange((r + g + b) / 3, 60, 120);
    }

    [Fact]
    public void Href_BrukerOmfargetFilBareForTemaMedOmfarging()
    {
        Assert.Equal("tema/Marinbla/app.css?v=3", TemaCss.Href(OrganisasjonTema.Marinbla, "app.css", 3));
        Assert.Equal("app.css?v=3", TemaCss.Href(OrganisasjonTema.Standard, "app.css", 3));
        Assert.Equal("app.css?v=3", TemaCss.Href(null, "app.css", 3));
        Assert.Equal("kassa.css?v=3", TemaCss.Href(OrganisasjonTema.Marinbla, "kassa.css", 3));
    }

    [Fact]
    public void Rammer_TarBareStoreHviteBokserMedKant()
    {
        const string css = """
            /* .kommentar { border: 1px solid red; border-radius: 16px; background: #fff } */
            .kort[b-1], .panel[b-1] { border: 1px solid #ddd; border-radius: 18px; background: #fff; }
            @media (max-width: 800px) { .smal { border: 1px solid #ddd; border-radius: 1rem; background-color: var(--itlock-surface); } }
            .pille { border: 1px solid #ddd; border-radius: 999px; background: #fff; }
            .felt { border: 1px solid #ddd; border-radius: 8px; background: #fff; }
            .farget { border: 1px solid #ddd; border-radius: 16px; background: #eee; }
            .utenkant { border-radius: 16px; background: #fff; }
            .kort[b-1]:hover { border: 1px solid #000; border-radius: 18px; background: #fff; }
            """;

        Assert.Equal([".kort[b-1]", ".panel[b-1]", ".smal"], TemaCss.Bokser(css));
        Assert.Contains("border-color: #1B1E24", TemaCss.Rammer("#1B1E24", css));
        Assert.Equal("", TemaCss.Rammer("#1B1E24", ".a{color:red}"));
    }

    [Fact]
    public void MarinblaHvit_HarHvitBakgrunnOgErValgbar()
    {
        Assert.Same(OrganisasjonTema.MarinblaHvit, OrganisasjonTema.FraId("MarinblaHvit"));
        Assert.Equal("#FFFFFF", OrganisasjonTema.MarinblaHvit.Bakgrunn);
        Assert.Equal(OrganisasjonTema.Marinbla.Primaer, OrganisasjonTema.MarinblaHvit.Primaer);
        Assert.Null(OrganisasjonTema.Marinbla.Ramme);
    }

    private static string Omfarg(string css) => TemaCss.Omfarg(css, 214);
}
