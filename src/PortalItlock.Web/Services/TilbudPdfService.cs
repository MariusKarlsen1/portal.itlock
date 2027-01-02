using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PortalItlock.Web.Services;

public class TilbudPdfService(ApplicationDbContext db, PdfLogo pdfLogo, ITenantContext tenantContext)
{
    private static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("nb-NO");
    private static readonly Color Sand = PdfStil.Sand;
    private static readonly Color SandBorder = PdfStil.SandBorder;
    private static readonly Color Accent = PdfStil.Accent;
    private static readonly Color Ink = Color.FromHex("#292927");

    private const decimal MvaSats = 0.25m;

    // Forsidens kolonne: lysegrå, med prikker som blir større ned mot høyre. De stopper
    // over kontaktpersonen, så teksten nederst står rent.
    private static readonly Color ForsideGra = Color.FromHex("#EFF1F4");
    private static readonly string ForsidePrikker = LagForsidePrikker();

    // Plattformeierens skjulte bruker vises aldri for kunder. For itlock selv brukes den
    // personlige e-posten i stedet for fellesadressen når kontaktpersonen er daglig leder.
    public static (string? Navn, string? Epost) Kontaktperson(RapportProfil org, Bruker? oppretter, Bruker? prosjektleder)
    {
        static bool Synlig(Bruker? b) => b is { ErSkjult: false } && !EpostHjelper.ErLik(b.Epost, FirmaInfo.EierEpost);
        var person = Synlig(oppretter) ? oppretter : Synlig(prosjektleder) ? prosjektleder : null;
        var navn = person?.Navn ?? (org.ErStandard ? FirmaInfo.Kontaktperson : null);
        var epost = person?.Epost ?? org.Epost;
        if (org.ErStandard && navn == FirmaInfo.Kontaktperson && (person is null || EpostHjelper.ErLik(epost, org.Epost)))
        {
            epost = FirmaInfo.Epost;
        }
        return (navn, epost);
    }

