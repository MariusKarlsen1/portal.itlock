using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class OrganisasjonBackupTests : IDisposable
{
    private readonly string _mappe = Path.Combine(Path.GetTempPath(), "backuptest-" + Guid.NewGuid().ToString("N"));
    private readonly PlatformDbContext _db;
    private readonly OrganisasjonBackupService _svc;
    private readonly Tenant _tenant;

    private sealed class IngenHttp : IHttpClientFactory { public HttpClient CreateClient(string name) => new(); }

    public OrganisasjonBackupTests()
    {
        Directory.CreateDirectory(_mappe);
        var cs = $"Data Source={Path.Combine(_mappe, "org.db")}";
        Sql(cs, "CREATE TABLE T (Id INTEGER PRIMARY KEY, Navn TEXT); INSERT INTO T (Navn) VALUES ('Testkunde AS');");
        _db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSqlite($"Data Source={Path.Combine(_mappe, "platform.db")}").Options);
        _db.Database.EnsureCreated();
        _tenant = new Tenant { Navn = "Testkunde AS", ConnectionString = cs };
        _db.Tenants.Add(_tenant);
        _db.SaveChanges();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = cs,
            ["Backup:Mappe"] = Path.Combine(_mappe, "backups"),
            ["Backup:Nokkel"] = Convert.ToBase64String(new byte[32])
        }).Build();
        _svc = new OrganisasjonBackupService(_db, config, new IngenHttp(), NullLogger<OrganisasjonBackupService>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_mappe, true); } catch (IOException) { }
    }

    private static void Sql(string cs, string sql)
    {
        using var con = new SqliteConnection(cs);
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private string[] Filer() => Directory.GetFiles(Path.Combine(_mappe, "backups"), "*.fkb", SearchOption.AllDirectories);
    private string Full(string sti) => Path.Combine(_mappe, "backups", sti.Replace('/', Path.DirectorySeparatorChar));

    private TenantBackup Gammel(BackupType type, int dagerSiden, string? sti = null, int? tenantId = -1)
    {
        sti ??= $"gammel/{type}-{dagerSiden}.fkb";
        Directory.CreateDirectory(Path.GetDirectoryName(Full(sti))!);
        File.WriteAllText(Full(sti), "x");
        var b = new TenantBackup { TenantId = tenantId == -1 ? _tenant.Id : tenantId, Type = type, Tidspunkt = DateTime.Now.AddDays(-dagerSiden), Sti = sti, Storrelse = 1 };
        _db.TenantBackuper.Add(b);
        _db.SaveChanges();
        return b;
    }

    [Fact]
    public async Task UendretDatabase_BrukerSammeFil_EndretFaarNy()
    {
        var a = await _svc.TaAsync(_tenant, BackupType.Daglig);
        await Task.Delay(1100);
        var b = await _svc.TaAsync(_tenant, BackupType.Daglig);
        Assert.Null(a.Feil);
        Assert.Null(b.Feil);
        Assert.Equal(a.Sti, b.Sti);
        Assert.Single(Filer());

        Sql(_tenant.ConnectionString, "INSERT INTO T (Navn) VALUES ('Ola Nordmann');");
        var c = await _svc.TaAsync(_tenant, BackupType.Daglig);
        Assert.NotEqual(a.Sti, c.Sti);
        Assert.Equal(2, Filer().Length);

        // Kopien som deler fil, kan hentes ut som før.
        var hentet = await _svc.HentDatabaseAsync(b);
        using var con = new SqliteConnection($"Data Source={hentet};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT group_concat(Navn) FROM T";
        Assert.Equal("Testkunde AS", cmd.ExecuteScalar());
        con.Close();
        Directory.Delete(Path.GetDirectoryName(hentet)!, true);
    }

    [Fact]
    public async Task SkadetFil_BrukesIkkeOmIgjen()
    {
        var a = await _svc.TaAsync(_tenant, BackupType.Daglig);
        File.WriteAllText(Full(a.Sti), "skadet");
        await Task.Delay(1100);
        var b = await _svc.TaAsync(_tenant, BackupType.Daglig);
        Assert.Null(b.Feil);
        Assert.NotEqual(a.Sti, b.Sti);
    }

    [Fact]
    public async Task Rydder_TilSyvFireTre_OgLarManuelleStaa()
    {
        for (var i = 1; i <= 14; i++) Gammel(BackupType.Daglig, i);
        for (var i = 1; i <= 8; i++) Gammel(BackupType.Ukentlig, i * 7);
        for (var i = 1; i <= 12; i++) Gammel(BackupType.Manedlig, i * 30);
        var manuell = Gammel(BackupType.Manuell, 20);

        await _svc.TaAsync(_tenant, BackupType.Daglig);

        var igjen = await _db.TenantBackuper.AsNoTracking().ToListAsync();
        Assert.Equal(7, igjen.Count(b => b.Type == BackupType.Daglig));
        Assert.Equal(4, igjen.Count(b => b.Type == BackupType.Ukentlig));
        Assert.Equal(3, igjen.Count(b => b.Type == BackupType.Manedlig));
        Assert.True(File.Exists(Full(manuell.Sti)));
        Assert.Equal(15, Filer().Length);
        // De nyeste er beholdt.
        Assert.True(igjen.Where(b => b.Type == BackupType.Manedlig).All(b => b.Tidspunkt > DateTime.Now.AddDays(-91)));
    }

    [Fact]
    public async Task DeltFil_SlettesForstMedSisteKopi()
    {
        Gammel(BackupType.Daglig, 100, "delt/fil.fkb");
        Gammel(BackupType.Manedlig, 10, "delt/fil.fkb");
        for (var i = 1; i <= 7; i++) Gammel(BackupType.Daglig, i);
        await _svc.TaAsync(_tenant, BackupType.Daglig);
        Assert.Equal(1, await _db.TenantBackuper.CountAsync(b => b.Sti == "delt/fil.fkb"));
        Assert.True(File.Exists(Full("delt/fil.fkb")));
    }

    [Fact]
    public async Task SlettetOrganisasjon_KopierFjernesEtter90Dager()
    {
        var gammel = Gammel(BackupType.Daglig, 91, "slettet/a.fkb", null);
        var ny = Gammel(BackupType.Daglig, 80, "slettet/b.fkb", null);
        var annen = Gammel(BackupType.Daglig, 200);
        await _svc.RyddSlettedeOrganisasjonerAsync();
        Assert.False(File.Exists(Full(gammel.Sti)));
        Assert.True(File.Exists(Full(ny.Sti)));
        Assert.True(File.Exists(Full(annen.Sti)));
    }
}
