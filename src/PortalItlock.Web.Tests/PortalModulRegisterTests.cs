using PortalItlock.Web.Models;

namespace PortalItlock.Web.Tests;

// Forsiden ble bygget om fra tre rolleseksjoner ("For montører", "For admin",
// "For prosjektledere") til én felles modulliste med kategorier. Kravet var at
// INGEN skal miste tilgang til noe de hadde fra før: en montør skal se nøyaktig
// det samme som før, en prosjektleder det samme, og admin alt.
//
// Disse testene holder det kravet på plass. Den gamle rollelista (Roller) ligger
// fortsatt i registeret som fasit og for bakoverkompatible "?rolle="-lenker;
// hvis noen senere fjerner en modul fra kategoriene uten å fjerne den fra den
// gamle lista, faller testen her.
public class PortalModulRegisterTests
{
    // Nøyaktig samme rolle-til-seksjon-oppslag som den gamle venstremenyen
    // brukte før ombyggingen (se NavMenu/TopBar før 2026-10-12).
    private static readonly Dictionary<BrukerRolle, string[]> GammelMenyPerRolle = new()
    {
        [BrukerRolle.Montor] = ["montorer"],
        [BrukerRolle.Prosjektleder] = ["montorer", "prosjektledere"],
        [BrukerRolle.Admin] = ["montorer", "prosjektledere", "admin"]
    };

    private static HashSet<string> GamleModulerFor(BrukerRolle rolle) =>
        PortalModulRegister.Roller
            .Where(r => GammelMenyPerRolle[rolle].Contains(r.Nokkel))
            .SelectMany(r => r.Grupper)
            .SelectMany(g => g.Lenker)
            .SelectMany(BladeneI)
            .Select(l => l.Href)
            .ToHashSet();

    private static IEnumerable<Lenke> BladeneI(Lenke lenke) =>
        lenke.Undermoduler is { Count: > 0 } under ? under : [lenke];

    // Moduler en rolle BEVISST har fått i tillegg etter ombyggingen. Alt annet
    // som dukker opp får testen under til å feile, slik at ingen får utvidet
    // tilgang ved et uhell.
    //
    // Montørene fikk lesetilgang til disse 2026-10-13 på uttrykkelig ønske:
    // hele Teknisk skal de kunne se, og Finn dørpakke likeså. Hva de
    // får GJØRE der styres av ModulRettigheter (se ModulRettigheterTests).
    // Godkjenninger er IKKE med - den skal de ikke se.
    private static readonly Dictionary<BrukerRolle, string[]> BevisstLagtTil = new()
    {
        // Serviceavtaler (2026-11-19): montører ser, redigerer og oppretter avtaler.
        [BrukerRolle.Montor] = ["finn-dorpakke", "systemregister", "service"],
        // Prosjektøkonomi (2026-10-20): ny modul for prosjektleder og admin.
        // StepLock-kalkulator: viser nettopriser, derfor ikke for montører.
        // Ressursplan (2026-11-17): timer per uke, bare prosjektleder og admin.
        [BrukerRolle.Prosjektleder] = ["prosjektokonomi", "steplock-kalkulator", "ressursplan"],
        [BrukerRolle.Admin] = ["prosjektokonomi", "steplock-kalkulator", "ressursplan", "prinsippskisser"]
    };

    // Moduler som bevisst er tatt HELT ut av portalen. Sidene lever videre på
    // sine adresser, men ligger ikke i menyen lenger.
    // Merk at "fravar" IKKE staar her: den ble bare fjernet som duplikat under
    // Brukere og kunder, og ligger fortsatt under Prosjekt, service og tilbud.
    // Tickets (2026-11-17) er slått av med Funksjonsbrytere.Tickets.
    // Flyttet til Administrasjon (bare admin). Sidene virker fortsatt for de andre.
    // Finn dørpakke: 2026-12-18.
    private static readonly string[] FlyttetTilAdministrasjon = ["finn-dorpakke"];

    private static readonly string[] BevisstFjernet = ["nyheter", "notater", "hjemmesidetekster", "min-dag", "min-bil", "tickets", "ticket-kategorier"];

    [Theory]
    [InlineData(BrukerRolle.Montor)]
    [InlineData(BrukerRolle.Prosjektleder)]
    [InlineData(BrukerRolle.Admin)]
    public void NyeKategorier_GirSammeModulerSomFor_UtenomDeBevisstEndrede(BrukerRolle rolle)
    {
        var gamle = GamleModulerFor(rolle);
        var nye = PortalModulRegister.BladLenkerFor(rolle, new HashSet<string> { TilleggsModuler.Ce, TilleggsModuler.Timer, TilleggsModuler.Okonomi }).Select(l => l.Href).ToHashSet();

        var mistet = gamle.Except(nye).Except(BevisstFjernet).Except(rolle == BrukerRolle.Admin ? [] : FlyttetTilAdministrasjon).OrderBy(h => h).ToList();
        var nyeEkstra = nye.Except(gamle).Except(BevisstLagtTil[rolle]).OrderBy(h => h).ToList();

        Assert.True(mistet.Count == 0, $"{rolle} mistet tilgang til: {string.Join(", ", mistet)}");
        Assert.True(nyeEkstra.Count == 0, $"{rolle} fikk nye moduler den ikke hadde før: {string.Join(", ", nyeEkstra)}");
    }

