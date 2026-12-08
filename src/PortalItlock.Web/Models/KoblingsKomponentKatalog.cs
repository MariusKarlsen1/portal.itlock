namespace PortalItlock.Web.Models;

// Én innebygd komponenttype i komponentpaletten til koblingsskjema-editoren.
// Nokkel lagres på KoblingsSymbol.KomponentNokkel, og Ikon peker på et ikon i
// det delte Icon-biblioteket (alle har prefiks "komp-").
//
// Bilde peker på en produktlik SVG-tegning i wwwroot/img/kobling. Bredde er
// startbredden i prosent av lerretet og Forhold er høyde/bredde på tegningen,
// slik at den legges inn uten å bli strukket.
// Porter: faste koblingspunkter (PorterJson) komponenten får når den legges inn,
// f.eks. én per skrue på en klemmerekke. UtenNavn: legges inn uten navn på tegningen.
public sealed record KoblingsKomponent(string Nokkel, string Navn, string Ikon, string? Bilde = null, double Bredde = 8, double Forhold = 1, string? Porter = null, bool UtenNavn = false);

public sealed record KoblingsKomponentGruppe(string Tittel, List<KoblingsKomponent> Komponenter);

// Én kabeltype i "Kabling"-tegnforklaringen nederst i paletten. Farge og
// Stiplet speiler standardverdiene streken får når montøren velger typen,
// slik at forklaringen alltid viser det som faktisk tegnes.
public sealed record KoblingsKabelType(string Navn, string Farge, bool Stiplet);

// Fast katalog over komponentene montørene bygger koblingsskjema av. Ligger i
// kode (ikke database) fordi det er en felles, bransjebestemt liste som skal
// være lik for alle organisasjoner - i motsetning til KoblingsSymbolBibliotek,
// som er bilder den enkelte organisasjonen selv laster opp.
public static class KoblingsKomponentKatalog
{
    public static readonly List<KoblingsKomponent> Elektronikk =
    [
        new("adk-sentral", "ADK-sentral", "komp-adk-sentral"),
        new("dorkort", "Dørkort", "komp-dorkort"),
        new("psu", "PSU", "komp-psu"),
        new("switch", "Switch", "komp-switch"),
        new("kac", "KAC", "komp-kac"),
        new("rele", "Relé", "komp-rele"),
        new("kortleser-inn", "Kortleser inn", "komp-kortleser-inn"),
        new("kortleser-ut", "Kortleser ut", "komp-kortleser-ut"),
        new("apneknapp", "Åpneknapp", "komp-apneknapp"),
        new("albuebryter", "Albuebryter", "komp-albuebryter"),
        new("bevegelsessensor", "Bevegelsessensor", "komp-bevegelsessensor"),
        new("flatscan", "Flatscan", "komp-flatscan"),
        new("dorpumpe", "Dørpumpe", "komp-dorpumpe"),
        new("dorautomatikk", "Dørautomatikk", "komp-dorautomatikk"),
        new("magnetkontakt", "Magnetkontakt", "komp-magnetkontakt"),
        new("el-sluttstykke", "El. sluttstykke", "komp-el-sluttstykke"),
        new("dorkontakt", "Dørkontakt", "komp-dorkontakt"),
    ];

    // Egne, produktlike tegninger av sentraler og dørmoduler med klemmenavn.
    public static readonly List<KoblingsKomponent> Sentraler =
    [
        Tegning("salto-cu4200", "SALTO CU4200", 22, 300, 240),
        Tegning("arx-dac500", "ARX DAC 500", 12, 160, 280),
        Tegning("arx-dac630", "ARX DAC630", 13, 180, 300),
        Tegning("iloq-n50x", "iLOQ N50x dørmodul", 17, 240, 200),
        Tegning("paxton-net2plus", "Paxton Net2 plus", 20, 280, 220),
        Tegning("paxton10-sdc", "Paxton10 dørkontroller", 17, 240, 180),
        Tegning("rco-rcard-m5", "RCO R-CARD M5", 19, 260, 190),
        Tegning("koblingsboks", "Koblingsboks 40", 14, 200, 260),
        Tegning("stromforsyning", "Strømforsyning", 9, 120, 100),
        Tegning("rele", "Relé", 9, 120, 80),
    ];

