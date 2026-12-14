using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;

namespace PortalItlock.Web.Services;

// Fargene på en tilbudsforside: hovedfargen, en mørkere utgave til tekst når fargen er
// lys, og feltene bak (lys tone av fargen, litt mer farge, grått eller egen farge).
public sealed partial record ForsideFarger(string Hoved, string Tekst, string Felt, string Felt2, string Mellom)
{
    public const string Gra = "#F1F2F4";

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Hex();

    public static bool ErFarge(string? hex) => hex is not null && Hex().IsMatch(hex);

    // Gyldig felt-valg: "lys", "middels", "gra" eller en farge. Alt annet blir "lys".
    public static string RensFelt(string? felt) => felt is "middels" or "gra" || ErFarge(felt) ? felt! : "lys";

    public static ForsideFarger Lag(string farge, string? felt)
    {
        if (!ErFarge(farge))
        {
            farge = "#1F4E8C";
        }
        var tekst = farge;
        for (var k = 1.0; Kontrast(tekst, "#FFFFFF") < 5 && k > 0.2;)
        {
            k -= 0.04;
            tekst = Morkere(farge, k);
        }

        var (f1, f2) = RensFelt(felt) switch
        {
            "lys" => (Bland(farge, 0.10), Bland(farge, 0.20)),
            "middels" => (Bland(farge, 0.20), Bland(farge, 0.32)),
            "gra" => (Gra, "#E2E5E9"),
            var egen => Egen(egen)
        };
        return new ForsideFarger(farge, tekst, f1, f2, Bland(farge, 0.34));
    }

    // Egen feltfarge gjøres lys nok til at teksten på den kan leses.
    private static (string, string) Egen(string hex)
    {
        var x = hex;
        for (var k = 1.0; Lyshet(x) < 0.55 && k > 0.1;)
        {
            k -= 0.04;
            x = Bland(hex, k);
        }
        return (x, Morkere(x, 0.93));
    }

    public static string Bland(string hex, double andel) => Endre(hex, v => 255 - (255 - v) * andel);
    private static string Morkere(string hex, double k) => Endre(hex, v => v * k);

    private static string Endre(string hex, Func<double, double> f)
    {
        var c = SKColor.Parse(hex);
        byte D(byte v) => (byte)Math.Clamp(Math.Round(f(v)), 0, 255);
        return $"#{D(c.Red):X2}{D(c.Green):X2}{D(c.Blue):X2}";
    }

    private static double Lyshet(string hex)
    {
        var c = SKColor.Parse(hex);
        static double L(byte b) { var v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.Red) + 0.7152 * L(c.Green) + 0.0722 * L(c.Blue);
    }

