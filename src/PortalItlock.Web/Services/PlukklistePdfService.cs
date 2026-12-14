using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

public class PlukklistePdfService(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext)
{
    public sealed record Behov(int ComponentId, Component Component, int Antall);

    // Varene på plukklisten, som valgt i «Vis» på siden: "godkjente", "alle", "t{id}"
    // (ett tilbud) eller null/"dorer" (alle dørene). Samme utvalg som på skjermen.
    public async Task<List<Behov>> HentBehovAsync(int prosjektId, string? byggetrinn, string? kilde)
    {
        if (kilde is { Length: > 0 } && kilde != "dorer")
        {
            var tilbud = await db.Tilbud.AsNoTracking()
                .Where(t => t.ProsjektId == prosjektId && t.Status != EndringsmeldingStatus.Avslatt && !t.IkkeValgt)
                .Select(t => new { t.Id, t.Status }).ToListAsync();
            var ider = kilde switch
            {
                "godkjente" => tilbud.Where(t => t.Status == EndringsmeldingStatus.Godkjent).Select(t => t.Id).ToList(),
                "alle" => tilbud.Select(t => t.Id).ToList(),
                _ => tilbud.Where(t => $"t{t.Id}" == kilde).Select(t => t.Id).ToList()
            };
            var tilbudLinjer = await db.TilbudLinjer.AsNoTracking()
                .Where(l => ider.Contains(l.TilbudId) && l.ComponentId != null && l.LevertAv == LevertAv.F && !l.ErGruppering && !l.Component!.ErForbruksvare)
                .Include(l => l.Component).ThenInclude(c => c!.Type)
                .ToListAsync();
            return tilbudLinjer.Where(l => l.Component is not null)
                .GroupBy(l => l.ComponentId!.Value)
                .Select(g => new Behov(g.Key, g.First().Component!, g.Sum(l => l.Antall)))
                .Where(g => g.Antall > 0)
                .OrderBy(g => g.Component.Type?.Navn).ThenBy(g => g.Component.Navn)
                .ToList();
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);
        var behov = await db.DorKomponenter
            .Where(k => k.Dor!.ProsjektId == prosjektId && k.LevertAv == LevertAv.F && !k.ErOpsjon && k.ComponentId != 0 && !k.Component!.ErForbruksvare
                && (valgteByggetrinn == null || (k.Dor!.Plantegning != null && valgteByggetrinn.Contains(k.Dor!.Plantegning!.Byggetrinn))))
            .Include(k => k.Component).ThenInclude(c => c!.Type)
            .ToListAsync();
        return behov
            .Where(k => k.Component is not null)
            .GroupBy(k => k.ComponentId)
            .Select(g => new Behov(g.Key, g.First().Component!, g.Sum(x => x.Antall)))
            .OrderBy(x => x.Component.Type?.Navn)
            .ThenBy(x => x.Component.Navn)
            .ToList();
    }

    public async Task<List<LagretPdfLinje>> GetSnapshotLinjerAsync(int prosjektId, string? byggetrinn = null, string? kilde = null) =>
        (await HentBehovAsync(prosjektId, byggetrinn, kilde))
            .GroupBy(b => b.Component.Navn)
            .Select(g => new LagretPdfLinje(g.Key, g.Sum(x => x.Antall), null))
            .OrderBy(l => l.Navn)
            .ToList();

