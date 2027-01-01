using System.Net;
using System.Text.RegularExpressions;

namespace PortalItlock.Web.Services;

/// <summary>
/// E-post til og fra kunden om et tilbud i Elektro. Hvert sendt tilbud har sin egen svaradresse,
/// så et svar på e-posten havner i riktig samtale (webhooken resend-inbound i Program.cs).
/// </summary>
public static partial class ElektroEpost
{
    public const int MaksInnkommende = 8000;
    private const string Prefiks = "tilbud-";
    // Lås og beslag: svaret havner i Forespørsler.
    private const string LasPrefiks = "svar-";

    /// «tilbud-7-ab12…@full-kontroll.no»
    public static string SvarAdresse(int tenantId, string token) => $"{Prefiks}{tenantId}-{token}@{OrganisasjonOppsett.EpostDomene}";

    public static string LasSvarAdresse(int tenantId, string token) => $"{LasPrefiks}{tenantId}-{token}@{OrganisasjonOppsett.EpostDomene}";

    /// Nøkkelen til tilbudet (samme som i lenken) når e-posten er sendt til en svaradresse.
    public static string? FinnNokkel(IEnumerable<string> mottakere) => Finn(mottakere, Prefiks);

    public static string? FinnLasNokkel(IEnumerable<string> mottakere) => Finn(mottakere, LasPrefiks);

    private static string? Finn(IEnumerable<string> mottakere, string prefiks)
    {
        var slutt = "@" + OrganisasjonOppsett.EpostDomene;
        return mottakere.Where(m => m.StartsWith(prefiks, StringComparison.OrdinalIgnoreCase) && m.EndsWith(slutt, StringComparison.OrdinalIgnoreCase))
            .Select(m => m[prefiks.Length..^slutt.Length].ToLowerInvariant()).FirstOrDefault(n => ElektroService.LesNokkel(n) is not null);
    }

    public static bool Gyldig(string? epost) => !string.IsNullOrWhiteSpace(epost) && Adresse().IsMatch(epost.Trim());

    /// Det kunden selv har skrevet, uten e-posten vår som ligger sitert under.
    /// Er vi i tvil, beholdes teksten: det er verre å miste noe enn å vise for mye.
    public static string Rens(string? tekst, string? html = null)
    {
        var hel = (string.IsNullOrWhiteSpace(tekst) ? FraHtml(html) : tekst).Replace("\r\n", "\n").Replace('\u00a0', ' ').Trim();
        var kutt = Sitat().Match(hel);
        var ny = kutt.Success ? hel[..kutt.Index] : hel;
        ny = string.Join('\n', ny.Split('\n').Where(l => !l.TrimStart().StartsWith('>')));
        ny = MangeLinjer().Replace(ny, "\n\n").Trim();
        if (ny.Length == 0)
        {
            ny = hel;
        }
        return ny.Length > MaksInnkommende ? ny[..MaksInnkommende] + " …" : ny;
    }

    private static string FraHtml(string? html)
    {
        var s = Usynlig().Replace(html ?? "", "");
        s = Linjeskift().Replace(s, "\n");
        return WebUtility.HtmlDecode(Merke().Replace(s, ""));
    }

    [GeneratedRegex(@"^[^@\s<>,;]+@[^@\s<>,;]+\.[^@\s<>,;.]{2,}$")]
    private static partial Regex Adresse();

    // Starten på sitatet: «… skrev … :» med dato eller adresse (Gmail, Apple), «Fra: … Sendt/Dato: …» (Outlook) eller en skillelinje.
    [GeneratedRegex(@"^[ \t>]*(?:(?=[^\n]{0,200}(?:\n[^\n]{0,200})?(?:kl\.|\d{1,2}[:.]\d{2}|@))[^\n]{0,200}(?:\n[^\n]{0,200})?\b(?:skrev|wrote)\b[^\n]{0,200}(?:\n[^\n]{0,200})?:[ \t]*$|\*?(?:Fra|From):\*?[^\n]+\n(?:[^\n]*\n){0,2}?[ \t]*\*?(?:Sendt|Sent|Dato|Date|Til|To):|-{2,}[ \t]*(?:Opprinnelig melding|Original Message|Videresendt melding|Forwarded message)|_{20,})", RegexOptions.Multiline | RegexOptions.IgnoreCase, 500)]
    private static partial Regex Sitat();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MangeLinjer();

    [GeneratedRegex(@"<(style|script|head)\b.*?</\1>|<!--.*?-->", RegexOptions.Singleline | RegexOptions.IgnoreCase, 500)]
    private static partial Regex Usynlig();

    [GeneratedRegex(@"<br\s*/?>|</(?:p|div|tr|li|h\d)>", RegexOptions.IgnoreCase)]
    private static partial Regex Linjeskift();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Merke();
}
