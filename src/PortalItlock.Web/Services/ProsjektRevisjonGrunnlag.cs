using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// En plantegning slik den var i en versjon. Revisjon = hvilken fil av tegningen som gjaldt.
public sealed record RevTegning(int Id, string Navn, string? Byggetrinn, int Revisjon);

/// Det en låst versjon husker i tillegg til dørene. DorIder er null i versjoner som ble
/// låst før Dør ID-ene ble tatt vare på.
public sealed record RevGrunnlag(List<RevTegning> Tegninger, List<DorIdMal>? DorIder);

/// Tegningen med adressen til riktig bilde. Url null = filen finnes ikke lenger.
public sealed record RevTegningBilde(RevTegning Tegning, string? Url);

/// Alt en låst versjon viser. Dørene er løse kopier som aldri lagres.
public sealed record RevVisning(int Nr, List<Dor> Dorer, List<RevTegningBilde> Tegninger, List<DorIdMal>? DorIder);

/// Tegningene og Dør ID-ene i revisjonene av et prosjekt.
public static class ProsjektRevisjonGrunnlag
{
    public static async Task<string> DagensJsonAsync(ApplicationDbContext db, int prosjektId) => JsonSerializer.Serialize(new RevGrunnlag(
        await db.Plantegninger.AsNoTracking().Where(p => p.ProsjektId == prosjektId).OrderBy(p => p.Id)
            .Select(p => new RevTegning(p.Id, p.Navn, p.Byggetrinn, p.Revisjon)).ToListAsync(),
        await db.DorIdMaler.AsNoTracking().Where(m => m.ProsjektId == prosjektId).OrderBy(m => m.Kode).ToListAsync()));