    public async Task<byte[]?> GenerateAsync(int prosjektId, string? byggetrinn = null, string? kilde = null)
    {
        var prosjekt = await db.Prosjekter.FindAsync(prosjektId);
        if (prosjekt is null)
        {
            return null;
        }

        var valgteByggetrinn = ByggetrinnHelper.ParseFilter(byggetrinn);

        var fraTilbud = kilde is { Length: > 0 } && kilde != "dorer";
        var gruppert = await HentBehovAsync(prosjektId, byggetrinn, kilde);

        if (gruppert.Count == 0)
        {
            return null;
        }

        var linjer = await db.PlukklisteLinjer
            .Where(p => p.ProsjektId == prosjektId)
            .ToListAsync();

        // P1 (liste-pdf-forslag.html): stående A4 i tilbudets stil - én liste nedover der det
        // som er plukket fylles inn for hånd, rute for OK og signatur nederst. Lager og
        // bestilling følges opp i lagermodulen og står ikke her.
        var org = RapportProfil.Fra(tenantContext.Current);
        var kunde = prosjekt.KundeId is { } kid ? await db.Kunder.FindAsync(kid) : null;
        var byggetrinnTekst = valgteByggetrinn is not null ? string.Join(", ", valgteByggetrinn) : "Alle";
        var utvalg = kilde switch
        {
            "godkjente" => "Godkjente tilbud",
            "alle" => "Alle tilbud",
            { Length: > 1 } k when k.StartsWith('t') && int.TryParse(k[1..], out var tid) => await db.Tilbud.AsNoTracking().Where(t => t.Id == tid).Select(t => "Tilbud " + t.Nr).FirstOrDefaultAsync() ?? "Ett tilbud",
            _ => null
        };
        var plukketPer = linjer.GroupBy(l => l.ComponentId).ToDictionary(g => g.Key, g => g.Max(l => l.AntallPlukket));
        var sum = gruppert.Sum(g => g.Antall);

        var document = Document.Create(doc =>
        {
            doc.Page(page =>
            {
                ListePdfStil.Side(page);
                ListePdfStil.Topp(page, org, pdfLogo, "Plukkliste", prosjekt.Navn);

                page.Content().PaddingTop(12).Column(col =>
                {
                    ListePdfStil.Info(col,
                        ("Kunde", kunde?.Navn ?? "–"),
                        ("Prosjekt", $"P-{prosjekt.Id}"),
                        fraTilbud ? ("Utvalg", utvalg ?? "Tilbud") : ("Byggetrinn", byggetrinnTekst),
                        ("Utskrevet", DateTime.Now.ToString("dd.MM.yyyy")),
                        ("Varer / stk", $"{gruppert.Count} varer · {sum} stk"));

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(22);
                            c.RelativeColumn(4.2f);
                            c.RelativeColumn(1.7f);
                            c.RelativeColumn(1f);
                            c.RelativeColumn(1f);
                            c.RelativeColumn(0.8f);
                            c.ConstantColumn(32);
                        });

                        table.Header(h =>
                        {
                            ListePdfStil.HodeTekst(h.Cell(), "#");
                            ListePdfStil.HodeTekst(h.Cell(), "Vare");
                            ListePdfStil.HodeTekst(h.Cell(), "Leverandør");
                            ListePdfStil.HodeTekst(h.Cell(), "Antall", hoyre: true);
                            ListePdfStil.HodeTekst(h.Cell(), "Plukket", midt: true);
                            ListePdfStil.HodeTekst(h.Cell(), "Rest", midt: true);
                            ListePdfStil.HodeTekst(h.Cell(), "OK", midt: true);
                        });

                        for (var n = 0; n < gruppert.Count; n++)
                        {
                            var g = gruppert[n];
                            const bool zebra = false; // ingen grå/hvite rader
                            var plukket = plukketPer.GetValueOrDefault(g.ComponentId);
                            ListePdfStil.Rad(table.Cell(), zebra).Text((n + 1).ToString()).FontSize(8).FontColor(ListePdfStil.Mut);
                            ListePdfStil.Vare(ListePdfStil.Rad(table.Cell(), zebra), g.Component.Navn, g.Component.Produktkode, g.Component.Type?.Navn);
                            ListePdfStil.Rad(table.Cell(), zebra).Text(g.Component.Leverandor ?? "").FontSize(8.5f);
                            ListePdfStil.Rad(table.Cell(), zebra).AlignRight().Text($"{g.Antall} {(g.Component.Enhet ?? "stk").ToLowerInvariant()}").FontSize(8.8f).Bold();
                            // Allerede plukket står med; ellers en strek å skrive på.
                            if (plukket > 0)
                            {
                                ListePdfStil.Rad(table.Cell(), zebra).AlignCenter().Text($"{Math.Min(plukket, g.Antall)}").FontSize(8.8f).Bold();
                            }
                            else
                            {
                                ListePdfStil.Rad(table.Cell(), zebra).AlignCenter().AlignBottom().Width(34).Height(11).BorderBottom(0.8f).BorderColor(Colors.Grey.Medium);
                            }
                            ListePdfStil.Rest(ListePdfStil.Rad(table.Cell(), zebra), Math.Max(0, g.Antall - plukket));
                            ListePdfStil.OkRute(ListePdfStil.Rad(table.Cell(), zebra), plukket >= g.Antall);
                        }

                        ListePdfStil.SumRad(table.Cell()).Text("");
                        ListePdfStil.SumRad(table.Cell().ColumnSpan(2)).Text("Totalt").Bold();
                        ListePdfStil.SumRad(table.Cell()).AlignRight().Text($"{sum} stk").Bold();
                        ListePdfStil.SumRad(table.Cell()).AlignCenter().Text($"{gruppert.Sum(g => Math.Min(plukketPer.GetValueOrDefault(g.ComponentId), g.Antall))}").Bold();
                        ListePdfStil.SumRad(table.Cell()).AlignCenter().Text($"{gruppert.Sum(g => Math.Max(0, g.Antall - plukketPer.GetValueOrDefault(g.ComponentId)))}").Bold();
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
            });
        });

        return document.GeneratePdf();
    }
}
