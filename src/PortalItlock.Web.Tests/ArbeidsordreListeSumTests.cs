using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Summen i listene (Klar til fakturering, Fakturert, oversikten) skal være den
// samme som på fanen Ordrelinjer for ordre uten tilbud.
public class ArbeidsordreListeSumTests
{
    [Fact]
    public void DirekteOrdre_SummenErLikOrdrelinjene()
    {
        var koder = new List<PrisKode>
        {
            new() { Id = 1, Kode = "TA100", Navn = "Montasje", Type = PrisKodeType.Arbeid, Enhet = PrisKodeEnhet.Time, ErMontasje = true, Aktiv = true, Kostpris = 550, Salgspris = 950 },
        };
        var ordre = new Arbeidsordre
        {
            Tittel = "Kjerjaneset alarmer",
            Timeregistreringer = [new Timeregistrering { Start = TimeSpan.FromHours(8), Slutt = TimeSpan.FromHours(10) }],
            KodeLinjer = [new ArbeidsordreKodeLinje { Kode = "LK101", Navn = "Lokal kjøring Egersund", Type = PrisKodeType.Kjoring, Enhet = PrisKodeEnhet.Stk, Antall = 1, Kostpris = 100, Salgspris = 350 }],
            // Utprisen på montasjen er overstyrt på ordren.
            ArbeidOverstyringJson = ArbeidsordreOkonomiBeregner.SkrivOverstyring(new() { ["TA100"] = new() { Utpris = 1180 } }),
        };

        Assert.Equal(2710m, ArbeidsordreBeregningHelper.BeregnVareSum(ordre, koder));
        Assert.Equal(1200m, ArbeidsordreBeregningHelper.BeregnVareKost(ordre, koder));
    }
}
