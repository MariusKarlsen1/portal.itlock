using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using Xunit;

namespace PortalItlock.Web.Tests;

public class OverforingBeregnerTests
{
    private static Arbeidsordre Ordre() => new() { Id = 112, Tittel = "Adgangskontroll blokk B" };

    [Fact]
    public void Innestaaende_regnes_av_akonto_og_rundes()
    {
        Assert.Equal(1944m, OverforingBeregner.Innestaaende(19440m, 10m));
        Assert.Equal(0m, OverforingBeregner.Innestaaende(19440m, 0m));
        Assert.Equal(0m, OverforingBeregner.Innestaaende(0m, 10m));
    }

    [Fact]
    public void Akonto_med_innestaaende_sender_netto_og_forklarer_i_teksten()
    {
        var (linjer, feil) = TripletexSyncService.ByggOrdrelinjer(Ordre(), [], TripletexOverforingsType.Akonto,
            19440m, "Akonto 2", 1944m, []);

        Assert.Null(feil);
        var l = Assert.Single(linjer);
        Assert.Equal(17496m, l.EnhetsprisEksMva);
        Assert.Equal(1m, l.Antall);
        Assert.StartsWith("Akonto - Akonto 2 (", l.Beskrivelse);
        Assert.Contains("innestående", l.Beskrivelse);
    }

    [Fact]
    public void Akonto_uten_belop_gir_feil()
    {
        var (linjer, feil) = TripletexSyncService.ByggOrdrelinjer(Ordre(), [], TripletexOverforingsType.Akonto, null, null, 0, []);
        Assert.Empty(linjer);
        Assert.NotNull(feil);
    }

    [Fact]
    public void Sluttfaktura_trekker_fra_fakturert_akonto()
    {
        List<TidligereAkonto> tidligere = [new("akonto 1 - Oppstart", 13122m, 1458m, null)];
        var linjer = OverforingBeregner.SluttfakturaLinjer(Ordre(), 48600m, tidligere);

        Assert.Equal(2, linjer.Count);
        Assert.Equal(48600m, linjer[0].Belop);
        Assert.Equal(-13122m, linjer[1].Belop);
        Assert.Contains("frigis", linjer[1].Tekst);
        Assert.Equal(35478m, linjer.Sum(l => l.Belop));
    }

    [Fact]
    public void Sluttfaktura_uten_tidligere_akonto_gir_feil()
    {
        var (_, feil) = TripletexSyncService.ByggOrdrelinjer(Ordre(), [], TripletexOverforingsType.Sluttfaktura, null, null, 0, []);
        Assert.NotNull(feil);
    }

    [Fact]
    public void Anbefalt_valg_folger_situasjonen()
    {
        Assert.Equal(TripletexOverforingsType.Sluttfaktura, OverforingBeregner.Anbefalt(true, true));
        Assert.Equal(TripletexOverforingsType.KunSum, OverforingBeregner.Anbefalt(true, false));
        Assert.Equal(TripletexOverforingsType.AlleLinjer, OverforingBeregner.Anbefalt(false, false));
    }

    [Fact]
    public void Kommentar_til_kunde_er_bestillingsnummeret()
    {
        var o = Ordre();
        o.Bestillingsnummer = " AO-4411 ";
        o.KommentarTilKunde = "Gammel kommentar";
        Assert.Equal("AO-4411", ArbeidsordreOkonomiBeregner.KommentarTilKunde(o));
        o.Bestillingsnummer = null;
        Assert.Equal("Gammel kommentar", ArbeidsordreOkonomiBeregner.KommentarTilKunde(o));
    }

    [Fact]
    public void Importfilen_har_rabatten_i_prisen_og_varenummer_i_teksten()
    {
        var kunde = new Kunde { Navn = "Testkunde Bygg AS", TripletexKundenummer = "10045" };
        List<TripletexService.OrdreLinjeInput> linjer =
        [
            new("iLOQ S50 sylinder", 2, 1000m, "S50-C", null, 10m),
            new("Montasje", 1.5m, 890m),
        ];

        var csv = TripletexOrdreCsvService.Lag(Ordre(), kunde, linjer);
        var rader = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, rader.Length);
        // Nøyaktig overskriftene i Tripletex' eksempelfil, og ingen kundeopplysninger ut over nummeret.
        Assert.Equal("ORDER NO;ORDER DATE;CUSTOMER NO;DELIVERY DATE;ORDER LINE - DESCRIPTION;ORDER LINE - UNIT PRICE;ORDER LINE - COUNT;ORDER LINE - VAT CODE", rader[0]);
        Assert.Matches(@"^112;\d{4}-\d\d-\d\d;10045;\d{4}-\d\d-\d\d;", rader[1]);
        Assert.DoesNotContain("Testkunde", csv);
        Assert.EndsWith(";S50-C iLOQ S50 sylinder;900;2;3", rader[1]);
        Assert.EndsWith(";Montasje;890;1,5;3", rader[2]);
        Assert.StartsWith("112;;;;Montasje", rader[2]);
    }

    [Fact]
    public void Importfilen_taaler_minus_spesialtegn_og_linjeskift()
    {
        var o = Ordre();
        o.Bestillingsnummer = "AO-4411";
        var kunde = new Kunde { Navn = "Testkunde Bygg AS", TripletexKundenummer = "10045" };
        var csv = TripletexOrdreCsvService.Lag(o, kunde,
        [
            new("Dør 1–4; hovedinngang\nplan 2", 1, 1000m),
            new("Fradrag akonto", 1, -1944.5m),
        ]);
        var rader = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, rader.Length);
        Assert.Contains(";COMMENTS;", rader[0]);
        Assert.Contains(";AO-4411;", rader[1]);
        Assert.Contains(";Dør 1–4, hovedinngang plan 2;1000;1;3", rader[1]);
        Assert.EndsWith(";Fradrag akonto;-1944,5;1;3", rader[2]);
        Assert.All(rader, r => Assert.Equal(rader[0].Count(t => t == ';'), r.Count(t => t == ';')));

        var fil = TripletexOrdreCsvService.TilFil(csv);
        Assert.Equal((byte)'O', fil[0]);
        Assert.Contains((byte)0xF8, fil);
        Assert.DoesNotContain((byte)'?', fil);
    }
}