    [Fact]
    public void Montor_SerIkkeModulerSomKreverProsjektlederEllerAdmin()
    {
        var montor = PortalModulRegister.BladLenkerFor(BrukerRolle.Montor).Select(l => l.Href).ToHashSet();

        // Moduler montører ikke skal se i det hele tatt.
        foreach (var sperret in new[] { "tickets", "kunder", "foresporsler", "tilbud-service", "timegodkjenning", "brukere", "komponenter" })
        {
            Assert.DoesNotContain(sperret, montor);
        }
    }

    [Fact]
    public void Administrasjon_ErKunForAdmin()
    {
        var adminKategori = PortalModulRegister.Kategorier.Single(k => k.Nokkel == "administrasjon");

        foreach (var lenke in adminKategori.Grupper.SelectMany(g => g.Lenker))
        {
            Assert.Equal(ModulTilgang.KunAdmin, lenke.Tilgang);
        }

        Assert.DoesNotContain(PortalModulRegister.KategorierFor(BrukerRolle.Montor), k => k.Nokkel == "administrasjon");
        Assert.DoesNotContain(PortalModulRegister.KategorierFor(BrukerRolle.Prosjektleder), k => k.Nokkel == "administrasjon");
        Assert.Contains(PortalModulRegister.KategorierFor(BrukerRolle.Admin), k => k.Nokkel == "administrasjon");
    }

    // Moduler merket KunIMeny skal fortsatt ligge i venstremenyen - de er bare
    // tatt ut av kategorikortene på forsiden. Blir de borte fra menyen også,
    // har noen mistet en modul uten å mene det.
    [Theory]
    [InlineData(BrukerRolle.Montor)]
    [InlineData(BrukerRolle.Prosjektleder)]
    [InlineData(BrukerRolle.Admin)]
    public void KunIMenyModuler_LiggerIMenyenMenIkkePaKategorikortene(BrukerRolle rolle)
    {
        var kunIMeny = PortalModulRegister.Kategorier
            .SelectMany(k => k.Grupper)
            .SelectMany(g => g.Lenker)
            .Where(l => l.KunIMeny && l.Tilgang.HasFlag(TilgangFor(rolle)))
            .Select(l => l.Href)
            .ToList();

        Assert.NotEmpty(kunIMeny);

        // Med alle tilleggsmoduler på, siden f.eks. Lager bare vises når
        // organisasjonen har kjøpt modulen.
        var alleTillegg = TilleggsModuler.Alle.Select(m => m.Nokkel).ToHashSet();
        var meny = PortalModulRegister.ModulerFor(rolle, alleTillegg).Select(l => l.Href).ToHashSet();
        var kort = PortalModulRegister.KategorierFor(rolle)
            .SelectMany(k => k.Grupper)
            .SelectMany(g => g.Lenker)
            .Select(l => l.Href)
            .ToHashSet();

        foreach (var href in kunIMeny)
        {
            Assert.Contains(href, meny);
            Assert.DoesNotContain(href, kort);
        }
    }

    private static ModulTilgang TilgangFor(BrukerRolle rolle) => rolle switch
    {
        BrukerRolle.Admin => ModulTilgang.Admin,
        BrukerRolle.Prosjektleder => ModulTilgang.Prosjektleder,
        _ => ModulTilgang.Montor
    };

    [Fact]
    public void IngenKategorilenke_PekerPaEnHubUtenUndermoduler()
    {
        // Hub-nøkler ("oppsettmodul") har ingen egen side - de skal alltid ha
        // undermoduler, ellers blir kortet en blindvei.
        foreach (var lenke in PortalModulRegister.Kategorier.SelectMany(k => k.Grupper).SelectMany(g => g.Lenker))
        {
            if (lenke.Href.EndsWith("modul", StringComparison.Ordinal))
            {
                Assert.True(lenke.Undermoduler is { Count: > 0 }, $"{lenke.Tittel} er en hub uten undermoduler.");
            }
        }
    }

    // Timer og fravær er en tilleggsmodul: uten den skal sidene ikke vises.
    [Theory]
    [InlineData(BrukerRolle.Montor)]
    [InlineData(BrukerRolle.Prosjektleder)]
    [InlineData(BrukerRolle.Admin)]
    public void UtenTimerModul_VisesIkkeTimerFravarOgKalender(BrukerRolle rolle)
    {
        var uten = PortalModulRegister.BladLenkerFor(rolle, new HashSet<string>()).Select(l => l.Href).ToHashSet();
        var med = PortalModulRegister.BladLenkerFor(rolle, new HashSet<string> { TilleggsModuler.Timer }).Select(l => l.Href).ToHashSet();

        Assert.DoesNotContain("timeregistrering", uten);
        Assert.DoesNotContain("fravar", uten);
        Assert.DoesNotContain("kalender", uten);
        Assert.Contains("fravar", med);
    }
}