    // Utstyr ved døra, tegnet slik det ser ut.
    public static readonly List<KoblingsKomponent> VedDora =
    [
        Tegning("kortleser-tastatur", "Kortleser m/tastatur", 6, 90, 150),
        Tegning("kortleser", "Kortleser", 5, 70, 120),
        Tegning("nokkelbryter", "Nøkkelbryter", 6, 90, 90),
        Tegning("albuebryter", "Albuebryter", 5.5, 80, 110),
        Tegning("nodapner", "Nødåpner (grønn)", 7, 110, 110),
        Tegning("magnetkontakt", "Magnetkontakt", 4.5, 70, 108),
        Tegning("el-sluttstykke", "El-sluttstykke", 5, 80, 140),
        Tegning("motorlas", "Motorlås", 4.5, 60, 180),
        Tegning("magnetlas", "Magnetlås", 13, 184, 70),
        Tegning("holdemagnet", "Holdemagnet", 7, 96, 78),
        Tegning("dorlukker", "Dørlukker", 11, 150, 80),
        Tegning("dorautomatikk", "Dørautomatikk", 14, 194, 82),
    ];

    // Komponentene paletten viser: illustrasjoner (PNG med gjennomsiktig
    // bakgrunn) i wwwroot/img/kobling/egne.
    public static readonly List<KoblingsKomponent> LaserOgSluttstykker =
    [
        Illustrasjon("sluttstykke-kompakt", "El-sluttstykke kompakt", 4.5, 103, 232),
        Illustrasjon("sluttstykke", "El-sluttstykke", 5, 107, 289),
        Illustrasjon("sluttstykke-dobbel", "El-sluttstykke dobbel", 4.5, 98, 330),
        Illustrasjon("sluttstykke-kraftig", "El-sluttstykke kraftig", 5.5, 135, 372),
        Illustrasjon("sluttstykke-led", "El-sluttstykke med LED", 5, 631, 1081),
        Illustrasjon("motorlas-kabel-hvit", "Motorlås med kabel", 8, 198, 338),
        Illustrasjon("motorlas-kabel-sort", "Motorlås med kabel, sort", 8, 209, 337),
        Illustrasjon("motorlas-kasse", "Motorlås (låskasse)", 12, 574, 264),
        Illustrasjon("krokfallas-vrider", "Krokfallås (vrider)", 7, 159, 335),
        Illustrasjon("krokfallas-sylinder", "Krokfallås (sylinder)", 7.5, 178, 340),
        Illustrasjon("step-st550", "STEP ST550 krokfallås (låskasse)", 13, 1735, 781),
        Illustrasjon("el-krokfallas-kabel", "El-krokfallås med kabel", 8, 733, 1099),
        Illustrasjon("magnetlas-anker", "Magnetlås med ankerplate", 14, 1740, 888),
    ];

    public static readonly List<KoblingsKomponent> LesereOgSentraler =
    [
        Illustrasjon("kodeleser-stal", "Kodeleser (stål)", 6, 269, 638),
        Illustrasjon("kodeleser-sort", "Kodeleser (sort)", 6, 270, 639),
        Illustrasjon("dorsentral-boks", "Dørsentral i boks", 22, 758, 676),
        Illustrasjon("salto-cu42e0", "SALTO CU42E0", 20, 458, 600),
        Illustrasjon("salto-kodeleser", "SALTO kodeleser", 7, 293, 316),
        Illustrasjon("iloq-kodeleser", "iLOQ kodeleser", 6, 377, 677),
        Illustrasjon("iloq-leser-slank", "iLOQ leser (slank)", 4, 130, 298),
        Illustrasjon("steplock-osdp", "StepLock OSDP dørkontroller", 20, 1075, 1108),
        Illustrasjon("arx-dorsentral", "ARX dørsentral", 22, 1149, 1013),
        Illustrasjon("arx-dorsentral-addon", "ARX dørsentral med tilleggskort", 22, 1102, 1101),
        Illustrasjon("arx-dorsentral-enkel", "ARX dørsentral uten tilleggskort", 22, 1104, 1104),
        Illustrasjon("arx-sentral-sort", "ARX sentral (sort kapsling)", 11, 477, 1108),
    ];

