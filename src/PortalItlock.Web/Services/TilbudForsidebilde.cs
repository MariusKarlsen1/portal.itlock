using SkiaSharp;

namespace PortalItlock.Web.Services;

// Prosjektbildet på forsiden av tilbudet. Ved opplasting snus bildet riktig vei
// (EXIF fra mobilkamera), skaleres ned og lagres som JPEG, så tilbudet og PDF-en
// ikke blir tunge. I PDF-en beskjæres bildet fra midten så det fyller hele
// feltet under informasjonen på forsiden, fra kant til kant.
public static class TilbudForsidebilde
{
    public const long MaksStorrelse = 25 * 1024 * 1024;
    private const int MaksSide = 2400;

    public static (byte[]? Data, string? Feil) Forbered(byte[] data)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData);
        if (codec is null)
        {
            return (null, "Fant ikke et bilde i fila. Bruk JPG eller PNG.");
        }

        using var original = SKBitmap.Decode(codec);
        if (original is null)
        {
            return (null, "Bildet kunne ikke leses. Bruk JPG eller PNG.");
        }

        using var snudd = Snu(original, codec.EncodedOrigin);
        var skala = Math.Min(1d, (double)MaksSide / Math.Max(snudd.Width, snudd.Height));
        var b = Math.Max(1, (int)Math.Round(snudd.Width * skala));
        var h = Math.Max(1, (int)Math.Round(snudd.Height * skala));

        using var flate = new SKBitmap(new SKImageInfo(b, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(flate))
        {
            // Hvit bakgrunn under gjennomsiktige PNG-er.
            canvas.Clear(SKColors.White);
            using var bilde = SKImage.FromBitmap(snudd);
            canvas.DrawImage(bilde, new SKRect(0, 0, b, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var ut = SKImage.FromBitmap(flate);
        using var jpeg = ut.Encode(SKEncodedImageFormat.Jpeg, 85);
        return (jpeg.ToArray(), null);
    }

    // Beskjærer bildet fra midten til målformatet og skalerer til oppgitt antall piksler.
    public static byte[]? Beskjaer(byte[] data, int bredde, int hoyde)
    {
        if (bredde <= 0 || hoyde <= 0)
        {
            return null;
        }

        using var kilde = SKBitmap.Decode(data);
        if (kilde is null)
        {
            return null;
        }

        var malForhold = (double)bredde / hoyde;
        var kildeForhold = (double)kilde.Width / kilde.Height;
        SKRect utsnitt;
        if (kildeForhold > malForhold)
        {
            var w = (float)(kilde.Height * malForhold);
            utsnitt = SKRect.Create((kilde.Width - w) / 2f, 0, w, kilde.Height);
        }
        else
        {
            var hh = (float)(kilde.Width / malForhold);
            utsnitt = SKRect.Create(0, (kilde.Height - hh) / 2f, kilde.Width, hh);
        }

        // Ikke skaler opp mer enn bildet har piksler til.
        var skala = Math.Min(1d, utsnitt.Width / bredde);
        var b = Math.Max(1, (int)Math.Round(bredde * skala));
        var h = Math.Max(1, (int)Math.Round(hoyde * skala));

        using var flate = new SKBitmap(new SKImageInfo(b, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(flate))
        {
            canvas.Clear(SKColors.White);
            using var bilde = SKImage.FromBitmap(kilde);
            canvas.DrawImage(bilde, utsnitt, new SKRect(0, 0, b, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var ut = SKImage.FromBitmap(flate);
        using var jpeg = ut.Encode(SKEncodedImageFormat.Jpeg, 85);
        return jpeg.ToArray();
    }

    private static SKBitmap Snu(SKBitmap kilde, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return kilde.Copy();
        }

        var bytt = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var ut = new SKBitmap(bytt ? kilde.Height : kilde.Width, bytt ? kilde.Width : kilde.Height);
        using var c = new SKCanvas(ut);
        var w = kilde.Width;
        var h = kilde.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: c.Scale(-1, 1); c.Translate(-w, 0); break;
            case SKEncodedOrigin.BottomRight: c.RotateDegrees(180); c.Translate(-w, -h); break;
            case SKEncodedOrigin.BottomLeft: c.Scale(1, -1); c.Translate(0, -h); break;
            case SKEncodedOrigin.LeftTop: c.Scale(-1, 1); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightTop: c.Translate(h, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: c.Scale(-1, 1); c.Translate(-h, w); c.RotateDegrees(-90); break;
            case SKEncodedOrigin.LeftBottom: c.Translate(0, w); c.RotateDegrees(-90); break;
        }
        c.DrawBitmap(kilde, 0, 0);
        return ut;
    }
}
