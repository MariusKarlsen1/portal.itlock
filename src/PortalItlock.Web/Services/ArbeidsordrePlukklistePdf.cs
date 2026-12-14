using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace PortalItlock.Web.Services;

// Plukkliste for én arbeidsordre (Dørbeslag → Skriv ut): varene fra tilbudene som er
// knyttet til ordren og varene lagt inn på ordren, med hylleplass, antall, plukket og
// en rute å krysse av i. Samme stil som plukklisten på prosjektet.
public class ArbeidsordrePlukklistePdf(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext)
{
    private sealed record Linje(string Navn, string? Varenr, string? Hylle, int Antall, string Enhet, int Plukket, string? Hente = null);

    public async Task<byte[]?> GenerateAsync(int arbeidsordreId)
    {
        var ordre = await db.Arbeidsordre.AsNoTracking()
            .Include(a => a.Varer).ThenInclude(v => v.Component)
            .Include(a => a.AnsvarligMontor)
            .Include(a => a.Montorer).ThenInclude(m => m.Bruker)
            .FirstOrDefaultAsync(a => a.Id == arbeidsordreId);
        if (ordre is null)
        {
            return null;
        }

        var tilbudIder = await ArbeidsordreTilbudHelper.TilbudIderAsync(db, ordre.Id, ordre.TilbudId);
        var tilbudLinjer = tilbudIder.Count == 0 ? [] : await db.TilbudLinjer.AsNoTracking()
            .Include(l => l.Component)
            .Where(l => tilbudIder.Contains(l.TilbudId) && !l.ErGruppering && l.LevertAv == LevertAv.F && !(l.Component != null && l.Component.ErForbruksvare))
            .OrderBy(l => l.TilbudId == ordre.TilbudId ? 0 : 1).ThenBy(l => l.TilbudId).ThenBy(l => l.Rekkefolge)
            .ToListAsync();

        var linjer = tilbudLinjer
            .Select(l => (l.ComponentId, Linje: new Linje(l.Navn, l.Component?.Produktkode, null, l.Antall, l.Enhet ?? l.Component?.Enhet ?? "stk",
                PlukkBestilling.Plukket(l.Plukket, l.Antall, l.AntallPlukket))))
            .Concat(ordre.Varer.Where(v => v.Antall > 0).OrderBy(v => v.Rekkefolge == 0 ? int.MaxValue : v.Rekkefolge).ThenBy(v => v.Id)
                .Select(v => (v.ComponentId, Linje: new Linje(v.Navn, v.Component?.Produktkode, null, v.Antall, v.Component?.Enhet ?? "stk",
                    v.FraLagerId is not null ? v.Antall : PlukkBestilling.Plukket(v.Plukket, v.Antall, v.AntallPlukket)))))
            .Where(x => x.Linje.Antall > 0)
            .ToList();

        // Hylleplassen på hovedlageret, når lagermodulen er i bruk.
        var ider = linjer.Where(x => x.ComponentId is not null).Select(x => x.ComponentId!.Value).Distinct().ToList();
        var hylle = ider.Count == 0 ? [] : (await db.VareLagerplasser.AsNoTracking()
                .Where(p => ider.Contains(p.ComponentId) && p.Hylle != null && p.Hylle != "" && p.Lager!.Type == LagerType.Hovedlager)
                .Select(p => new { p.ComponentId, p.Hylle }).ToListAsync())
            .GroupBy(p => p.ComponentId).ToDictionary(g => g.Key, g => g.First().Hylle!);
        // Hentehylla: egen hylle på varen, ellers ordrens. Kolonnen vises bare når varene ligger på flere hyller.
        var egne = await Hentehyller.HentAsync(db, ordre.Id);
        var rader = linjer.Select(x => (x.ComponentId is { } c && hylle.TryGetValue(c, out var h) ? x.Linje with { Hylle = h } : x.Linje)
            with { Hente = Hentehyller.For(egne, x.ComponentId, ordre.Hentehylle) }).ToList();
        var medHylle = rader.Any(r => r.Hylle is not null);
        var medHente = rader.Select(r => r.Hente?.ToUpperInvariant()).Distinct().Count() > 1;

        var org = RapportProfil.Fra(tenantContext.Current);
        var prosjekt = ordre.ProsjektId is { } pid ? await db.Prosjekter.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Navn).FirstOrDefaultAsync() : null;
        var montorer = new[] { ordre.AnsvarligMontor?.Navn }.Concat(ordre.Montorer.Select(m => m.Bruker?.Navn))
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        var adresse = string.Join(", ", new[] { ordre.Adresse, ordre.Sted }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var sum = rader.Sum(r => r.Antall);

        var document = Document.Create(doc => doc.Page(page =>
        {
            ListePdfStil.Side(page);
            ListePdfStil.Topp(page, org, pdfLogo, "Plukkliste", $"{ordre.Id} {ordre.Tittel}");

            page.Content().PaddingTop(12).Column(col =>
            {
                ListePdfStil.Info(col,
                    ("Prosjekt", prosjekt ?? "–"),
                    ("Adresse", adresse.Length > 0 ? adresse : "–"),
                    ("Dato", ordre.PlanlagtDato?.ToString("dd.MM.yyyy") ?? "–"),
                    ("Montør", montorer.Count > 0 ? string.Join(", ", montorer) : "–"),
                    ("Varer / stk", $"{rader.Count} varer · {sum} stk"));

                if (rader.Count == 0)
                {
                    col.Item().PaddingTop(10).Text("Ingen varer på ordren ennå.").FontColor(ListePdfStil.Mut);
                    return;
                }

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(22);
                        c.RelativeColumn(4.4f);
                        if (medHente) c.RelativeColumn(1.1f);
                        if (medHylle) c.RelativeColumn(1.2f);
                        c.RelativeColumn(1f);
                        c.RelativeColumn(1f);
                        c.RelativeColumn(0.8f);
                        c.ConstantColumn(32);
                    });

                    table.Header(h =>
                    {
                        ListePdfStil.HodeTekst(h.Cell(), "#");
                        ListePdfStil.HodeTekst(h.Cell(), "Vare");
                        if (medHente) ListePdfStil.HodeTekst(h.Cell(), "Hentehylle");
                        if (medHylle) ListePdfStil.HodeTekst(h.Cell(), "Lagerhylle");
                        ListePdfStil.HodeTekst(h.Cell(), "Antall", hoyre: true);
                        ListePdfStil.HodeTekst(h.Cell(), "Plukket", midt: true);
                        ListePdfStil.HodeTekst(h.Cell(), "Rest", midt: true);
                        ListePdfStil.HodeTekst(h.Cell(), "OK", midt: true);
                    });

                    for (var n = 0; n < rader.Count; n++)
                    {
                        var r = rader[n];
                        ListePdfStil.Rad(table.Cell(), false).Text((n + 1).ToString()).FontSize(8).FontColor(ListePdfStil.Mut);
                        ListePdfStil.Vare(ListePdfStil.Rad(table.Cell(), false), r.Navn, r.Varenr);
                        if (medHente) ListePdfStil.Rad(table.Cell(), false).Text(r.Hente ?? "").FontSize(8.8f).Bold();
                        if (medHylle) ListePdfStil.Rad(table.Cell(), false).Text(r.Hylle ?? "").FontSize(8.5f);
                        ListePdfStil.Rad(table.Cell(), false).AlignRight().Text($"{r.Antall} {r.Enhet.ToLowerInvariant()}").FontSize(8.8f).Bold();
                        // Allerede plukket står med; ellers en strek å skrive på.
                        if (r.Plukket > 0)
                        {
                            ListePdfStil.Rad(table.Cell(), false).AlignCenter().Text($"{Math.Min(r.Plukket, r.Antall)}").FontSize(8.8f).Bold();
                        }
                        else
                        {
                            ListePdfStil.Rad(table.Cell(), false).AlignCenter().AlignBottom().Width(34).Height(11).BorderBottom(0.8f).BorderColor(Colors.Grey.Medium);
                        }
                        var ferdig = r.Plukket >= r.Antall;
                        ListePdfStil.Rest(ListePdfStil.Rad(table.Cell(), false), Math.Max(0, r.Antall - r.Plukket));
                        ListePdfStil.OkRute(ListePdfStil.Rad(table.Cell(), false), ferdig);
                    }

                    ListePdfStil.SumRad(table.Cell()).Text("");
                    ListePdfStil.SumRad(table.Cell().ColumnSpan(1u + (medHylle ? 1u : 0u) + (medHente ? 1u : 0u))).Text("Totalt").Bold();
                    ListePdfStil.SumRad(table.Cell()).AlignRight().Text($"{sum} stk").Bold();
                    ListePdfStil.SumRad(table.Cell()).AlignCenter().Text($"{rader.Sum(r => Math.Min(r.Plukket, r.Antall))}").Bold();
                    ListePdfStil.SumRad(table.Cell()).AlignCenter().Text($"{rader.Sum(r => Math.Max(0, r.Antall - r.Plukket))}").Bold();
                    ListePdfStil.SumRad(table.Cell()).Text("");
                });

                col.Item().PaddingTop(26).ShowEntire().Row(row =>
                {
                    foreach (var felt in new[] { "Plukket av", "Dato", "Kontrollert av" })
                    {
                        row.RelativeItem().PaddingRight(14).BorderTop(0.8f).BorderColor(Colors.Grey.Medium).PaddingTop(3)
                            .Text(felt).FontSize(7.5f).FontColor(ListePdfStil.Mut);
                    }
                });
            });

            ListePdfStil.Bunn(page, org, "Plukkliste");
        }));

        return document.GeneratePdf();
    }
}
