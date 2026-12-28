using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

// Lagerliste som PDF (lagerliste-pdf-forslag.html, nr. 8): hvert lager og hver bil for seg
// med egen sum, og alt lagt sammen nederst. Prisen er varens nettopris eks. mva.
public class LagerlistePdfService(ApplicationDbContext db, LagerService lagerSvc, PdfLogo logo, ITenantContext tenantContext)
{
    public sealed record Linje(Component Vare, int Antall)
    {
        public decimal? Netto => Vare.PrisNetto;
        public decimal Sum => Antall * (Netto ?? 0m);
    }

    public sealed record Gruppe(Lager Lager, List<Linje> Linjer)
    {
        public decimal Sum => Linjer.Sum(l => l.Sum);
    }

    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");

    /// Varene som ligger på hvert lager. Varer og lagre uten beholdning er ikke med.
    public async Task<List<Gruppe>> HentAsync(int? lagerId = null, IReadOnlyCollection<int>? bareVarer = null)
    {
        var varer = await db.Components.AsNoTracking().Where(c => c.ILagerstyring && c.Aktiv).ToDictionaryAsync(c => c.Id);
        var beholdning = (await lagerSvc.BeholdningAsync(lagerId: lagerId))
            .Where(b => b.Antall != 0 && varer.ContainsKey(b.ComponentId) && (bareVarer is null || bareVarer.Contains(b.ComponentId)))
            .ToLookup(b => b.LagerId);
        var lagre = await db.Lagre.AsNoTracking().Where(l => lagerId == null || l.Id == lagerId).ToListAsync();
        return lagre.Where(l => beholdning[l.Id].Any())
            .OrderBy(l => l.Type switch { LagerType.Hovedlager => 0, LagerType.Prosjektlager => 1, _ => 2 })
            .ThenBy(l => l.Navn, StringComparer.Create(Kultur, true))
            .Select(l => new Gruppe(l, beholdning[l.Id].Select(b => new Linje(varer[b.ComponentId], b.Antall))
                .OrderBy(x => x.Vare.Navn, StringComparer.Create(Kultur, true)).ToList()))
            .ToList();
    }

    public async Task<byte[]?> GenerateAsync(bool medBilde, int? lagerId = null, IReadOnlyCollection<int>? bareVarer = null)
    {
        var grupper = await HentAsync(lagerId, bareVarer);
        if (grupper.Count == 0)
        {
            return null;
        }

        var bilder = new Dictionary<int, Image>();
        if (medBilde)
        {
            var ider = grupper.SelectMany(g => g.Linjer).Select(l => l.Vare.Id).Distinct().ToList();
            foreach (var id in await db.KomponenterMedFilAsync("BildeData", ider))
            {
                // Én vare om gangen, så store originalbilder ikke blir liggende i minnet sammen.
                var vare = await db.LastFilerAsync(db.Components.FirstOrDefaultAsync(c => c.Id == id));
                if (Miniatyr(vare?.BildeData) is { } bilde)
                {
                    bilder[id] = bilde;
                }
                db.ChangeTracker.Clear();
            }
        }

        var under = grupper.Count == 1 && lagerId is not null ? grupper[0].Lager.Navn : "Alle lagre";
        return Lag(grupper, medBilde ? bilder : null, under, RapportProfil.Fra(tenantContext.Current), logo, DateTime.Now);
    }

    private static Image? Miniatyr(byte[]? data)
    {
        try
        {
            // Null fra BildeMiniatyr betyr at bildet alt er lite nok (eller ukjent format).
            return data is { Length: > 0 } ? Image.FromBinaryData(BildeMiniatyr.Lag(data, 140, trimKanter: true)?.Data ?? data) : null;
        }
        catch (Exception)
        {
            return null; // et ødelagt bilde skal ikke stoppe listen
        }
    }

    public static byte[] Lag(List<Gruppe> grupper, IReadOnlyDictionary<int, Image>? bilder, string under, RapportProfil org, PdfLogo logo, DateTime dato) =>
        Document.Create(doc => doc.Page(page =>
        {
            ListePdfStil.Side(page);
            ListePdfStil.Topp(page, org, logo, "Lagerliste", $"{under} · per {dato:dd.MM.yyyy}");
            page.Content().PaddingTop(14).Column(col =>
            {
                foreach (var g in grupper)
                {
                    col.Item().EnsureSpace(90).PaddingBottom(16).Table(t => Lagertabell(t, g, bilder, org));
                }
                if (grupper.Count > 1)
                {
                    col.Item().ShowEntire().Table(t => Oppsummert(t, grupper));
                }
                else
                {
                    col.Item().ShowEntire().BorderTop(0.9f).BorderColor(ListePdfStil.Ink).PaddingVertical(6).PaddingHorizontal(5).Row(r =>
                    {
                        r.RelativeItem().Text("Sum lagerverdi").FontSize(11).Bold();
                        r.AutoItem().Text(Kr(grupper[0].Sum) + " kr").FontSize(11).Bold();
                    });
                }

                var utenPris = grupper.SelectMany(g => g.Linjer).Where(l => l.Netto is null).Select(l => l.Vare.Id).Distinct().Count();
                col.Item().PaddingTop(6).PaddingHorizontal(5).Text("Nettopriser uten mva." + (utenPris == 0 ? ""
                    : $" {utenPris} {(utenPris == 1 ? "vare" : "varer")} mangler nettopris og er ikke med i summen.")).FontSize(7.5f).FontColor(ListePdfStil.Mut);
            });
            ListePdfStil.Bunn(page, org, "Lagerliste");
        })).GeneratePdf();

