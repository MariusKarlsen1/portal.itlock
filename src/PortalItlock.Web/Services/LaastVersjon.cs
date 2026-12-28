using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Åpner en låst versjon av et prosjekt i de vanlige sidene (?versjon=prosjekt-nr).
///
/// Dørene, beslagene, tegningene og Dør ID-ene fra versjonen legges i midlertidige tabeller på
/// koblingen til denne ene siden. SQLite leser en midlertidig tabell foran den ekte med samme
/// navn, så alle faner, dørkortet og PDF-ene viser versjonen uten egen kode. De ekte tabellene
/// røres ikke, og ApplicationDbContext forkaster alt som prøves lagret så lenge versjonen er åpen.
public static class LaastVersjon
{
    public const string Parameter = "versjon";

    public static (int ProsjektId, int Nr)? FraUrl(string url)
    {
        var start = url.IndexOf('?');
        if (start < 0 || !Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url[start..].Split('#')[0]).TryGetValue(Parameter, out var verdi))
        {
            return null;
        }
        var deler = verdi.ToString().Split('-');
        return deler.Length == 2 && int.TryParse(deler[0], NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            && int.TryParse(deler[1], NumberStyles.None, CultureInfo.InvariantCulture, out var nr) ? (p, nr) : null;
    }

    /// Adressen med versjonen som er åpen, eller uendret når ingen er det.
    public static string MedVersjon(this ApplicationDbContext db, string url) =>
        db.LaastVersjon is { } v ? $"{url}{(url.Contains('?') ? '&' : '?')}{Parameter}={v.ProsjektId}-{v.Nr}" : url;

    /// Valgene på prinsippskissen slik de er på døra nå. Eldre versjoner har dem ikke.
    public static async Task<string?> PrinsippskisseValgAsync(ApplicationDbContext db, int dorId) =>
        (await db.Database.SqlQuery<string?>($"SELECT PrinsippskisseValg AS Value FROM main.Dorer WHERE Id = {dorId}").ToListAsync()).FirstOrDefault();

    /// Adressen bestemmer: viser versjonen den peker på, ellers prosjektet slik det er nå.
    public static async Task FraUrlAsync(ApplicationDbContext db, string url, AuthenticationStateProvider auth)
    {
        if (FraUrl(url) is { } v && await Tilgang.RolleAsync(auth) is BrukerRolle.Admin or BrukerRolle.Prosjektleder)
        {
            await AapneAsync(db, v.ProsjektId, v.Nr);
        }
        else
        {
            Lukk(db);
        }
    }

    public static void Lukk(ApplicationDbContext db)
    {
        if (db.LaastVersjon is null)
        {
            return;
        }
        // De midlertidige tabellene forsvinner med koblingen, som ikke deles med andre.
        db.LaastVersjon = null;
        db.ChangeTracker.Clear();
        db.Database.CloseConnection();
        db.Database.SetConnectionString(db.ApenKobling);
    }

