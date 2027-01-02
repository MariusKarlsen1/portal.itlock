using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using static PortalItlock.Web.Services.ElektroTegningOppsett;

namespace PortalItlock.Web.Services;

/// <summary>
/// Tegninger i Elektro: lagring, opplasting, oppsettet for symboler og regler, og veien
/// fra tegning til tilbud. Hver operasjon bruker egen databasekobling, som i ElektroService.
/// </summary>
public class ElektroTegningService(ApplicationDbContext db, ElektroService elektro)
{
    public const long MaksDokument = 30_000_000;

    private ApplicationDbContext Ny() => db.UtenVersjon();

    // ---------- Oppsett ----------

    public async Task<TegneOppsett> OppsettAsync()
    {
        await using var d = Ny();
        var json = await d.ElektroTegneoppsett.OrderBy(o => o.Id).Select(o => o.Innhold).FirstOrDefaultAsync();
        return json is null ? Standard() : Les<TegneOppsett>(json);
    }

    public async Task LagreOppsettAsync(TegneOppsett o)
    {
        await using var d = Ny();
        var id = await d.ElektroTegneoppsett.OrderBy(x => x.Id).Select(x => x.Id).FirstOrDefaultAsync();
        d.Update(new ElektroTegneoppsett { Id = id, Innhold = Skriv(o) });
        await d.SaveChangesAsync();
    }

    /// Eksempler på produkter, kabelpriser og regler. Rører ikke det som er satt opp fra før.
    public async Task LeggInnEksemplerAsync()
    {
        var o = await OppsettAsync();
        await using var d = Ny();
        var finnes = await d.ElektroProdukter.ToListAsync();
        var nye = new List<(TegneSymbol S, ElektroProdukt P)>();
        foreach (var (symbol, navn, kost, timer) in EksempelProdukter)
        {
            if (o.Symboler.FirstOrDefault(s => s.Id == symbol) is not { } s || s.Produkter.Any(id => finnes.Any(p => p.Id == id)))
            {
                continue;
            }
            var p = finnes.FirstOrDefault(x => x.Navn == navn);
            if (p is null)
            {
                p = new ElektroProdukt { Navn = navn, Timer = timer, Materiell = ElektroBeregning.Skriv(new List<ElektroMateriell> { new() { Navn = navn, Kost = kost } }) };
                d.ElektroProdukter.Add(p);
            }
            nye.Add((s, p));
        }
        await d.SaveChangesAsync();
        nye.ForEach(x => x.S.Produkter = [x.P.Id]);
        foreach (var (id, kost, timer) in EksempelKabler)
        {
            if (o.Kabler.FirstOrDefault(k => k.Id == id) is { Kost: 0, Timer: 0 } k)
            {
                (k.Kost, k.Timer) = (kost, timer);
            }
        }
        if (o.Regler.Count <= ElektroRegelverk.Regler().Count)
        {
            ElektroRegelverk.LeggTil(o, EksempelRegler());
        }
        await LagreOppsettAsync(o);
    }

    // ---------- Tegninger ----------

    public async Task<List<ElektroTegning>> AlleAsync(int? tilbudId = null)
    {
        await using var d = Ny();
        return await d.ElektroTegninger.AsNoTracking().Where(t => tilbudId == null || t.TilbudId == tilbudId).OrderByDescending(t => t.EndretDato).Select(t => new ElektroTegning
        {
            Id = t.Id, Navn = t.Navn, TilbudId = t.TilbudId, AntallUtstyr = t.AntallUtstyr, Sum = t.Sum, EndretDato = t.EndretDato,
            Tilbud = t.Tilbud == null ? null : new ElektroTilbud { Id = t.Tilbud.Id, Nummer = t.Tilbud.Nummer, Navn = t.Tilbud.Navn, KundeNavn = t.Tilbud.KundeNavn, Status = t.Tilbud.Status }
        }).ToListAsync();
    }

    public async Task<ElektroTegning?> HentAsync(int id)
    {
        await using var d = Ny();
        return await d.ElektroTegninger.AsNoTracking().Include(t => t.Tilbud).FirstOrDefaultAsync(t => t.Id == id);
    }

    public async Task<int?> BildeIdAsync(int tegningId)
    {
        await using var d = Ny();
        return await d.ElektroFiler.Where(f => f.TegningId == tegningId).OrderByDescending(f => f.Id).Select(f => (int?)f.Id).FirstOrDefaultAsync();
    }

