using System.Text.RegularExpressions;

namespace PortalItlock.Web.Services;

// Leser dørtypeskjemaer fra arkitekt (ArchiCAD-oppsett: «Skjema innerdører/ytterdører»)
// der hver kolonne er én dørtype: ID, Slagretning, Åpningstype, Antall, Størrelse B=/H=,
// Veggåpningsmål, Brannkrav, Lydkrav, U-verdi, Funksjon, Terskel, Glass, Glassareal,
// Dørblad og Anmerkning. Samme ID kan stå i flere kolonner (ulik slagretning/anmerkning);
// de slås sammen til én Dør ID.
public static partial class DorTypeSkjemaLeser
{
    public sealed record Kolonne(string Kode, string? Slag, int Antall, string? Apningstype, int? Bredde, int? Hoyde, bool ToFloyet,
        string? Brann, string? Lyd, string? UVerdi, string? Funksjon, string? Terskel, string? Glass, decimal? Glassareal, string? Dorblad, string? Anmerkning,
        List<string>? Dornumre = null, string? Farge = null);

    public sealed record DorType(string Kode, int AntallH, int AntallV, int AntallUten, string? Apningstype, int? Bredde, int? Hoyde, bool ToFloyet,
        string? Brann, string? Lyd, string? UVerdi, string? Funksjon, string? Terskel, string? Glass, decimal? Glassareal, string? Dorblad, List<string> Anmerkninger,
        List<string>? Dornumre = null, string? Farge = null)
    {
        public int Antall => AntallH + AntallV + AntallUten;
        public bool FriBredde860 => Anmerkninger.Any(a => a.Contains("fri bredde", StringComparison.OrdinalIgnoreCase));
        public bool Romningsvei => Anmerkninger.Any(a => a.Contains("rømningsvei", StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] Etiketter =
        ["ID", "Slagretning", "Åpningstype", "Antall", "Sett fra hengslesiden", "Størrelse", "B=", "H=", "Veggåpningsmål",
         "Brannkrav", "Lydkrav", "U-verdi", "Funksjon", "Terskel", "Glass", "Glassareal", "Dørblad", "Anmerkning"];

    private const string Sett = "Sett fra hengslesiden";

    [GeneratedRegex(@"^[A-ZÆØÅ]{1,4}[-_]?\d[\wÆØÅæøå-]*$")]
    private static partial Regex KodeRegex();

    [GeneratedRegex(@"\d{4,}|\d{1,3}(?:[    ]\d{3})*")]
    private static partial Regex TallRegex();

    [GeneratedRegex(@"^\s*([HV])\b", RegexOptions.IgnoreCase)]
    private static partial Regex SlagRegex();

    private sealed record Linje(double Y, string Tekst, double X0);

    private static List<Linje> Linjer(IEnumerable<PdfTekst.Ord> ord, double tol = 2.5)
    {
        var grupper = new List<(double Y, List<PdfTekst.Ord> Ord)>();
        foreach (var w in ord.OrderBy(o => o.MidtY))
        {
            var g = grupper.FindIndex(x => Math.Abs(x.Y - w.MidtY) < tol);
            if (g >= 0)
            {
                grupper[g].Ord.Add(w);
            }
            else
            {
                grupper.Add((w.MidtY, [w]));
            }
        }
        return grupper.Select(g => new Linje(g.Y, string.Join(' ', g.Ord.OrderBy(o => o.X0).Select(o => o.Tekst)), g.Ord.Min(o => o.X0))).ToList();
    }

    private static double Median(List<double> v)
    {
        if (v.Count == 0) return 0;
        var s = v.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    public static int? Tall(string? s)
    {
        var m = TallRegex().Match(s ?? "");
        return m.Success && int.TryParse(Regex.Replace(m.Value, @"\D", ""), out var n) ? n : null;
    }

    [GeneratedRegex(@"(?<!\d)(?:\d{4}|\d{1,2}[\s.,'’]\d{3}|\d{3})(?!\d)")]
    private static partial Regex MaalRegex();

    // Bredde/høyde i mm. Tegningen kan ha andre tall på samme linje («1 1 090»), og noen
    // PDF-er deler tallet opp («1 1 90»). Finnes ikke et troverdig dørmål, står feltet
    // tomt i stedet for å bli 1.
    public static int? Maal(string? s)
    {
        s ??= "";
        foreach (Match m in MaalRegex().Matches(s))
        {
            if (int.Parse(Regex.Replace(m.Value, @"\D", "")) is var n and >= 300 and <= 9999)
            {
                return n;
            }
        }
        var samlet = Regex.Replace(s, @"\s|mm", "");
        return Regex.IsMatch(samlet, @"^\d{3,4}$") && int.Parse(samlet) is var k and >= 300 ? k : null;
    }

    // «- -» er et tomt felt, «EI-30-S -» er EI-30-S, og «Sidehengslet Sidehengslet» er ett ord.
    public static string? Rens(string? s)
    {
        var ord = (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool Strek(string o) => o.All(c => c is '-' or '–' or '—');
        while (ord.Count > 0 && Strek(ord[0])) ord.RemoveAt(0);
        while (ord.Count > 0 && Strek(ord[^1])) ord.RemoveAt(ord.Count - 1);
        if (ord.Count > 1 && ord.Count % 2 == 0 && ord.Take(ord.Count / 2).SequenceEqual(ord.Skip(ord.Count / 2)))
        {
            ord = ord.Take(ord.Count / 2).ToList();
        }
        return ord.Count == 0 ? null : string.Join(' ', ord);
    }

    private static List<int> AlleTall(string s) =>
        TallRegex().Matches(s).Select(m => int.TryParse(Regex.Replace(m.Value, @"\D", ""), out var n) ? n : 0).ToList();

    public static List<Kolonne> LesKolonner(List<PdfTekst.Side> sider)
    {
        var ut = new List<Kolonne>();
        foreach (var side in sider)
        {
            var ord = side.Ord;
            var idRader = new List<(PdfTekst.Ord Etikett, List<PdfTekst.Ord> Koder)>();
            var forFor = ut.Count;
            foreach (var w in ord.Where(o => o.Tekst == "ID"))
            {
                var koder = ord.Where(v => Math.Abs(v.MidtY - w.MidtY) < 2 && v.X0 > w.X1 + 5 && KodeRegex().IsMatch(v.Tekst))
                    .OrderBy(v => v.X0).ToList();
                if (koder.Count > 0)
                {
                    idRader.Add((w, koder));
                }
            }

            foreach (var (idw, koder) in idRader)
            {
                var venstre = idw.X0;
                var topp = idw.Y0;
                var under = idRader.Where(r => r.Etikett.Y0 > topp + 5 && Math.Abs(r.Etikett.X0 - venstre) < 30).Select(r => r.Etikett.Y0).ToList();
                var bunn = under.Count > 0 ? under.Min() - 2 : side.Hoyde;
                var starter = koder.Select(k => k.X0).ToList();
                var bredde = starter.Count > 1 ? Median(starter.Zip(starter.Skip(1), (a, b) => b - a).ToList()) : 200;
                var labelGrense = starter[0] - 2;

                var etiketter = new List<(double Y, string Navn)>();
                foreach (var l in Linjer(ord.Where(w => w.X0 >= venstre - 3 && w.X0 < labelGrense && w.Y0 >= topp - 2 && w.Y0 < bunn)))
                {
                    var t = l.Tekst.Trim();
                    var treff = Etiketter.FirstOrDefault(e => t.StartsWith(e, StringComparison.Ordinal) && etiketter.All(x => x.Navn != e));
                    if (treff is not null)
                    {
                        etiketter.Add((l.Y, treff));
                        var rest = t[treff.Length..].Trim();
                        if (rest is "B=" or "H=")
                        {
                            etiketter.Add((l.Y, rest));
                        }
                    }
                    else if (t is "B=" or "H=" && etiketter.All(x => x.Navn != t))
                    {
                        etiketter.Add((l.Y, t));
                    }
                }
                etiketter = etiketter.OrderBy(e => e.Y).ToList();
                if (etiketter.Count < 4)
                {
                    continue;
                }
                var avst = etiketter.Zip(etiketter.Skip(1), (a, b) => b.Y - a.Y).Where(d => d > 0.5).ToList();
                var radh = avst.Count > 0 ? Median(avst) / 2 : 6;
                var siste = etiketter[^1].Y;
                var harSett = etiketter.Any(e => e.Navn == Sett);

                for (var i = 0; i < koder.Count; i++)
                {
                    var x0 = starter[i] - 2;
                    var x1 = i + 1 < starter.Count ? starter[i + 1] - 2 : starter[i] + bredde - 2;
                    var celle = ord.Where(w => w.X0 >= x0 && w.X0 < x1 && w.Y0 >= topp - 2 && w.Y1 <= siste + radh * 3);
                    var rad = etiketter.Select(e => e.Navn).Distinct().ToDictionary(e => e, _ => new List<string>());
                    foreach (var l in Linjer(celle))
                    {
                        var nest = etiketter.MinBy(e => Math.Abs(e.Y - l.Y));
                        if (nest.Navn != Sett && Math.Abs(nest.Y - l.Y) > radh * 2.2)
                        {
                            if (!harSett) continue;
                            nest = etiketter.First(e => e.Navn == Sett);
                        }
                        rad[nest.Navn].Add(l.Tekst);
                    }

                    string? Tekst(string e) => rad.TryGetValue(e, out var v) && v.Count > 0 ? string.Join(' ', v).Trim() : null;
                    string? Verdi(string e) => Rens(Tekst(e));

                    var kode = koder[i].Tekst;
                    var slagTekst = Tekst("Slagretning") ?? "";
                    var slagM = SlagRegex().Match(slagTekst);
                    var antall = Tall(Tekst("Antall")) ?? Tall(Regex.Match(slagTekst, @"\((\d+)\)").Groups[1].Value) ?? 1;
                    var b = Maal(Tekst("B="));
                    var h = Maal(Tekst("H="));
                    var apning = Verdi("Åpningstype");
                    var talliBilde = AlleTall(string.Join(' ', (rad.GetValueOrDefault(Sett) ?? []).Concat(rad.GetValueOrDefault("B=") ?? []))).Where(n => n >= 250).ToList();
                    var toFloyet = (apning?.Contains("dobbel", StringComparison.OrdinalIgnoreCase) ?? false)
                        || (b is int bb && talliBilde.Where((a, ai) => talliBilde.Skip(ai + 1).Any(c => Math.Abs(a + c - bb) <= 5)).Any());
                    decimal? glassareal = decimal.TryParse((Verdi("Glassareal") ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var ga) ? ga : null;

                    ut.Add(new Kolonne(kode, slagM.Success ? slagM.Groups[1].Value.ToUpperInvariant() : null, antall, apning, b, h, toFloyet,
                        Verdi("Brannkrav"), Verdi("Lydkrav"), Verdi("U-verdi"), Verdi("Funksjon"), Verdi("Terskel"), Verdi("Glass"), glassareal,
                        Verdi("Dørblad"), Verdi("Anmerkning")));
                }
            }
            // Ingen ArchiCAD-tabell på siden: prøv Revit-oppsettet med ett kort per Dør ID.
            if (ut.Count == forFor)
            {
                ut.AddRange(LesKort(side));
            }
        }
        return ut;
    }

    // Revit-oppsett («Innerdørskjema»): ett kort per Dør ID med stor overskrift (ID01) og
    // etikettene Antall:, Bredde:, Høyde:, Lydklasse:, Brannklasse:, Farge:, Terskel:, Slagretning:
    // (Høyre: 1Stk. Venstre: 1Stk.), Glass:, Dørnummer (018,175) og Merknader:. Verdien står til høyre for etiketten.
    private static readonly string[] KortEtiketter =
        ["Antall:", "Bredde:", "Høyde:", "Lydklasse:", "Brannklasse:", "Farge:", "Terskel:", "Vrider/Håndtak:", "Låskasse:",
         "Beslag:", "Slagretning:", "Glass:", "Dørnummer", "Dørnummer:", "Merknader:", "Merknad:"];

    [GeneratedRegex(@"(Høyre|Venstre)\s*:?\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex KortSlagRegex();

    public static List<Kolonne> LesKort(PdfTekst.Side side)
    {
        var ut = new List<Kolonne>();
        var ord = side.Ord;
        if (ord.Count == 0)
        {
            return ut;
        }
        var medianH = Median(ord.Select(o => o.Y1 - o.Y0).ToList());
        var koder = ord.Where(o => KodeRegex().IsMatch(o.Tekst) && o.Y1 - o.Y0 >= medianH * 1.8).ToList();
        if (koder.Count == 0)
        {
            return ut;
        }
        var bredder = koder.SelectMany(a => koder.Where(b => Math.Abs(b.MidtY - a.MidtY) < 5 && b.X0 > a.X0 + 50).Select(b => b.X0 - a.X0)).ToList();
        var hoyder = koder.SelectMany(a => koder.Where(b => Math.Abs(b.X0 - a.X0) < 50 && b.Y0 > a.Y0 + 50).Select(b => b.Y0 - a.Y0)).ToList();
        var stdB = bredder.Count > 0 ? bredder.Min() : 520;
        var stdH = hoyder.Count > 0 ? hoyder.Min() : 470;

        foreach (var k in koder)
        {
            var hoyre = koder.Where(b => Math.Abs(b.MidtY - k.MidtY) < 5 && b.X0 > k.X0 + 50).Select(b => b.X0 - 10).DefaultIfEmpty(k.X0 + stdB - 10).Min();
            var bunn = koder.Where(b => Math.Abs(b.X0 - k.X0) < 50 && b.Y0 > k.Y0 + 50).Select(b => b.Y0 - 5).DefaultIfEmpty(k.Y0 + stdH - 5).Min();
            var venstre = k.X0 - 15;
            var kort = ord.Where(o => o.X0 >= venstre && o.X0 < hoyre && o.Y0 >= k.Y1 - 2 && o.Y1 <= bunn).ToList();

            string? Felt(string etikett)
            {
                var e = kort.Where(o => o.Tekst.Equals(etikett, StringComparison.OrdinalIgnoreCase)).OrderBy(o => o.Y0).FirstOrDefault();
                if (e is null) return null;
                var tol = Math.Max(4, (e.Y1 - e.Y0) * 0.7);
                var neste = kort.Where(o => o.X0 > e.X1 + 1 && Math.Abs(o.MidtY - e.MidtY) < tol && KortEtiketter.All(x => !x.Equals(o.Tekst, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(o => o.X0).Select(o => o.Tekst).ToList();
                var t = string.Join(' ', neste).Trim();
                return t.Length == 0 || t is "-" or "–" ? null : t;
            }
            // Slagretning har «Høyre:»/«Venstre:» som ser ut som etiketter, så de leses for seg.
            string? SlagFelt()
            {
                var e = kort.Where(o => o.Tekst.Equals("Slagretning:", StringComparison.OrdinalIgnoreCase)).OrderBy(o => o.Y0).FirstOrDefault();
                if (e is null) return null;
                var tol = Math.Max(4, (e.Y1 - e.Y0) * 0.7);
                return string.Join(' ', kort.Where(o => o.X0 > e.X1 + 1 && Math.Abs(o.MidtY - e.MidtY) < tol).OrderBy(o => o.X0).Select(o => o.Tekst));
            }

            if (Felt("Antall:") is null && Felt("Bredde:") is null && Felt("Slagretning:") is null && SlagFelt() is null)
            {
                continue;
            }
            // «2090mm» skal bli 2090 (Tall() leser tusenskille med mellomrom og ville gitt 209).
            static int? Heltall(string? s) => Regex.Match(s ?? "", @"\d+") is { Success: true } m && int.TryParse(m.Value, out var n) ? n : null;
            var antall = Heltall(Felt("Antall:")) ?? 1;
            var b = Heltall(Felt("Bredde:"));
            var h = Heltall(Felt("Høyde:"));
            var nr = (Felt("Dørnummer") ?? Felt("Dørnummer:") ?? "")
                .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(n => n.Any(char.IsDigit)).ToList();
            List<(string? S, int N)> slag = KortSlagRegex().Matches(SlagFelt() ?? "")
                .Select(m => ((string?)(m.Groups[1].Value.StartsWith("H", StringComparison.OrdinalIgnoreCase) ? "H" : "V"), int.Parse(m.Groups[2].Value)))
                .Where(x => x.Item2 > 0).ToList();
            var merknad = Felt("Merknader:") ?? Felt("Merknad:");
            var funksjon = string.Join("; ", new[] { Felt("Låskasse:"), Felt("Vrider/Håndtak:"), Felt("Beslag:") }.Where(v => v is not null));
            List<(string? S, int N)> deler = slag.Count > 0 ? slag : [(null, antall)];
            var forste = true;
            foreach (var (s, n) in deler)
            {
                ut.Add(new Kolonne(k.Tekst, s, n, null, b, h, false,
                    Felt("Brannklasse:"), Felt("Lydklasse:"), null, funksjon.Length == 0 ? null : funksjon, Felt("Terskel:"), Felt("Glass:"), null, null,
                    forste ? merknad : null, forste ? nr : null, Felt("Farge:")));
                forste = false;
            }
            // Antall uten slagretning (f.eks. «Antall: 3stk», men bare 2 med slag): resten uten slag.
            var medSlag = slag.Sum(x => x.N);
            if (slag.Count > 0 && antall > medSlag)
            {
                ut.Add(new Kolonne(k.Tekst, null, antall - medSlag, null, b, h, false, null, null, null, null, null, null, null, null, null));
            }
        }
        return ut;
    }

    public static List<DorType> SlaSammen(IEnumerable<Kolonne> kolonner) => kolonner
        .GroupBy(k => k.Kode, StringComparer.OrdinalIgnoreCase)
        .Select(g =>
        {
            string? Forste(Func<Kolonne, string?> f) => g.Select(f).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            string? Alle(Func<Kolonne, string?> f)
            {
                var v = g.Select(f).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).Distinct().ToList();
                return v.Count == 0 ? null : string.Join("; ", v);
            }
            return new DorType(g.First().Kode,
                g.Where(k => k.Slag == "H").Sum(k => k.Antall),
                g.Where(k => k.Slag == "V").Sum(k => k.Antall),
                g.Where(k => k.Slag is null).Sum(k => k.Antall),
                Forste(k => k.Apningstype),
                g.Select(k => k.Bredde).FirstOrDefault(v => v is not null),
                g.Select(k => k.Hoyde).FirstOrDefault(v => v is not null),
                g.Any(k => k.ToFloyet),
                Forste(k => k.Brann), Forste(k => k.Lyd), Forste(k => k.UVerdi), Alle(k => k.Funksjon), Forste(k => k.Terskel),
                Forste(k => k.Glass), g.Select(k => k.Glassareal).FirstOrDefault(v => v is > 0), Forste(k => k.Dorblad),
                g.Select(k => k.Anmerkning).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).Distinct().ToList(),
                g.SelectMany(k => k.Dornumre ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Forste(k => k.Farge));
        })
        .OrderBy(t => t.Kode, NaturligSammenligner.Instans)
        .ToList();

    // Samme Dør ID selv om den er skrevet litt ulikt («ID21», «ID-21», «id 21»).
    public static string Norm(string? kode) => Regex.Replace((kode ?? "").ToUpperInvariant(), "[^A-Z0-9ÆØÅ]", "");

    // Dørtype ut fra prefikset i ID-en (forklaringen står i skjemaet: ID-, BD-, IDS-, VSD-, YD-, YDP-).
    public static string? Konstruksjon(string kode)
    {
        var prefiks = kode.Split('-')[0].ToUpperInvariant();
        return prefiks switch
        {
            "ID" => "Innerdør",
            "BD" => "Boddør",
            "IDS" => "Innvendig skyvedør",
            "VSD" => "Skyvedør i yttervegg",
            "YD" => "Ytterdør",
            "YDP" => "Port",
            _ => null
        };
    }
}