    public static async Task AapneAsync(ApplicationDbContext db, int prosjektId, int nr)
    {
        if (db.LaastVersjon == (prosjektId, nr))
        {
            return;
        }
        Lukk(db);
        // Bare låste versjoner har innhold. Den åpne vises som vanlig.
        var json = await db.ProsjektRevisjoner.AsNoTracking().Where(r => r.ProsjektId == prosjektId && r.Nr == nr).Select(r => r.Innhold).FirstOrDefaultAsync();
        if (json is null)
        {
            return;
        }
        var innhold = ProsjektRevisjonService.Les(json);
        var grunnlag = await ProsjektRevisjonGrunnlag.HentAsync(db, prosjektId, nr);
        var naa = await db.Dorer.AsNoTracking().Include(d => d.Komponenter).Where(d => d.ProsjektId == prosjektId).ToDictionaryAsync(d => d.Id);
        var tegningNaa = await db.Plantegninger.AsNoTracking().Where(p => p.ProsjektId == prosjektId).Select(p => new { p.Id, p.Revisjon }).ToDictionaryAsync(p => p.Id, p => p.Revisjon);
        var tegningEldre = await db.PlantegningRevisjoner.AsNoTracking().Where(r => r.Plantegning!.ProsjektId == prosjektId).Select(r => new { r.Id, r.PlantegningId, r.Revisjon }).ToListAsync();
        var tegningArkiv = await db.PlantegningArkiv.AsNoTracking().Where(a => a.ProsjektId == prosjektId).Select(a => new { a.Id, a.PlantegningId, a.Revisjon }).ToListAsync();

        // Varer og funksjoner som er slettet eller har byttet navn siden versjonen ble låst.
        var vareNavn = innhold.SelectMany(d => d.Varer).GroupBy(v => v.ComponentId).ToDictionary(g => g.Key, g => g.First());
        var vareIder = vareNavn.Keys.ToList();
        var varerNaa = await db.Components.AsNoTracking().Where(c => vareIder.Contains(c.Id)).Select(c => new { c.Id, c.Navn }).ToDictionaryAsync(c => c.Id, c => c.Navn);
        var andreVarer = vareNavn.Where(v => varerNaa.GetValueOrDefault(v.Key) != v.Value.Navn).Select(v => v.Value).ToList();
        var typer = andreVarer.Count == 0 ? [] : await db.ComponentTypes.AsNoTracking().Select(t => new { t.Id, t.Navn }).ToListAsync();
        var funksjonNavn = innhold.SelectMany(d => d.Funksjoner).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First().Navn);
        var funksjonIder = funksjonNavn.Keys.ToList();
        var funksjonerNaa = await db.DorFunksjoner.AsNoTracking().Where(f => funksjonIder.Contains(f.Id)).Select(f => new { f.Id, f.Navn }).ToDictionaryAsync(f => f.Id, f => f.Navn);
        var andreFunksjoner = funksjonNavn.Where(f => funksjonerNaa.GetValueOrDefault(f.Key) != f.Value).ToList();

        var dorer = new List<Dor>();
        var komponenter = new List<DorKomponent>();
        var tegningIder = grunnlag.Tegninger.Select(t => t.Id).ToHashSet();
        foreach (var r in innhold)
        {
            // Montasjen er felles for alle versjonene, så status og montert er slik det er nå.
            var dor = naa.GetValueOrDefault(r.Id) ?? new Dor { Id = r.Id, ProsjektId = prosjektId, Dornummer = r.Dornummer };
            var montert = dor.Komponenter.ToDictionary(k => k.ComponentId);
            ProsjektRevisjonService.Kopier(r, dor);
            dor.DorIdMalId = r.DorIdMalId;
            var paaTegning = r.PlantegningId is int pid && tegningIder.Contains(pid);
            (dor.PlantegningId, dor.PosX, dor.PosY) = paaTegning ? (r.PlantegningId, r.PosX, r.PosY) : (null, null, null);
            dorer.Add(dor);
            komponenter.AddRange(r.Varer.Select(v =>
            {
                var m = montert.GetValueOrDefault(v.ComponentId);
                return new DorKomponent
                {
                    DorId = r.Id, ComponentId = v.ComponentId, Antall = v.Antall, Enhet = v.Enhet, LevertAv = v.LevertAv, Plassering = v.Plassering, ErOpsjon = v.ErOpsjon, ComponentTypeId = v.TypeId,
                    Montert = m?.Montert ?? false, MontertDato = m?.MontertDato, MontertAvBrukerId = m?.MontertAvBrukerId
                };
            }));
        }