    private static string LagForsidePrikker()
    {
        var svg = new System.Text.StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"160\" height=\"842\" viewBox=\"0 0 160 842\"><g fill=\"{LogoGraatone.Farge}\">");
        for (var y = 230.0; y <= 638; y += 13.5)
        {
            for (var x = 8.0; x <= 158; x += 13.5)
            {
                var dy = (y - 638) * 0.8;
                var r = 3.6 - Math.Sqrt((x - 160) * (x - 160) + dy * dy) / 128;
                if (r > 0.35)
                {
                    svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{x:0.0}\" cy=\"{y:0.0}\" r=\"{r:0.0}\"/>");
                }
            }
        }
        return svg.Append("</g></svg>").ToString();
    }

    // Feilsøking når PDF-en feiler: lager hver dør som et eget lite dokument og melder
    // hvilke dører som feiler. Feiler ingen, er det størrelsen på hele dokumentet.
    public async Task<List<string>> FinnFeilendeDorerAsync(int tilbudId)
    {
        var tilbud = await db.Tilbud.AsNoTracking().Include(t => t.Linjer).FirstOrDefaultAsync(t => t.Id == tilbudId);
        if (tilbud is null)
        {
            return [];
        }

        var dorFilter = await DorFilterAsync(tilbud);
        var dorer = await db.Dorer.AsNoTracking()
            .Where(d => d.ProsjektId == tilbud.ProsjektId && (dorFilter == null || dorFilter.Contains(d.Id)))
            .Include(d => d.Komponenter).ThenInclude(k => k.Component)
            .Include(d => d.Funksjoner)
            .Include(d => d.DorIdMal)
            .OrderBy(d => d.Dornummer)
            .ToListAsync();
        var utpris = tilbud.Linjer.Where(l => l.ComponentId.HasValue).GroupBy(l => l.ComponentId!.Value).ToDictionary(g => g.Key, g => g.First().Utpris);
        decimal HentUtpris(DorKomponent k) => utpris.GetValueOrDefault(k.ComponentId, k.Component!.PrisVeiledende ?? 0);

        var feil = new List<string>();
        foreach (var dor in dorer.Where(d => d.Komponenter.Any(k => k.Component is not null)))
        {
            dor.Komponenter = dor.Komponenter.Where(k => !k.ErOpsjon).ToList();
            try
            {
                Document.Create(c => c.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(2, Unit.Centimetre);
                    page.DefaultTextStyle(x => x.FontSize(10).FontColor(Ink));
                    page.Content().Column(col => DorPdfSeksjoner.RenderDorSide(col, dor, true, HentUtpris, hodeBak: LysGra, hodeTekst: Ink, visStatus: false, montasje: 100));
                })).GeneratePdf();
            }
            catch (Exception ex)
            {
                var indre = ex.InnerException ?? ex;
                feil.Add($"Dør {dor.Dornummer} (id {dor.Id}, {dor.Komponenter.Count} beslag): {indre.GetType().Name}: {indre.Message}");
            }
        }

        feil.Insert(0, $"{dorer.Count} dører, {dorer.Sum(d => d.Komponenter.Count)} beslag sjekket hver for seg, {feil.Count} feilet.");
        return feil;
    }

    public async Task<List<LagretPdfLinje>?> GetSnapshotLinjerAsync(int tilbudId)
    {
        var tilbud = await db.Tilbud
            .Include(t => t.Linjer).ThenInclude(l => l.Component).ThenInclude(c => c!.Type)
            .FirstOrDefaultAsync(t => t.Id == tilbudId);

        if (tilbud is null)
        {
            return null;
        }

        var linjer = await BuildLinjerAsync(tilbud);
        return linjer
            .Select(l => new LagretPdfLinje(l.Navn, l.Antall, l.LevertAv == LevertAv.F ? l.Utpris : null))
            .ToList();
    }

    // Dørene tilbudet gjelder når byggetrinn og/eller egendefinerte dører er valgt.
    // null = alle dørene på prosjektet.
    public static HashSet<int>? LesEgendefinerteDorer(string? verdi) =>
        verdi is null
            ? null
            : verdi.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).ToHashSet();

    private async Task<HashSet<int>?> DorFilterAsync(Tilbud tilbud)
    {
        var valgteByggetrinn = string.IsNullOrWhiteSpace(tilbud.ByggetrinnFilter)
            ? null
            : tilbud.ByggetrinnFilter.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var egne = LesEgendefinerteDorer(tilbud.EgendefinerteDorer);
        if (egne is null && tilbud.Type == TilbudType.Tilbud)
        {
            // Uten dørvalg gjelder tilbudet dørene som ikke ligger i andre tilbud.
            var fordeling = await TilbudDorFordeling.HentTilbudAsync(db, tilbud.ProsjektId);
            if (fordeling.Any(t => t.Id != tilbud.Id && t.Dorer is not null))
            {
                var alle = fordeling.Where(t => t.Id != tilbud.Id).Append(TilbudDorFordeling.Info(tilbud)).ToList();
                var dorIder = await db.Dorer.Where(d => d.ProsjektId == tilbud.ProsjektId).Select(d => d.Id).ToListAsync();
                egne = TilbudDorFordeling.Effektive(TilbudDorFordeling.Info(tilbud), alle, dorIder);
            }
        }
        if (valgteByggetrinn is null && egne is null)
        {
            return null;
        }

        var ider = await db.Dorer
            .Where(d => d.ProsjektId == tilbud.ProsjektId
                && (valgteByggetrinn == null || (d.Plantegning != null && valgteByggetrinn.Contains(d.Plantegning.Byggetrinn))))
            .Select(d => d.Id).ToListAsync();
        return ider.Where(id => egne is null || egne.Contains(id)).ToHashSet();
    }

    private async Task<List<TilbudLinje>> BuildLinjerAsync(Tilbud tilbud)
    {
        var dorFilter = await DorFilterAsync(tilbud);

        // Ld/Le leveres av dørprodusent/elektro og skal ikke stå på tilbudet.
        var linjer = tilbud.Linjer.Where(l => l.ErGruppering || l.LevertAv == LevertAv.F).OrderBy(l => l.Rekkefolge).ToList();

        if (dorFilter is not null)
        {
            var erOpsjon = tilbud.Type == Models.TilbudType.Opsjon;
            var dorIderIByggetrinn = dorFilter.ToList();
            var antallPerComponent = await db.DorKomponenter
                .Where(dk => dk.Dor!.ProsjektId == tilbud.ProsjektId && dk.LevertAv == LevertAv.F && dk.ErOpsjon == erOpsjon
                    && dorIderIByggetrinn.Contains(dk.DorId))
                .GroupBy(dk => dk.ComponentId)
                .Select(g => new { ComponentId = g.Key, Antall = g.Sum(x => x.Antall) })
                .ToDictionaryAsync(x => x.ComponentId, x => x.Antall);

            linjer = linjer
                .Select(l => l.ComponentId is null ? l : new TilbudLinje
                {
                    Id = l.Id,
                    TilbudId = l.TilbudId,
                    ComponentId = l.ComponentId,
                    Component = l.Component,
                    Navn = l.Navn,
                    Innpris = l.Innpris,
                    PrisVeiledende = l.PrisVeiledende,
                    EkstraRabattInnProsent = l.EkstraRabattInnProsent,
                    Utpris = l.Utpris,
                    Antall = antallPerComponent.GetValueOrDefault(l.ComponentId.Value),
                    Enhet = l.Enhet,
                    MontasjeMinutter = l.MontasjeMinutter,
                    LevertAv = l.LevertAv,
                    PrisType = l.PrisType,
                    Prosentsats = l.Prosentsats,
                    RabattProsent = l.RabattProsent,
                    Rekkefolge = l.Rekkefolge,
                    ErGruppering = l.ErGruppering,
                    Beskrivelse = l.Beskrivelse
                })
                .Where(l => l.ComponentId is null || l.Antall > 0)
                .ToList();

            // Opsjoner per dør: dørene utenfor utvalget tas ut, resten står som de er.
            if (erOpsjon)
            {
                linjer = tilbud.Linjer.Where(l => l.ErGruppering || l.LevertAv == LevertAv.F).OrderBy(l => l.Rekkefolge)
                    .Where(l => l.DorId is int d ? dorIderIByggetrinn.Contains(d) : linjer.Any(x => x.Id == l.Id))
                    .Select(l => l.DorId is null && !l.ErGruppering ? linjer.First(x => x.Id == l.Id) : l)
                    .ToList();
            }
        }

        return linjer;
    }

    // Store tilbud kan treffe en feil i PDF-motoren når et sideskift havner på et bestemt
    // sted (sett på Linux-serveren med «Vis alle dører» + «Vis pris per dør»). Da lages PDF-en
    // på nytt med hver dør på egen side og uten «hold sammen» rundt dørkortene og totalen.
    public async Task<byte[]?> GenerateAsync(int tilbudId)
    {
        try
        {
            return await GenererAsync(tilbudId, sikkerSideskift: false);
        }
        catch (QuestPDF.Drawing.Exceptions.DocumentDrawingException)
        {
            return await GenererAsync(tilbudId, sikkerSideskift: true);
        }
    }

    /// Det samme innholdet som på PDF-en, til den moderne siden kunden får.
    public async Task<ElektroKundeTilbud?> KundeVisningAsync(int tilbudId)
    {
        ElektroKundeTilbud? v = null;
        await GenererAsync(tilbudId, false, x => v = x);
        return v;
    }

    // Forbeholdene skrives med formatering. På siden vises de som vanlig tekst.
    public static List<string> TekstLinjer(string? html) => ElektroBeregning.Linjer(System.Net.WebUtility.HtmlDecode(
        System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(html ?? "", @"(?i)<br\s*/?>|</(p|li|div|h\d|tr)>", "\n"), "<[^>]*>", "")).Replace('\u00a0', ' '));

    private static ElektroKundeTilbud LagVisning(Tilbud t, List<TilbudLinje> linjer, List<(string Navn, decimal Belop)> montering, decimal totalt, bool visRabatt, Func<TilbudLinje, decimal> rabattFor, string tittel, string? kunde, string? adresse, string? kontakt, string? epost)
    {
        static string T(decimal d) => d.ToString("0.##", CultureInfo.GetCultureInfo("nb-NO"));
        var deler = new List<ElektroKundeDel>();
        ElektroKundeDel Del(string navn)
        {
            var d = new ElektroKundeDel($"d{deler.Count}", navn, 0, [], []);
            deler.Add(d);
            return d;
        }
        ElektroKundeDel? del = null;
        var harVarenr = t.PdfEnkel ? t.EnkelVisVarenr : !t.SkjulVarenummerISammendrag;
        foreach (var l in linjer)
        {
            if (l.ErGruppering)
            {
                del = Del(string.IsNullOrWhiteSpace(l.Navn) ? "Varer" : l.Navn.Trim());
                continue;
            }
            if (l.LevertAv != LevertAv.F)
            {
                continue;
            }
            del ??= Del("Varer");
            var rabatt = visRabatt ? rabattFor(l) : 0;
            var under = string.Join(" · ", new[] { harVarenr ? l.Component?.Produktkode?.Trim() : null, rabatt > 0 ? $"{T(rabatt)} % rabatt" : null }.Where(x => !string.IsNullOrEmpty(x)));
            del.Linjer.Add(new($"l{l.Id}", l.Navn, under == "" ? null : under, l.Antall, l.Utpris * l.Antall, AntallTekst: $"{l.Antall} {(string.IsNullOrWhiteSpace(l.Enhet) ? "stk" : l.Enhet)}"));
        }
        if (montering.Count > 0)
        {
            var m = Del(linjer.Count == 0 ? "Arbeid" : "Montering");
            m.Linjer.AddRange(montering.Select((x, n) => new ElektroKundeLinje($"m{n}", x.Navn, null, 1, x.Belop, AntallTekst: "")));
        }
        deler = deler.Where(d => d.Linjer.Count > 0).Select(d => d with { Sum = d.Linjer.Sum(l => l.Pris) }).ToList();
        // Summen på siden er alltid summen på PDF-en.
        if (totalt - deler.Sum(d => d.Sum) is var rest && rest != 0)
        {
            deler.Add(new("rest", "Øvrig", rest, [new("rest1", "Øvrig", null, 1, rest, AntallTekst: "")], []));
        }
        var vis = t.PdfEnkel
            ? new ElektroVis { Enhetspris = t.VisEnhetspris, Belop = t.EnkelVisBelop, Delsum = t.EnkelVisDelsum, Mva = t.EnkelVisMva, Rabatt = false, Moderne = true }
            : new ElektroVis { Enhetspris = t.VisEnhetspris, Belop = t.VisEnhetspris, Delsum = t.VisEnhetspris, Rabatt = false, Moderne = true };
        return new(t.Nummer ?? 0, string.IsNullOrWhiteSpace(t.Tittel) ? tittel : t.Tittel.Trim(), t.VisForesporselIPdf ? t.ForesporselBeskrivelse?.Trim() : null, kunde ?? "", adresse, false, kontakt, epost,
            t.OpprettetDato, t.GyldigTil, vis.Belop, false, 0, TekstLinjer(t.Forside), deler, [], vis);
    }

    public async Task<byte[]?> GenererAsync(int tilbudId, bool sikkerSideskift, Action<ElektroKundeTilbud>? bareVisning = null)
    {
        var tilbud = await db.Tilbud
            .Include(t => t.Prosjekt).ThenInclude(p => p!.Kunde)
            .Include(t => t.Prosjekt).ThenInclude(p => p!.Prosjektleder)
            .Include(t => t.Linjer).ThenInclude(l => l.Component).ThenInclude(c => c!.Type)
            .Include(t => t.KodeLinjer)
            .FirstOrDefaultAsync(t => t.Id == tilbudId);

        if (tilbud is null)
        {
            return null;
        }

        var dorFilter = await DorFilterAsync(tilbud);
        var forsidebilde = await db.TilbudBilder.AsNoTracking().Where(b => b.TilbudId == tilbudId).Select(b => b.Data).FirstOrDefaultAsync();

        var linjer = await BuildLinjerAsync(tilbud);

        // Samme vare kan stå flere ganger - første treff gjelder.
        var monteringMinutterPerComponent = (await db.MonteringLinjer
            .Where(m => m.ProsjektId == tilbud.ProsjektId && m.ComponentId != null)
            .ToListAsync())
            // Opsjonstilbud bruker minuttene fra opsjonsseksjonen først, andre tilbud de vanlige.
            .OrderBy(m => m.ErOpsjon != (tilbud.Type == TilbudType.Opsjon))
            .GroupBy(m => m.ComponentId!.Value)
            .ToDictionary(g => g.Key, g => g.First().Minutter);

        // Rabatten vises bare når «Vis rabatt» er huket av. Rabatt på veiledende uten egen
        // rabatt på linjen bruker satsen på tilbudet, som i tilbudet.
        decimal RabattFor(TilbudLinje l)
        {
            if (l.Component?.IngenRabattTilgjengelig == true)
            {
                return 0;
            }

            if ((l.PrisType ?? tilbud.PrisType) == TilbudPrisType.Rabatt && l.RabattProsent == 0)
            {
                return l.Prosentsats ?? tilbud.Prosentsats;
            }

            return l.RabattProsent;
        }
        var visRabatt = tilbud.VisRabattIPdf && linjer.Any(l => !l.ErGruppering && RabattFor(l) > 0);
        var utprisVarer = linjer.Where(l => l.LevertAv == LevertAv.F).Sum(l => l.Utpris * l.Antall);
        var minutter = linjer.Where(l => l.LevertAv == LevertAv.F)
            .Sum(l => ((l.ComponentId.HasValue && monteringMinutterPerComponent.TryGetValue(l.ComponentId.Value, out var m) ? m : null) ?? l.MontasjeMinutter ?? 0) * l.Antall);
        // Med byggetrinn eller egendefinerte dører gjelder montasjen (timer, fast montasjekost
        // og kodelinjer) for hele prosjektet. Den skaleres til de valgte dørenes andel.
        var montasjeAndel = dorFilter is null ? 1m : MontasjeAndel(tilbud, linjer, monteringMinutterPerComponent);
        var arbeidstidTimerBase = tilbud.EstimertTimerOverride ?? (minutter / 60m);
        var arbeidstidTimer = arbeidstidTimerBase * (1 + (tilbud.RiggDriftProsent ?? 0) / 100m) * montasjeAndel;
        var kalkulertMontasjekost = Math.Round(tilbud.Timepris * arbeidstidTimer, 2);
        var montasjekost = tilbud.Montasjekost is decimal fast ? Math.Round(fast * montasjeAndel, 2) : kalkulertMontasjekost;
        var totaltUtenMva = utprisVarer + montasjekost;

        // Opsjoner per dør: pris per dør (varer + dørens andel av montasjen) i dør-overskriften.
        var dorPriser = tilbud.Type == Models.TilbudType.Opsjon && tilbud.OpsjonPerDor
            ? TilbudBeregningHelper.PrisPerDor(tilbud, l => (l.ComponentId.HasValue && monteringMinutterPerComponent.TryGetValue(l.ComponentId.Value, out var mm) ? mm : null) ?? l.MontasjeMinutter ?? 0)
            : null;

        // Opsjoner per dør med gruppering (etasje/pakke): gruppeverdiene til hver dør,
        // så PDF-en kan skrive en overskrift med delsum når gruppen skifter.
        Dictionary<int, List<string>>? dorGrupper = null;
        var grupperingFelt = OpsjonDorOrden.LesGruppering(tilbud.OpsjonGruppering);
        if (dorPriser is not null && grupperingFelt.Count > 0)
        {
            var dorIder = tilbud.Linjer.Where(l => l.DorId is not null).Select(l => l.DorId!.Value).Distinct().ToList();
            var gDorer = await db.Dorer.AsNoTracking().Where(d => dorIder.Contains(d.Id)).Include(d => d.Komponenter).ToListAsync();
            var pakker = (await db.Packages.AsNoTracking().Include(p => p.Komponenter).Include(p => p.DorFunksjoner).ToListAsync())
                .Select(DorPakkeService.Info).ToList();
            dorGrupper = gDorer.ToDictionary(d => d.Id, d =>
            {
                var info = OpsjonDorOrden.Info(d, DorPakkeService.PakkeFor(d, pakker)?.Navn);
                return grupperingFelt.Select(g => OpsjonDorOrden.GruppeVerdi(info, g)).ToList();
            });
        }

        // Samme vare kan stå på flere linjer i tilbudet (f.eks. med ulik pris) - på dørene
        // brukes prisen fra den første linjen vi leverer selv.
        var utprisPerComponent = linjer.Where(l => l.ComponentId.HasValue)
            .GroupBy(l => l.ComponentId!.Value)
            .ToDictionary(g => g.Key, g => (g.FirstOrDefault(l => l.LevertAv == LevertAv.F) ?? g.First()).Utpris);

        var medDorer = tilbud.PdfEnkel ? tilbud.EnkelVisDorer : tilbud.VisAlleDorerFraBeslagsliste;
        var dorer = new List<Dor>();
        if (medDorer)
        {
            dorer = await db.Dorer.AsNoTracking()
                .Where(d => d.ProsjektId == tilbud.ProsjektId && (dorFilter == null || dorFilter.Contains(d.Id)))
                .Include(d => d.Komponenter).ThenInclude(k => k.Component)
                .Include(d => d.Funksjoner)
                .Include(d => d.DorIdMal)
                .OrderBy(d => d.Dornummer)
                .ToListAsync();

            // Varetypen hentes bare med navnet. Med Include fulgte CE-dokumentet (en PDF-fil)
            // med én gang per beslag på hver dør, og store tilbud med samme beslag på mange
            // dører gikk tom for minne.
            var typeIder = dorer.SelectMany(d => d.Komponenter).Select(k => k.Component?.ComponentTypeId)
                .OfType<int>().Distinct().ToList();
            var typer = await db.ComponentTypes.AsNoTracking()
                .Where(t => typeIder.Contains(t.Id))
                .Select(t => new ComponentType { Id = t.Id, Navn = t.Navn, Sortering = t.Sortering })
                .ToDictionaryAsync(t => t.Id);
            foreach (var c in dorer.SelectMany(d => d.Komponenter).Select(k => k.Component).OfType<Component>())
            {
                c.Type = c.ComponentTypeId is int tid ? typer.GetValueOrDefault(tid) : null;
            }

            // Vanlige tilbud viser ikke opsjonene på dørene; opsjonstilbud viser bare dem.
            var erOpsjonstilbud = tilbud.Type == Models.TilbudType.Opsjon;
            var opsjonDorer = erOpsjonstilbud && !string.IsNullOrWhiteSpace(tilbud.OpsjonDorer)
                ? tilbud.OpsjonDorer.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var i) ? i : 0).ToHashSet()
                : null;
            foreach (var d in dorer)
            {
                d.Komponenter = d.Komponenter.Where(k => k.ErOpsjon == erOpsjonstilbud && (opsjonDorer is null || opsjonDorer.Contains(d.Id))).ToList();
            }
        }

        // Pris per dør: hver dør får sin egen montasje = montasjetiden på varene på døren
        // (minutter × antall) × montasjens timepris. Montasjen under Info (timer, kodelinjer,
        // festemateriell osv.) kommer i tillegg som egen linje nederst, og totalen er varer +
        // dørenes montasje + Info. Uten pris per dør står montasjen fra Info nederst som før.
        var montasjePerDor = new Dictionary<int, decimal>();
        var infoMontasje = montasjekost;
        var infoTimer = arbeidstidTimer;
        var dorTimepris = tilbud.BrukerKodelinjer && KodeLinjeBeregner.MontasjeLinjer(tilbud.KodeLinjer).FirstOrDefault() is { } montLinje
            ? montLinje.Salgspris
            : tilbud.Timepris;
        if (tilbud.VisPrisPerDor && medDorer && dorTimepris > 0)
        {
            var minutterPerVare = linjer.Where(l => l.ComponentId.HasValue && l.LevertAv == LevertAv.F)
                .GroupBy(l => l.ComponentId!.Value)
                .ToDictionary(g => g.Key, g => (decimal)((monteringMinutterPerComponent.TryGetValue(g.Key, out var mm) ? mm : null) ?? g.First().MontasjeMinutter ?? 0));
            var dorMinutter = dorer
                .Select(d => (d.Id, Minutter: d.Komponenter.Where(k => k.Component is not null && k.LevertAv == LevertAv.F)
                    .Sum(k => minutterPerVare.GetValueOrDefault(k.ComponentId) * k.Antall)))
                .Where(x => x.Minutter > 0)
                .ToList();
            foreach (var (id, min) in dorMinutter)
            {
                montasjePerDor[id] = MontasjeForDor(min, dorTimepris);
            }

            if (montasjePerDor.Count > 0)
            {
                montasjekost = montasjePerDor.Values.Sum() + infoMontasje;
                totaltUtenMva = utprisVarer + montasjekost;
            }
        }

        // Mal M7 (tilbudpdf-forslag.html): forsiden med fargekolonne til venstre
        // (logo, kontaktperson, firma) og tittel/kunde/datoer/pris til høyre,
        // deretter forbehold, produktsammendrag med montering som egen linje og
        // totalsum. Avsenderen er organisasjonen som er logget inn.
        var forsideValg = await db.TilbudForsideOppsett.AsNoTracking().FirstOrDefaultAsync(o => o.Dokument == "tilbud");
        var temaFarge = forsideValg?.Farge is { } egenFarge && ForsideFarger.ErFarge(egenFarge) ? egenFarge : OrganisasjonTema.FraId(tenantContext.Current?.Tema).Primaer;
        var forsideFarger = ForsideFarger.Lag(temaFarge, forsideValg?.Felt);
        // Er fargen valgt under Maler, brukes den i hele tilbudet (mørk nok til å leses).
        var org = RapportProfil.Fra(tenantContext.Current, forsideValg?.Farge is null ? null : forsideFarger.Tekst);
        var forsideMal = TilbudForsider.Finn(tilbud.PdfForside ?? forsideValg?.Mal);
        // «· Revisjon 2» når prosjektet har revisjoner.
        var revNavn = await ProsjektRevisjonService.ForTilbudAsync(db, tilbud) is int revNr ? ProsjektRevisjon.NavnFor(revNr) : null;
        var revTekst = revNavn is null ? "" : $" · {revNavn}";
        var dokumentTittel = tilbud.Type switch { Models.TilbudType.Endringsmelding => "Endringsmelding", Models.TilbudType.Opsjon => "Opsjoner", _ => "Tilbud" };
        var tilbudsnummer = tilbud.Nr;
        // Kontaktpersonen er den som opprettet tilbudet. Er det ukjent, prosjektlederen.
        var oppretter = tilbud.OpprettetAvBrukerId is int opprettetAv
            ? await db.Brukere.AsNoTracking().FirstOrDefaultAsync(b => b.Id == opprettetAv && b.Aktiv && b.SlettetDato == null)
            : null;
        var (kontaktNavn, kontaktEpost) = Kontaktperson(org, oppretter, tilbud.Prosjekt?.Prosjektleder);
        // Mottakeren under «Til»: tilbudets kunde (som før), en annen kunde,
        // eller fritekst på eldre tilbud. «v/» med kontaktperson hører bare til prosjektets kunde.
        var kunde = tilbud.PdfMottaker switch
        {
            TilbudMottaker.Kunde or TilbudMottaker.Ingen => tilbud.ForKunde,
            TilbudMottaker.AnnenKunde when tilbud.PdfMottakerKundeId is int mk => await db.Kunder.AsNoTracking().FirstOrDefaultAsync(k => k.Id == mk),
            _ => null
        };
        string? AdresseFor(Kunde k) => string.Join(", ", new[] { k.Adresse, string.Join(" ", new[] { k.Postnr, k.Sted }.Where(s => !string.IsNullOrWhiteSpace(s))) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var mottakerNavn = tilbud.PdfMottaker == TilbudMottaker.Fritekst ? tilbud.PdfMottakerNavn?.Trim() : kunde?.Navn;
        var kundeAdresse = tilbud.PdfMottaker == TilbudMottaker.Fritekst ? tilbud.PdfMottakerAdresse?.Trim() : kunde is null ? null : AdresseFor(kunde);
        var attNavn = tilbud.PdfMottaker is TilbudMottaker.Kunde or TilbudMottaker.Ingen ? tilbud.KontaktpersonNavn : null;
        var bunnLinje = string.Join(" · ", new[] { org.Navn, org.Adresse, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}" }.Where(s => !string.IsNullOrWhiteSpace(s)));

        if (bareVisning is not null)
        {
            var koder = montasjePerDor.Count > 0 ? [] : KodeRader(tilbud, montasjeAndel).Select(k => (k.Navn, k.Belop)).ToList();
            if (koder.Sum(k => k.Belop) != montasjekost)
            {
                koder = montasjekost == 0 ? [] : [(tilbud.BrukerKodelinjer ? "Montering og tillegg" : "Montering og igangsetting", montasjekost)];
            }
            bareVisning(LagVisning(tilbud, linjer, koder, totaltUtenMva, visRabatt, RabattFor, dokumentTittel, mottakerNavn, kundeAdresse, kontaktNavn, kontaktEpost));
            return null;
        }

        if (tilbud.PdfEnkel)
        {
            // Står montasjen på dørene, er den ikke blant linjene.
            var enkelDorer = medDorer && dorer.Any(d => d.Komponenter.Any(k => k.Component is not null));
            var enkelMontasjePaDorer = enkelDorer && montasjePerDor.Count > 0;
            var enkelKoder = KodeRader(tilbud, montasjeAndel);
            var monteringLinjer = enkelMontasjePaDorer ? [] : enkelKoder.Select(k => (k.Navn, k.Belop)).ToList();
            if (!enkelMontasjePaDorer && monteringLinjer.Count == 0 && montasjekost > 0)
            {
                monteringLinjer.Add((tilbud.BrukerKodelinjer ? "Montering og tillegg" : "Montering og igangsetting", montasjekost));
            }
            void EnkelDorer(ColumnDescriptor col)
            {
                // Uten varelinjene over begynner dørene på første side.
                if (linjer.Count + monteringLinjer.Count > 0)
                {
                    col.Item().PageBreak();
                }
                else
                {
                    col.Item().PaddingTop(20);
                }
                RenderDorer(col, tilbud, dorer, utprisPerComponent, enkelMontasjePaDorer ? montasjePerDor : null, sikkerSideskift);
                if (enkelMontasjePaDorer && infoMontasje > 0)
                {
                    RenderInfoMontasje(col, tilbud, infoMontasje, infoTimer, enkelKoder);
                }
            }
            var tilLinjer = new List<string?> { mottakerNavn };
            tilLinjer.AddRange((kundeAdresse ?? "").Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return TilbudEnkelPdf.Lag(org, pdfLogo, tilbud, dokumentTittel == "Opsjoner" ? "Opsjon" : dokumentTittel, revTekst, bunnLinje,
                tilLinjer.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList(), attNavn, kontaktNavn,
                linjer, monteringLinjer, visRabatt, RabattFor, totaltUtenMva, enkelDorer ? EnkelDorer : null,
                tilbud.EnkelMedForside ? doc => TilbudForsider.Tegn(doc, forsideMal ?? TilbudForsider.Alle[0], forsideFarger, LagForsideInnhold()) : null);
        }

        static void Etikett(ColumnDescriptor c, string tekst, Color farge) =>
            c.Item().Text(tekst.ToUpperInvariant()).FontSize(7f).Bold().FontColor(farge).LetterSpacing(0.08f);

        var forsideInnhold = forsideMal is null ? null : LagForsideInnhold();
        ForsideInnhold LagForsideInnhold()
        {
            var prosjektNavn = tilbud.Prosjekt?.Navn.Trim();
            var kundeLinjer = new List<string?> { string.IsNullOrWhiteSpace(attNavn) ? null : $"v/ {attNavn.Trim()}" };
            kundeLinjer.AddRange((kundeAdresse ?? "").Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            var fakta = new List<(string, string)> { ("Dato", tilbud.OpprettetDato.ToString("dd.MM.yyyy")) };
            if (tilbud.GyldigTil is { } gyldigTil) fakta.Add(("Gyldig til", gyldigTil.ToString("dd.MM.yyyy")));
            if (!string.IsNullOrWhiteSpace(tilbud.Leveringstid)) fakta.Add(("Levering", tilbud.Leveringstid.Trim()));
            static List<string> Utfylt(IEnumerable<string?> linjer) => linjer.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).ToList();
            return new ForsideInnhold(org, pdfLogo,
                $"{(dokumentTittel == "Opsjoner" ? "Opsjon" : dokumentTittel)} {tilbudsnummer}{revTekst}", tilbud.Tittel,
                string.Equals(prosjektNavn, tilbud.Tittel.Trim(), StringComparison.OrdinalIgnoreCase) ? null : prosjektNavn,
                string.IsNullOrWhiteSpace(mottakerNavn) ? attNavn : mottakerNavn, string.IsNullOrWhiteSpace(mottakerNavn) ? [] : Utfylt(kundeLinjer),
                kontaktNavn, Utfylt([org.Telefon, kontaktEpost]), fakta, forsidebilde);
        }

        var document = Document.Create(doc =>
        {
            // Forside: malen organisasjonen har valgt, ellers den opprinnelige.
            if (forsideMal is not null)
            {
                TilbudForsider.Tegn(doc, forsideMal, forsideFarger, forsideInnhold!);
            }
            else
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor(Ink));

                // Lysegrå kolonne med prikker som tones inn mot det hvite (forslag 1U i
                // tilbud-forside-forslag-7.html, tekstoppsett 6).
                page.Background().AlignLeft().Width(160).Background(ForsideGra).Svg(ForsidePrikker).FitWidth();

                page.Content().Row(row =>
                {
                    // Kolonnen til venstre
                    row.ConstantItem(160).PaddingVertical(42).PaddingHorizontal(20).Column(kol =>
                    {
                        kol.Item().Element(e => org.TegnLogoEgneFarger(e, pdfLogo, "#EFF1F4"));
                        kol.Item().ExtendVertical().AlignBottom().Column(bunn =>
                        {
                        if (!string.IsNullOrWhiteSpace(kontaktNavn))
                        {
                            Etikett(bunn, "Kontaktperson", org.Aksent);
                            bunn.Item().PaddingTop(2).Text(kontaktNavn).FontSize(9.5f).SemiBold();
                            if (!string.IsNullOrWhiteSpace(org.Telefon))
                            {
                                bunn.Item().Text(org.Telefon).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                            }
                            if (!string.IsNullOrWhiteSpace(kontaktEpost))
                            {
                                bunn.Item().Text(kontaktEpost).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                            }
                            bunn.Item().Height(12);
                        }
                        Etikett(bunn, "Firma", org.Aksent);
                        bunn.Item().PaddingTop(2).Text(org.Navn).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        if (!string.IsNullOrWhiteSpace(org.Adresse))
                        {
                            bunn.Item().Text(org.Adresse).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        }
                        if (!string.IsNullOrWhiteSpace(org.OrgNr))
                        {
                            bunn.Item().Text($"Org.nr {org.OrgNr}").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        }
                        if (string.IsNullOrWhiteSpace(kontaktNavn) && !string.IsNullOrWhiteSpace(org.Telefon))
                        {
                            bunn.Item().Text(org.Telefon).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        }
                        if (!string.IsNullOrWhiteSpace(org.Nettside))
                        {
                            bunn.Item().Text(org.Nettside).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        }
                        });
                    });

                    // Tittel, kunde og datoer midtstilt på det hvite. Prosjektbildet fyller resten
                    // av siden under, fra kant til kant.
                    row.RelativeItem().Column(hvit =>
                    {
                    hvit.Item().PaddingTop(forsidebilde is null ? 225 : 64).PaddingBottom(forsidebilde is null ? 42 : 12).PaddingHorizontal(24).Column(kol =>
                    {
                        void Midt(ColumnDescriptor c, string tekst, float storrelse, bool dempet = false, float luft = 0, bool fet = false)
                        {
                            var t = c.Item().PaddingTop(luft).Text(tekst).FontSize(storrelse).AlignCenter();
                            if (dempet)
                            {
                                t.FontColor(Colors.Grey.Darken2);
                            }
                            if (fet)
                            {
                                t.SemiBold();
                            }
                        }
                        void MidtEtikett(ColumnDescriptor c, string tekst) =>
                            c.Item().Text(tekst.ToUpperInvariant()).FontSize(7f).Bold().FontColor(org.Aksent).LetterSpacing(0.08f).AlignCenter();

                        // Stort nummer over tittelen (forslag 3 i tilbud-forside-nummer-forslag.html).
                        kol.Item().Text(dokumentTittel.ToUpperInvariant()).FontSize(11).Bold().FontColor(org.Aksent).LetterSpacing(0.08f).AlignCenter();
                        kol.Item().PaddingTop(1).Text(tilbudsnummer).FontSize(27).Bold().FontColor(org.Aksent).LineHeight(1.15f).AlignCenter();
                        if (revNavn is not null)
                        {
                            Midt(kol, revNavn, 10, dempet: true);
                        }
                        kol.Item().PaddingTop(14).AlignCenter().Width(54).Height(3).Background(org.Aksent);
                        kol.Item().PaddingTop(14).Text(tilbud.Tittel).FontSize(30).Bold().LineHeight(1.15f).AlignCenter();
                        // Prosjektnavnet vises bare når det ikke er det samme som tittelen.
                        if (tilbud.Prosjekt?.Navn is { } prosjektNavn
                            && !string.Equals(prosjektNavn.Trim(), tilbud.Tittel.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            Midt(kol, prosjektNavn, 12, dempet: true, luft: 4);
                        }
                        kol.Item().Height(24);

                        if (!string.IsNullOrWhiteSpace(mottakerNavn) || !string.IsNullOrWhiteSpace(attNavn))
                        {
                            kol.Item().PaddingBottom(34).Column(til =>
                            {
                                MidtEtikett(til, "Til");
                                if (!string.IsNullOrWhiteSpace(mottakerNavn))
                                {
                                    Midt(til, mottakerNavn, 13, luft: 2, fet: true);
                                    if (!string.IsNullOrWhiteSpace(kundeAdresse))
                                    {
                                        Midt(til, kundeAdresse, 10, dempet: true);
                                    }
                                }
                                if (!string.IsNullOrWhiteSpace(attNavn))
                                {
                                    Midt(til, string.Join(" · ", new[] { $"v/ {attNavn}", tilbud.KontaktpersonTelefon }.Where(s => !string.IsNullOrWhiteSpace(s))), 10, dempet: true);
                                }
                            });
                        }

                        // Gyldig til og levering vises bare når de er fylt ut.
                        var fakta = new List<(string Navn, string Verdi)> { ("Dato", tilbud.OpprettetDato.ToString("dd.MM.yyyy")) };
                        if (tilbud.GyldigTil is { } gyldig)
                        {
                            fakta.Add(("Gyldig til", gyldig.ToString("dd.MM.yyyy")));
                        }
                        if (!string.IsNullOrWhiteSpace(tilbud.Leveringstid))
                        {
                            fakta.Add(("Levering", tilbud.Leveringstid.Trim()));
                        }
                        kol.Item().PaddingHorizontal(fakta.Count > 2 ? 0 : 55).Row(rad =>
                        {
                            for (var i = 0; i < fakta.Count; i++)
                            {
                                var (navn, verdi) = fakta[i];
                                rad.RelativeItem().BorderLeft(i == 0 ? 0 : 1).BorderColor("#E3E6EA").PaddingHorizontal(8).Column(f =>
                                {
                                    MidtEtikett(f, navn);
                                    Midt(f, verdi, 10.5f, luft: 1, fet: true);
                                });
                            }
                        });

                        // Forsiden er bare informasjon - prisen står på neste side.
                    });

                    if (forsidebilde is not null)
                    {
                        hvit.Item().ExtendVertical().PaddingTop(16).Image(p => TilbudForsidebilde.Beskjaer(forsidebilde, p.ImageSize.Width, p.ImageSize.Height));
                    }
                    });
                });
            });

            // Forbehold + produktsammendrag + totalsum
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor(Ink));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().AlignBottom().Element(e => org.TegnLogoOriginal(e, pdfLogo));
                        row.RelativeItem().AlignRight().AlignBottom().Column(c =>
                        {
                            c.Item().AlignRight().Text(tilbud.Tittel).FontSize(9).SemiBold();
                            c.Item().AlignRight().Text($"{dokumentTittel} {tilbudsnummer}{revTekst} · {tilbud.OpprettetDato:dd.MM.yyyy}").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        });
                    });
                    col.Item().PaddingTop(6).BorderBottom(2).BorderColor(org.Aksent);
                });

                page.Content().PaddingTop(14).Column(col =>
                {
                    if (tilbud.VisForesporselIPdf && !string.IsNullOrWhiteSpace(tilbud.ForesporselBeskrivelse))
                    {
                        Etikett(col, "Forespørsel", org.Aksent);
                        col.Item().PaddingTop(4).Text(tilbud.ForesporselBeskrivelse.Trim()).FontSize(10).LineHeight(1.4f);
                        col.Item().Height(16);
                    }

                    if (!string.IsNullOrWhiteSpace(tilbud.Forside))
                    {
                        ForsideRenderer.Render(col, tilbud.Forside);
                        col.Item().Height(14);
                    }

                    var visSammendrag = tilbud.SummerAlleBeslag && linjer.Count > 0;
                    var visDorer = tilbud.VisAlleDorerFraBeslagsliste && dorer.Any(d => d.Komponenter.Any(k => k.Component is not null));
                    var montasjePaDorer = visDorer && montasjePerDor.Count > 0;

                    if (visSammendrag)
                    {
                        // Fordeles montasjen på dørene, står den ikke i sammendraget.
                        RenderProduktsammendrag(col, tilbud, linjer, visRabatt, RabattFor, arbeidstidTimer, montasjePaDorer ? 0 : montasjekost, org.Aksent, org.AksentLys, montasjePaDorer ? [] : KodeRader(tilbud, montasjeAndel), dorPriser, dorGrupper);
                    }

                    if (visDorer)
                    {
                        if (visSammendrag)
                        {
                            col.Item().PageBreak();
                        }

                        RenderDorer(col, tilbud, dorer, utprisPerComponent, montasjePaDorer ? montasjePerDor : null, sikkerSideskift);
                    }

                    // Pris per dør: montasjen fra Info står som egen linje helt nederst, i tillegg
                    // til montasjen på dørene.
                    if (montasjePaDorer && infoMontasje > 0)
                    {
                        RenderInfoMontasje(col, tilbud, infoMontasje, infoTimer, KodeRader(tilbud, montasjeAndel));
                    }

                    // Totalboksen deles aldri over to sider.
                    var totalPlass = col.Item().PaddingTop(12).AlignRight().Width(260);
                    (sikkerSideskift ? totalPlass : totalPlass.PreventPageBreak()).Element(container => RenderTotalsBox(container, utprisVarer, montasjekost, totaltUtenMva, org.Aksent, org.AksentLys));
                });

                // Bunnteksten må ha samme høyde på alle sider. Med AutoItem ble sidetallet bredere
                // når totalen fikk to sifre, firmalinjen brøt over to linjer og sidene ble delt
                // annerledes i andre runde av PDF-motoren - store tilbud feilet da med «cannot
                // instantiate native object». Fast bredde og én linje holder høyden lik.
                page.Footer().BorderTop(0.5f).BorderColor(SandBorder).PaddingTop(5).Row(row =>
                {
                    row.RelativeItem().Text(bunnLinje).FontSize(7).FontColor(Colors.Grey.Darken1).ClampLines(1);
                    row.ConstantItem(170).AlignRight().Text(x =>
                    {
                        x.ClampLines(1);
                        x.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Darken1));
                        x.Span($"{dokumentTittel} {tilbudsnummer}{revTekst} · side ");
                        x.CurrentPageNumber();
                        x.Span(" / ");
                        x.TotalPages();
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    private static void RenderProduktsammendrag(ColumnDescriptor col, Tilbud tilbud, List<TilbudLinje> linjer, bool visRabatt, Func<TilbudLinje, decimal> rabattFor, decimal monteringTimer, decimal montasjekost, Color aksent, Color aksentLys,
        List<(string Kode, string Navn, decimal Belop)> kodeRader, Dictionary<int, TilbudBeregningHelper.DorPris>? dorPriser = null,
        Dictionary<int, List<string>>? dorGrupper = null)
    {
        var visVarenummer = !tilbud.SkjulVarenummerISammendrag;
        var visLevering = linjer.Any(l => l.LevertAv != LevertAv.F);
        var visOverflate = linjer.Any(l => !string.IsNullOrWhiteSpace(l.Component?.Overflate));
        var totaltAntallKolonner = (visVarenummer ? 1 : 0) + 1 + 1 + (visOverflate ? 1 : 0) + 1 + (visLevering ? 1 : 0)
            + (visRabatt ? 1 : 0) + (tilbud.VisEnhetspris ? 2 : 0);

        col.Item().Text("Produktsammendrag").FontSize(16).Bold().FontColor(Ink);

        col.Item().PaddingTop(8).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                if (visVarenummer)
                {
                    columns.RelativeColumn(1.5f);
                }
                columns.RelativeColumn(3f);
                columns.RelativeColumn(2f);
                if (visOverflate)
                {
                    columns.RelativeColumn(1.3f);
                }
                columns.RelativeColumn(1f);
                if (visLevering)
                {
                    columns.RelativeColumn(1f);
                }
                // «Vis rabatt» gjelder også når enhetsprisene er skjult.
                if (visRabatt)
                {
                    columns.RelativeColumn(1f);
                }
                if (tilbud.VisEnhetspris)
                {
                    columns.RelativeColumn(2.2f); // plass til «117 600,00 kr» på én linje
                    columns.RelativeColumn(2.2f);
                }
            });

            table.Header(header =>
            {
                IContainer Hode() => header.Cell().Background(LysGra).PaddingVertical(5).PaddingHorizontal(6);

                if (visVarenummer)
                {
                    Hode().Text("Varenr").FontSize(8).Bold().FontColor(Ink);
                }
                Hode().Text("Varenavn").FontSize(8).Bold().FontColor(Ink);
                Hode().Text("Beslagstype").FontSize(8).Bold().FontColor(Ink);
                if (visOverflate)
                {
                    Hode().Text("Overflate").FontSize(8).Bold().FontColor(Ink);
                }
                Hode().Text("Ant.").FontSize(8).Bold().FontColor(Ink);
                if (visLevering)
                {
                    Hode().Text("Lev.").FontSize(8).Bold().FontColor(Ink);
                }
                if (visRabatt)
                {
                    Hode().AlignRight().Text("Rabatt").FontSize(8).Bold().FontColor(Ink);
                }
                if (tilbud.VisEnhetspris)
                {
                    Hode().AlignRight().Text("Pris").FontSize(8).Bold().FontColor(Ink);
                    Hode().AlignRight().Text("Totalt").FontSize(8).Bold().FontColor(Ink);
                }
            });

            var radIndeks = 0;
            // Delsum per overskrift: summen av varene under, skrives før neste overskrift.
            var visDelsum = tilbud.VisDelsumPerOverskrift && tilbud.VisEnhetspris;
            string? delsumNavn = null;
            var delsum = 0m;
            var delsumVarer = 0;
            void SkrivDelsum()
            {
                if (!visDelsum || delsumNavn is null || delsumVarer == 0)
                {
                    return;
                }
                table.Cell().ColumnSpan((uint)(totaltAntallKolonner - 1)).BorderBottom(0.5f).BorderColor(SandBorder)
                    .PaddingVertical(4).PaddingHorizontal(6).AlignRight().Text($"Sum {delsumNavn}").Bold().FontColor(Ink);
                table.Cell().BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(4).PaddingHorizontal(6)
                    .AlignRight().Text(FormatKr(delsum)).Bold().FontColor(Ink);
            }
            // Gruppeoverskrift (f.eks. etasje, så pakke) med summen av dørene i gruppen.
            List<string> forrigeGruppe = [];
            void SkrivGrupper(int dorId)
            {
                if (dorGrupper is null || dorPriser is null || !dorGrupper.TryGetValue(dorId, out var nokler))
                {
                    return;
                }
                for (var k = 0; k < nokler.Count; k++)
                {
                    if (forrigeGruppe.Count > k && forrigeGruppe.Take(k + 1).SequenceEqual(nokler.Take(k + 1)))
                    {
                        continue;
                    }
                    var niva = k;
                    var sum = dorGrupper.Where(x => x.Value.Take(niva + 1).SequenceEqual(nokler.Take(niva + 1)))
                        .Sum(x => dorPriser.TryGetValue(x.Key, out var p) ? p.Total : 0);
                    table.Cell().ColumnSpan((uint)totaltAntallKolonner)
                        .PaddingTop(niva == 0 ? 10 : 6).BorderBottom(niva == 0 ? 1.2f : 0.6f).BorderColor(niva == 0 ? aksent : SandBorder)
                        .PaddingVertical(4).PaddingLeft(niva == 0 ? 0 : 8).PaddingRight(6)
                        .Row(rad =>
                        {
                            var navn = rad.RelativeItem().Text(nokler[niva]).Bold().FontColor(niva == 0 ? aksent : Ink);
                            if (niva == 0)
                            {
                                navn.FontSize(11);
                            }
                            rad.AutoItem().AlignRight().Text(t =>
                            {
                                t.Span("Sum  ").FontSize(8).FontColor(Ink);
                                t.Span(FormatKrHel(sum)).Bold().FontColor(Ink);
                            });
                        });
                }
                forrigeGruppe = nokler;
            }
            foreach (var l in linjer)
            {
                if (l.ErGruppering)
                {
                    SkrivDelsum();
                    if (l.DorId is int gDor)
                    {
                        SkrivGrupper(gDor);
                    }
                    delsumNavn = string.IsNullOrWhiteSpace(l.Navn) ? "" : l.Navn;
                    delsum = 0;
                    delsumVarer = 0;
                    table.Cell().ColumnSpan((uint)totaltAntallKolonner)
                        .Background(Sand).BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(5).PaddingHorizontal(6)
                        .Column(inner =>
                        {
                            if (dorPriser is not null && l.DorId is int grpDor && dorPriser.TryGetValue(grpDor, out var dp))
                            {
                                inner.Item().Row(rad =>
                                {
                                    rad.RelativeItem().Text(l.Navn).Bold().FontColor(aksent);
                                    rad.AutoItem().AlignRight().Text(t =>
                                    {
                                        t.Span("Pris dør inkl. montering  ").FontSize(8).FontColor(Ink);
                                        t.Span(FormatKrHel(dp.Total)).Bold().FontColor(Ink);
                                    });
                                });
                            }
                            else if (!string.IsNullOrWhiteSpace(l.Navn))
                            {
                                inner.Item().Text(l.Navn).Bold().FontColor(aksent);
                            }
                            if (!string.IsNullOrWhiteSpace(l.Beskrivelse))
                            {
                                inner.Item().PaddingTop(2).Text(l.Beskrivelse).FontSize(9);
                            }
                        });
                    continue;
                }

                IContainer Rad() => table.Cell().BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(4).PaddingHorizontal(6);



                if (visVarenummer)
                {
                    Rad().Text(l.Component?.Produktkode ?? "");
                }
                Rad().Text(l.Navn);
                Rad().Text(l.Component?.Type?.Navn ?? "");
                if (visOverflate)
                {
                    Rad().Text(l.Component?.Overflate ?? "");
                }
                Rad().Text(l.Antall.ToString());
                if (visLevering)
                {
                    Rad().Text(l.LevertAv.Visningsnavn());
                }
                if (l.LevertAv == LevertAv.F)
                {
                    delsum += l.Utpris * l.Antall;
                    delsumVarer++;
                }
                if (visRabatt)
                {
                    Rad().AlignRight().Text(rabattFor(l) > 0 ? $"{rabattFor(l).ToString("0.#", Kultur)} %" : "–");
                }
                if (tilbud.VisEnhetspris)
                {
                    var visPrisPaLinje = l.LevertAv == LevertAv.F;
                    Rad().AlignRight().Text(visPrisPaLinje ? FormatKr(l.Utpris) : "–");
                    Rad().AlignRight().Text(visPrisPaLinje ? FormatKr(l.Utpris * l.Antall) : "–");
                }
            }
            SkrivDelsum();

            // Montering nederst i sammendraget som en vanlig linje med antall 1, eller én
            // linje per kode (arbeid, kjøring, småmateriell osv.) når det er valgt. Timer, km
            // og timepris på kodene er interne og vises ikke for kunden. Uten enhetspriser
            // står linjen uten beløp.
            void MontRad(string kode, string navn, decimal belop)
            {
                IContainer Mont() => table.Cell().BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(5).PaddingHorizontal(6);

                if (visVarenummer)
                {
                    Mont().Text(kode);
                }
                Mont().Text(navn);
                Mont().Text("");
                if (visOverflate)
                {
                    Mont().Text("");
                }
                Mont().Text("1");
                if (visLevering)
                {
                    Mont().Text("");
                }
                if (visRabatt)
                {
                    Mont().AlignRight().Text("–");
                }
                if (tilbud.VisEnhetspris)
                {
                    Mont().AlignRight().Text(FormatKr(belop));
                    Mont().AlignRight().Text(FormatKr(belop));
                }
            }

            if (montasjekost > 0)
            {
                if (kodeRader.Count > 0)
                {
                    foreach (var (kode, navn, belop) in kodeRader)
                    {
                        MontRad(kode, navn, belop);
                    }
                }
                else
                {
                    var navn = tilbud.BrukerKodelinjer ? "Montering og tillegg" : "Montering og igangsetting";
                    MontRad("", monteringTimer > 0 && !tilbud.BrukerKodelinjer ? $"{navn} ({monteringTimer.ToString("0.#", Kultur)} t)" : navn, montasjekost);
                }
            }
        });
    }

    // Én rad per kodelinje i PDF-en (når tilbudet bruker kodelinjer og det er
    // valgt å vise dem), med antall 1 og summen. Prosentlinjene regnes av hele
    // tilbudets varer, som i tilbudet.
    // Montasjen på én dør når pris per dør er valgt: minuttene på varene × timeprisen.
    public static decimal MontasjeForDor(decimal minutter, decimal timepris) => Math.Round(minutter / 60m * timepris, 2);

    // De valgte dørenes andel av montasjen: montasjeminuttene på linjene for de valgte dørene
    // delt på minuttene for hele tilbudet. Uten montasjetid på varene brukes andelen av varene.
    public static decimal MontasjeAndel(Tilbud tilbud, List<TilbudLinje> filtrerteLinjer, IReadOnlyDictionary<int, int?> minutterPerComponent)
    {
        decimal Minutter(IEnumerable<TilbudLinje> ls) => ls.Where(l => l.LevertAv == LevertAv.F && !l.ErGruppering)
            .Sum(l => (decimal)((l.ComponentId.HasValue && minutterPerComponent.TryGetValue(l.ComponentId.Value, out var m) ? m : null) ?? l.MontasjeMinutter ?? 0) * l.Antall);
        decimal Varer(IEnumerable<TilbudLinje> ls) => ls.Where(l => l.LevertAv == LevertAv.F && !l.ErGruppering).Sum(l => l.Utpris * l.Antall);

        var alleMinutter = Minutter(tilbud.Linjer);
        if (alleMinutter > 0)
        {
            return Math.Min(1m, Minutter(filtrerteLinjer) / alleMinutter);
        }

        var alleVarer = Varer(tilbud.Linjer);
        return alleVarer > 0 ? Math.Min(1m, Varer(filtrerteLinjer) / alleVarer) : 1m;
    }

    private static List<(string Kode, string Navn, decimal Belop)> KodeRader(Tilbud tilbud, decimal andel = 1m)
    {
        if (!tilbud.BrukerKodelinjer || !tilbud.VisKodelinjerIPdf || tilbud.KodeLinjer.Count == 0)
        {
            return [];
        }

        var utprisVarer = tilbud.Linjer.Where(l => l.LevertAv == LevertAv.F && !l.ErGruppering).Sum(l => l.Utpris * l.Antall);
        return tilbud.KodeLinjer.OrderBy(l => l.Rekkefolge).ThenBy(l => l.Id)
            .Select(l => (Kode: l.Kode, Navn: l.Navn, Belop: Math.Round(KodeLinjeBeregner.Sum(l, tilbud.KodeLinjer, utprisVarer).Salg * andel, 2)))
            .Where(x => x.Belop != 0)
            .ToList();
    }

    private static void RenderDorer(ColumnDescriptor col, Tilbud tilbud, List<Dor> dorer, Dictionary<int, decimal> utprisPerComponent, Dictionary<int, decimal>? montasjePerDor, bool sikkerSideskift = false)
    {
        var relevanteDorer = dorer.Where(d => d.Komponenter.Any(k => k.Component is not null)).ToList();

        col.Item().Text("Dører").FontSize(16).SemiBold();

        decimal HentUtpris(DorKomponent k) => utprisPerComponent.GetValueOrDefault(k.ComponentId, k.Component!.PrisVeiledende ?? 0);

        for (var i = 0; i < relevanteDorer.Count; i++)
        {
            var dor = relevanteDorer[i];
            // Et dørkort flyttes heller til neste side enn å deles (deles bare hvis det er høyere enn en side).
            if (sikkerSideskift && i > 0)
            {
                col.Item().PageBreak();
            }
            var plass = col.Item().PaddingTop(i == 0 || sikkerSideskift ? 8 : 16);
            (sikkerSideskift ? plass : plass.PreventPageBreak()).Column(inner => DorPdfSeksjoner.RenderDorSide(inner, dor, tilbud.VisPrisPerDor, HentUtpris, hodeBak: LysGra, hodeTekst: Ink, visStatus: false, montasje: montasjePerDor?.GetValueOrDefault(dor.Id) ?? 0));
        }
    }

    // Montasjen fra Info som egne linjer nederst når montasjen ellers står på dørene.
    private static void RenderInfoMontasje(ColumnDescriptor col, Tilbud tilbud, decimal belop, decimal timer, List<(string Kode, string Navn, decimal Belop)> kodeRader)
    {
        var rader = kodeRader.Count > 0
            ? kodeRader.Select(k => (Navn: k.Navn, k.Belop)).ToList()
            : [(Navn: timer > 0 && !tilbud.BrukerKodelinjer ? $"Montasje ({timer.ToString("0.#", Kultur)} t)" : tilbud.BrukerKodelinjer ? "Montasje og tillegg" : "Montasje", Belop: belop)];

        col.Item().PaddingTop(16).Column(m =>
        {
            m.Item().Background(LysGra).PaddingVertical(5).PaddingHorizontal(8).Row(row =>
            {
                row.RelativeItem().Text("Montasje og tillegg").FontSize(8.5f).Bold().FontColor(Ink);
                row.AutoItem().Text("Beløp").FontSize(8.5f).Bold().FontColor(Ink);
            });
            foreach (var (navn, sum) in rader)
            {
                m.Item().BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(5).PaddingHorizontal(8).Row(row =>
                {
                    row.RelativeItem().Text(navn).FontSize(9);
                    row.AutoItem().Text(FormatKr(sum)).FontSize(9);
                });
            }
        });
    }

    // Lysegrått på tabelloverskrifter, dørkort og totalen; bare forsiden har firmaets lyse farge.
    private static readonly Color LysGra = Color.FromHex("#E9ECF0");

    private static void RenderTotalsBox(IContainer container, decimal utprisVarer, decimal montasjekost, decimal totaltUtenMva, Color aksent, Color aksentLys)
    {
        var mva = Math.Round(totaltUtenMva * MvaSats, 2);
        var totaltInklMva = totaltUtenMva + mva;

        container.Border(1).BorderColor(SandBorder).Column(col =>
        {
            void Rad(string label, decimal verdi)
            {
                col.Item().BorderBottom(0.5f).BorderColor(SandBorder).PaddingVertical(5).PaddingHorizontal(8).Row(row =>
                {
                    row.RelativeItem().Text(label).FontSize(9.5f);
                    row.AutoItem().Text(FormatKr(verdi)).FontSize(9.5f);
                });
            }

            // Bare totalene – varer og montering vises aldri hver for seg her.
            Rad("Totalt uten MVA", totaltUtenMva);
            Rad("MVA (25 %)", mva);

            col.Item().Background(LysGra).PaddingVertical(7).PaddingHorizontal(9).Row(row =>
            {
                row.RelativeItem().Text("Totalt inkl. MVA").FontSize(11).Bold().FontColor(Ink);
                row.AutoItem().Text(FormatKr(totaltInklMva)).FontSize(12).Bold().FontColor(Ink);
            });
        });
    }

    private static string FormatKr(decimal value) => value.ToString("N2", Kultur) + " kr";

    private static string FormatKrHel(decimal value) => value.ToString("N0", Kultur) + " kr";
}
