using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

public class EtikettPdfTests
{
    public static IEnumerable<object[]> Formater => EtikettPdfService.Formater.Select(f => new object[] { f.Kode });

    // Lange nummer og navn, pris og manglende nummer skal få plass på alle størrelsene.
    [Theory]
    [MemberData(nameof(Formater))]
    public async Task Etiketten_faar_plass_i_alle_storrelser(string format)
    {
        await using var tilkobling = new SqliteConnection("Data Source=:memory:");
        await tilkobling.OpenAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(tilkobling).Options);
        await db.Database.EnsureCreatedAsync();
        db.Components.AddRange(
            new Component { Id = 9001, Navn = "Step Vriderpinne 80 Mm", Produktkode = "ST1088-80", Gtin = "7350030249317", PrisVeiledende = 129 },
            new Component { Id = 9002, Navn = "Et veldig langt varenavn på en låskasse med mange detaljer og utførelser", Produktkode = "EN-VELDIG-LANG-VAREKODE-1234567890", Leverandor = "Leverandøren AS", PrisVeiledende = 12999 },
            new Component { Id = 9003, Navn = "Uten varenummer" });
        await db.SaveChangesAsync();
        var tjeneste = new EtikettPdfService(db);

        Assert.Null(await tjeneste.GenerateAsync([1234567], new EtikettPdfService.Valg()));
        var enkel = await tjeneste.GenerateAsync([9001, 9002, 9003], new EtikettPdfService.Valg { Format = format });
        var alt = await tjeneste.GenerateAsync([9001, 9002, 9003], new EtikettPdfService.Valg { Format = format, Leverandor = true, PrisInklMva = true, PrisEksMva = true });
        var sider = EtikettPdfService.Formater.First(f => f.Kode == format).ErRull ? 3 : 1;
        foreach (var pdf in new[] { enkel, alt })
        {
            Assert.NotNull(pdf);
            Assert.Equal(sider, System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page\b").Count);
        }
        if (Environment.GetEnvironmentVariable("ETIKETT_UT") is { Length: > 0 } mappe)
        {
            await File.WriteAllBytesAsync(Path.Combine(mappe, $"etikett-{format}.pdf"), enkel!);
            await File.WriteAllBytesAsync(Path.Combine(mappe, $"etikett-{format}-alt.pdf"), alt!);
        }
    }
}
