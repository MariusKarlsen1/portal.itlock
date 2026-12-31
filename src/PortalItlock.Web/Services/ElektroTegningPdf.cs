using System.Globalization;
using System.Net;
using System.Text;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

/// Tegningen med utstyr, utstyrslisten og kabelplanen til montøren. Uten priser.
public static class ElektroTegningPdf
{
    public static byte[] Lag(ElektroTegning t, TegningInnhold i, TegneOppsett o, IEnumerable<ElektroProdukt> produkter, byte[] bilde, Tenant? tenant, PdfLogo logo)
    {
        var org = RapportProfil.Fra(tenant);
        var under = t.Tilbud is { } x ? $"{t.Navn} · {x.KundeNavn}" : t.Navn;
        var oppslag = produkter.ToDictionary(p => p.Id);
        string Produkt(TegningUtstyr u, TegneSymbol s) => s.Produkter.Prepend(u.P ?? 0).Select(id => oppslag.GetValueOrDefault(id)?.Navn).FirstOrDefault(n => n is not null) ?? "";
        var kabler = ElektroTegningBeregning.Kabelplan(i, o);
        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                page.Size(i.B >= i.H ? PageSizes.A3.Landscape() : PageSizes.A3.Portrait());
                ListePdfStil.Topp(page, org, logo, "Tegning", under);
                page.Content().PaddingTop(10).AlignCenter().AlignMiddle().AspectRatio((float)(i.B / i.H), AspectRatioOption.FitArea).Layers(l =>
                {
                    l.PrimaryLayer().Image(bilde).FitUnproportionally();
                    l.Layer().Svg(Svg(i, o));
                });
                ListePdfStil.Bunn(page, org, "Tegning");
            });
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                ListePdfStil.Topp(page, org, logo, "Utstyr og kabler", under);
                page.Content().PaddingTop(12).Column(col =>
                {
                    col.Item().PaddingBottom(4).Text("Utstyr").FontSize(12).Bold();
                    col.Item().Table(tab =>
                    {
                        tab.ColumnsDefinition(c => { c.ConstantColumn(54); c.RelativeColumn(3); c.RelativeColumn(3); c.RelativeColumn(2); c.RelativeColumn(2); c.ConstantColumn(42); c.ConstantColumn(48); });
                        tab.Header(h =>
                        {
                            foreach (var s in new[] { "Merking", "Utstyr", "Produkt", "Rom", "Skap / kurs", "Høyde", "Status" }) { ListePdfStil.HodeTynn(h.Cell(), s); }
                        });
                        foreach (var u in i.Utstyr.OrderBy(u => u.Kode, StringComparer.CurrentCulture))
                        {
                            if (ElektroTegningBeregning.Symbol(o, u.S) is not { } s) { continue; }
                            void Celle(string? tekst) => ListePdfStil.RadTynn(tab.Cell()).Text(tekst ?? "").FontSize(8.5f);
                            Celle(u.Kode);
                            Celle(string.Join(" · ", new[] { s.Navn, u.Navn, u.Merknad }.Where(v => !string.IsNullOrWhiteSpace(v))));
                            Celle(u.St is ElektroTegningBeregning.Finnes or ElektroTegningBeregning.Fjernes ? "" : Produkt(u, s));
                            Celle(ElektroTegningBeregning.RomNavn(i, u));
                            Celle(string.Join(" / ", new[] { u.Skap, u.Kurs }.Where(v => !string.IsNullOrWhiteSpace(v))));
                            Celle($"{u.Hoyde:0.##} m");
                            Celle(u.St);
                        }
                    });
                    if (kabler.Count == 0) { return; }
                    col.Item().PaddingTop(18).PaddingBottom(4).Text("Kabelplan").FontSize(12).Bold();
                    col.Item().Table(tab =>
                    {
                        tab.ColumnsDefinition(c => { c.ConstantColumn(48); c.RelativeColumn(3); c.RelativeColumn(3); c.RelativeColumn(2); c.ConstantColumn(40); c.ConstantColumn(44); });
                        tab.Header(h =>
                        {
                            foreach (var s in new[] { "Merking", "Fra", "Til", "Type", "Antall", "Meter" }) { ListePdfStil.HodeTynn(h.Cell(), s); }
                        });
                        foreach (var k in kabler)
                        {
                            foreach (var s in new[] { k.Merking, k.Fra, k.Til, k.Type, k.Antall.ToString(), k.Meter > 0 ? k.Meter.ToString("0") : "–" })
                            {
                                ListePdfStil.RadTynn(tab.Cell()).Text(s).FontSize(8.5f);
                            }
                        }
                    });
                });
                ListePdfStil.Bunn(page, org, "Utstyr og kabler");
            });
        }).GeneratePdf();
    }

    public static byte[]? Miniatyr(byte[] bilde)
    {
        using var strom = new MemoryStream(bilde);
        using var kodek = SkiaSharp.SKCodec.Create(strom);
        using var stort = kodek is null ? null : SkiaSharp.SKBitmap.Decode(kodek);
        if (stort is null)
        {
            return null;
        }
        using var lite = new SkiaSharp.SKBitmap(600, Math.Max(1, 600 * stort.Height / stort.Width));
        using (var flate = new SkiaSharp.SKCanvas(lite))
        {
            flate.Clear(SkiaSharp.SKColors.White);
            using var kilde = SkiaSharp.SKImage.FromBitmap(stort);
            flate.DrawImage(kilde, new SkiaSharp.SKRect(0, 0, lite.Width, lite.Height), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear));
        }
        using var ut = SkiaSharp.SKImage.FromBitmap(lite);
        return ut.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 82).ToArray();
    }

    /// Utstyret og kablene som SVG over tegningen. Samme utseende som i js/elektroTegning.js.
    public static string Svg(TegningInnhold t, TegneOppsett o)
    {
        static string T(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);
        var s = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {T(t.B)} {T(t.H)}\">");
        var (k, m) = (t.Str, t.M > 0 ? t.M : 40);
        foreach (var u in t.Utstyr.Where(u => ElektroTegningBeregning.Symbol(o, u.S)?.Dekning == true))
        {
            var farge = ElektroTegningOppsett.Kat(ElektroTegningBeregning.Symbol(o, u.S)!.Kat).Farge;
            s.Append($"<path d=\"M{string.Join("L", Dekning(u, t.Vegger, u.R * m).Select(p => $"{T(p.X)} {T(p.Y)}"))}Z\" fill=\"{farge}\" fill-opacity=\"0.16\"/>");
        }
        foreach (var x in t.Kabler)
        {
            if (t.Utstyr.FirstOrDefault(u => u.Id == x.A) is { } a && t.Utstyr.FirstOrDefault(u => u.Id == x.B) is { } b)
            {
                s.Append($"<path d=\"M{T(a.X)} {T(a.Y)}L{T(a.X)} {T(x.Y)}L{T(b.X)} {T(x.Y)}L{T(b.X)} {T(b.Y)}\" fill=\"none\" stroke=\"{Farge(o.Kabler.FirstOrDefault(c => c.Id == x.T)?.Farge)}\" stroke-width=\"{T(2 * k)}\"/>");
            }
        }
        foreach (var u in t.Utstyr)
        {
            if (ElektroTegningBeregning.Symbol(o, u.S) is not { } sym) { continue; }
            var bredde = u.Kode.Length * 6.8 + 8;
            s.Append($"<g transform=\"translate({T(u.X)} {T(u.Y)}) scale({T(k)})\"><circle r=\"15.5\" fill=\"{ElektroTegningOppsett.Kat(sym.Kat).Farge}\" stroke=\"#ffffff\" stroke-width=\"2\"/>")
             .Append($"<g transform=\"translate(-9.6 -9.6) scale(0.8)\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"1.9\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{ElektroTegningOppsett.Ikoner.GetValueOrDefault(sym.Ikon) ?? ElektroTegningOppsett.Ikoner["punkt"]}</g>");
            if (u.St == ElektroTegningBeregning.Fjernes)
            {
                s.Append("<path d=\"M-13 -13L13 13M13 -13L-13 13\" stroke=\"#A33A1E\" stroke-width=\"3\"/>");
            }
            s.Append($"<rect x=\"{T(-bredde / 2)}\" y=\"17\" width=\"{T(bredde)}\" height=\"14\" rx=\"4\" fill=\"#ffffff\"/><text x=\"0\" y=\"28\" text-anchor=\"middle\" font-size=\"11\" fill=\"#14213D\">{WebUtility.HtmlEncode(u.Kode)}</text></g>");
        }
        return s.Append("</svg>").ToString();
    }

    /// Flaten et kamera dekker, kuttet der en vegg står i veien. Samme regning som i js/elektroTegning.js.
    public static List<(double X, double Y)> Dekning(TegningUtstyr u, List<TegningVegg> vegger, double rekkevidde)
    {
        const double rundt = 2 * Math.PI;
        var (fra, bue) = ((u.Rot - u.V / 2) * Math.PI / 180, u.V * Math.PI / 180);
        var n = Math.Max(2, (int)Math.Ceiling(u.V / 3));
        var vinkler = Enumerable.Range(0, n + 1).Select(i => bue * i / n).ToList();
        foreach (var (x, y) in vegger.SelectMany(v => new[] { (v.X1, v.Y1), (v.X2, v.Y2) }))
        {
            foreach (var e in new[] { -0.0005, 0.0005 })
            {
                var t = ((Math.Atan2(y - u.Y, x - u.X) - fra + e) % rundt + rundt) % rundt;
                if (t < bue)
                {
                    vinkler.Add(t);
                }
            }
        }
        var ut = new List<(double, double)> { (u.X, u.Y) };
        foreach (var t in vinkler.Order())
        {
            var (cx, cy, l) = (Math.Cos(fra + t), Math.Sin(fra + t), rekkevidde);
            foreach (var v in vegger)
            {
                var (ex, ey, ax, ay) = (v.X2 - v.X1, v.Y2 - v.Y1, v.X1 - u.X, v.Y1 - u.Y);
                var d = cx * ey - cy * ex;
                if (Math.Abs(d) < 1e-9)
                {
                    continue;
                }
                var (s, w) = ((ax * ey - ay * ex) / d, (ax * cy - ay * cx) / d);
                if (s > 0.01 && s < l && w is >= 0 and <= 1)
                {
                    l = s;
                }
            }
            ut.Add((u.X + l * cx, u.Y + l * cy));
        }
        return ut;
    }

    // Fargen er lagret av brukeren og settes rett inn i SVG-en.
    private static string Farge(string? f) => f is { Length: 7 } && f[0] == '#' && f.Skip(1).All(Uri.IsHexDigit) ? f : "#194783";
}