    /// Grunnlaget til en låst versjon. Versjoner fra før det ble lagret får tegningene ut fra
    /// når versjonen ble låst (da den neste ble laget) og når tegningene ble lastet opp.
    public static async Task<RevGrunnlag> HentAsync(ApplicationDbContext db, int prosjektId, int nr)
    {
        var json = await db.ProsjektRevisjoner.AsNoTracking().Where(r => r.ProsjektId == prosjektId && r.Nr == nr).Select(r => r.Grunnlag).FirstOrDefaultAsync();
        if (json is not null)
        {
            return JsonSerializer.Deserialize<RevGrunnlag>(json)!;
        }
        var neste = await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId && r.Nr > nr).OrderBy(r => r.Nr).Select(r => (DateTime?)r.OpprettetDato).FirstOrDefaultAsync();
        var laast = neste?.ToUniversalTime() ?? DateTime.MaxValue;
        var tegninger = await db.Plantegninger.AsNoTracking().Where(p => p.ProsjektId == prosjektId && p.OpprettetDato <= laast).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Navn, p.Byggetrinn, p.Revisjon }).ToListAsync();
        var byttet = await db.PlantegningRevisjoner.AsNoTracking().Where(r => r.Plantegning!.ProsjektId == prosjektId && r.ErstattetDato > laast)
            .Select(r => new { r.PlantegningId, r.Revisjon }).ToListAsync();
        return new RevGrunnlag(tegninger.Select(p => new RevTegning(p.Id, p.Navn, p.Byggetrinn,
            byttet.Where(r => r.PlantegningId == p.Id).Select(r => (int?)r.Revisjon).Min() ?? p.Revisjon)).ToList(), null);
    }

    public static async Task<RevVisning> VisningAsync(ApplicationDbContext db, int prosjektId, int nr, List<RevDor> dorer)
    {
        var grunnlag = await HentAsync(db, prosjektId, nr);
        var ider = grunnlag.Tegninger.Select(t => t.Id).ToList();
        var naa = await db.Plantegninger.AsNoTracking().Where(p => ider.Contains(p.Id)).Select(p => new { p.Id, p.Revisjon }).ToDictionaryAsync(p => p.Id, p => p.Revisjon);
        var eldre = await db.PlantegningRevisjoner.AsNoTracking().Where(r => ider.Contains(r.PlantegningId)).Select(r => new { r.Id, r.PlantegningId, r.Revisjon }).ToListAsync();
        var arkiv = await db.PlantegningArkiv.AsNoTracking().Where(a => a.ProsjektId == prosjektId).Select(a => new { a.Id, a.PlantegningId, a.Revisjon }).ToListAsync();
        var tegninger = grunnlag.Tegninger.Select(t => new RevTegningBilde(t,
            naa.TryGetValue(t.Id, out var r) && r == t.Revisjon ? $"/plantegningbilde/{t.Id}?r={r}"
            : eldre.FirstOrDefault(e => e.PlantegningId == t.Id && e.Revisjon == t.Revisjon) is { } e ? $"/plantegningrevisjon/{e.Id}"
            : arkiv.FirstOrDefault(a => a.PlantegningId == t.Id && a.Revisjon == t.Revisjon) is { } a ? $"/plantegningarkiv/{a.Id}" : null)).ToList();

        // Varene hentes for bilde og type, men navnet er det versjonen husker.
        var vareIder = dorer.SelectMany(d => d.Varer).Select(v => v.ComponentId).Distinct().ToList();
        var varer = await db.Components.AsNoTracking().Include(c => c.Type).Where(c => vareIder.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        // Montasjen er felles for alle versjonene, så fremdriften er den som gjelder nå.
        var status = await db.Dorer.AsNoTracking().Where(d => d.ProsjektId == prosjektId).Select(d => new { d.Id, d.Status, d.MontertDato }).ToDictionaryAsync(d => d.Id);
        var montert = (await db.DorKomponenter.AsNoTracking().Where(k => k.Dor!.ProsjektId == prosjektId && k.Montert).Select(k => new { k.DorId, k.ComponentId }).ToListAsync())
            .Select(k => (k.DorId, k.ComponentId)).ToHashSet();
        var ferdig = new List<Dor>();
        foreach (var d in dorer)
        {
            var tegning = grunnlag.Tegninger.FirstOrDefault(t => t.Id == d.PlantegningId);
            ferdig.Add(new Dor
            {
                Id = d.Id, ProsjektId = prosjektId, Dornummer = d.Dornummer, Romnr = d.Romnr, DorTil = d.DorTil, Etasje = d.Etasje, Sone = d.Sone,
                Dortype = d.Dortype, AluProfil = d.AluProfil, ToFloyet = d.ToFloyet, BxH = d.BxH, Slagretning = d.Slagretning, Notater = d.Notater,
                MontorInfo = d.MontorInfo, Brann = d.Brann, Lyd = d.Lyd, Energi = d.Energi, FriBredde086 = d.FriBredde086, Bredde = d.Bredde, Hoyde = d.Hoyde,
                DorIdMalId = d.DorIdMalId, DorIdMal = grunnlag.DorIder?.FirstOrDefault(m => m.Id == d.DorIdMalId), IfcGuid = d.IfcGuid,
                PlantegningId = tegning?.Id, PosX = tegning is null ? null : d.PosX, PosY = tegning is null ? null : d.PosY,
                Plantegning = tegning is null ? null : new Plantegning { Id = tegning.Id, Navn = tegning.Navn, Byggetrinn = tegning.Byggetrinn, Filnavn = "", ContentType = "", Data = [] },
                PakkeId = d.PakkeId, PakkeKomponentIder = d.PakkeKomponentIder, PakkeFunksjonIder = d.PakkeFunksjonIder, OpsjonFunksjonIder = d.OpsjonFunksjonIder,
                Status = status.GetValueOrDefault(d.Id)?.Status ?? MontasjeStatus.IkkeStartet, MontertDato = status.GetValueOrDefault(d.Id)?.MontertDato,
                Funksjoner = d.Funksjoner.Select(f => new DorFunksjon { Id = f.Id, Navn = f.Navn }).ToList(),
                Komponenter = d.Varer.Select(v =>
                {
                    if (!varer.TryGetValue(v.ComponentId, out var vare))
                    {
                        // Varen er slettet siden. Navn og type er tatt vare på i versjonen.
                        vare = varer[v.ComponentId] = new Component { Id = v.ComponentId, Navn = v.Navn, Type = new ComponentType { Navn = v.Type ?? "Annet" } };
                    }
                    vare.Navn = v.Navn;
                    return new DorKomponent
                    {
                        DorId = d.Id, ComponentId = v.ComponentId, Component = vare, Antall = v.Antall, Enhet = v.Enhet, LevertAv = v.LevertAv,
                        Plassering = v.Plassering, ErOpsjon = v.ErOpsjon, Montert = montert.Contains((d.Id, v.ComponentId))
                    };
                }).ToList()
            });
        }
        return new RevVisning(nr, ferdig, tegninger, grunnlag.DorIder);
    }

    /// Sletter en tegning. Dørene mister plasseringen, men filene de låste versjonene viser, tas vare på.
    public static async Task SlettTegningAsync(ApplicationDbContext db, Plantegning tegning)
    {
        await TaVarePaaTegningAsync(db, tegning.ProsjektId, tegning.Id);
        // Filen ligger i samme rad (PlantegningFil), og dørene må være lastet for å bli koblet fra.
        await db.Entry(tegning).Reference(x => x.Fil).LoadAsync();
        await db.Dorer.Where(d => d.PlantegningId == tegning.Id).LoadAsync();
        db.Plantegninger.Remove(tegning);
        await db.SaveChangesAsync();
    }

    private static async Task TaVarePaaTegningAsync(ApplicationDbContext db, int prosjektId, int plantegningId)
    {
        var brukt = new HashSet<int>();
        foreach (var rev in await db.ProsjektRevisjoner.Where(r => r.ProsjektId == prosjektId && r.Innhold != null).ToListAsync())
        {
            var grunnlag = await HentAsync(db, prosjektId, rev.Nr);
            // Eldre versjoner finner tegningene fra tabellen, og må huske dem før tegningen er borte.
            rev.Grunnlag ??= JsonSerializer.Serialize(grunnlag);
            brukt.UnionWith(grunnlag.Tegninger.Where(t => t.Id == plantegningId).Select(t => t.Revisjon));
        }
        brukt.ExceptWith(await db.PlantegningArkiv.Where(a => a.ProsjektId == prosjektId && a.PlantegningId == plantegningId).Select(a => a.Revisjon).ToListAsync());
        if (brukt.Count > 0)
        {
            var tegning = await db.Plantegninger.AsNoTracking().Include(p => p.Fil).FirstAsync(p => p.Id == plantegningId);
            if (brukt.Contains(tegning.Revisjon))
            {
                Arkiver(tegning.Revisjon, tegning.Filnavn, tegning.ContentType, tegning.Data);
            }
            foreach (var r in await db.PlantegningRevisjoner.AsNoTracking().Where(r => r.PlantegningId == plantegningId && brukt.Contains(r.Revisjon)).ToListAsync())
            {
                Arkiver(r.Revisjon, r.Filnavn, r.ContentType, r.Data);
            }
        }
        await db.SaveChangesAsync();

        void Arkiver(int revisjon, string filnavn, string contentType, byte[] data) => db.PlantegningArkiv.Add(new PlantegningArkiv
        {
            ProsjektId = prosjektId, PlantegningId = plantegningId, Revisjon = revisjon, Filnavn = filnavn, ContentType = contentType, Data = data
        });
    }

    /// Setter tegningene og Dør ID-ene slik de var i versjonen. Tegninger og Dør ID-er som er
    /// kommet til senere, blir stående. Returnerer ny id for Dør ID-er som har fått det.
    public static async Task<Dictionary<int, int>> GjenopprettAsync(ApplicationDbContext db, int prosjektId, RevGrunnlag grunnlag)
    {
        foreach (var t in grunnlag.Tegninger)
        {
            var tegning = await db.Plantegninger.Include(p => p.Fil).FirstOrDefaultAsync(p => p.Id == t.Id && p.ProsjektId == prosjektId);
            if (tegning is null)
            {
                var arkiv = await db.PlantegningArkiv.AsNoTracking().Where(a => a.ProsjektId == prosjektId && a.PlantegningId == t.Id).ToListAsync();
                if (arkiv.FirstOrDefault(a => a.Revisjon == t.Revisjon) is { } fil)
                {
                    // Nytt revisjonsnummer, så de låste versjonene fortsatt peker på sine egne filer.
                    db.Plantegninger.Add(new Plantegning
                    {
                        Id = t.Id, ProsjektId = prosjektId, Navn = t.Navn, Byggetrinn = t.Byggetrinn, Filnavn = fil.Filnavn, ContentType = fil.ContentType, Data = fil.Data,
                        Revisjon = arkiv.Max(a => a.Revisjon) + 1, RevidertDato = DateTime.UtcNow
                    });
                }
                continue;
            }
            tegning.Navn = t.Navn;
            tegning.Byggetrinn = t.Byggetrinn;
            if (tegning.Revisjon != t.Revisjon
                && await db.PlantegningRevisjoner.AsNoTracking().FirstOrDefaultAsync(r => r.PlantegningId == t.Id && r.Revisjon == t.Revisjon) is { } gammel
                && !gammel.Data.AsSpan().SequenceEqual(tegning.Data))
            {
                await PlantegningOpplasting.NyRevisjonAsync(db, tegning, gammel.Filnavn, gammel.ContentType, gammel.Data);
            }
        }

        var nyId = new Dictionary<int, int>();
        var maler = await db.DorIdMaler.Where(m => m.ProsjektId == prosjektId).ToListAsync();
        foreach (var m in grunnlag.DorIder ?? [])
        {
            var mal = maler.FirstOrDefault(x => x.Id == m.Id) ?? maler.FirstOrDefault(x => x.Kode == m.Kode);
            if (mal is null)
            {
                mal = new DorIdMal { Id = m.Id, ProsjektId = prosjektId, Kode = m.Kode };
                db.DorIdMaler.Add(mal);
                maler.Add(mal);
            }
            nyId[m.Id] = mal.Id;
            var (id, kode) = (mal.Id, maler.Any(x => x != mal && x.Kode == m.Kode) ? mal.Kode : m.Kode);
            (m.Id, m.Kode, m.ProsjektId) = (id, kode, prosjektId);
            db.Entry(mal).CurrentValues.SetValues(m);
        }
        await db.SaveChangesAsync();
        return nyId;
    }
}
