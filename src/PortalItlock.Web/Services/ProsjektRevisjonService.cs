using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// En vare på en dør slik den sto i en versjon.
public sealed record RevVare(int ComponentId, string Navn, string? Type, int Antall, string? Enhet, LevertAv LevertAv,
    DorKomponentPlassering? Plassering, bool ErOpsjon, int Minutter, int? TypeId = null)
{
    // Bare varer vi leverer teller i pris og montasjetid.
    public bool Teller => LevertAv == LevertAv.F && !ErOpsjon;
}

public sealed record RevFunksjon(int Id, string Navn);

/// En dør slik den sto i en versjon.
public sealed record RevDor
{
    public int Id { get; init; }
    public string Dornummer { get; init; } = "";
    public string? Romnr { get; init; }
    public string? DorTil { get; init; }
    public string? Etasje { get; init; }
    public string? Sone { get; init; }
    public string? Dortype { get; init; }
    public string? AluProfil { get; init; }
    public bool ToFloyet { get; init; }
    public string? BxH { get; init; }
    public string? Slagretning { get; init; }
    public string? Notater { get; init; }
    public string? MontorInfo { get; init; }
    public string? Brann { get; init; }
    public string? Lyd { get; init; }
    public string? Energi { get; init; }
    public bool? FriBredde086 { get; init; }
    public int? Bredde { get; init; }
    public int? Hoyde { get; init; }
    public int? DorIdMalId { get; init; }
    public int? PlantegningId { get; init; }
    public double? PosX { get; init; }
    public double? PosY { get; init; }
    public string? IfcGuid { get; init; }
    public int? PakkeId { get; init; }
    public string? PakkeKomponentIder { get; init; }
    public string? PakkeFunksjonIder { get; init; }
    public string? OpsjonFunksjonIder { get; init; }
    public List<RevFunksjon> Funksjoner { get; init; } = [];
    public List<RevVare> Varer { get; init; } = [];

    public string Rom => !string.IsNullOrWhiteSpace(DorTil) ? DorTil : Romnr ?? "";
    public string Mal => Bredde is not null || Hoyde is not null ? $"{Bredde?.ToString() ?? "-"} × {Hoyde?.ToString() ?? "-"}" : BxH ?? "";
}

public enum RevType { Lik, Ny, Endret, Fjernet }

/// Én rad i sammenligningen: en vare (ComponentId) eller et felt på døren (Felt).
public sealed record RevRad(int DorId, string Dornummer, string Rom, RevType Dor, string Navn, int? ComponentId, string? Felt,
    int Fra, int Til, string FraTekst, string TilTekst, RevType Type, decimal Kr, int Minutter)
{
    public string? VareType { get; init; }
    public string? Enhet { get; init; }
}

/// Én linje i tabellen med Før og Etter. En vare som er byttet i en annen av samme type, står på én linje.
public sealed record RevLinje(RevRad Fra, RevRad Til)
{
    public RevRad[] Rader => ReferenceEquals(Fra, Til) ? [Fra] : [Fra, Til];
    public string Hva => Til.Felt == "dør" ? "Beslag" : Til.Felt ?? Til.VareType ?? "Vare";
    public string Foer => Tekst(Fra, Fra.Fra, Fra.FraTekst);
    public string Etter => Tekst(Til, Til.Til, Til.TilTekst);
    public decimal Kr => Rader.Sum(r => r.Kr);
    private static string Tekst(RevRad r, int antall, string tekst) =>
        tekst.Length == 0 || r.Felt is not null ? tekst : $"{tekst}, {antall} {(string.IsNullOrWhiteSpace(r.Enhet) ? "stk" : r.Enhet.Trim().ToLowerInvariant())}";
}

public class ProsjektRevisjonService(ApplicationDbContext kontekst) : IDisposable
{
    // Versjonene leses og skrives alltid i de ekte tabellene, også når siden viser en låst versjon.
    private ApplicationDbContext? _apen;
    public ApplicationDbContext Apen => kontekst.LaastVersjon is null ? kontekst : _apen ??= kontekst.UtenVersjon();
    private ApplicationDbContext db => Apen;
    public void Dispose() => _apen?.Dispose();

