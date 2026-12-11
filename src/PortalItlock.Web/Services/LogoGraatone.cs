using System.Globalization;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace PortalItlock.Web.Services;

// Logoer i én farge, til tilbud: grå som prikkene på forsiden, blå (organisasjonens farge) på
// sidene etter. Mørke deler får fargen, lysere deler en lysere tone av den.
public static partial class LogoGraatone
{
    private const int MaksBredde = 900;
    public const string Farge = "#C2C8D0";

    [GeneratedRegex("#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![0-9a-fA-F])")]
    private static partial Regex Hex();

    private static double Lyshet(int r, int g, int b) => 0.299 * r + 0.587 * g + 0.114 * b;

    // Alle farger i en SVG gjort om til toner av fargen. Er hele logoen laget for mørk
    // bakgrunn (bare lyse farger), får alt fargen så den synes.
    public static string Svg(string svg, string farge)
    {
        var verdier = Hex().Matches(svg).Select(m => Graa(m.Value)).ToList();
        var bareLys = verdier.Count > 0 && verdier.All(v => v > 215);
        var blekk = SKColor.Parse(farge);
        return Hex().Replace(svg, m =>
        {
            var t = bareLys ? 1 : Math.Min(1.0, (255 - Graa(m.Value)) / (255 - Lyshet(blekk.Red, blekk.Green, blekk.Blue)));
            int Tone(byte del) => (int)Math.Round(255 - (255 - del) * t);
            return $"#{Tone(blekk.Red):X2}{Tone(blekk.Green):X2}{Tone(blekk.Blue):X2}";
        });
    }

    // Bare lyse farger: laget for mørk bakgrunn.
    public static bool ErLysSvg(string svg)
    {
        var verdier = Hex().Matches(svg).Select(m => Graa(m.Value)).ToList();
        return verdier.Count > 0 && verdier.All(v => v > 215);
    }

    // Logoen i egne farger på en lys flate. Hvit bakgrunn får flatens farge, så den ikke blir
    // en hvit boks, og hvit logo på gjennomsiktig får temafargen. Null når bildet ikke kan leses.
    public static byte[]? EgneFarger(byte[] data, string bakgrunn, string temafarge)
    {
        try
        {
            using var b = SKBitmap.Decode(data);
            if (b is null || b.Width == 0 || b.Height == 0)
            {
                return null;
            }
            var steg = Math.Max(1, Math.Max(b.Width, b.Height) / 200);
            double sum = 0;
            int synlig = 0, alle = 0;
            for (var y = 0; y < b.Height; y += steg)
            {
                for (var x = 0; x < b.Width; x += steg)
                {
                    alle++;
                    var p = b.GetPixel(x, y);
                    if (p.Alpha < 40)
                    {
                        continue;
                    }
                    synlig++;
                    sum += Lyshet(p.Red, p.Green, p.Blue);
                }
            }
            if (synlig == 0)
            {
                return null;
            }
            if (synlig < alle * 0.95 && sum / synlig > 215)
            {
                return Bilde(data, temafarge);
            }
            var hjorne = b.GetPixel(0, 0);
            if (hjorne.Alpha < 250 || Lyshet(hjorne.Red, hjorne.Green, hjorne.Blue) < 240)
            {
                return data;
            }
            using var ut = new SKBitmap(b.Width, b.Height);
            using (var lerret = new SKCanvas(ut))
            using (var maling = new SKPaint { BlendMode = SKBlendMode.Multiply })
            {
                lerret.Clear(SKColor.Parse(bakgrunn));
                lerret.DrawBitmap(b, 0, 0, maling);
            }
            using var png = ut.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int Graa(string hex)
    {
        var h = hex[1..];
        if (h.Length == 3)
        {
            h = string.Concat(h.Select(c => $"{c}{c}"));
        }
        int Del(int i) => int.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (int)Math.Round(Lyshet(Del(0), Del(2), Del(4)));
    }

    // Et bilde gjort om til «blekk» i fargen: jo mørkere piksel, jo tettere. Hvit bakgrunn
    // blir gjennomsiktig, så logoen ikke får en hvit boks rundt seg.
    // Logoer laget for mørk bakgrunn (mørk boks, eller hvit på gjennomsiktig) snus, så de også
    // blir mørke på lyst. Tomme kanter skjæres bort. Null når bildet ikke kan leses.
    public static byte[]? Bilde(byte[] data, string farge)
    {
        try
        {
            var blekk = SKColor.Parse(farge);
            var fullTetthet = 255 - Lyshet(blekk.Red, blekk.Green, blekk.Blue);
            using var original = SKBitmap.Decode(data);
            if (original is null || original.Width == 0 || original.Height == 0)
            {
                return null;
            }

            var skala = Math.Min(1.0, (double)MaksBredde / original.Width);
            var b = Math.Max(1, (int)(original.Width * skala));
            var h = Math.Max(1, (int)(original.Height * skala));
            using var bilde = new SKBitmap(new SKImageInfo(b, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            if (!original.ScalePixels(bilde, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)))
            {
                return null;
            }

            int Tetthet(SKColor p) => (int)Math.Round((255 - Lyshet(p.Red, p.Green, p.Blue)) * p.Alpha / 255);
            var morkBunn = new[] { bilde.GetPixel(0, 0), bilde.GetPixel(b - 1, 0), bilde.GetPixel(0, h - 1), bilde.GetPixel(b - 1, h - 1) }
                .All(p => Tetthet(p) > 170);
            var bareLys = !morkBunn && Enumerable.Range(0, h).All(y => Enumerable.Range(0, b).All(x => Tetthet(bilde.GetPixel(x, y)) < 60));

            var tettest = 0;
            int x0 = b, y0 = h, x1 = -1, y1 = -1;
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < b; x++)
                {
                    var p = bilde.GetPixel(x, y);
                    var tetthet = morkBunn ? Math.Max(0, 255 - Tetthet(p) - (255 - p.Alpha))
                        : bareLys ? p.Alpha
                        : Tetthet(p);
                    tettest = Math.Max(tettest, tetthet);
                    if (tetthet > 12)
                    {
                        x0 = Math.Min(x0, x);
                        y0 = Math.Min(y0, y);
                        x1 = Math.Max(x1, x);
                        y1 = Math.Max(y1, y);
                    }
                    bilde.SetPixel(x, y, blekk.WithAlpha((byte)Math.Min(255, tetthet * 255 / fullTetthet)));
                }
            }
            var heleFlaten = bareLys && Enumerable.Range(0, b).All(x => bilde.GetPixel(x, 0).Alpha > 200);
            if (heleFlaten || tettest < 60 || x1 < x0 || y1 < y0)
            {
                return null;
            }

            using var utsnitt = new SKBitmap();
            if (!bilde.ExtractSubset(utsnitt, new SKRectI(x0, y0, x1 + 1, y1 + 1)))
            {
                return null;
            }
            using var png = SKImage.FromBitmap(utsnitt).Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
        catch (Exception)
        {
            // En ødelagt logo skal aldri stoppe tilbudet. Da brukes firmanavnet.
            return null;
        }
    }
}