    public async Task<ElektroFil?> FilAsync(int id)
    {
        await using var d = Ny();
        return await d.ElektroFiler.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id);
    }

    public sealed record Lest(string Navn, string ContentType, byte[] Data, TegningInnhold Innhold);

    /// Gjør en PDF eller et bilde klart: størrelse, og rom, dører og målestokk når PDF-en har tekst og streker.
    public static async Task<(Lest? Tegning, string? Feil)> LesFilAsync(IBrowserFile fil)
    {
        var l = await PlantegningOpplasting.LesAsync(fil);
        return l.Data is null ? (null, l.Feil ?? "Filen kunne ikke leses.") : await Task.Run(() => Klargjor(fil.Name, l.Data, l.ContentType, l.Pdf));
    }

    public static (Lest? Tegning, string? Feil) Klargjor(string filnavn, byte[] data, string contentType, byte[]? pdf)
    {
        using var strom = new MemoryStream(data);
        using var kodek = SkiaSharp.SKCodec.Create(strom);
        if (kodek is null || kodek.Info.Width < 50 || kodek.Info.Height < 50 || contentType is not ("image/png" or "image/jpeg" or "image/webp"))
        {
            return (null, "Bruk en PDF eller et bilde (PNG, JPG eller WebP).");
        }
        // Bilder fra mobil kan være lagret på siden, med beskjed om å snu dem.
        var snudd = (int)kodek.EncodedOrigin >= 5;
        var (b, h) = snudd ? (kodek.Info.Height, kodek.Info.Width) : (kodek.Info.Width, kodek.Info.Height);
        var i = new TegningInnhold { H = Math.Round(1400.0 * h / b, 1) };
        if (pdf is not null)
        {
            try
            {
                LesPlan(PdfPlan.LesSide(pdf), i);
            }
            catch (Exception)
            {
                // Tegningen kan fortsatt brukes. Rom og målestokk settes for hånd.
                (i.Rom, i.Dorer, i.M, i.Skala) = ([], [], 0, 0);
            }
        }
        return (new Lest(Path.GetFileNameWithoutExtension(filnavn), contentType, data, i), null);
    }

    public static void LesPlan(PdfPlan.Side side, TegningInnhold i)
    {
        var k = i.B / side.Bredde;
        if (PlanDorLeser.LesSkala(side) is { } skala)
        {
            // Ett PDF-punkt er 1/72 tomme på papiret.
            i.Skala = skala;
            i.M = k / (0.0254 / 72 * skala);
        }
        foreach (var r in PlanDorLeser.LesRom(side).Take(400))
        {
            var (x, y, b, h) = Ramme(side, r, i.M / k);
            i.Rom.Add(new TegningRom
            {
                Id = i.Neste++, Navn = r.Navn, Type = RomType(r.Navn), M2 = r.M2,
                X = Math.Round(x * k, 1), Y = Math.Round(y * k, 1), B = Math.Round(b * k, 1), H = Math.Round(h * k, 1)
            });
        }
        i.Dorer = PlanDorLeser.Les(side, []).Take(400).Select(d => new TegningDor
        {
            X = Math.Round(d.PosX / 100 * i.B, 1), Y = Math.Round(d.PosY / 100 * i.H, 1),
            Navn = string.Join(" · ", new[] { d.DorIdKode ?? d.Nummer, d.RomNavn }.Where(s => !string.IsNullOrWhiteSpace(s)))
        }).ToList();
        // Dører med samme navn får nummer, så de kan velges hver for seg.
        foreach (var g in i.Dorer.GroupBy(d => d.Navn).Where(g => g.Count() > 1 || g.Key.Length == 0).ToList())
        {
            var nr = 1;
            foreach (var d in g)
            {
                d.Navn = $"{(g.Key.Length == 0 ? "Dør" : g.Key)} ({nr++})";
            }
        }
    }

    // Rommet rundt romstempelet: veggene som gir det arealet som står på tegningen.
    // Finnes ingen slike, brukes et kvadrat med riktig areal.
    private static (double X, double Y, double B, double H) Ramme(PdfPlan.Side side, PlanDorLeser.FunnetRom r, double perMeter)
    {
        var (cx, cy) = (r.Midt.X, r.Midt.Y);
        if (perMeter <= 0 || r.M2 is not { } m2)
        {
            var s = side.Bredde * 0.06;
            return (cx - s / 2, cy - s / 2, s, s);
        }
        var areal = m2 * perMeter * perMeter;
        var maks = Math.Sqrt(areal) * 4;
        List<double> v = [], hoy = [], o = [], n = [];
        void Strek(PdfPlan.P a, PdfPlan.P b)
        {
            if (Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) > 0.6 * perMeter && Math.Abs(a.X - cx) < maks && Math.Min(a.Y, b.Y) < cy && Math.Max(a.Y, b.Y) > cy)
            {
                (a.X < cx ? v : hoy).Add(Math.Abs(a.X - cx));
            }
            else if (Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(a.X - b.X) > 0.6 * perMeter && Math.Abs(a.Y - cy) < maks && Math.Min(a.X, b.X) < cx && Math.Max(a.X, b.X) > cx)
            {
                (a.Y < cy ? o : n).Add(Math.Abs(a.Y - cy));
            }
        }
        side.Streker.ForEach(s => Strek(s.A, s.B));
        foreach (var l in side.Linjer)
        {
            for (var i = 1; i < l.Count; i++)
            {
                Strek(l[i - 1], l[i]);
            }
        }
        static List<double> Naere(List<double> l) => l.Where(d => d > 2).Select(d => Math.Round(d, 1)).Distinct().Order().Take(14).ToList();
        (double Feil, double V, double H, double O, double N)? best = null;
        var (lo, ln) = (Naere(o), Naere(n));
        foreach (var a in Naere(v))
        {
            foreach (var b in Naere(hoy))
            {
                foreach (var c in lo)
                {
                    foreach (var e in ln)
                    {
                        var feil = Math.Abs((a + b) * (c + e) / areal - 1);
                        if (feil < 0.1 && (best is null || feil < best.Value.Feil))
                        {
                            best = (feil, a, b, c, e);
                        }
                    }
                }
            }
        }
        if (best is { } x)
        {
            return (cx - x.V, cy - x.O, x.V + x.H, x.O + x.N);
        }
        var side2 = Math.Sqrt(areal);
        return (cx - side2 / 2, cy - side2 / 2, side2, side2);
    }

    public async Task<int> OpprettAsync(string navn, Lest l, int? tilbudId)
    {
        await using var d = Ny();
        var t = new ElektroTegning { Navn = navn.Trim(), TilbudId = tilbudId, Innhold = Skriv(l.Innhold), OpprettetDato = NorskTid.Na, EndretDato = NorskTid.Na };
        d.ElektroFiler.Add(new ElektroFil { Tegning = t, Navn = l.Navn, ContentType = l.ContentType, Data = l.Data, Storrelse = l.Data.Length, Dato = NorskTid.Na });
        await d.SaveChangesAsync();
        return t.Id;
    }

    /// Ny versjon av tegningen. Utstyret og kablene blir stående på samme sted.
    public async Task ByttFilAsync(int id, Lest l)
    {
        await using var d = Ny();
        if (await d.ElektroTegninger.FirstOrDefaultAsync(t => t.Id == id) is not { } t)
        {
            return;
        }
        var (gammel, ny) = (Les<TegningInnhold>(t.Innhold), l.Innhold);
        var f = ny.H / gammel.H;
        foreach (var u in gammel.Utstyr)
        {
            u.Y *= f;
        }
        foreach (var k in gammel.Kabler)
        {
            k.Y *= f;
        }
        foreach (var v in gammel.Vegger)
        {
            (v.Y1, v.Y2) = (v.Y1 * f, v.Y2 * f);
        }
        gammel.H = ny.H;
        if (ny.M > 0)
        {
            (gammel.M, gammel.Skala) = (ny.M, ny.Skala);
        }
        if (ny.Rom.Count > 0)
        {
            ny.Rom.ForEach(r => r.Id = gammel.Neste++);
            gammel.Rom = ny.Rom;
        }
        if (ny.Dorer.Count > 0)
        {
            gammel.Dorer = ny.Dorer;
        }
        (t.Innhold, t.EndretDato, t.Versjon) = (Skriv(gammel), NorskTid.Na, t.Versjon + 1);
        await using var tx = await d.Database.BeginTransactionAsync();
        await d.ElektroFiler.Where(x => x.TegningId == id).ExecuteDeleteAsync();
        d.ElektroFiler.Add(new ElektroFil { TegningId = id, Navn = l.Navn, ContentType = l.ContentType, Data = l.Data, Storrelse = l.Data.Length, Dato = NorskTid.Na });
        await d.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task GiNavnAsync(int id, string navn)
    {
        await using var d = Ny();
        await d.ElektroTegninger.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Navn, navn.Trim()));
    }

    public async Task SlettAsync(int id)
    {
        await using var d = Ny();
        await d.ElektroTegninger.Where(t => t.Id == id).ExecuteDeleteAsync();
    }

    /// Satsene i tilbudet når tegningen hører til et, ellers de vanlige.
    public async Task<ElektroInnhold> SatserAsync(int? tilbudId)
    {
        if (tilbudId is { } id && await elektro.HentAsync(id) is { } t)
        {
            var i = ElektroBeregning.Les<ElektroInnhold>(t.Innhold);
            return new ElektroInnhold { Timepris = i.Timepris, Timekost = i.Timekost, Paslag = i.Paslag };
        }
        var o = await elektro.OppsettAsync();
        return new ElektroInnhold { Timepris = o.Timepris, Timekost = o.Timekost, Paslag = o.Paslag };
    }

    /// Lagrer. Svaret er null når noen andre har lagret i mellomtiden.
    public async Task<int?> LagreAsync(int id, int versjon, TegningInnhold t, decimal sum)
    {
        await using var d = Ny();
        var (json, na, antall) = (Skriv(t), NorskTid.Na, t.Utstyr.Count);
        return await d.ElektroTegninger.Where(x => x.Id == id && x.Versjon == versjon).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Innhold, json).SetProperty(x => x.Sum, sum).SetProperty(x => x.AntallUtstyr, antall)
            .SetProperty(x => x.EndretDato, na).SetProperty(x => x.Versjon, versjon + 1)) == 1 ? versjon + 1 : null;
    }

    /// Lager tilbudet, eller bytter ut det som kom fra denne tegningen sist.
    public async Task<(int? TilbudId, string? Feil)> TilTilbudAsync(int id, Kunde? kunde, int? kontaktId)
    {
        if (await HentAsync(id) is not { } tegning)
        {
            return (null, "Fant ikke tegningen.");
        }
        var deler = ElektroTegningBeregning.Deler(id, tegning.Navn, Les<TegningInnhold>(tegning.Innhold), await OppsettAsync(), await elektro.ProdukterAsync());
        if (deler.Count == 0)
        {
            return (null, "Tegningen har ikke noe nytt utstyr ennå.");
        }
        var tilbudId = tegning.TilbudId;
        if (tilbudId is null)
        {
            if (kunde is null)
            {
                return (null, "Velg en kunde først.");
            }
            tilbudId = await elektro.OpprettAsync(kunde, kontaktId);
            await using var d = Ny();
            await d.ElektroTegninger.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.TilbudId, tilbudId));
        }
        if (await elektro.HentAsync(tilbudId.Value) is not { } tilbud)
        {
            return (null, "Fant ikke tilbudet.");
        }
        var i = ElektroBeregning.Les<ElektroInnhold>(tilbud.Innhold);
        var plass = i.Deler.FindIndex(x => x.TegningId == id);
        i.Deler.RemoveAll(x => x.TegningId == id);
        i.Deler.InsertRange(plass < 0 ? i.Deler.Count : plass, deler);
        if (string.IsNullOrWhiteSpace(tilbud.Navn))
        {
            tilbud.Navn = tegning.Navn;
        }
        return await elektro.LagreAsync(tilbud, i) ? (tilbudId, null) : (null, "Tilbudet er signert og kan ikke endres.");
    }

    public async Task<byte[]?> PdfAsync(int id, Tenant? tenant, PdfLogo logo)
    {
        if (await HentAsync(id) is not { } t || await BildeIdAsync(id) is not { } fil || await FilAsync(fil) is not { } bilde)
        {
            return null;
        }
        return ElektroTegningPdf.Lag(t, Les<TegningInnhold>(t.Innhold), await OppsettAsync(), await elektro.ProdukterAsync(), bilde.Data, tenant, logo);
    }

    // ---------- Dokumenter ----------

    public async Task<List<ElektroFil>> DokumenterAsync()
    {
        await using var d = Ny();
        return await d.ElektroFiler.AsNoTracking().Where(f => f.TegningId == null && f.MeldingId == null && f.TilbudId == null && !f.Produktbilde).OrderBy(f => f.Navn)
            .Select(f => new ElektroFil { Id = f.Id, Navn = f.Navn, ContentType = f.ContentType, Storrelse = f.Storrelse, Dato = f.Dato }).ToListAsync();
    }

    public async Task LeggTilDokumentAsync(string navn, string contentType, byte[] data)
    {
        await using var d = Ny();
        d.ElektroFiler.Add(new ElektroFil { Navn = navn, ContentType = contentType, Data = data, Storrelse = data.Length, Dato = NorskTid.Na });
        await d.SaveChangesAsync();
    }

    public async Task SlettDokumentAsync(int id)
    {
        await using var d = Ny();
        await d.ElektroFiler.Where(f => f.Id == id && f.TegningId == null && f.MeldingId == null && f.TilbudId == null && !f.Produktbilde).ExecuteDeleteAsync();
    }
}