    public static readonly List<KoblingsKomponent> UtstyrVedDora =
    [
        Illustrasjon("apneknapp", "Åpneknapp", 4.5, 142, 315),
        Illustrasjon("beroringsfri", "Berøringsfri åpneknapp", 3, 93, 321),
        Illustrasjon("radar", "Radar / bevegelsessensor", 9, 279, 166),
        Illustrasjon("nodapner", "Nødåpner", 7, 237, 260),
        Illustrasjon("magnetkontakt", "Magnetkontakt", 10, 473, 110),
        Illustrasjon("lasevakt-mikrobryter", "Låsevakt med mikrobryter (NO/NC/C)", 6, 682, 973),
        Illustrasjon("dorautomatikk", "Dørautomatikk", 14, 429, 194),
        Illustrasjon("dormakaba-es200", "dormakaba ES200 styring (skyvedør)", 30, 2000, 685),
        Illustrasjon("assaabloy-skyvedor", "ASSA ABLOY skyvedørsautomatikk med sensorer", 34, 2000, 650),
        Illustrasjon("exit-knapp", "Exit-knapp", 6, 185, 190),
        Illustrasjon("nokkelbryter-vippe", "Nøkkelbryter (vippe)", 6, 178, 197),
        Illustrasjon("nokkelbryter-sylinder", "Nøkkelbryter (sylinder)", 6, 198, 202),
        Illustrasjon("magnetlas", "Magnetlås", 13, 384, 227),
    ];

    // Strømforsyning og relé (2026-11-19).
    public static readonly List<KoblingsKomponent> StromOgRele =
    [
        Illustrasjon("stromforsyning-24v", "Strømforsyning 24V", 12, 524, 589),
        Illustrasjon("adapter-12v", "Adapter 12V", 6, 336, 584),
        Illustrasjon("relekort", "Relékort", 9, 524, 436),
        // Relémodul med LED: koblingspunkt på hver skrue (øverst -, NO, +; nederst NC, C, NO).
        Illustrasjon("relemodul", "Relémodul (NO/NC/C)", 5, 538, 965) with { Porter = "[[0.375,0.202],[0.615,0.202],[0.857,0.202],[0.372,0.798],[0.611,0.798],[0.846,0.798]]" },
        // Ekte bilde (nytt filnavn, så nettleseren ikke viser den gamle tegningen fra hurtigminnet).
        Illustrasjon("arx-power-x008", "ARX Power X008 med batterier", 26, 1095, 919) with { Bilde = "/img/kobling/egne/arx-power-x008-foto.png" },
    ];

    // Klemmerekker som legges oppå komponentene; hver skrue er et koblingspunkt.
    public static readonly List<KoblingsKomponent> Klemmerekker = [.. new[] { 2, 3, 4, 6, 8 }.Select(Klemme)];

    private static KoblingsKomponent Klemme(int poler)
    {
        var porter = "[" + string.Join(",", Enumerable.Range(0, poler).Select(i =>
            $"[0.5,{((2 + i * 40 + 20) / (poler * 40.0 + 4)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}]")) + "]";
        return new($"k-klemme-{poler}", $"Klemmerekke {poler}-polet", "box", $"/img/kobling/klemme-{poler}.svg",
            1.6, (poler * 40.0 + 4) / 44, porter, UtenNavn: true);
    }

    public static readonly List<KoblingsKomponentGruppe> Grupper =
    [
        new("Låser og sluttstykker", LaserOgSluttstykker),
        new("Lesere og sentraler", LesereOgSentraler),
        new("Ved døra", UtstyrVedDora),
        new("Strøm og relé", StromOgRele),
        new("Klemmerekker", Klemmerekker),
    ];

    // Eldre komponenter vises ikke lenger i paletten, men koblingsskjemaer som
    // allerede bruker dem skal fortsatt tegnes riktig.
    private static readonly List<KoblingsKomponent> Utgatte = [.. Sentraler, .. VedDora, .. Elektronikk];

    private static KoblingsKomponent Illustrasjon(string nokkel, string navn, double bredde, double w, double h) =>
        new($"b-{nokkel}", navn, "box", $"/img/kobling/egne/{nokkel}.png", bredde, h / w);

    private static KoblingsKomponent Tegning(string nokkel, string navn, double bredde, double w, double h) =>
        new($"p-{nokkel}", navn, "box", $"/img/kobling/{nokkel}.svg", bredde, h / w);

    public static readonly List<KoblingsKabelType> Kabling =
    [
        new("Nettverk (Cat6)", "#2f6f8f", false),
        new("Strøm 230V", "#b23b3b", false),
        new("Strøm 12/24V", "#c98a2e", false),
        new("Signal/data", "#835e41", false),
        new("Buss (OSDP/RS485)", "#5d7a4a", true),
        new("Trekkerør/reserve", "#6b6863", true),
    ];

    public static KoblingsKomponent? Finn(string? nokkel) =>
        nokkel is null ? null : Grupper.SelectMany(g => g.Komponenter).Concat(Utgatte).FirstOrDefault(k => k.Nokkel == nokkel);
}
