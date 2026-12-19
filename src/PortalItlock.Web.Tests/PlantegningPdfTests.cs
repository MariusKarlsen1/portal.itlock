using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// «Finn dører» leser fra PDF-en som lagres når plantegningen lastes opp.
public class PlantegningPdfTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ApplicationDbContext _db;
    private readonly Prosjekt _prosjekt = new() { Navn = "Testbygget" };

    public PlantegningPdfTests()
    {
        _conn.Open();
        _db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.Prosjekter.Add(_prosjekt);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }

    [Fact]
    public async Task PdfLagresFolgerNyesteRevisjonOgSlettesMedTegningen()
    {
        byte[] png = [1, 2, 3], pdf1 = [37, 80, 68, 70, 1], pdf2 = [37, 80, 68, 70, 2];
        var lagret = await PlantegningOpplasting.LagreAsync(_db, _prosjekt.Id, "Plan 1. etasje", null, "plan.pdf", "image/png", png, pdf1);
        var id = lagret.Plantegning.Id;
        Assert.Equal(pdf1, (await _db.PlantegningPdfer.SingleAsync(p => p.PlantegningId == id)).Data);

        // Samme navn = ny revisjon, og PDF-en byttes ut.
        await PlantegningOpplasting.LagreAsync(_db, _prosjekt.Id, "Plan 1. etasje", null, "plan.pdf", "image/png", png, pdf2);
        Assert.Equal(pdf2, (await _db.PlantegningPdfer.AsNoTracking().SingleAsync(p => p.PlantegningId == id)).Data);

        // Ny revisjon som bilde: ingen PDF å lese dørene fra.
        await PlantegningOpplasting.NyRevisjonAsync(_db, lagret.Plantegning, "plan.png", "image/png", png);
        Assert.False(await _db.PlantegningPdfer.AnyAsync());

        await PlantegningOpplasting.LagrePdfAsync(_db, id, pdf1);
        _db.Plantegninger.Remove(lagret.Plantegning);
        await _db.SaveChangesAsync();
        Assert.False(await _db.PlantegningPdfer.AnyAsync());
    }
}