    // ---------- Lesing ----------

    /// Versjonene, eldste først. Innhold er ikke lastet. Tom liste = bare Original.
    public async Task<List<ProsjektRevisjon>> HentAsync(int prosjektId) =>
        await db.ProsjektRevisjoner.AsNoTracking().Where(r => r.ProsjektId == prosjektId).OrderBy(r => r.Nr)
            .Select(r => new ProsjektRevisjon { Id = r.Id, ProsjektId = r.ProsjektId, Nr = r.Nr, Notat = r.Notat, OpprettetDato = r.OpprettetDato, LagetAv = r.LagetAv, ForMontorer = r.ForMontorer })
            .ToListAsync();

    /// Nummeret på den åpne versjonen, eller null når prosjektet ikke har revisjoner.
    public async Task<int?> AapenNrAsync(int prosjektId) =>
        await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId).MaxAsync(r => (int?)r.Nr);

    /// Versjonen et tilbud gjelder: den åpne, eller den tilbudet ble godkjent i når det er låst.
    /// Null når prosjektet ikke har revisjoner.
    public static async Task<int?> ForTilbudAsync(ApplicationDbContext db, Tilbud tilbud)
    {
        var aapen = await db.ProsjektRevisjoner.Where(r => r.ProsjektId == tilbud.ProsjektId).MaxAsync(r => (int?)r.Nr);
        if (aapen is null || tilbud.Status != EndringsmeldingStatus.Godkjent)
        {
            return aapen;
        }
        var ob = await db.LagredePdfer.Where(p => p.EntityType == OrdrebekreftelsePdfService.EntityType && p.EntityId == tilbud.Id)
            .OrderByDescending(p => p.OpprettetDato).Select(p => new { p.RevisjonNr }).FirstOrDefaultAsync();
        return ob is null ? aapen : ob.RevisjonNr ?? 0;
    }

    public async Task<List<RevDor>> InnholdAsync(int prosjektId, int nr)
    {
        var json = await db.ProsjektRevisjoner.AsNoTracking().Where(r => r.ProsjektId == prosjektId && r.Nr == nr).Select(r => r.Innhold).FirstOrDefaultAsync();
        return json is null ? await DagensAsync(prosjektId) : Les(json);
    }

    public async Task<List<RevDor>> DagensAsync(int prosjektId) => Sorter((await db.Dorer.AsNoTracking()
            .Where(d => d.ProsjektId == prosjektId)
            .Include(d => d.Funksjoner)
            .Include(d => d.Komponenter).ThenInclude(k => k.Component).ThenInclude(c => c!.Type)
            .AsSplitQuery().ToListAsync())
        .Select(Fra));

    internal static List<RevDor> Les(string json) => JsonSerializer.Deserialize<List<RevDor>>(json) ?? [];

    private static List<RevDor> Sorter(IEnumerable<RevDor> dorer) =>
        dorer.OrderBy(d => d.Dornummer.Length).ThenBy(d => d.Dornummer, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static RevDor Fra(Dor d) => new()
    {
        Id = d.Id, Dornummer = d.Dornummer, Romnr = d.Romnr, DorTil = d.DorTil, Etasje = d.Etasje, Sone = d.Sone, Dortype = d.Dortype,
        AluProfil = d.AluProfil, ToFloyet = d.ToFloyet, BxH = d.BxH, Slagretning = d.Slagretning, Notater = d.Notater, MontorInfo = d.MontorInfo,
        Brann = d.Brann, Lyd = d.Lyd, Energi = d.Energi, FriBredde086 = d.FriBredde086, Bredde = d.Bredde, Hoyde = d.Hoyde, DorIdMalId = d.DorIdMalId,
        PlantegningId = d.PlantegningId, PosX = d.PosX, PosY = d.PosY, IfcGuid = d.IfcGuid, PakkeId = d.PakkeId,
        PakkeKomponentIder = d.PakkeKomponentIder, PakkeFunksjonIder = d.PakkeFunksjonIder, OpsjonFunksjonIder = d.OpsjonFunksjonIder,
        Funksjoner = d.Funksjoner.IFastRekkefolge().Select(f => new RevFunksjon(f.Id, f.Navn)).ToList(),
        Varer = d.Komponenter.IFastRekkefolge().Select(k => new RevVare(k.ComponentId, k.Component?.Navn ?? "Vare", k.Type?.Navn,
            k.Antall, k.Enhet ?? k.Component?.Enhet, k.LevertAv, k.Plassering, k.ErOpsjon, k.Component?.MontasjeMinutterProsjekt ?? 0, k.ComponentTypeId)).ToList()
    };

    /// Prisene versjonene regnes med: prisen fra tilbudet, ellers veiledende pris.
    /// Samme priser brukes på alle versjonene, så forskjellen bare kommer av det som er endret.
    public async Task<Dictionary<int, decimal>> PriserAsync(int prosjektId, IEnumerable<int> componentIder)
    {
        var ider = componentIder.Distinct().ToList();
        var priser = (await db.Components.AsNoTracking().Where(c => ider.Contains(c.Id))
            .Select(c => new { c.Id, c.PrisVeiledende, c.PrisNetto }).ToListAsync()).ToDictionary(c => c.Id, c => c.PrisVeiledende ?? c.PrisNetto ?? 0);
        var linjer = await db.TilbudLinjer.AsNoTracking()
            .Where(l => l.Tilbud!.ProsjektId == prosjektId && l.Tilbud.Status != EndringsmeldingStatus.Avslatt && l.ComponentId != null && !l.ErGruppering && l.LevertAv == LevertAv.F)
            .OrderBy(l => l.Tilbud!.Type == TilbudType.Tilbud ? 1 : 0).ThenBy(l => l.Tilbud!.OpprettetDato)
            .Select(l => new { Id = l.ComponentId!.Value, l.Utpris }).ToListAsync();
        foreach (var l in linjer.Where(l => l.Utpris > 0))
        {
            priser[l.Id] = l.Utpris;
        }
        return priser;
    }

    public static decimal Sum(IEnumerable<RevDor> dorer, IReadOnlyDictionary<int, decimal> priser) =>
        dorer.SelectMany(d => d.Varer).Where(v => v.Teller).Sum(v => v.Antall * priser.GetValueOrDefault(v.ComponentId));

    public static int Minutter(IEnumerable<RevDor> dorer) => dorer.SelectMany(d => d.Varer).Where(v => v.Teller).Sum(v => v.Antall * v.Minutter);

    // ---------- Sammenligning ----------

    // Feltene på døren som sammenlignes.
    private static readonly (string Navn, Func<RevDor, string?> Les)[] Felter =
    [
        ("Dørnummer", d => d.Dornummer),
        ("Dør til", d => d.DorTil),
        ("Romnummer", d => d.Romnr),
        ("Etasje", d => d.Etasje),
        ("Sone", d => d.Sone),
        ("Dørtype", d => d.Dortype),
        ("Mål", d => d.Mal),
        ("Slagretning", d => d.Slagretning),
        ("Tofløyet", d => d.ToFloyet ? "Ja" : "Nei"),
        ("Brannklasse", d => d.Brann),
        ("Lyd", d => d.Lyd),
        ("Energi", d => d.Energi),
        ("Dørfunksjoner", d => string.Join(", ", d.Funksjoner.Select(f => f.Navn))),
        ("Til montøren", d => d.MontorInfo),
    ];

    private static string VareTekst(RevVare v) => v.ErOpsjon ? $"{v.Navn} (opsjon)" : v.LevertAv == LevertAv.F ? v.Navn : $"{v.Navn} ({v.LevertAv.Visningsnavn()})";

    /// Alle radene fra versjon a til versjon b, også det som er likt.
    public static List<RevRad> Sammenlign(IReadOnlyCollection<RevDor> a, IReadOnlyCollection<RevDor> b, IReadOnlyDictionary<int, decimal> priser)
    {
        var ut = new List<RevRad>();
        var fra = a.ToDictionary(d => d.Id);
        var til = b.ToDictionary(d => d.Id);
        foreach (var dor in Sorter(b.Concat(a.Where(d => !til.ContainsKey(d.Id)))))
        {
            var x = fra.GetValueOrDefault(dor.Id);
            var y = til.GetValueOrDefault(dor.Id);
            var type = x is null ? RevType.Ny : y is null ? RevType.Fjernet : RevType.Lik;
            var antallFor = ut.Count;
            if (x is not null && y is not null)
            {
                foreach (var (navn, les) in Felter)
                {
                    var f = (les(x) ?? "").Trim();
                    var t = (les(y) ?? "").Trim();
                    if (f != t)
                    {
                        ut.Add(new RevRad(dor.Id, dor.Dornummer, dor.Rom, type, navn, null, navn, 0, 0, f.Length == 0 ? "Ingen" : f, t.Length == 0 ? "Ingen" : t, RevType.Endret, 0, 0));
                    }
                }
            }
            var xv = x?.Varer.ToDictionary(v => v.ComponentId) ?? [];
            var yv = y?.Varer.ToDictionary(v => v.ComponentId) ?? [];
            foreach (var id in yv.Keys.Concat(xv.Keys.Where(k => !yv.ContainsKey(k))))
            {
                var f = xv.GetValueOrDefault(id);
                var t = yv.GetValueOrDefault(id);
                var diffF = f is { Teller: true } ? f.Antall : 0;
                var diffT = t is { Teller: true } ? t.Antall : 0;
                var rt = f is null ? RevType.Ny : t is null ? RevType.Fjernet
                    : f.Antall != t.Antall || f.LevertAv != t.LevertAv || f.ErOpsjon != t.ErOpsjon ? RevType.Endret : RevType.Lik;
                ut.Add(new RevRad(dor.Id, dor.Dornummer, dor.Rom, type, (t ?? f)!.Navn, id, null, f?.Antall ?? 0, t?.Antall ?? 0,
                    f is null ? "" : VareTekst(f), t is null ? "" : VareTekst(t), rt, (diffT - diffF) * priser.GetValueOrDefault(id), (diffT - diffF) * (t ?? f)!.Minutter)
                    { VareType = (t ?? f)!.Type, Enhet = (t ?? f)!.Enhet });
            }
            // En ny eller fjernet dør uten beslag skal også vises.
            if (type != RevType.Lik && ut.Count == antallFor)
            {
                ut.Add(new RevRad(dor.Id, dor.Dornummer, dor.Rom, type, "Ingen beslag", null, "dør", 0, 0, x is null ? "" : "Ingen beslag", y is null ? "" : "Ingen beslag", type, 0, 0));
            }
        }
        return ut;
    }

    /// Endringene på én dør som linjer. Er én vare tatt bort og én lagt til av samme type, er den byttet.
    public static List<RevLinje> Linjer(IEnumerable<RevRad> dorensRader)
    {
        var rader = dorensRader.Where(r => r.Type != RevType.Lik).ToList();
        var bytter = rader.Where(r => r.Dor == RevType.Lik && r.VareType is not null && r.Type is (RevType.Ny or RevType.Fjernet)).GroupBy(r => r.VareType!)
            .Where(g => g.Count(r => r.Type == RevType.Ny) == 1 && g.Count(r => r.Type == RevType.Fjernet) == 1)
            .Select(g => new RevLinje(g.First(r => r.Type == RevType.Fjernet), g.First(r => r.Type == RevType.Ny))).ToList();
        return rader.Where(r => !bytter.Any(b => ReferenceEquals(b.Fra, r)))
            .Select(r => bytter.FirstOrDefault(b => ReferenceEquals(b.Til, r)) ?? new RevLinje(r, r)).ToList();
    }

    /// Samlet per vare for hele prosjektet (bare varer vi leverer).
    public static List<RevRad> PerVare(IReadOnlyCollection<RevDor> a, IReadOnlyCollection<RevDor> b, IReadOnlyDictionary<int, decimal> priser)
    {
        static Dictionary<int, (string Navn, int Antall, int Min)> Samle(IEnumerable<RevDor> dorer) => dorer.SelectMany(d => d.Varer).Where(v => v.Teller)
            .GroupBy(v => v.ComponentId).ToDictionary(g => g.Key, g => (g.First().Navn, g.Sum(v => v.Antall), g.First().Minutter));
        var fra = Samle(a);
        var til = Samle(b);
        return fra.Keys.Union(til.Keys).Select(id =>
        {
            var harF = fra.TryGetValue(id, out var f);
            var harT = til.TryGetValue(id, out var t);
            var navn = harT ? t.Navn : f.Navn;
            return new RevRad(0, "", "", RevType.Lik, navn, id, null, f.Antall, t.Antall, harF ? navn : "", harT ? navn : "",
                !harF ? RevType.Ny : !harT ? RevType.Fjernet : f.Antall != t.Antall ? RevType.Endret : RevType.Lik,
                (t.Antall - f.Antall) * priser.GetValueOrDefault(id), (t.Antall - f.Antall) * (harT ? t.Min : f.Min));
        }).OrderBy(r => r.Type == RevType.Lik).ThenBy(r => r.Navn, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---------- Ny revisjon ----------

    /// Siden kan huske dører som er endret et annet sted (en kollega eller en annen fane). Da ville
    /// gamle verdier sett like ut som målet og ikke blitt satt tilbake. Derfor leses alt ferskt.
    /// Den som kaller, må hente sine egne data på nytt etterpå.
    private async Task LesFerskAsync()
    {
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    public sealed record NyResultat(int Nr, List<string> Beholdt);

    /// Låser den åpne versjonen og starter en ny. Uten fraNr starter den som en kopi av
    /// den åpne; med fraNr settes dørene, tegningene og Dør ID-ene tilbake slik de var der først.
    /// Beholdt = dører som ikke var med i fraNr, men som har historikk og derfor står igjen.
    public async Task<NyResultat> NyAsync(int prosjektId, string? notat, string? lagetAv, int? fraNr = null)
    {
        await LesFerskAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var rader = await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId).OrderBy(r => r.Nr).ToListAsync();
        if (rader.Count == 0)
        {
            var opprettet = await db.Prosjekter.Where(p => p.Id == prosjektId).Select(p => p.OpprettetDato).FirstAsync();
            var original = new ProsjektRevisjon { ProsjektId = prosjektId, Nr = 0, OpprettetDato = opprettet.ToLocalTime(), ForMontorer = true };
            db.ProsjektRevisjoner.Add(original);
            rader.Add(original);
        }
        var aapen = rader[^1];
        aapen.Innhold = JsonSerializer.Serialize(await DagensAsync(prosjektId));
        aapen.Grunnlag = await ProsjektRevisjonGrunnlag.DagensJsonAsync(db, prosjektId);
        var ny = new ProsjektRevisjon { ProsjektId = prosjektId, Nr = aapen.Nr + 1, Notat = string.IsNullOrWhiteSpace(notat) ? null : notat.Trim(), LagetAv = lagetAv };
        db.ProsjektRevisjoner.Add(ny);
        await db.SaveChangesAsync();

        List<string> beholdt = [];
        if (fraNr is int nr && nr != aapen.Nr && rader.FirstOrDefault(r => r.Nr == nr)?.Innhold is { } json)
        {
            // Tegningene og Dør ID-ene først, så dørene kan kobles til dem igjen.
            var nyId = await ProsjektRevisjonGrunnlag.GjenopprettAsync(db, prosjektId, await ProsjektRevisjonGrunnlag.HentAsync(db, prosjektId, nr));
            var maal = Les(json).Select(d => d.DorIdMalId is int m && nyId.TryGetValue(m, out var n) ? d with { DorIdMalId = n } : d).ToList();
            var ider = maal.Select(d => d.Id).ToHashSet();
            foreach (var id in await db.Dorer.Where(d => d.ProsjektId == prosjektId).Select(d => d.Id).ToListAsync())
            {
                if (!ider.Contains(id) && await SettDorAsync(prosjektId, id, null) is { } navn)
                {
                    beholdt.Add(navn);
                }
            }
            foreach (var d in maal)
            {
                await SettDorAsync(prosjektId, d.Id, d);
            }
        }
        await tx.CommitAsync();
        return new NyResultat(ny.Nr, beholdt);
    }

    public async Task SettNotatAsync(int prosjektId, int nr, string? notat)
    {
        var verdi = string.IsNullOrWhiteSpace(notat) ? null : notat.Trim();
        await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId && r.Nr == nr).ExecuteUpdateAsync(s => s.SetProperty(r => r.Notat, verdi));
    }

    /// Montørene skal jobbe etter denne versjonen. Dører som var ferdige, men har fått
    /// nye beslag, åpnes igjen.
    public async Task SendTilMontorerAsync(int prosjektId, int nr)
    {
        if (!await db.ProsjektRevisjoner.AnyAsync(r => r.ProsjektId == prosjektId && r.Nr == nr))
        {
            return;
        }
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ForMontorer, r => r.Nr == nr));
        foreach (var d in await db.Dorer.Include(d => d.Komponenter)
            .Where(d => d.ProsjektId == prosjektId && d.Status == MontasjeStatus.FerdigMontert).ToListAsync())
        {
            var mine = d.Komponenter.Where(k => k.MonteresAvOss).ToList();
            if (mine.Any(k => k.Montert) && mine.Any(k => !k.Montert))
            {
                d.Status = MontasjeStatus.Montert;
                d.MontertDato = null;
                d.MontertAvBrukerId = null;
            }
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    // ---------- Angre én endring i den åpne versjonen ----------

    /// Setter en vare, et felt eller hele døren (begge null) tilbake slik den var i fra-versjonen.
    /// Feil = hvorfor det ikke gikk. Forrige brukes til «Gjør om» (SettDorAsync).
    public async Task<(string? Feil, RevDor? Forrige)> AngreAsync(int prosjektId, int fraNr, int dorId, int? componentId, string? felt)
    {
        await LesFerskAsync();
        var gammel = (await InnholdAsync(prosjektId, fraNr)).FirstOrDefault(d => d.Id == dorId);
        var naa = (await DagensAsync(prosjektId)).FirstOrDefault(d => d.Id == dorId);
        var maal = gammel;
        if (naa is not null && gammel is not null && componentId is int cid)
        {
            var varer = naa.Varer.Where(v => v.ComponentId != cid).ToList();
            if (gammel.Varer.FirstOrDefault(v => v.ComponentId == cid) is { } v0)
            {
                varer.Add(v0);
            }
            maal = naa with { Varer = varer };
        }
        else if (naa is not null && gammel is not null && felt is not null)
        {
            maal = felt switch
            {
                "Dørnummer" => naa with { Dornummer = gammel.Dornummer },
                "Dør til" => naa with { DorTil = gammel.DorTil },
                "Romnummer" => naa with { Romnr = gammel.Romnr },
                "Etasje" => naa with { Etasje = gammel.Etasje },
                "Sone" => naa with { Sone = gammel.Sone },
                "Dørtype" => naa with { Dortype = gammel.Dortype },
                "Mål" => naa with { Bredde = gammel.Bredde, Hoyde = gammel.Hoyde, BxH = gammel.BxH },
                "Slagretning" => naa with { Slagretning = gammel.Slagretning },
                "Tofløyet" => naa with { ToFloyet = gammel.ToFloyet },
                "Brannklasse" => naa with { Brann = gammel.Brann },
                "Lyd" => naa with { Lyd = gammel.Lyd },
                "Energi" => naa with { Energi = gammel.Energi },
                "Dørfunksjoner" => naa with { Funksjoner = gammel.Funksjoner },
                "Til montøren" => naa with { MontorInfo = gammel.MontorInfo },
                _ => naa
            };
        }
        var sperret = await SettDorAsync(prosjektId, dorId, maal);
        return sperret is null
            ? (null, naa)
            : ($"Dør {sperret} har bilder, avvik eller annen historikk, og kan ikke fjernes her. Slett den fra dørlisten hvis den skal bort.", null);
    }

    /// Feltene på døren, uten koblingene til tegning, Dør ID, beslag og funksjoner.
    internal static void Kopier(RevDor maal, Dor dor)
    {
        dor.Dornummer = maal.Dornummer;
        dor.Romnr = maal.Romnr;
        dor.DorTil = maal.DorTil;
        dor.Etasje = maal.Etasje;
        dor.Sone = maal.Sone;
        dor.Dortype = maal.Dortype;
        dor.AluProfil = maal.AluProfil;
        dor.ToFloyet = maal.ToFloyet;
        dor.BxH = maal.BxH;
        dor.Slagretning = maal.Slagretning;
        dor.Notater = maal.Notater;
        dor.MontorInfo = maal.MontorInfo;
        dor.Brann = maal.Brann;
        dor.Lyd = maal.Lyd;
        dor.Energi = maal.Energi;
        dor.FriBredde086 = maal.FriBredde086;
        dor.Bredde = maal.Bredde;
        dor.Hoyde = maal.Hoyde;
        dor.IfcGuid = maal.IfcGuid;
        dor.PakkeId = maal.PakkeId;
        dor.PakkeKomponentIder = maal.PakkeKomponentIder;
        dor.PakkeFunksjonIder = maal.PakkeFunksjonIder;
        dor.OpsjonFunksjonIder = maal.OpsjonFunksjonIder;
    }

    /// Setter døren slik den skal være. maal null = fjern døren. Returnerer dørnummeret
    /// når døren ikke kan fjernes fordi den har historikk.
    public async Task<string?> SettDorAsync(int prosjektId, int dorId, RevDor? maal)
    {
        var dor = await db.Dorer.Include(d => d.Komponenter).Include(d => d.Funksjoner).FirstOrDefaultAsync(d => d.Id == dorId && d.ProsjektId == prosjektId);
        if (maal is null)
        {
            if (dor is null)
            {
                return null;
            }
            if (await HarHistorikkAsync(dor))
            {
                return dor.Dornummer;
            }
            db.Dorer.Remove(dor);
            await db.SaveChangesAsync();
            return null;
        }

        if (dor is null)
        {
            // Samme id som før, så versjonene fortsatt kan sammenlignes.
            dor = new Dor { Id = dorId, ProsjektId = prosjektId, Dornummer = maal.Dornummer };
            db.Dorer.Add(dor);
        }
        Kopier(maal, dor);
        // Kan ha blitt slettet siden versjonen ble låst.
        dor.DorIdMalId = maal.DorIdMalId is int mid && await db.DorIdMaler.AnyAsync(m => m.Id == mid) ? mid : null;
        if (maal.PlantegningId is int pid && await db.Plantegninger.AnyAsync(p => p.Id == pid))
        {
            (dor.PlantegningId, dor.PosX, dor.PosY) = (pid, maal.PosX, maal.PosY);
        }
        else
        {
            (dor.PlantegningId, dor.PosX, dor.PosY) = (null, null, null);
        }
        dor.OppdatertDato = DateTime.Now;

        var vareIder = maal.Varer.Select(v => v.ComponentId).ToList();
        var finnes = (await db.Components.Where(c => vareIder.Contains(c.Id)).Select(c => c.Id).ToListAsync()).ToHashSet();
        foreach (var k in dor.Komponenter.Where(k => !vareIder.Contains(k.ComponentId)).ToList())
        {
            db.DorKomponenter.Remove(k);
            dor.Komponenter.Remove(k);
        }
        foreach (var v in maal.Varer.Where(v => finnes.Contains(v.ComponentId)))
        {
            var k = dor.Komponenter.FirstOrDefault(x => x.ComponentId == v.ComponentId);
            if (k is null)
            {
                k = new DorKomponent { ComponentId = v.ComponentId };
                dor.Komponenter.Add(k);
            }
            k.Antall = v.Antall;
            k.Enhet = v.Enhet;
            k.LevertAv = v.LevertAv;
            k.Plassering = v.Plassering;
            k.ErOpsjon = v.ErOpsjon;
            k.ComponentTypeId = v.TypeId is int tid && await db.ComponentTypes.AnyAsync(t => t.Id == tid) ? tid : null;
        }

        var funkIder = maal.Funksjoner.Select(f => f.Id).ToList();
        dor.Funksjoner.RemoveAll(f => !funkIder.Contains(f.Id));
        var mangler = funkIder.Where(id => dor.Funksjoner.All(f => f.Id != id)).ToList();
        dor.Funksjoner.AddRange(await db.DorFunksjoner.Where(f => mangler.Contains(f.Id)).ToListAsync());
        await db.SaveChangesAsync();
        return null;
    }

    private async Task<bool> HarHistorikkAsync(Dor d) =>
        d.Komponenter.Any(k => k.Montert) || d.Status != MontasjeStatus.IkkeStartet
        || await db.DorMedia.AnyAsync(x => x.DorId == d.Id)
        || await db.Avvik.AnyAsync(x => x.DorId == d.Id)
        || await db.CeGodkjenninger.AnyAsync(x => x.DorId == d.Id)
        || await db.ServicerundeDorer.AnyAsync(x => x.DorId == d.Id)
        || await db.ServicerundeDeler.AnyAsync(x => x.DorId == d.Id)
        || await db.Driftsmeldinger.AnyAsync(x => x.DorId == d.Id)
        || await db.KoblingsSkjemaer.AnyAsync(x => x.DorId == d.Id);

    // ---------- Det montørene ser ----------

    /// Dørene slik montørene skal jobbe etter dem, eller null når de bruker den åpne versjonen.
    public static async Task<Dictionary<int, RevDor>?> MontorVersjonAsync(ApplicationDbContext db, int prosjektId)
    {
        var json = await db.ProsjektRevisjoner.AsNoTracking().Where(r => r.ProsjektId == prosjektId && r.ForMontorer).Select(r => r.Innhold).FirstOrDefaultAsync();
        return json is null ? null : Les(json).ToDictionary(d => d.Id);
    }

    /// Tar bort dører og beslag montørene ikke har fått ennå. Radene kobles fra sporingen,
    /// så de aldri slettes eller endres når montøren lagrer. Returnerer beskjed per dør om
    /// beslag som er tatt ut eller endret i versjonen de ikke har fått.
    public static Dictionary<int, List<string>> TilpassMontor(ApplicationDbContext db, List<Dor> dorer, IReadOnlyDictionary<int, RevDor>? versjon)
    {
        var beskjeder = new Dictionary<int, List<string>>();
        if (versjon is null)
        {
            return beskjeder;
        }
        dorer.RemoveAll(d => !versjon.ContainsKey(d.Id));
        foreach (var d in dorer)
        {
            var rev = versjon[d.Id];
            var gjelder = rev.Varer.ToDictionary(v => v.ComponentId);
            foreach (var k in d.Komponenter.Where(k => !gjelder.ContainsKey(k.ComponentId)).ToList())
            {
                db.Entry(k).State = EntityState.Detached;
                d.Komponenter.Remove(k);
            }
            var liste = rev.Varer.Where(v => v.Teller)
                .Where(v => d.Komponenter.FirstOrDefault(k => k.ComponentId == v.ComponentId) is not { } k || k.Antall != v.Antall || k.LevertAv != v.LevertAv || k.ErOpsjon != v.ErOpsjon)
                .Select(v => $"{v.Antall} × {v.Navn}").ToList();
            if (liste.Count > 0)
            {
                beskjeder[d.Id] = liste;
            }
        }
        return beskjeder;
    }
}
