using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Rekkefølgen på byggetrinnene i et prosjekt. Begge metodene sier om noe ble endret.
public static class ByggetrinnRekkefolge
{
    /// Byggetrinnet tar plassen til det man slapp på: drar man nedover havner det etter, oppover foran.
    public static bool FlyttTil(IEnumerable<ProsjektByggetrinn> alle, string navn, string mal)
    {
        var rekke = Sortert(alle);
        var fra = rekke.FindIndex(b => b.Navn == navn);
        var til = rekke.FindIndex(b => b.Navn == mal);
        if (fra < 0 || til < 0 || fra == til)
        {
            return false;
        }

        var b = rekke[fra];
        rekke.RemoveAt(fra);
        rekke.Insert(til, b);
        for (var i = 0; i < rekke.Count; i++)
        {
            rekke[i].Rekkefolge = i;
        }
        return true;
    }

    public static bool Flytt(IEnumerable<ProsjektByggetrinn> alle, string navn, int retning)
    {
        var rekke = Sortert(alle);
        var nabo = rekke.FindIndex(b => b.Navn == navn) is var i and >= 0 ? i + retning : -1;
        return nabo >= 0 && nabo < rekke.Count && FlyttTil(rekke, navn, rekke[nabo].Navn);
    }

    private static List<ProsjektByggetrinn> Sortert(IEnumerable<ProsjektByggetrinn> alle) =>
        alle.OrderBy(b => b.Rekkefolge).ThenBy(b => b.Navn).ToList();
}