    private static void Lagertabell(TableDescriptor t, Gruppe g, IReadOnlyDictionary<int, Image>? bilder, RapportProfil org)
    {
        var kolonner = bilder is null ? 5u : 6u;
        t.ColumnsDefinition(c =>
        {
            if (bilder is not null) c.ConstantColumn(36);
            c.ConstantColumn(88);
            c.RelativeColumn();
            c.ConstantColumn(46);
            c.ConstantColumn(66);
            c.ConstantColumn(78);
        });
        // Lagernavnet og summen gjentas når lageret går over flere sider.
        t.Header(h =>
        {
            h.Cell().ColumnSpan(kolonner).PaddingBottom(2).Row(r =>
            {
                r.RelativeItem().Text(g.Lager.Navn).FontSize(11.5f).Bold().FontColor(org.Aksent);
                r.AutoItem().Text(Kr(g.Sum) + " kr").FontSize(11.5f).Bold().FontColor(org.Aksent);
            });
            if (bilder is not null) ListePdfStil.HodeTynn(h.Cell(), " ");
            ListePdfStil.HodeTynn(h.Cell(), "Varenr.");
            ListePdfStil.HodeTynn(h.Cell(), "Varenavn");
            ListePdfStil.HodeTynn(h.Cell(), "Antall", hoyre: true);
            ListePdfStil.HodeTynn(h.Cell(), "Netto", hoyre: true);
            ListePdfStil.HodeTynn(h.Cell(), "Sum", hoyre: true);
        });
        foreach (var l in g.Linjer)
        {
            var v = l.Vare;
            if (bilder is not null)
            {
                var celle = t.Cell().BorderBottom(0.5f).BorderColor(ListePdfStil.Linje).PaddingVertical(3).AlignMiddle().Height(26).Width(30).AlignCenter().AlignMiddle();
                if (bilder.TryGetValue(v.Id, out var bilde)) celle.Image(bilde).FitArea();
            }
            ListePdfStil.RadTynn(t.Cell()).Text(v.Produktkode ?? "–").FontSize(8.5f).FontColor(ListePdfStil.Mut);
            ListePdfStil.RadTynn(t.Cell()).Text(string.IsNullOrWhiteSpace(v.Navn2) ? v.Navn : $"{v.Navn} {v.Navn2}");
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Antall.ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Netto is { } n ? Kr(n) : "–");
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(l.Netto is null ? "–" : Kr(l.Sum)).SemiBold();
        }
    }

    private static void Oppsummert(TableDescriptor t, List<Gruppe> grupper)
    {
        t.ColumnsDefinition(c =>
        {
            c.RelativeColumn();
            c.ConstantColumn(60);
            c.ConstantColumn(60);
            c.ConstantColumn(100);
        });
        ListePdfStil.HodeTynn(t.Cell(), "Oppsummert");
        ListePdfStil.HodeTynn(t.Cell(), "Varer", hoyre: true);
        ListePdfStil.HodeTynn(t.Cell(), "Antall", hoyre: true);
        ListePdfStil.HodeTynn(t.Cell(), "Sum", hoyre: true);
        foreach (var g in grupper)
        {
            ListePdfStil.RadTynn(t.Cell()).Text(g.Lager.Navn);
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(g.Linjer.Count.ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(g.Linjer.Sum(l => l.Antall).ToString("N0", Kultur));
            ListePdfStil.RadTynn(t.Cell()).AlignRight().Text(Kr(g.Sum));
        }
        var varer = grupper.SelectMany(g => g.Linjer).Select(l => l.Vare.Id).Distinct().Count();
        ListePdfStil.SumTynn(t.Cell()).Text("Sum lagerverdi").FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(varer.ToString("N0", Kultur)).FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(grupper.Sum(g => g.Linjer.Sum(l => l.Antall)).ToString("N0", Kultur)).FontSize(11).Bold();
        ListePdfStil.SumTynn(t.Cell()).AlignRight().Text(Kr(grupper.Sum(g => g.Sum)) + " kr").FontSize(11).Bold();
    }

    private static string Kr(decimal v) => v.ToString("N2", Kultur);
}