        // Egen kobling utenom fellesskapet av koblinger, så ingen andre kan få de midlertidige tabellene.
        db.ChangeTracker.Clear();
        db.ApenKobling = db.Database.GetConnectionString();
        db.Database.CloseConnection();
        db.Database.SetConnectionString(new SqliteConnectionStringBuilder(db.ApenKobling) { Pooling = false }.ToString());
        try
        {
            await db.Database.OpenConnectionAsync();
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                await TabellAsync(db, dorer);
                await TabellAsync(db, komponenter);
                if (grunnlag.DorIder is not null)
                {
                    await TabellAsync(db, grunnlag.DorIder);
                }
                await FunksjonerPaaDorerAsync(db, innhold);
                await KjorAsync(db, "CREATE TEMP TABLE rv_Plantegninger (Id INTEGER PRIMARY KEY, Navn TEXT, Byggetrinn TEXT, Revisjon INTEGER, Eldre INTEGER, Arkiv INTEGER)");
                foreach (var t in grunnlag.Tegninger)
                {
                    var gjeldende = tegningNaa.TryGetValue(t.Id, out var rev) && rev == t.Revisjon;
                    await KjorAsync(db, "INSERT INTO temp.rv_Plantegninger VALUES ($p0, $p1, $p2, $p3, $p4, $p5)", t.Id, t.Navn, t.Byggetrinn, t.Revisjon,
                        gjeldende ? null : tegningEldre.FirstOrDefault(e => e.PlantegningId == t.Id && e.Revisjon == t.Revisjon)?.Id,
                        gjeldende ? null : tegningArkiv.FirstOrDefault(a => a.PlantegningId == t.Id && a.Revisjon == t.Revisjon)?.Id);
                }
                // Filen leses først når noen ber om den, så store tegninger kopieres ikke.
                static string Fil(string felt) => $"CASE WHEN r.Eldre IS NOT NULL THEN (SELECT {felt} FROM main.PlantegningRevisjoner WHERE Id = r.Eldre) WHEN r.Arkiv IS NOT NULL THEN (SELECT {felt} FROM main.PlantegningArkiv WHERE Id = r.Arkiv) ELSE coalesce(m.{felt}, '') END";
                await VisningAsync(db, "Plantegninger", medResten: false, new()
                {
                    ["Navn"] = "r.Navn", ["Byggetrinn"] = "r.Byggetrinn", ["Revisjon"] = "r.Revisjon", ["ProsjektId"] = prosjektId.ToString(CultureInfo.InvariantCulture),
                    ["Data"] = Fil("Data"), ["Filnavn"] = Fil("Filnavn"), ["ContentType"] = Fil("ContentType")
                });
                if (andreVarer.Count > 0 && typer.Count > 0)
                {
                    await KjorAsync(db, "CREATE TEMP TABLE rv_Components (Id INTEGER PRIMARY KEY, Navn TEXT, TypeId INTEGER)");
                    foreach (var v in andreVarer)
                    {
                        await KjorAsync(db, "INSERT INTO temp.rv_Components VALUES ($p0, $p1, $p2)", v.ComponentId, v.Navn, (typer.FirstOrDefault(t => t.Navn == v.Type) ?? typer[0]).Id);
                    }
                    var typeKolonne = db.Model.FindEntityType(typeof(Component))!.FindNavigation(nameof(Component.Type))!.ForeignKey.Properties[0].GetColumnName();
                    await VisningAsync(db, "Components", medResten: true, new() { ["Navn"] = "r.Navn", [typeKolonne] = $"coalesce(m.\"{typeKolonne}\", r.TypeId)" });
                }
                if (andreFunksjoner.Count > 0)
                {
                    await KjorAsync(db, "CREATE TEMP TABLE rv_DorFunksjoner (Id INTEGER PRIMARY KEY, Navn TEXT)");
                    foreach (var f in andreFunksjoner)
                    {
                        await KjorAsync(db, "INSERT INTO temp.rv_DorFunksjoner VALUES ($p0, $p1)", f.Key, f.Value);
                    }
                    await VisningAsync(db, "DorFunksjoner", medResten: true, new() { ["Navn"] = "r.Navn" });
                }
                await tx.CommitAsync();
            }
            db.LaastVersjon = (prosjektId, nr);
        }
        catch
        {
            db.LaastVersjon = (prosjektId, nr);
            Lukk(db);
            throw;
        }
    }

    private static async Task KjorAsync(ApplicationDbContext db, string sql, params object?[] verdier)
    {
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(db.Database.CurrentTransaction!);
        cmd.CommandText = sql;
        for (var i = 0; i < verdier.Length; i++)
        {
            cmd.Parameters.Add(new SqliteParameter($"$p{i}", verdier[i] ?? DBNull.Value));
        }
        await cmd.ExecuteNonQueryAsync();
    }

    /// Midlertidig tabell med samme navn og kolonner som den ekte, fylt med radene.
    private static async Task TabellAsync<T>(ApplicationDbContext db, List<T> rader) where T : class
    {
        var type = db.Model.FindEntityType(typeof(T))!;
        var felter = type.GetProperties().ToList();
        var tabell = type.GetTableName();
        await KjorAsync(db, $"CREATE TEMP TABLE \"{tabell}\" ({string.Join(", ", felter.Select(f => $"\"{f.GetColumnName()}\" {f.GetColumnType()}"))}, PRIMARY KEY ({string.Join(", ", type.FindPrimaryKey()!.Properties.Select(f => $"\"{f.GetColumnName()}\""))}))");
        foreach (var rad in rader)
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(db.Database.CurrentTransaction!);
            cmd.CommandText = $"INSERT INTO temp.\"{tabell}\" VALUES ({string.Join(", ", felter.Select((_, i) => $"$p{i}"))})";
            for (var i = 0; i < felter.Count; i++)
            {
                cmd.Parameters.Add(felter[i].GetRelationalTypeMapping().CreateParameter(cmd, $"$p{i}", felter[i].IsShadowProperty() ? null : felter[i].PropertyInfo!.GetValue(rad), felter[i].IsNullable));
            }
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static async Task FunksjonerPaaDorerAsync(ApplicationDbContext db, List<RevDor> innhold)
    {
        var nav = db.Model.FindEntityType(typeof(Dor))!.FindSkipNavigation(nameof(Dor.Funksjoner))!;
        var (tabell, dor, funksjon) = (nav.JoinEntityType.GetTableName(), nav.ForeignKey.Properties[0].GetColumnName(), nav.Inverse.ForeignKey.Properties[0].GetColumnName());
        await KjorAsync(db, $"CREATE TEMP TABLE \"{tabell}\" (\"{dor}\" INTEGER, \"{funksjon}\" INTEGER, PRIMARY KEY (\"{dor}\", \"{funksjon}\"))");
        foreach (var (d, f) in innhold.SelectMany(d => d.Funksjoner.Select(f => (d.Id, f.Id)).Distinct()))
        {
            await KjorAsync(db, $"INSERT INTO temp.\"{tabell}\" (\"{dor}\", \"{funksjon}\") VALUES ($p0, $p1)", d, f);
        }
    }

    /// Midlertidig visning: radene i rv_{tabell}, med det som er annerledes, og eventuelt resten av den ekte tabellen.
    private static async Task VisningAsync(ApplicationDbContext db, string tabell, bool medResten, Dictionary<string, string> egne)
    {
        // Flere entiteter kan dele tabell (filene ligger i egne entiteter).
        var kolonner = db.Model.GetEntityTypes().Where(t => t.GetTableName() == tabell).SelectMany(t => t.GetProperties())
            .GroupBy(p => p.GetColumnName()).Select(g => g.First()).ToList();
        string Uttrykk(IProperty p)
        {
            var navn = p.GetColumnName();
            return egne.TryGetValue(navn, out var eget) ? eget
                : navn == "Id" ? "r.Id"
                : p.IsColumnNullable() ? $"m.\"{navn}\""
                : $"coalesce(m.\"{navn}\", {Tom(p)})";
        }
        var alle = string.Join(", ", kolonner.Select(k => $"\"{k.GetColumnName()}\""));
        var sql = $"CREATE TEMP VIEW \"{tabell}\" ({alle}) AS SELECT {string.Join(", ", kolonner.Select(Uttrykk))} FROM temp.rv_{tabell} r LEFT JOIN main.\"{tabell}\" m ON m.Id = r.Id";
        if (medResten)
        {
            sql += $" UNION ALL SELECT {alle} FROM main.\"{tabell}\" WHERE Id NOT IN (SELECT Id FROM temp.rv_{tabell})";
        }
        await KjorAsync(db, sql);
        // En visning kan ikke skrives til. Da skal det ikke skje noe, i stedet for en feil.
        foreach (var hendelse in new[] { "INSERT", "UPDATE", "DELETE" })
        {
            await KjorAsync(db, $"CREATE TEMP TRIGGER rv_{tabell}_{hendelse} INSTEAD OF {hendelse} ON temp.\"{tabell}\" BEGIN SELECT 1; END");
        }
    }

    // Verdien i påkrevde felt når raden er slettet fra den ekte tabellen.
    private static string Tom(IProperty p) => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) switch
    {
        var t when t == typeof(string) => "''",
        var t when t == typeof(byte[]) => "x''",
        var t when t == typeof(decimal) => "'0.0'",
        var t when t == typeof(DateTime) => "'2000-01-01 00:00:00'",
        _ => p.GetColumnType() == "TEXT" ? "''" : "0"
    };
}