    public static double Kontrast(string a, string b)
    {
        var (x, y) = (Lyshet(a), Lyshet(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}

// Det som står på forsiden.
public sealed record ForsideInnhold(
    RapportProfil Org, PdfLogo Logo, string Nummerlinje, string Tittel, string? Undertittel,
    string? KundeNavn, IReadOnlyList<string> KundeLinjer, string? KontaktNavn, IReadOnlyList<string> KontaktLinjer,
    IReadOnlyList<(string Navn, string Verdi)> Fakta, byte[]? Bilde,
    // Overskriftene endres når forsiden brukes på andre dokumenter (f.eks. FDV).
    string KundeEtikett = "Tilbud til", string FaktaEtikett = "Om tilbudet",
    // Ekstra blokk (FDV: «Service og feil» med telefon og e-post). Null = ingen.
    string? EkstraEtikett = null, IReadOnlyList<string>? EkstraLinjer = null,
    string KontaktEtikett = "Din kontakt hos oss");

public enum ForsideJustering { Venstre, Midt, Hoyre }

// Hvor alt står på en forside. Vannrett i prosent av bredden, loddrett i prosent av høyden.
// Svg ligger bak alt, SvgOver ligger over bildet. Begge har viewBox 0 0 100 141.43.
public sealed class ForsideOppsett
{
    public ForsideJustering LogoPlass { get; init; } = ForsideJustering.Hoyre;
    public float LogoMarg { get; init; } = 9;
    public float LogoTopp { get; init; } = 6;
    public float LogoBredde { get; init; } = 21;
    public bool LogoHvit { get; init; }
    public bool LogoPaFelt { get; init; }

    public float TittelV { get; init; } = 9;
    public float TittelH { get; init; } = 9;
    public float TittelTopp { get; init; }
    public float TittelBunn { get; init; }
    public bool TittelMidt { get; init; }
    public bool TittelStrek { get; init; }
    public float TittelStorrelse { get; init; } = 39;

    // Bildet: venstre, topp, høyre og bunn kant.
    public (float V, float T, float H, float B) Bilde { get; init; } = (9, 35, 91, 73);
    public float BildeRunding { get; init; }
    public bool BildeRundt { get; init; }

    // Infofeltet: tre kolonner nederst, eller under hverandre i et felt på siden.
    public float InfoV { get; init; } = 9;
    public float InfoH { get; init; } = 9;
    public float InfoBunn { get; init; } = 9.5f;
    public bool InfoStablet { get; init; }
    public bool InfoFirma { get; init; }
    public bool Bunnlinje { get; init; } = true;
    public float BunnH { get; init; } = 9;

    public string Svg { get; init; } = "";
    public string SvgOver { get; init; } = "";
}

public sealed record ForsideMal(string Id, string Navn, Func<ForsideFarger, bool, ForsideOppsett> Lag);

// Forsidene organisasjonen kan velge mellom (Oppsett → Maler → Tilbudsforsider). Logo, navn
// og farge kommer fra organisasjonen, så alle malene passer for alle.
public static class TilbudForsider
{
    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static double Y(double prosent) => prosent * 1.41429;

    private static string Rekt(double x, double y, double b, double h, string fyll) => $"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(b)}\" height=\"{N(h)}\" fill=\"{fyll}\"/>";
    private static string Sirkel(double cx, double cy, double r, string fyll, double? tett = null) => $"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(r)}\" fill=\"{fyll}\"{(tett is { } t ? $" fill-opacity=\"{N(t)}\"" : "")}/>";
    private static string Ring(double cx, double cy, double r, string farge, double tykk = 0.17) => $"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(r)}\" fill=\"none\" stroke=\"{farge}\" stroke-width=\"{N(tykk)}\"/>";
    private static string Strek(string d, string farge, double tykk) => $"<path d=\"{d}\" fill=\"none\" stroke=\"{farge}\" stroke-width=\"{N(tykk)}\"/>";
    private static string Flate(string d, string fyll) => $"<path d=\"{d}\" fill=\"{fyll}\"/>";

    // Prikker som tones ut: tetthet(x, y) gir 0-1 for hvert punkt.
    private static string Prikker(ForsideFarger f, double x0, double y0, double x1, double y1, Func<double, double, double> tetthet)
    {
        var s = new StringBuilder();
        for (var y = y0 + 1.2; y < y1; y += 2.4)
        {
            for (var x = x0 + 1.2; x < x1; x += 2.4)
            {
                var t = Math.Clamp(tetthet(x, y), 0, 1);
                if (t > 0.04)
                {
                    s.Append(Sirkel(x, y, 0.42, ForsideFarger.Bland(f.Mellom, t)));
                }
            }
        }
        return s.ToString();
    }

    // Prikker fra hjørnet oppe til venstre, over et felt på b × h.
    private static string PrikkHjorne(ForsideFarger f, double x0, double b, double h) =>
        Prikker(f, x0, 0, x0 + b, h, (x, y) => 1 - (Math.Sqrt(Math.Pow((x - x0) / b, 2) + Math.Pow(y / h, 2)) * 1 - 0.14) / 0.85);

    private const string Kant = "#B8BEC6";

    private static string Hjorner(ForsideFarger f, double lengde, double runding)
    {
        double v = 5, h = 95, t = Y(3.6), b = Y(96.4), r = runding, l = lengde;
        string Bue(double x, double y) => r > 0 ? $"Q{N(x)} {N(y)} " : $"L{N(x)} {N(y)} L";
        return Strek(
            $"M{N(v)} {N(t + l)}L{N(v)} {N(t + r)}{Bue(v, t)}{N(v + r)} {N(t)}L{N(v + l)} {N(t)}" +
            $"M{N(h - l)} {N(t)}L{N(h - r)} {N(t)}{Bue(h, t)}{N(h)} {N(t + r)}L{N(h)} {N(t + l)}" +
            $"M{N(v)} {N(b - l)}L{N(v)} {N(b - r)}{Bue(v, b)}{N(v + r)} {N(b)}L{N(v + l)} {N(b)}" +
            $"M{N(h - l)} {N(b)}L{N(h - r)} {N(b)}{Bue(h, b)}{N(h)} {N(b - r)}L{N(h)} {N(b - l)}", f.Hoved, 0.3);
    }

    public static readonly IReadOnlyList<ForsideMal> Alle =
    [
        new("midtstilt", "Midtstilt", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = b ? 5 : 8, LogoBredde = b ? 21 : 27,
            TittelMidt = true, TittelStrek = true, TittelTopp = b ? 17.5f : 36, TittelBunn = b ? 35 : 70, Bilde = (9, 36, 91, 74)
        }),
        new("felt-hoyre", "Felt til høyre", (f, b) => new()
        {
            LogoMarg = 7, LogoPaFelt = true, TittelV = 8, TittelH = 40, TittelTopp = b ? 18 : 37, TittelBunn = b ? 46 : 80, Bilde = (0, 48, 64, 100),
            InfoStablet = true, InfoFirma = true, InfoV = 70, InfoH = 6, InfoBunn = 6, Bunnlinje = false, Svg = Rekt(64, 0, 36, 142, f.Felt)
        }),
        new("farget-kant", "Farget kant", (f, b) => new()
        {
            TittelV = 11, TittelTopp = b ? 18 : 38, TittelBunn = b ? 34 : 72, Bilde = (2.4f, 35, 100, 72), InfoV = 11, Svg = Rekt(0, 0, 2.4, 142, f.Hoved)
        }),
        new("tynn-ramme", "Tynn ramme", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = 2.2f, LogoBredde = 24, LogoHvit = true, TittelV = 11, TittelH = 11, TittelMidt = true,
            TittelTopp = b ? 17.5f : 37, TittelBunn = b ? 33 : 70, Bilde = (11, 34, 89, 72), InfoV = 11, InfoH = 11, InfoBunn = 7, Bunnlinje = false,
            Svg = Strek($"M5.1 {N(Y(3.6))}H94.9V{N(Y(96.4))}H5.1Z", Kant, 0.17)
        }),
        new("farget-hjorne", "Farget hjørne", (f, b) => new()
        {
            TittelTopp = b ? 18 : 37, TittelBunn = b ? 34 : 66,
            Svg = b ? "" : Flate($"M100 {N(Y(57))}V{N(Y(78))}H70Z", f.Hoved), SvgOver = b ? Flate($"M100 {N(Y(64))}V{N(Y(76.5))}H82Z", f.Hoved) : ""
        }),
        new("prikker", "Prikker", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Venstre, TittelH = b ? 9 : 34, TittelTopp = b ? 18 : 37, TittelBunn = b ? 34 : 70,
            Svg = Prikker(f, 66, 0, 100, Y(76), (x, y) => (x - 67) / 32 * Math.Min(1, (Y(77) - y) / Y(22)))
        }),
        new("ringer", "Ringer", (f, b) => new()
        {
            TittelTopp = b ? 18 : 30, TittelBunn = b ? 34 : 50,
            Svg = b ? Ring(7, 6.7, 23, f.Mellom) + Ring(7, 6.7, 15, f.Mellom)
                : Ring(87, 103, 35, f.Mellom) + Ring(87, 103, 23, f.Mellom) + Rekt(0, Y(75), 100, 40, "#FFFFFF")
        }),
        new("lys-sirkel", "Lys sirkel", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = 5, LogoBredde = 22, TittelV = 19, TittelH = 19, TittelMidt = true,
            TittelTopp = b ? 18 : 41, TittelBunn = b ? 34 : 60, Bilde = (9, 36, 91, 74), Svg = Sirkel(50, Y(b ? 13 : 23.5) + 36, 36, f.Felt)
        }),
        new("hjornemerker", "Hjørnemerker", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = b ? 7 : 8, LogoBredde = b ? 20 : 26, TittelV = 11, TittelH = 11, TittelMidt = true,
            TittelTopp = b ? 20 : 37, TittelBunn = b ? 36 : 70, Bilde = (11, 37, 89, 72), InfoV = 11, InfoH = 11, InfoBunn = 7, Bunnlinje = false, Svg = Hjorner(f, 9, 0)
        }),
        new("rundt-bilde", "Rundt bilde", (f, b) => new()
        {
            TittelH = b ? 56 : 38, TittelTopp = 38, TittelBunn = 66, TittelStorrelse = b ? 27 : 39, Bilde = (46, 29.3f, 104, 70.3f), BildeRundt = true,
            Svg = Sirkel(b ? 75 : 81, Y(27) + 33, 33, f.Felt)
        }),
        new("buet-bunn", "Buet lys bunn", (f, b) => new()
        {
            TittelTopp = b ? 17.5f : 36, TittelBunn = b ? 33 : 68, Bilde = (9, 33.5f, 91, 70), BildeRunding = 8,
            Svg = Flate("M-25 126A75 25 0 0 1 125 126V143H-25Z", f.Felt)
        }),
        new("to-sirkler", "To sirkler", (f, b) => new()
        {
            TittelTopp = b ? 18 : 37, TittelBunn = b ? 34 : 72,
            Svg = b ? Sirkel(4, 1.6, 20, f.Felt) + Sirkel(22, -3.6, 12, f.Felt2, 0.75) : Sirkel(7, 3.5, 29, f.Felt) + Sirkel(33, -0.4, 18, f.Felt2, 0.75)
        }),
        new("runde-hjorner", "Runde hjørnemerker", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = b ? 7 : 8, LogoBredde = b ? 20 : 26, TittelV = 13, TittelH = 13, TittelMidt = true,
            TittelTopp = b ? 20 : 38, TittelBunn = b ? 36 : 70, Bilde = (11, 37, 89, 72), BildeRunding = 8, InfoV = 11, InfoH = 11, InfoBunn = 7, Bunnlinje = false, Svg = Hjorner(f, 11, 3)
        }),
        new("to-hjorner", "To hjørnemerker", (f, b) => new()
        {
            LogoMarg = 11, LogoTopp = 8, TittelV = 11, TittelH = 11, TittelTopp = b ? 20 : 38, TittelBunn = b ? 35.5f : 72, Bilde = (11, 37, 89, 72),
            InfoV = 11, InfoH = 11, InfoBunn = 7, Bunnlinje = false,
            Svg = Strek($"M5 {N(Y(3.6) + 30)}V{N(Y(3.6))}H35M65 {N(Y(96.4))}H95V{N(Y(96.4) - 30)}", f.Hoved, 0.4)
        }),
        new("kant-prikker", "Farget kant og prikker", (f, b) => new()
        {
            TittelV = 11, TittelTopp = b ? 18 : 37, TittelBunn = b ? 34 : 72, Bilde = (11, 35, 91, 73), InfoV = 11,
            Svg = PrikkHjorne(f, 2.4, b ? 34 : 52, Y(b ? 17 : 34)) + Rekt(0, 0, 2.4, 142, f.Hoved)
        }),
        new("sirkel-logo", "Lys sirkel bak logoen", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoPaFelt = true, LogoTopp = b ? 5 : 8, LogoBredde = b ? 20 : 25, TittelV = 13, TittelH = 13, TittelMidt = true,
            TittelTopp = b ? 20 : 40, TittelBunn = b ? 36 : 72, Bilde = (9, 37, 91, 74), BildeRunding = 8, Svg = b ? Sirkel(50, 3, 20, f.Felt) : Sirkel(50, 10.6, 29, f.Felt)
        }),
        new("prikker-topp", "Prikker øverst", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = 4.6f, LogoBredde = b ? 20 : 24, LogoHvit = true, TittelV = 13, TittelH = 13, TittelMidt = true,
            TittelTopp = b ? 19 : 38, TittelBunn = b ? 35 : 72, Bilde = (9, 36, 91, 74), Svg = Prikker(f, -0.4, 0, 100, Y(b ? 16 : 27), (x, y) => 1 - y / Y(b ? 15 : 25))
        }),
        new("prikker-kant", "Prikker med farget kant", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Venstre, TittelH = b ? 15 : 33, TittelTopp = b ? 18 : 37, TittelBunn = b ? 34 : 72,
            Svg = Prikker(f, 71.6, 0, 97.6, Y(75.5), (x, y) => (x - 72) / 26) + Rekt(97.6, 0, 2.4, 142, f.Hoved)
        }),
        new("apen-ramme", "Åpen ramme", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Midt, LogoTopp = b ? 4.5f : 6, LogoBredde = b ? 21 : 27, TittelV = 13, TittelH = 13, TittelMidt = true,
            TittelTopp = b ? 20 : 38, TittelBunn = b ? 35.5f : 70, Bilde = (11, 37, 89, 72), InfoV = 11, InfoH = 11, InfoBunn = 7, Bunnlinje = false,
            Svg = Strek($"M23 {N(Y(b ? 11 : 13))}H5V{N(Y(96.4))}H95V{N(Y(b ? 11 : 13))}H77", Kant, 0.17)
        }),
        new("felt-bue", "Felt til høyre med bue", (f, b) => new()
        {
            LogoPlass = ForsideJustering.Venstre, TittelH = 41, TittelTopp = b ? 18 : 37, TittelBunn = b ? 36 : 72, Bilde = (0, 37, 58, 73),
            InfoStablet = true, InfoFirma = true, InfoV = 72, InfoH = 5, InfoBunn = 6, Bunnlinje = false,
            Svg = $"<ellipse cx=\"98\" cy=\"{N(Y(50))}\" rx=\"35\" ry=\"{N(Y(60))}\" fill=\"{f.Felt}\"/>"
        }),
        new("felt-venstre", "Felt til venstre med kant", (f, b) => new()
        {
            LogoMarg = 9, TittelV = 41, TittelH = 7, TittelTopp = b ? 18 : 38, TittelBunn = b ? 36 : 80, Bilde = (34.6f, 37, 100, 77),
            InfoStablet = true, InfoFirma = true, InfoV = 6, InfoH = 71, InfoBunn = 6, Bunnlinje = false,
            Svg = Rekt(0, 0, 34, 142, f.Felt) + Rekt(34, 0, 0.6, 142, f.Hoved)
        }),
    ];

    public static ForsideMal? Finn(string? id) => string.IsNullOrWhiteSpace(id) ? null : Alle.FirstOrDefault(m => m.Id == id);

    private const float B = 595.28f, H = 841.89f;
    private static float X(float prosent) => prosent * B / 100f;
    private static float YPt(float prosent) => prosent * H / 100f;
    private static readonly Color Blekk = Color.FromHex("#292927");
    private static readonly Color Dempet = Color.FromHex("#5A6069");

    private static string SvgSide(string innhold) => $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"595\" height=\"842\" viewBox=\"0 0 100 141.43\">{innhold}</svg>";

    public static void Tegn(IDocumentContainer doc, ForsideMal mal, ForsideFarger f, ForsideInnhold d)
    {
        var medBilde = d.Bilde is { Length: > 0 };
        var o = mal.Lag(f, medBilde);
        doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(0);
            page.DefaultTextStyle(x => x.FontSize(9.4f).FontColor(Blekk).LineHeight(1.35f));
            if (o.Svg.Length > 0)
            {
                page.Background().Svg(SvgSide(o.Svg)).FitArea();
            }
            page.Content().Layers(lag =>
            {
                lag.PrimaryLayer().Extend();
                if (medBilde)
                {
                    Bilde(lag.Layer(), o, d.Bilde!);
                }
                if (o.SvgOver.Length > 0)
                {
                    lag.Layer().Svg(SvgSide(o.SvgOver)).FitArea();
                }
                Logo(lag.Layer(), o, f, d);
                Tittel(lag.Layer(), o, f, d);
                if (o.InfoStablet)
                {
                    lag.Layer().PaddingLeft(X(o.InfoV)).PaddingRight(X(o.InfoH)).PaddingBottom(YPt(o.InfoBunn)).AlignBottom().Element(e => InfoStablet(e, f, d, o.InfoFirma));
                }
                else
                {
                    lag.Layer().PaddingLeft(X(o.InfoV)).PaddingRight(X(o.InfoH)).PaddingBottom(YPt(o.InfoBunn)).AlignBottom().Element(e => Info(e, f, d));
                }
                if (o.Bunnlinje)
                {
                    lag.Layer().PaddingLeft(X(o.InfoV)).PaddingRight(X(o.BunnH)).PaddingBottom(YPt(3.4f)).AlignBottom().Element(e => Bunnlinje(e, d.Org));
                }
            });
        });
    }

    private static void Bilde(IContainer c, ForsideOppsett o, byte[] data)
    {
        var (v, t, h, b) = o.Bilde;
        var bredde = X(h - v);
        var hoyde = o.BildeRundt ? bredde : YPt(b - t);
        var boks = c.PaddingLeft(X(v)).PaddingTop(YPt(t)).AlignLeft().AlignTop().Unconstrained().Width(bredde).Height(hoyde);
        if (o.BildeRundt)
        {
            boks = boks.CornerRadius(bredde / 2);
        }
        else if (o.BildeRunding > 0)
        {
            boks = boks.CornerRadius(o.BildeRunding);
        }
        if (TilbudForsidebilde.Beskjaer(data, (int)(bredde * 2.4f), (int)(hoyde * 2.4f)) is { } bilde)
        {
            boks.Image(bilde).FitUnproportionally();
        }
    }

    private static void Logo(IContainer c, ForsideOppsett o, ForsideFarger f, ForsideInnhold d)
    {
        var bredde = X(o.LogoBredde);
        var boks = c.PaddingHorizontal(X(o.LogoMarg)).PaddingTop(YPt(o.LogoTopp)).AlignTop();
        boks = o.LogoPlass switch { ForsideJustering.Midt => boks.AlignCenter(), ForsideJustering.Hoyre => boks.AlignRight(), _ => boks.AlignLeft() };
        if (o.LogoHvit)
        {
            boks = boks.Background(Colors.White).PaddingHorizontal(12).PaddingVertical(6);
        }
        boks.Width(d.Org.HarLogo ? bredde * 1.15f : bredde * 1.45f).Column(k =>
        {
            IContainer Plass(IContainer x) => o.LogoPlass switch { ForsideJustering.Midt => x.AlignCenter(), ForsideJustering.Hoyre => x.AlignRight(), _ => x.AlignLeft() };
            if (d.Org.HarLogo)
            {
                k.Item().Element(Plass).Element(e => d.Org.TegnLogoForside(e, d.Logo, bredde, bredde * 0.5f, o.LogoPaFelt ? f.Felt : "#FFFFFF"));
                k.Item().PaddingTop(7);
            }
            var t = k.Item().Text(d.Org.Navn).Bold().FontSize(d.Org.HarLogo ? 10.5f : 15).LineHeight(1.2f);
            _ = o.LogoPlass switch { ForsideJustering.Midt => t.AlignCenter(), ForsideJustering.Hoyre => t.AlignRight(), _ => t.AlignLeft() };
        });
    }

    private static void Tittel(IContainer c, ForsideOppsett o, ForsideFarger f, ForsideInnhold d)
    {
        var bredde = X(100 - o.TittelV - o.TittelH);
        var hoyde = YPt(o.TittelBunn - o.TittelTopp);
        var storrelse = TittelStorrelse(d.Tittel, bredde, hoyde - 46, o.TittelStorrelse);
        c.PaddingLeft(X(o.TittelV)).PaddingTop(YPt(o.TittelTopp)).AlignLeft().AlignTop().Width(bredde).MaxHeight(hoyde).ScaleToFit().Column(k =>
        {
            var nr = k.Item().Text(d.Nummerlinje).FontSize(14.5f).Bold().FontColor(f.Tekst);
            var t = k.Item().PaddingTop(2).Text(d.Tittel).FontSize(storrelse).Bold().LineHeight(1.14f);
            TextBlockDescriptor? under = string.IsNullOrWhiteSpace(d.Undertittel) ? null
                : k.Item().PaddingTop(7).Text(d.Undertittel).FontSize(13).FontColor(Dempet);
            if (o.TittelMidt)
            {
                nr.AlignCenter();
                t.AlignCenter();
                under?.AlignCenter();
            }
            if (o.TittelStrek)
            {
                k.Item().PaddingTop(13).AlignCenter().Width(54).Height(2.6f).Background(Color.FromHex(f.Hoved));
            }
        });
    }

    // Størst mulig skrift som får plass. Det lengste ordet skal også få plass på én linje.
    public static float TittelStorrelse(string tittel, float bredde, float hoyde, float maks)
    {
        var lengsteOrd = tittel.Split([' ', '-', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(o => o.Length).DefaultIfEmpty(1).Max();
        for (var s = maks; s > 17; s -= 1)
        {
            var tegnPerLinje = Math.Max(1, (int)(bredde / (s * 0.55f)));
            var linjer = 1;
            var brukt = 0;
            foreach (var ord in tittel.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (brukt > 0 && brukt + 1 + ord.Length > tegnPerLinje)
                {
                    linjer++;
                    brukt = 0;
                }
                brukt += ord.Length + (brukt > 0 ? 1 : 0);
            }
            if (lengsteOrd <= tegnPerLinje && linjer * s * 1.14f <= hoyde)
            {
                return s;
            }
        }
        return 17;
    }

    private static void Etikett(ColumnDescriptor k, string tekst, ForsideFarger f) =>
        k.Item().PaddingBottom(4).Text(tekst).FontSize(8.4f).Bold().FontColor(f.Tekst);

    private static void Blokk(ColumnDescriptor k, string etikett, string navn, IEnumerable<string> linjer, ForsideFarger f)
    {
        Etikett(k, etikett, f);
        k.Item().PaddingBottom(2).Text(navn).FontSize(12).Bold().LineHeight(1.25f);
        foreach (var l in linjer)
        {
            k.Item().Text(l).FontSize(9.4f).FontColor(Dempet).LineHeight(1.45f);
        }
    }

    private static void Fakta(ColumnDescriptor k, ForsideInnhold d, ForsideFarger f)
    {
        Etikett(k, d.FaktaEtikett, f);
        foreach (var (navn, verdi) in d.Fakta)
        {
            // Uten navn står verdien alene, som en vanlig linje (FDV: bare overlevert dato).
            if (string.IsNullOrEmpty(navn))
            {
                k.Item().PaddingBottom(2).Text(verdi).FontSize(12).Bold().LineHeight(1.25f);
                continue;
            }
            k.Item().PaddingVertical(2).Row(r =>
            {
                r.ConstantItem(48).Text(navn).FontSize(9.4f).FontColor(Dempet);
                r.RelativeItem().AlignRight().Text(verdi).FontSize(9.4f).Bold().AlignRight();
            });
        }
    }

    private static List<Action<ColumnDescriptor>> Deler(ForsideInnhold d, ForsideFarger f)
    {
        var deler = new List<Action<ColumnDescriptor>>();
        if (!string.IsNullOrWhiteSpace(d.KundeNavn))
        {
            deler.Add(k => Blokk(k, d.KundeEtikett, d.KundeNavn, d.KundeLinjer, f));
        }
        if (!string.IsNullOrWhiteSpace(d.KontaktNavn))
        {
            deler.Add(k => Blokk(k, d.KontaktEtikett, d.KontaktNavn, d.KontaktLinjer, f));
        }
        if (!string.IsNullOrWhiteSpace(d.EkstraEtikett) && d.EkstraLinjer is { Count: > 0 } ekstra)
        {
            deler.Add(k => Blokk(k, d.EkstraEtikett!, ekstra[0], ekstra.Skip(1), f));
        }
        deler.Add(k => Fakta(k, d, f));
        return deler;
    }

    private static void Info(IContainer c, ForsideFarger f, ForsideInnhold d) => c.Column(ut =>
    {
        ut.Item().Width(42).Height(2.6f).Background(Color.FromHex(f.Hoved));
        ut.Item().BorderTop(0.6f).BorderColor(Color.FromHex("#D4D4D4")).PaddingTop(11).Row(r =>
        {
            r.Spacing(26);
            foreach (var del in Deler(d, f))
            {
                r.RelativeItem().Column(k => del(k));
            }
        });
    });

    private static void InfoStablet(IContainer c, ForsideFarger f, ForsideInnhold d, bool firma) => c.Column(k =>
    {
        k.Spacing(0);
        foreach (var del in Deler(d, f))
        {
            k.Item().PaddingBottom(16).Column(x => del(x));
        }
        if (firma)
        {
            k.Item().Column(x => Blokk(x, "Firma", d.Org.Navn, FirmaLinjer(d.Org), f));
        }
    });

    private static IEnumerable<string> FirmaLinjer(RapportProfil org) =>
        new[] { org.Adresse, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}", org.Nettside }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!);

    private static void Bunnlinje(IContainer c, RapportProfil org) =>
        c.BorderTop(0.6f).BorderColor(Color.FromHex("#D4D4D4")).PaddingTop(7).Inlined(i =>
        {
            i.AlignJustify();
            i.HorizontalSpacing(12);
            i.Item().Text(org.Navn).FontSize(8.2f).Bold();
            foreach (var l in FirmaLinjer(org))
            {
                i.Item().Text(l).FontSize(8.2f).FontColor(Dempet);
            }
        });

    // Bilde av forsiden slik den blir, til oppsettsiden. Firmaet er organisasjonens eget,
    // resten er eksempel.
    public static byte[] Eksempel(ForsideMal mal, ForsideFarger f, RapportProfil org, PdfLogo logo, bool medBilde, int dpi = 88)
    {
        var d = new ForsideInnhold(org, logo, "Tilbud 10001", "Testbygget, nye låser", "Lås, beslag og adgangskontroll",
            "Testkunde AS", ["v/ Kari Nordmann", "Testveien 2", "4611 Kristiansand"],
            "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
            [("Dato", "11.12.2026"), ("Gyldig til", "10.01.2027"), ("Levering", "4 uker")], medBilde ? EksempelBilde.Value : null);
        return Document.Create(doc => Tegn(doc, mal, f, d))
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Jpeg, ImageCompressionQuality = ImageCompressionQuality.High, RasterDpi = dpi })
            .First();
    }

    // FDV-forsiden med eksempeltekst (Maler → FDV-forsider).
    public static byte[] EksempelFdv(ForsideMal mal, ForsideFarger f, RapportProfil org, PdfLogo logo, bool medBilde, int dpi = 88)
    {
        var d = FdvInnhold(org, logo, "Testbygget, blokk C", "Testveien 10, 4611 Kristiansand",
            "Testkunde AS", ["Testveien 2", "4611 Kristiansand"], "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
            "11.12.2026", medBilde ? EksempelBilde.Value : null);
        return Document.Create(doc => Tegn(doc, mal, f, d))
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Jpeg, ImageCompressionQuality = ImageCompressionQuality.High, RasterDpi = dpi })
            .First();
    }

    // Servicerapport-forsiden med eksempeltekst (Maler → Servicerapport-forsider).
    public static byte[] EksempelServicerapport(ForsideMal mal, ForsideFarger f, RapportProfil org, PdfLogo logo, bool medBilde, int dpi = 88)
    {
        var d = new ForsideInnhold(org, logo, "Servicerapport 41", "Testbygget, blokk C", "Service 11.12.2026 · Testveien 10, 4611 Kristiansand",
            "Testkunde AS", ["v/ Kari Nordmann", "Testveien 2", "4611 Kristiansand"],
            "Ola Nordmann", ["900 00 001", "ola@testlas.test"],
            [("Utført", "11.12.2026"), ("Neste", "11.06.2027")], medBilde ? EksempelBilde.Value : null,
            "Kunde", "Om servicen", null, null, "Utført av");
        return Document.Create(doc => Tegn(doc, mal, f, d))
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Jpeg, ImageCompressionQuality = ImageCompressionQuality.High, RasterDpi = dpi })
            .First();
    }

    // Innholdet på FDV-forsiden: byggeier, utarbeidet av, service og feil, og overlevert dato.
    public static ForsideInnhold FdvInnhold(RapportProfil org, PdfLogo logo, string prosjektNavn, string? byggAdresse,
        string? byggeier, IReadOnlyList<string> byggeierLinjer, string? utarbeidetAv, IReadOnlyList<string> utarbeidetLinjer,
        string overlevert, byte[]? bilde)
    {
        var service = new[] { org.Telefon, org.Epost }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList();
        return new ForsideInnhold(org, logo, "FDV-dokumentasjon", prosjektNavn,
            string.Join(" · ", new[] { "Forvaltning, drift og vedlikehold", byggAdresse }.Where(s => !string.IsNullOrWhiteSpace(s))),
            byggeier, byggeierLinjer, utarbeidetAv, utarbeidetLinjer, [("", overlevert)], bilde,
            "Byggeier", "Overlevering", service.Count > 0 ? "Service og feil" : null, service, "Utarbeidet av");
    }

    // Et enkelt, tegnet bygg til forhåndsvisningen.
    private static readonly Lazy<byte[]> EksempelBilde = new(() =>
    {
        using var bmp = new SKBitmap(1200, 800);
        using (var c = new SKCanvas(bmp))
        {
            void R(float x, float y, float b, float h, string farge)
            {
                using var m = new SKPaint { Color = SKColor.Parse(farge) };
                c.DrawRect(x * 2, y * 2, b * 2, h * 2, m);
            }
            R(0, 0, 600, 400, "#D9E4EF");
            R(0, 310, 600, 90, "#B4BDC7");
            R(60, 120, 300, 190, "#8496AA");
            R(360, 70, 180, 240, "#6B7F96");
            foreach (var x in new[] { 85f, 155, 225, 295 }) R(x, 150, x == 295 ? 40 : 50, 50, "#E8F0F7");
            foreach (var x in new[] { 85f, 155, 295 }) R(x, 225, x == 295 ? 40 : 50, 50, "#E8F0F7");
            foreach (var y in new[] { 100f, 155, 210 }) R(385, y, 130, 36, "#E8F0F7");
            R(225, 225, 50, 85, "#4B3A2E");
            R(430, 262, 44, 48, "#4B3A2E");
        }
        using var img = SKImage.FromBitmap(bmp);
        using var jpg = img.Encode(SKEncodedImageFormat.Jpeg, 88);
        return jpg.ToArray();
    });
}
