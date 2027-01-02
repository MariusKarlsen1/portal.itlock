using System.Globalization;
using System.Text.RegularExpressions;

namespace PortalItlock.Web.Services;

/// <summary>
/// Leser en ordrebekreftelse (PDF med tekst) med faste regler, uten AI: finner kolonnene fra
/// overskriftene i tabellen, tar rabatten med i prisen og holder frakt og gebyr utenfor varene.
/// Resultatet er bare «sikkert» når hver linje går opp og summen står i dokumentet.
/// </summary>
public static partial class OrdrebekreftelseLeser
{
    public sealed record Resultat(bool Sikker, DokumentTolkService.TolketDokument Dokument);

    private enum K { Pos, Nr, Besk, Antall, Enhet, Pris, Rabatt, Sum, Annet }
    private sealed record Kolonne(K Type, double X0, double X1);
    private sealed record Bit(double X0, double X1, string Tekst);
    private sealed class Rad(int side, double y, double hoyde)
    {
        public int Side { get; } = side;
        public double Y { get; set; } = y;
        public double Hoyde { get; } = hoyde;
        public List<Bit> Ord { get; set; } = [];
        public List<Bit> Segmenter(double gap)
        {
            var ut = new List<Bit>();
            foreach (var o in Ord)
            {
                if (ut.Count > 0 && o.X0 - ut[^1].X1 <= gap)
                {
                    ut[^1] = new Bit(ut[^1].X0, Math.Max(ut[^1].X1, o.X1), ut[^1].Tekst + " " + o.Tekst);
                }
                else
                {
                    ut.Add(o);
                }
            }
            return ut;
        }
    }
    private sealed class Linje
    {
        public required Rad Rad { get; init; }
        public string Nr { get; set; } = "";
        public List<(double Y, string Tekst)> Tekst { get; } = [];
        public decimal Antall { get; set; }
        public decimal? Pris { get; set; }
        public decimal? Rabatt { get; set; }
        public decimal? Sum { get; set; }
        public DateTime? Dato { get; set; }
        public string Navn => string.Join(" ", Tekst.OrderBy(t => t.Y).Select(t => t.Tekst)).Trim();
    }

    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"^(pos\.?|linje|line|#)$", O)] private static partial Regex RPos();
    [GeneratedRegex(@"^(nummer|nr\.?|vare ?(nr\.?|nummer|kode)|artikkel( ?(nr\.?|nummer))?|art\.? ?(nr\.?|no\.?)|produkt ?(nr\.?|nummer|kode)|item( (no\.?|number|code))?|product (code|no\.?|number)|sku)$", O)] private static partial Regex RNr();
    [GeneratedRegex(@"^(beskrivelse|varenavn|benevnelse|varetekst|varebeskrivelse|tekst|description|produkt(navn)?|betegnelse|vare)$", O)] private static partial Regex RBesk();
    [GeneratedRegex(@"^(antall|ant\.?|qty\.?|quantity|mengde|kvantum|bekreftet( antall)?)$", O)] private static partial Regex RAntall();
    [GeneratedRegex(@"^(enhet|enh\.?|unit|uom)$", O)] private static partial Regex REnhet();
    [GeneratedRegex(@"^(pris.*|enhetspris|[àa][ -]?pris|unit price|price.*|netto ?pris|stk\.? ?pris|brutto ?pris)$", O)] private static partial Regex RPris();
    [GeneratedRegex(@"^(rabatt.*|rab\.?( ?%)?|disc.*)$", O)] private static partial Regex RRabatt();
    [GeneratedRegex(@"^(total.*|sum.*|beløp.*|amount.*|linjesum|netto( ?beløp)?|nettosum)$", O)] private static partial Regex RSum();
    [GeneratedRegex(@"(levering|dato|date|mva|vat|valuta)", O)] private static partial Regex RAnnet();
    [GeneratedRegex(@"\b(\w*gebyr|frakt(kostnad|tillegg)?|porto|ekspedisjon\w*|freight|shipping|miljøavgift|emballasje)\b", O)] private static partial Regex RGebyr();
    [GeneratedRegex(@"^(total|sum|netto|brutto|delsum|subtotal|mva|ordresum|å betale|grunnlag)", O)] private static partial Regex RSlutt();
    [GeneratedRegex(@"^-?\d[\d.,]*%?$")] private static partial Regex RTall();
    [GeneratedRegex(@"^(\d{1,2})[./-](\d{1,2})[./-](\d{4}|\d{2})$")] private static partial Regex RDato();
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")] private static partial Regex RIso();
    [GeneratedRegex(@"^[\p{L}\d&.\-/ ]{1,50}\b(AS|ASA|Oy|Oyj|AB|A/S|ApS|GmbH|AG|Ltd\.?|Limited|B\.?V\.?|Inc\.?)$")] private static partial Regex RFirma();

    private static readonly string[] OrdreEtiketter =
        [@"(vårt? )?ordre ?(nummer|nr\.?|no\.?)", @"(sales )?order ?(number|no\.?|nr\.?)", @"salgsordre( ?(nummer|nr\.?))?", @"ordrebekreftelse( ?(nummer|nr\.?))?"];
    private static readonly string[] ReferanseEtiketter =
    [
        @"(kundens|deres|din) (innkjøps|bestillings|ordre|rekvisisjons) ?-?(nummer|nr\.?)|bestillings ?(nummer|nr\.?)|innkjøps ?(ordre)? ?(nummer|nr\.?)|rekvisisjon( ?nr\.?)?|(customer )?(po|purchase order)( ?(number|no\.?))?|your order( no\.?)?",
        @"merk(ing|et|es)?|varemerking", @"prosjekt ?navn|prosjekt", @"(deres|din) ref(\.|eranse)?|your ref(\.|erence)?"
    ];
    private static readonly string[] LeveringEtiketter = [@"(bekreftet )?(leverings|forsendelses|sendings) ?dato|levering|delivery date|ship(ping)? date"];
    private static readonly string[] DatoEtiketter = [@"(ordre|bekreftelses)? ?dato|(order )?date"];

    public static Resultat? Les(byte[] pdf)
    {
        List<PdfTekst.Side> sider;
        try
        {
            sider = PdfTekst.LesOrd(pdf);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        return Les(sider);
    }

    internal static Resultat? Les(List<PdfTekst.Side> sider)
    {
        var rader = sider.SelectMany(Rader).ToList();
        List<Kolonne>? kol = null;
        var linjer = new List<Linje>();
        var losTekst = new List<(Rad Rad, string Tekst)>();
        var sisteLinjeRad = -1;
        var slutt = false;
        for (var i = 0; i < rader.Count; i++)
        {
            if (Overskrift(rader[i]) is { } ny)
            {
                (kol, slutt) = (ny, false);
                continue;
            }
            if (kol is null || slutt)
            {
                continue;
            }
            if (linjer.Count > 0 && rader[i].Ord.Count > 0 && RSlutt().IsMatch(rader[i].Ord[0].Tekst) && rader[i].Ord.Any(o => RTall().IsMatch(o.Tekst)))
            {
                slutt = true;
                continue;
            }

            var (l, tekst) = TolkRad(rader[i], kol);
            if (l is not null)
            {
                linjer.Add(l);
                sisteLinjeRad = i;
            }
            else if (tekst.Length > 0)
            {
                losTekst.Add((rader[i], tekst));
            }
        }

        // Varenavn over flere linjer: teksten hører til raden over, eller til raden rett under når
        // tallene er midtstilt mot teksten.
        foreach (var (rad, tekst) in losTekst)
        {
            var under = linjer.Where(l => l.Rad.Side == rad.Side && l.Rad.Y > rad.Y).MinBy(l => l.Rad.Y);
            var over = linjer.Where(l => l.Rad.Side == rad.Side && l.Rad.Y < rad.Y).MaxBy(l => l.Rad.Y);
            var maal = under is not null && under.Rad.Y - rad.Y < rad.Hoyde * 1.15 ? under
                : over is not null && rad.Y - (over.Tekst.Count > 0 ? Math.Max(over.Rad.Y, over.Tekst.Max(t => t.Y)) : over.Rad.Y) < rad.Hoyde * 2.6 ? over : null;
            maal?.Tekst.Add((rad.Y, tekst));
        }

        if (linjer.Count == 0)
        {
            return null;
        }

        var varer = linjer.Where(l => !ErGebyr(l)).ToList();
        var gebyrer = linjer.Where(ErGebyr).ToList();
        var totalt = linjer.Sum(l => l.Sum ?? 0);
        var sumStaar = rader.Skip(sisteLinjeRad + 1).SelectMany(r => Tall(r.Ord)).Any(t => Math.Abs(t.Verdi - totalt) <= 0.05m);
        var sikker = varer.Count > 0 && sumStaar && linjer.All(GaarOpp) && varer.All(l => l.Antall == Math.Floor(l.Antall) && (l.Nr.Length > 0 || l.Navn.Length > 0));

        var segmenter = rader.Select(r => r.Segmenter(9)).ToList();
        var dok = new DokumentTolkService.TolketDokument(DokumentTolkService.Ordrebekreftelse, null,
            Finn(segmenter, OrdreEtiketter, v => v.Any(char.IsDigit)), IoNr().Match(string.Join(" ", segmenter.SelectMany(s => s).Select(b => b.Tekst))) is { Success: true } io ? io.Value : null,
            null, Dato(Finn(segmenter, LeveringEtiketter, v => Dato(v) is not null)),
            varer.Select(l => new DokumentTolkService.TolketLinje(l.Nr.Length == 0 ? null : l.Nr, l.Navn.Length == 0 ? null : l.Navn, (int)Math.Round(l.Antall), Netto(l), l.Dato, null)).ToList(),
            Referanse: ReferanseEtiketter.Select(e => Finn(segmenter, [e], _ => true)).FirstOrDefault(v => v is not null),
            Gebyr: gebyrer.Count == 0 ? null : gebyrer.Sum(l => l.Sum ?? l.Antall * (l.Pris ?? 0)),
            GebyrTekst: gebyrer.Count == 0 ? null : string.Join(", ", gebyrer.Select(l => l.Navn.Length > 0 ? l.Navn : l.Nr).Distinct()),
            Dato: Dato(Finn(segmenter, DatoEtiketter, v => Dato(v) is not null)),
            Firmaer: segmenter.SelectMany(s => s).Select(b => b.Tekst.Trim()).Where(t => RFirma().IsMatch(t)).ToList(),
            Leveringssted: Leveringssted(rader, segmenter));
        return new Resultat(sikker, dok);
    }

    [GeneratedRegex(@"\bIO[\s\-_]?\d{4,6}\b", O)] private static partial Regex IoNr();

    private static bool ErGebyr(Linje l) => RGebyr().IsMatch(l.Navn) && l.Antall == 1;

    private static decimal? Netto(Linje l) =>
        l.Sum is { } s && l.Antall > 0 ? Math.Round(s / l.Antall, 2) : l.Pris is { } p ? Math.Round(p * (1 - (l.Rabatt ?? 0) / 100), 2) : null;

    private static bool GaarOpp(Linje l) =>
        l.Sum is { } s && l.Antall > 0 && (l.Pris is not { } p || Math.Abs(l.Antall * p * (1 - (l.Rabatt ?? 0) / 100) - s) <= Math.Max(0.05m, l.Antall * 0.01m));

    private static IEnumerable<Rad> Rader(PdfTekst.Side side)
    {
        if (side.Ord.Count == 0)
        {
            return [];
        }
        var hoyder = side.Ord.Select(o => o.Y1 - o.Y0).Order().ToList();
        var hoyde = Math.Max(5, hoyder[hoyder.Count / 2] * 1.25);
        var rader = new List<Rad>();
        foreach (var o in side.Ord.OrderBy(o => o.MidtY))
        {
            var rad = rader.Count > 0 && Math.Abs(rader[^1].Y - o.MidtY) <= hoyde * 0.42 ? rader[^1] : null;
            if (rad is null)
            {
                rader.Add(rad = new Rad(side.Nr, o.MidtY, hoyde));
            }
            rad.Ord.Add(new Bit(o.X0, o.X1, o.Tekst));
            rad.Y += (o.MidtY - rad.Y) / rad.Ord.Count;
        }
        foreach (var r in rader)
        {
            r.Ord = r.Ord.OrderBy(o => o.X0).ToList();
        }
        return rader;
    }

    private static List<Kolonne>? Overskrift(Rad rad)
    {
        var kol = new List<Kolonne>();
        foreach (var b in rad.Segmenter(5))
        {
            var t = b.Tekst.Trim(':', ' ');
            K? type = RPos().IsMatch(t) ? K.Pos : RNr().IsMatch(t) ? K.Nr : RBesk().IsMatch(t) ? K.Besk : RAntall().IsMatch(t) ? K.Antall
                : REnhet().IsMatch(t) ? K.Enhet : RPris().IsMatch(t) ? K.Pris : RRabatt().IsMatch(t) ? K.Rabatt : RSum().IsMatch(t) ? K.Sum : RAnnet().IsMatch(t) ? K.Annet : null;
            if (type is { } k && (k == K.Annet || kol.All(x => x.Type != k)))
            {
                kol.Add(new Kolonne(k, b.X0, b.X1));
            }
        }
        bool Har(K k) => kol.Any(x => x.Type == k);
        return Har(K.Antall) && (Har(K.Pris) || Har(K.Sum)) && (Har(K.Nr) || Har(K.Besk)) ? kol : null;
    }

    private static (Linje? Linje, string Tekst) TolkRad(Rad rad, List<Kolonne> kol)
    {
        var tallKol = kol.Where(k => k.Type is K.Antall or K.Pris or K.Rabatt or K.Sum).ToList();
        var funnet = new Dictionary<K, decimal>();
        var nr = new List<string>();
        var tekst = new List<string>();
        DateTime? dato = null;
        double? sisteTekstX = null;
        foreach (var b in SlaSammenTusen(rad.Ord))
        {
            var i = kol.Where(k => k.X0 - 4 <= b.X0).MaxBy(k => k.X0)?.Type ?? kol.MinBy(k => k.X0)!.Type;
            if (i == K.Nr)
            {
                nr.Add(b.Tekst);
                continue;
            }
            if (i == K.Pos)
            {
                continue;
            }
            var inniTekst = i == K.Besk && sisteTekstX is { } x && b.X0 - x < 6;
            if (!inniTekst && Dato(b.Tekst) is { } d)
            {
                dato ??= d;
                continue;
            }
            if (!inniTekst && RTall().IsMatch(b.Tekst) && Verdi(b.Tekst) is { } v)
            {
                var n = tallKol.Select(k => (k.Type, Avstand: Math.Max(0, Math.Max(k.X0 - b.X1, b.X0 - k.X1)), Dekker: Math.Min(k.X1, b.X1) - Math.Max(k.X0, b.X0)))
                    .OrderBy(k => k.Avstand).ThenByDescending(k => k.Dekker).First();
                if (n.Avstand <= 30)
                {
                    funnet.TryAdd(n.Type, v);
                    continue;
                }
            }
            if (i == K.Besk)
            {
                tekst.Add(b.Tekst);
                sisteTekstX = b.X1;
            }
        }

        var t = string.Join(" ", tekst);
        if (!funnet.TryGetValue(K.Antall, out var antall) || !(funnet.ContainsKey(K.Pris) || funnet.ContainsKey(K.Sum)))
        {
            return (null, t);
        }
        var l = new Linje
        {
            Rad = rad, Nr = string.Join(" ", nr), Antall = antall, Dato = dato,
            Pris = funnet.TryGetValue(K.Pris, out var p) ? p : null, Rabatt = funnet.TryGetValue(K.Rabatt, out var r) ? r : null, Sum = funnet.TryGetValue(K.Sum, out var s) ? s : null
        };
        if (t.Length > 0)
        {
            l.Tekst.Add((rad.Y, t));
        }
        return (l, "");
    }

    // «4 786,00» leses som to ord i PDF-en.
    private static List<Bit> SlaSammenTusen(List<Bit> ord)
    {
        var ut = new List<Bit>();
        foreach (var o in ord)
        {
            if (ut.Count > 0 && o.X0 - ut[^1].X1 < 5 && ForTusen().IsMatch(ut[^1].Tekst) && EtterTusen().IsMatch(o.Tekst))
            {
                ut[^1] = new Bit(ut[^1].X0, o.X1, ut[^1].Tekst + o.Tekst);
            }
            else
            {
                ut.Add(o);
            }
        }
        return ut;
    }

    [GeneratedRegex(@"^-?\d{1,3}(\d{3})*$")] private static partial Regex ForTusen();
    [GeneratedRegex(@"^\d{3}([.,]\d{1,4})?$")] private static partial Regex EtterTusen();

    private static IEnumerable<(Bit Bit, decimal Verdi)> Tall(List<Bit> ord) =>
        SlaSammenTusen(ord).Where(b => RTall().IsMatch(b.Tekst)).Select(b => (b, Verdi(b.Tekst))).Where(x => x.Item2 is not null).Select(x => (x.b, x.Item2!.Value));

    internal static decimal? Verdi(string tekst)
    {
        var t = tekst.Trim().TrimEnd('%', ',', '.').Replace(" ", "");
        int komma = t.LastIndexOf(','), punkt = t.LastIndexOf('.');
        var desimal = komma >= 0 && punkt >= 0 ? (komma > punkt ? ',' : '.')
            : komma >= 0 ? (t.Count(c => c == ',') > 1 ? '\0' : ',')
            : punkt >= 0 && t.Count(c => c == '.') == 1 && t.Length - punkt - 1 != 3 ? '.' : '\0';
        var rent = new string(t.Where(c => char.IsDigit(c) || c == '-' || c == desimal).ToArray()).Replace(',', '.');
        return decimal.TryParse(rent, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    internal static DateTime? Dato(string? tekst)
    {
        if (tekst is null)
        {
            return null;
        }
        var t = tekst.Trim();
        if (RIso().IsMatch(t) && DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
        {
            return iso;
        }
        if (RDato().Match(t) is not { Success: true } m)
        {
            return null;
        }
        int dag = int.Parse(m.Groups[1].Value), mnd = int.Parse(m.Groups[2].Value), aar = int.Parse(m.Groups[3].Value);
        aar += aar < 100 ? 2000 : 0;
        return aar > 2000 && mnd is >= 1 and <= 12 && dag >= 1 && dag <= DateTime.DaysInMonth(aar, mnd) ? new DateTime(aar, mnd, dag) : null;
    }

    // Verdien til en etikett: «Ordrenummer    179567», «Ordrenr: 179567», eller verdien rett under.
    private static string? Finn(List<List<Bit>> rader, string[] etiketter, Func<string, bool> gyldig)
    {
        foreach (var e in etiketter)
        {
            var hel = new Regex($@"^({e})\s*:?$", O);
            var inni = new Regex($@"^({e})\s*[: ]\s*(?<v>.+)$", O);
            for (var i = 0; i < rader.Count; i++)
            {
                for (var j = 0; j < rader[i].Count; j++)
                {
                    var b = rader[i][j];
                    string? v = null;
                    if (hel.IsMatch(b.Tekst))
                    {
                        v = j + 1 < rader[i].Count && gyldig(rader[i][j + 1].Tekst) ? rader[i][j + 1].Tekst
                            : j + 1 >= rader[i].Count && b.Tekst.EndsWith(':') || i + 1 >= rader.Count || ErEtikett(rader[i + 1].FirstOrDefault(u => Math.Abs(u.X0 - b.X0) < 6)?.Tekst) ? null
                            : rader[i + 1].FirstOrDefault(u => Math.Abs(u.X0 - b.X0) < 6)?.Tekst;
                    }
                    else if (b.Tekst.Contains(':') && inni.Match(b.Tekst) is { Success: true } m)
                    {
                        v = m.Groups["v"].Value;
                    }
                    if (v is not null && !ErEtikett(v) && gyldig(v.Trim()))
                    {
                        return v.Trim();
                    }
                }
            }
        }
        return null;
    }

    [GeneratedRegex(@"^(delivery address|ship to|leverings?adresse|vareadresse|leveres til)\s*:?$", O)] private static partial Regex RLeveringssted();

    // Linjene rett under «Leveringsadresse».
    private static string? Leveringssted(List<Rad> rader, List<List<Bit>> segmenter)
    {
        for (var i = 0; i < segmenter.Count; i++)
        {
            if (segmenter[i].FirstOrDefault(b => RLeveringssted().IsMatch(b.Tekst)) is not { } tittel)
            {
                continue;
            }
            var linjer = new List<string>();
            for (var (j, y) = (i + 1, rader[i].Y); j < rader.Count && rader[j].Side == rader[i].Side && rader[j].Y - y < rader[i].Hoyde * 3 && linjer.Count < 7; j++)
            {
                if (segmenter[j].FirstOrDefault(b => Math.Abs(b.X0 - tittel.X0) < 6) is { } b)
                {
                    linjer.Add(b.Tekst);
                    y = rader[j].Y;
                }
            }
            return linjer.Count == 0 ? null : string.Join(", ", linjer);
        }
        return null;
    }

    private static bool ErEtikett(string? t) => t is null || t.TrimEnd().EndsWith(':')
        || EtikettOrd().IsMatch(t) || OrdreEtiketter.Concat(ReferanseEtiketter).Concat(LeveringEtiketter).Any(e => Regex.IsMatch(t, $"^({e})$", O));

    [GeneratedRegex(@"^(kunde\w*|kundens \w+|vår ref\w*\.?|betaling\w*|levering\w*|forsendelse\w*( dato)?|andre vilkår|web dokument nr\.?|prosjekt( ?(id|navn|nr))?|valuta|side|tel\.?|telefon|vat|org\.? ?nr\.?)$", O)] private static partial Regex EtikettOrd();
}
