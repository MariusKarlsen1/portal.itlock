using PortalItlock.Web.Models;
using PortalItlock.Web.Services;
using static PortalItlock.Web.Services.TilbudDorFordeling;

namespace PortalItlock.Web.Tests;

// Dørene fordeles på tilbudene: en dør ligger bare i ett tilbud, et tilbud uten
// dørvalg gjelder resten, og montøren kan bare starte på dører i godkjente tilbud.
public class TilbudDorFordelingTests
{
    private static readonly int[] Dorer = [1, 2, 3, 4, 5, 6, 7, 8];
    private static (int, bool)[] Frie(params int[] frigitt) => Dorer.Select(d => (d, frigitt.Contains(d))).ToArray();

    [Fact]
    public void UtenDorvalg_ErIngenDorerLaast()
    {
        var alle = new List<TilbudInfo> { new(1, EndringsmeldingStatus.SendtTilKunde, null) };
        Assert.All(Laaser(alle, Frie()).Values, l => Assert.False(l.ErLaast));
    }

    [Fact]
    public void NesteTilbudUtenValg_FarResten_IkkeDeFemFørste()
    {
        var a = new TilbudInfo(1, EndringsmeldingStatus.Godkjent, [1, 2, 3, 4, 5]);
        var b = new TilbudInfo(2, EndringsmeldingStatus.Utkast, null);
        var alle = new List<TilbudInfo> { a, b };

        Assert.Equal([6, 7, 8], Effektive(b, alle, Dorer).Order());
        Assert.Equal([1, 2, 3, 4, 5], Opptatt(b, alle, Dorer).Keys.Order());
        // Det godkjente tilbudet kan ikke ta dører fra det neste.
        Assert.Equal([6, 7, 8], Opptatt(a, alle, Dorer).Keys.Order());
    }

    [Fact]
    public void Montor_KanBareStartePaGodkjenteDorer()
    {
        var a = new TilbudInfo(1, EndringsmeldingStatus.Godkjent, [1, 2, 3, 4, 5]);
        var b = new TilbudInfo(2, EndringsmeldingStatus.SendtTilKunde, null);
        var laas = Laaser([a, b], Frie());

        Assert.All([1, 2, 3, 4, 5], d => Assert.False(laas[d].ErLaast));
        Assert.All([6, 7, 8], d => Assert.Equal(LaasType.VenterPaGodkjenning, laas[d].Type));
        Assert.Equal(2, laas[6].TilbudId);
    }

    [Fact]
    public void DorUtenTilbud_ErIkkeTilbudt_OgManuellFrigivelseApner()
    {
        var a = new TilbudInfo(1, EndringsmeldingStatus.Godkjent, [1, 2]);
        var laas = Laaser([a], Frie(8));

        Assert.Equal(LaasType.IkkeTilbudt, laas[3].Type);
        Assert.False(laas[8].ErLaast);
    }

    [Fact]
    public void AvslattTilbud_TellerIkke()
    {
        Assert.False(ErRelevant(TilbudType.Tilbud, EndringsmeldingStatus.Avslatt));
        Assert.False(ErRelevant(TilbudType.Opsjon, EndringsmeldingStatus.Utkast));
        Assert.True(ErRelevant(TilbudType.Tilbud, EndringsmeldingStatus.Utkast));
    }

    [Fact]
    public void ToTilbudUtenValg_ErIkkeKonflikt()
    {
        var a = new TilbudInfo(1, EndringsmeldingStatus.Godkjent, null);
        var b = new TilbudInfo(2, EndringsmeldingStatus.Utkast, null);
        Assert.Empty(Opptatt(b, [a, b], Dorer));
    }
}
