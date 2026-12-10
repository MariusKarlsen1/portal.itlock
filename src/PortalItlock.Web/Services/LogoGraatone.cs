using System.Globalization;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace PortalItlock.Web.Services;

// Logoer i svart og grått, til tilbudsforsiden.
public static partial class LogoGraatone
{
    private const int MaksBredde = 900;

    [GeneratedRegex("#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{3})(?![0-9a-fA-F])")]
    private static partial Regex Hex();

    private static double Lyshet(int r, int g, int b) => 0.299 * r + 0.587 * g + 0.114 * b;

    // Alle farger i en SVG gjort om til samme lyshet i grått. Er hele logoen laget for mørk
    // bakgrunn (bare lyse farger), blir den svart så den synes.
    public static string Svg(string svg)
    {
        var verdier = Hex().Matches(svg).Select(m => Graa(m.Value)).ToList();
        var bareLys = verdier.Count > 0 && verdier.All(v => v > 215);
        return Hex().Replace(svg, m =>
        {
            var v = Graa(m.Value);
            return bareLys ? "#292927" : $"#{v:x2}{v:x2}{v:x2}";
        });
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

    // Et bilde gjort om til svart «blekk»: jo mørkere piksel, jo tettere. Hvit bakgrunn
    // blir gjennomsiktig, så logoen ikke får en hvit boks rundt seg på den grå kolonnen.
    // Logoer laget for mørk bakgrunn (mørk boks, eller hvit på gjennomsiktig) snus, så de også
    // blir mørke på lyst. Tomme kanter skjæres bort. Null når bildet ikke kan leses.
    public static byte[]? Bilde(byte[] data)
    {
        try
        {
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
                    bilde.SetPixel(x, y, new SKColor(0x29, 0x29, 0x27, (byte)tetthet));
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
