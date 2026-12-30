using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.JSInterop;
using PortalItlock.Web.Data;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Prinsippskissene som står på siden av beslagene i dørskjemaet og på dørkortene.
// Skissene tegnes i nettleseren (js/prinsippskisse.js). Bildene ligger i minnet en kort stund
// under en tilfeldig nøkkel, til PDF-en hentes. Ingenting lagres på disk eller i databasen.
public class DorSkisser(ApplicationDbContext db, IMemoryCache minne, ITenantContext tenant, IJSRuntime js)
{
    public sealed record Tegn(string Navn, Image Bilde);
    public sealed record Skisse(Image Inn, Image Ut);
    public sealed record Samling(IReadOnlyDictionary<int, Skisse> Dorer, IReadOnlyList<Tegn> Forklaring);

    public sealed record Par(string Inn, string Ut);
    public sealed record Forklaring(string Navn, string Bilde);

    private const int PerRunde = 6;
    private static readonly TimeSpan Levetid = TimeSpan.FromMinutes(20);

    private string Nokkel(string id) => $"dorskisser:{tenant.Current?.Id}:{id}";

    /// Bildene som ble tegnet, eller null når nøkkelen er ukjent, utløpt eller fra en annen organisasjon.
    public Samling? Hent(string? id) => string.IsNullOrWhiteSpace(id) ? null : minne.Get<Samling>(Nokkel(id));

    public string Legg(Samling samling)
    {
        var id = Guid.NewGuid().ToString("N");
        minne.Set(Nokkel(id), samling, Levetid);
        return id;
    }

    /// Tegner skissene for dørene (alle når valgte er null). Dører uten beslag som kan tegnes, får ingen.
    public async Task<string> TegnAsync(int prosjektId, IReadOnlySet<int>? valgte, string? byggetrinn, Func<int, int, Task>? fremdrift = null)
    {
        var trinn = ByggetrinnHelper.ParseFilter(byggetrinn);
        var dorer = await db.Dorer.AsNoTracking()
            .Where(d => d.ProsjektId == prosjektId && (trinn == null || (d.Plantegning != null && trinn.Contains(d.Plantegning.Byggetrinn))))
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
            .Include(d => d.Komponenter.Where(k => !k.ErOpsjon)).ThenInclude(k => k.ValgtType)
            .Include(d => d.Funksjoner)
            .ToListAsync();

        var regler = await PrinsippskisseRegler.HentReglerAsync(db);
        // Like dører tegnes bare én gang.
        var grupper = new Dictionary<string, (PrinsippskisseTegning Tegning, List<int> Dorer)>();
        foreach (var dor in dorer.Where(d => valgte is null || valgte.Contains(d.Id)))
        {
            if (db.LaastVersjon is not null)
            {
                dor.PrinsippskisseValg = await LaastVersjon.PrinsippskisseValgAsync(db, dor.Id);
            }
            var t = PrinsippskisseRegler.FraDor(dor, PrinsippskisseValg.Les(dor.PrinsippskisseValg), regler).Tegning;
            if (t.Deler.Count == 0)
            {
                continue;
            }
            t.Merking = false;
            var lik = JsonSerializer.Serialize(new { t.Hengsler, t.Slaar, t.ToFloyet, t.Automatikkside, t.Panikktype, t.PanikkAktiv, t.SensorPaaBegge, t.VisHoyder, t.BareDora, t.SvartHvitt,
                Deler = t.Deler.Order(), El = t.Elektriske.Order(), Laas = t.Laas.OrderBy(x => x.Key), H = t.AlleHoyder.OrderBy(x => x.Key), t.Funksjoner });
            if (!grupper.TryGetValue(lik, out var g))
            {
                grupper[lik] = g = (t, []);
            }
            g.Dorer.Add(dor.Id);
        }

        var ferdige = new Dictionary<int, Skisse>();
        var antall = grupper.Values.Sum(g => g.Dorer.Count);
        foreach (var runde in grupper.Values.Chunk(PerRunde))
        {
            if (fremdrift is not null)
            {
                await fremdrift(ferdige.Count, antall);
            }
            var bilder = await js.InvokeAsync<List<Par>>("prinsippskisse.tilDokument", runde.Select(g => g.Tegning));
            for (var i = 0; i < runde.Length; i++)
            {
                var skisse = new Skisse(Bilde(bilder[i].Inn), Bilde(bilder[i].Ut));
                foreach (var id in runde[i].Dorer)
                {
                    ferdige[id] = skisse;
                }
            }
        }
        var forklaring = ferdige.Count == 0 ? [] : await js.InvokeAsync<List<Forklaring>>("prinsippskisse.forklaringTilDokument");
        return Legg(new Samling(ferdige, [.. forklaring.Select(f => new Tegn(f.Navn, Bilde(f.Bilde)))]));
    }

    private static Image Bilde(string base64) => Image.FromBinaryData(Convert.FromBase64String(base64));

    /// Spalten til høyre: innsiden over utsiden, og forklaringen under.
    public static void Spalte(ColumnDescriptor col, Skisse skisse, IReadOnlyList<Tegn> forklaring, float hoyde)
    {
        foreach (var (navn, bilde, luft) in new[] { ("Sett fra innsiden", skisse.Inn, 0f), ("Sett fra utsiden", skisse.Ut, 10f) })
        {
            col.Item().PaddingTop(luft).ShowEntire().Column(c =>
            {
                c.Item().AlignCenter().Text(navn).FontSize(8).SemiBold();
                c.Item().PaddingTop(3).MaxHeight(hoyde).AlignCenter().Image(bilde).FitArea();
            });
        }
        col.Item().PaddingTop(8).Inlined(rad =>
        {
            rad.HorizontalSpacing(9);
            rad.VerticalSpacing(3);
            foreach (var tegn in forklaring)
            {
                rad.Item().Row(r =>
                {
                    r.AutoItem().Width(14).Height(8.4f).Image(tegn.Bilde).FitArea();
                    r.AutoItem().PaddingLeft(3).AlignMiddle().Text(tegn.Navn).FontSize(6.5f).FontColor("#6B7280");
                });
            }
        });
        col.Item().PaddingTop(3).Text("Høyder er fra ferdig gulv til senter.").FontSize(6.5f).FontColor("#6B7280");
    }
}
