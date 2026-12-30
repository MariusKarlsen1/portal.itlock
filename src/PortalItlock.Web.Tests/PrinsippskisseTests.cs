using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Tests;

// Reglene for prinsippskissen: komponenttypene på døra bestemmer hva som tegnes.
public class PrinsippskisseTests
{
    private static Dor Dor(bool toFloyet, params string[] typer) => new()
    {
        Dornummer = "D1", ToFloyet = toFloyet,
        Komponenter = [.. typer.Select((t, i) => Beslag(t, i + 1))]
    };

    private static DorKomponent Beslag(string? type, int id, string vare = "Vare", int antall = 1) => new()
    {
        ComponentId = id, Antall = antall,
        Component = new Component { Id = id, Navn = vare, Type = type is null ? null : new ComponentType { Navn = type } }
    };

    private static (PrinsippskisseTegning T, List<string> M) Fra(Dor d, PrinsippskisseValg? v = null) => PrinsippskisseRegler.FraDor(d, v ?? new());

    [Fact]
    public void Komponenttypene_blir_deler_og_opsjoner_er_ikke_med()
    {
        var d = Dor(false, "Låskasse 1", "Sluttstykke 1", "Dørvrider", "Kortleser inn", "Impulsbryter utv.");
        d.Komponenter[3].ErOpsjon = true;
        var (t, m) = Fra(d);
        Assert.Equal(["impu", "laas1", "slutt1", "vrider"], t.Deler.Order());
        Assert.Empty(m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solenoidlaas_gir_karmoverforing_paa_aktiv_floy_og_vanlig_sluttstykke(bool to)
    {
        var (t, m) = Fra(Dor(to, "Solenoidlås", "Elektrisk sluttstykke"));
        Assert.True(t.ErSolenoid);
        Assert.Contains("karm", t.Deler);
        Assert.Contains("slutt1", t.Deler);
        Assert.DoesNotContain("esl", t.Deler);
        Assert.DoesNotContain("karmp", t.Deler);
        Assert.Contains(m, x => x.Contains("ligger ikke blant beslagene"));
    }

    [Fact]
    public void Solenoidlaas_uten_sluttstykke_paa_doora_faar_sluttstykke_1_tegnet()
    {
        var (t, m) = Fra(Dor(false, "Solenoidlås", "Karmoverføring 1 aktiv fløy"));
        Assert.Contains("slutt1", t.Deler);
        Assert.Contains("sluttstykke 1", Assert.Single(m));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Elektrisk_sluttstykke_gir_karmoverforing_bare_paa_tofloyet(bool to, bool karm)
    {
        var (t, _) = Fra(Dor(to, "Låskasse 1", "Elektrisk sluttstykke"));
        Assert.Contains("esl", t.Deler);
        Assert.Equal(karm, t.Deler.Contains("karmp"));
    }

    [Fact]
    public void Motorlaas_blir_laaskasse_2_naar_doora_har_laaskasse_1()
    {
        var (t, _) = Fra(Dor(false, "Låskasse 1", "Motorlås"));
        Assert.False(t.ErElektrisk("laas1"));
        Assert.True(t.ErElektrisk("laas2"));
        Assert.Equal("mot", Fra(Dor(false, "Motorlås")).T.Laas["laas1"]);
    }

    [Fact]
    public void Haandtak_gaar_foran_dorvrider()
    {
        var (t, m) = Fra(Dor(false, "Låskasse 1", "Håndtak", "Dørvrider"));
        Assert.Contains("handtak", t.Deler);
        Assert.DoesNotContain("vrider", t.Deler);
        Assert.Single(m);
    }

    [Fact]
    public void Automatikk_paa_hengselside_faar_glideskinne_og_to_stykk_dekker_begge_floyer()
    {
        var d = Dor(true, "Panikkbeslag/Skåte", "Sikkerhetssensor");
        d.Komponenter.Add(Beslag("Dørautomatikk", 9, antall: 2));
        d.Komponenter[2].Plassering = DorKomponentPlassering.Hengselside;
        d.Komponenter[1].Plassering = DorKomponentPlassering.Karmside;
        var (t, _) = Fra(d);
        Assert.Equal("HS", t.Automatikkside);
        Assert.Contains("autop", t.Deler);
        Assert.Contains("senk", t.Deler);
        Assert.Equal("KS", Fra(d, new() { Automatikkside = "KS" }).T.Automatikkside);
        d.ToFloyet = false;
        Assert.DoesNotContain("autop", Fra(d).T.Deler);
    }

    [Fact]
    public void Varenavnet_brukes_naar_komponenttypen_ikke_sier_at_laasen_er_elektrisk()
    {
        var d = Dor(false);
        d.Komponenter = [Beslag("Låskasse 1", 1, "Abloy EL560 solenoidlås"), Beslag("Låskasse 2", 2, "Motorlås EL520")];
        var (t, _) = Fra(d);
        Assert.True(t.ErSolenoid);
        Assert.Equal("mot", t.Laas["laas2"]);
        Assert.False(Fra(d, new() { Laas = { ["laas1"] = "mek" } }).T.ErElektrisk("laas1"));
    }

    [Fact]
    public void Tilbehor_hoppes_over_og_ukjente_typer_meldes()
    {
        var (t, m) = Fra(Dor(false, "Dørstopper", "Kabel", "Diverse 1", "Panikkbeslag utstyr", "Dørlukker arm/skinne", "Nkl.bryter sylinder", "Kelmsikring karmoverføring", "Sylinderskruer", "Turbolås"));
        Assert.Empty(t.Deler);
        Assert.Contains("Turbolås", Assert.Single(m));
        Assert.DoesNotContain("Kabel", m[0]);
    }

    [Theory]
    [InlineData("H", null, "H", "ut")]
    [InlineData("V", null, "V", "ut")]
    [InlineData("Høyre", null, "H", "ut")]
    [InlineData("H", "inn", "V", "inn")] // H er sett fra siden døra slår mot
    [InlineData(null, "inn", "V", "inn")]
    public void Hengslene_folger_slagretningen(string? slag, string? slaar, string hengsler, string ventetSlaar)
    {
        var d = Dor(false);
        d.Slagretning = slag;
        var (t, _) = Fra(d, new() { Slaar = slaar });
        Assert.Equal((hengsler, ventetSlaar), (t.Hengsler, t.Slaar));
    }

    [Fact]
    public void Dorkoordinator_faar_dorlukker_paa_begge_floyer_og_dreielager_der_det_er_automatikk()
    {
        var (t, m) = Fra(Dor(true, "Dørkoordinator", "Dørlukker aktiv fløy", "Panikkbeslag/Skåte"));
        Assert.Contains("lukp", t.Deler);
        Assert.Single(m);

        (t, m) = Fra(Dor(true, "Dørkoordinator", "Dørlukker aktiv fløy", "Dørlukker passiv fløy", "Dørautomatikk", "Panikkbeslag/Skåte"));
        Assert.DoesNotContain("luk", t.Deler);
        Assert.Contains("lukp", t.Deler);
        Assert.Contains("dreielager", Assert.Single(m));

        PrinsippskisseRegler.Veksle(t, "auto", false);
        Assert.Contains("luk", t.Deler);
    }

    // Én automatikk sitter alltid på aktiv fløy. To gir én på hver, uansett om de er to varer eller antall 2.
    [Theory]
    [InlineData("Dørautomatikk", null, false)]
    [InlineData("Dørautomatikk passiv fløy", null, false)]
    [InlineData("Min type", "autop", false)]
    [InlineData("Dørautomatikk,Dørautomatikk HS", null, true)]
    [InlineData("Dørautomatikk aktiv fløy,Dørautomatikk passiv fløy", null, true)]
    public void Dorautomatikk_sitter_paa_aktiv_floy_og_to_dekker_begge(string typer, string? koblet, bool begge)
    {
        var d = Dor(true, typer.Split(','));
        d.Komponenter[0].Component!.Type!.SkisseDel = koblet;
        var t = Fra(d).T;
        Assert.Contains("auto", t.Deler);
        Assert.Equal(begge, t.Har("autop"));
        Assert.DoesNotContain(PrinsippskisseRegler.Koblinger, k => k.Kode == "autop");
    }

    [Fact]
    public void Utvendig_haandtak_kommer_i_tillegg_til_panikkbeslaget()
    {
        var (t, m) = Fra(Dor(false, "Panikkbeslag/Skåte", "Panikkbeslag utstyr 6"));
        Assert.Equal(["pan", "panu"], t.Deler.Order());
        Assert.Empty(m);
        Assert.Contains("eget håndtak", Assert.Single(Fra(Dor(false, "Panikkbeslag/Skåte", "Panikkbeslag utstyr 6", "Dørvrider")).M));

        // Også når typen er med i en regel, og når en regel gir håndtaket.
        var d = DorMedTyper(true, (101, "Panikkbeslag utstyr", "pana", 1), (106, "Panikkbeslag utstyr 6", null, 1));
        PrinsippskisseTegning Med(string del) => PrinsippskisseRegler.FraDor(d, new(), [new(del, new Dictionary<int, int> { [101] = 1, [106] = 1 })]).Tegning;
        Assert.Equal(["pan", "pana", "panu"], Med("pan-begge-opp").Deler.Order());
        Assert.Equal(["pana", "panu"], Med("panu").Deler.Order());
    }

    [Fact]
    public void Trykkpute_paa_passiv_floy_kommer_i_tillegg_til_panikkbeslaget()
    {
        var (t, m) = Fra(Dor(true, "Panikkbeslag/Skåte", "Panikkbeslag utstyr 5"));
        Assert.Equal(["pan", "panp"], t.Deler.Order());
        Assert.Empty(m);
        Assert.Contains("bare på tofløyet", string.Join(' ', Fra(Dor(false, "Panikkbeslag/Skåte", "Panikkbeslag utstyr 5")).M));
        Assert.True(PrinsippskisseRegler.Eksempel("panp").ToFloyet);
    }

    private static Dor DorMedTyper(bool toFloyet, params (int Id, string Navn, string? Del, int Antall)[] typer)
    {
        var d = Dor(toFloyet, [.. typer.Select(t => t.Navn)]);
        for (var i = 0; i < typer.Length; i++)
        {
            d.Komponenter[i].Antall = typer[i].Antall;
            d.Komponenter[i].Component!.Type!.Id = typer[i].Id;
            d.Komponenter[i].Component!.Type!.SkisseDel = typer[i].Del;
        }
        return d;
    }

    [Theory]
    [InlineData("Langskilt 530D Vrider/Wc Sis Rstm", true)]
    [InlineData("WC-skilt 530D", true)]
    [InlineData("Langskilt 530D Blind Rstm", false)]
    public void Skilt_med_wc_i_varenavnet_faar_ledig_opptatt(string vare, bool wc)
    {
        // Typen heter noe eget og er koblet til skilt 1 for hånd.
        var d = DorMedTyper(false, (101, "Skilt til vridere", "skilt1", 1), (102, "Dørvrider", null, 1), (103, "Sylinder 1 utv", null, 1));
        d.Komponenter[0].Component!.Navn = vare;
        var (t, m) = Fra(d);
        Assert.True(t.Har("skilt1"));
        Assert.Equal(wc, t.Har("wc"));
        Assert.Equal(wc, m.Any(x => x.Contains("ledig/opptatt")));

        PrinsippskisseRegler.Veksle(t, "skilt1", false);
        Assert.False(t.Har("wc"));
        PrinsippskisseRegler.Veksle(t, "wc", true);
        Assert.True(t.Har("skilt1"));
    }

    // Samme type kan gi én tegning alene og en annen sammen med flere.
    [Fact]
    public void Panikkbeslag_kan_kreve_flere_typer_sammen()
    {
        PrinsippskisseRegler.Regel[] regler =
        [
            new("pan-begge-opp", new Dictionary<int, int> { [101] = 1, [104] = 1 }),
            new("pan-begge-stang", new Dictionary<int, int> { [101] = 1, [104] = 1, [105] = 1 }),
            new("pana-stang", new Dictionary<int, int> { [106] = 2 }),
        ];
        (string, string?, string?) Panikk(params (int, string, string?, int)[] typer)
        {
            var t = PrinsippskisseRegler.FraDor(DorMedTyper(true, typer), new(), regler).Tegning;
            return (string.Join(' ', t.Deler.Where(d => d is "pan" or "pana").Order()), t.Har("pana") ? t.PanikkAktiv : null, t.Har("pan") ? t.Panikktype : null);
        }

        (int, string, string?, int) utstyr = (101, "Panikkbeslag utstyr", "pana", 1), utstyr4 = (104, "Panikkbeslag utstyr 4", null, 1);
        Assert.Equal(("pana", "bort", null), Panikk(utstyr));
        Assert.Equal(("pan pana", "bort", "opp"), Panikk(utstyr, utstyr4));
        Assert.Equal(("pan pana", "bort", "stang"), Panikk(utstyr, utstyr4, (105, "Panikkbeslag utstyr 5", null, 1)));
        // To stykk av samme type.
        Assert.Equal(("pana", "bort", null), Panikk((106, "Panikkbeslag utstyr 6", "pana", 1)));
        Assert.Equal(("pana", "stang", null), Panikk((106, "Panikkbeslag utstyr 6", "pana", 2)));
        // Utstyr 4 alene tegnes ikke, og merknaden sier hvorfor.
        var (tegning, m) = PrinsippskisseRegler.FraDor(DorMedTyper(false, utstyr4), new(), regler);
        Assert.Empty(tegning.Deler);
        Assert.Contains(m, x => x.Contains("bare sammen med andre typer"));
        // Andre beslag i regelen tegnes som før.
        var laas = PrinsippskisseRegler.FraDor(DorMedTyper(true, (101, "Låskasse 1", null, 1), utstyr4), new(), regler).Tegning;
        Assert.Contains("laas1", laas.Deler);
        Assert.Contains("pan", laas.Deler);
    }

    // Sensoren følger automatikken: aktiv fløy, og begge bare med to automatikker og to sett sensorer.
    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, true)]
    public void Sikkerhetssensor_paa_begge_floyer_krever_to_automatikker_og_to_sett(int automatikker, int sett, bool begge)
    {
        var d = Dor(true, "Panikkbeslag/Skåte");
        d.Komponenter.Add(Beslag("Dørautomatikk", 7, antall: automatikker));
        d.Komponenter.Add(Beslag("Sikkerhetssensor HS", 8, antall: sett));
        d.Komponenter.Add(Beslag("Sikkerhetssensor KS", 9, antall: sett));
        var (t, m) = Fra(d);
        Assert.Equal(begge, t.SensorPaaBegge);
        Assert.Equal(automatikker == 2 && sett == 1, m.Any(x => x.Contains("bare ett sett")));
        // Uten to automatikker kan ikke sensoren velges på begge fløyene heller.
        Assert.Equal(automatikker == 2, Fra(d, new() { SensorBegge = true }).T.SensorPaaBegge);
    }

    // Hengselside har glideskinne, karmside har arm.
    [Theory]
    [InlineData("Dørautomatikk", "ED250", null, null, "KS")]
    [InlineData("Dørautomatikk HS", "ED250", null, null, "HS")]
    [InlineData("Dørautomatikk", "ED250 med glideskinne", null, null, "HS")]
    [InlineData("Dørautomatikk", "ED250 med normal arm", "Glideskinne automatikk", "Skinne", "KS")]
    [InlineData("Dørautomatikk", "ED250", "Glideskinne automatikk", "Skinne ED", "HS")]
    [InlineData("Dørautomatikk", "ED250", "Dørautomatikk arm/skinne", "Normalarm", "KS")]
    [InlineData("Dørautomatikk", "ED250", "Dørautomatikk arm/skinne", "Glideskinne ED", "HS")]
    [InlineData("Dørautomatikk", "ED250", "Glideskinne dørlukker", "Glideskinne", "KS")]
    public void Siden_paa_dorautomatikken_folger_typen_eller_arm_og_glideskinne(string type, string vare, string? type2, string? vare2, string side)
    {
        var d = Dor(false, type2 is null ? [type] : [type, type2]);
        d.Komponenter[0].Component!.Navn = vare;
        if (vare2 is not null) d.Komponenter[1].Component!.Navn = vare2;
        Assert.Equal(side, Fra(d).T.Automatikkside);
        // Det som er valgt på døra går foran.
        d.Komponenter[0].Plassering = DorKomponentPlassering.Hengselside;
        Assert.Equal("HS", Fra(d).T.Automatikkside);
        Assert.Equal("KS", Fra(d, new() { Automatikkside = "KS" }).T.Automatikkside);
    }

    [Theory]
    [InlineData("KS", "Dørautomatikk", "lukp")]
    [InlineData("HS", "Dørautomatikk", "lukp")]
    [InlineData("HS", "Dørautomatikk passiv fløy", "lukp")]
    public void Koordinator_gir_dorlukker_bare_paa_floyen_uten_automatikk_uansett_side(string side, string automatikk, string lukker)
    {
        var (t, m) = Fra(Dor(true, "Dørkoordinator", automatikk, "Panikkbeslag/Skåte"), new() { Automatikkside = side });
        Assert.Equal([lukker], t.Deler.Where(d => d is "luk" or "lukp"));
        Assert.Contains("koor", t.Deler);
        Assert.DoesNotContain(m, x => x.Contains("ikke tegnet"));
    }

    [Theory]
    [InlineData("pan-begge-opp", true, "bort", "opp")]
    [InlineData("pan-begge-stang", true, "bort", "stang")]
    [InlineData("pana-opp", true, "opp", null)]
    [InlineData("pan-bort", true, null, "bort")]
    [InlineData("pan-pad", true, null, "pad")]
    [InlineData("pana-stang", false, "stang", null)]
    [InlineData("pan-opp", false, "opp", null)]
    public void Panikkbeslag_tegnes_slik_komponenttypen_er_koblet(string del, bool toFloyet, string? aktiv, string? passiv)
    {
        var d = Dor(toFloyet, "Mitt panikkbeslag");
        d.Komponenter[0].Component!.Type!.SkisseDel = del;
        var (t, m) = Fra(d);
        Assert.DoesNotContain(m, x => x.Contains("ikke har en regel"));
        Assert.Equal((aktiv is not null, passiv is not null), toFloyet ? (t.Har("pana"), t.Har("pan")) : (t.Har("pan"), t.Har("pana")));
        if (aktiv is not null) Assert.Equal(aktiv, t.PanikkAktiv);
        if (passiv is not null) Assert.Equal(passiv, t.Panikktype);
        // Valget på selve døra går foran.
        Assert.Equal("stang", Fra(d, new() { PanikkAktiv = "stang" }).T.PanikkAktiv);
    }

    [Fact]
    public void To_magnetkontakter_gir_en_paa_hver_floy_bare_naar_dora_er_tofloyet()
    {
        var d = Dor(true);
        d.Komponenter = [Beslag("Magnetkontakt 1", 1, "DC107", 2)];
        Assert.True(Fra(d).T.Har("mk") && Fra(d).T.Har("mk2"));
        d.ToFloyet = false;
        Assert.False(Fra(d).T.Har("mk2"));
    }

    [Fact]
    public void Floy_med_automatikk_har_aldri_dorlukker_men_kan_ha_dreielager()
    {
        var (t, m) = Fra(Dor(false, "Dørautomatikk", "Dørlukker aktiv fløy"));
        Assert.Equal(["auto"], t.Deler.Where(d => d is "auto" or "luk" or "drei"));
        Assert.Contains(m, x => x.Contains("kan ikke ha dørlukker"));

        // Bare fløyen med automatikk mister dørlukkeren.
        (t, _) = Fra(Dor(true, "Dørautomatikk", "Dørlukker aktiv fløy", "Dørlukker passiv fløy", "Panikkbeslag/Skåte"));
        Assert.Equal(["lukp"], t.Deler.Where(d => d is "luk" or "lukp"));

        (t, m) = Fra(Dor(false, "Dørautomatikk", "Dørlukker dreielager"));
        Assert.True(t.Har("drei") && t.Har("auto") && !t.Har("luk"));
        Assert.DoesNotContain(m, x => x.Contains("Dreielager"));

        PrinsippskisseRegler.Veksle(t, "luk", true);
        Assert.Equal(["luk"], t.Deler.Where(d => d is "auto" or "luk" or "drei"));
        PrinsippskisseRegler.Veksle(t, "auto", true);
        Assert.False(t.Har("luk"));
    }

    [Fact]
    public void Motorlaas_kan_velges_i_listen_og_blir_den_forste_ledige_laaskassen()
    {
        Assert.Contains(PrinsippskisseRegler.Valgbare, d => d.Kode == PrinsippskisseRegler.Motorlaas);
        var t = new PrinsippskisseTegning { Deler = ["laas1", "slutt1"] };
        PrinsippskisseRegler.Veksle(t, PrinsippskisseRegler.Motorlaas, true);
        Assert.Equal("mot", t.Laas["laas2"]);
        Assert.True(t.Har("karm") && t.ErElektrisk("laas2"));

        PrinsippskisseRegler.Veksle(t, PrinsippskisseRegler.Motorlaas, false);
        Assert.Equal(["laas1", "slutt1"], t.Deler.Order());
        Assert.All(PrinsippskisseRegler.Koblinger, d => Assert.Contains(PrinsippskisseRegler.Valgbare, v => v.Kode == PrinsippskisseRegler.ValgbarKode(d.Kode)));
    }

    [Theory]
    [InlineData(false, "Motorlås")]
    [InlineData(true, "Motorlås")]
    [InlineData(false, "Låskasse 1", "Motorlås")]
    [InlineData(true, "Låskasse 1", "Låskasse 2", "Motorlås")]
    [InlineData(true, "Motorlås", "Karmoverføring 1 passiv fløy")]
    public void Motorlaas_har_alltid_karmoverforing(bool toFloyet, params string[] typer)
    {
        var (t, _) = Fra(Dor(toFloyet, typer));
        Assert.True(t.Har("karm"));
        PrinsippskisseRegler.Veksle(t, "karm", false);
        Assert.True(t.Har("karm"));

        // Varen er motorlås, men komponenttypen er bare låskasse.
        var d = Dor(toFloyet);
        d.Komponenter = [Beslag("Låskasse 2", 1, "Motorlås EL520")];
        Assert.True(Fra(d).T.Har("karm"));
    }

    [Theory]
    [InlineData("1", "Låskasse 2", "laas2")]
    [InlineData("1", "Låskasse 3", "laas3")]
    [InlineData("2", "Låskasse 2", "laas2")]
    [InlineData("2", "Låskasse 3", "laas3")]
    public void Motorlaas_valgt_som_laaskasse_2_eller_3_i_pakken_har_karmoverforing(string floyer, string valgt, string kode)
    {
        var dor = PakkeSkisse.SomDor("Pakke", floyer,
        [
            new("LK411", new ComponentType { Navn = "Låskasse 1" }, 1),
            new("EL520", new ComponentType { Navn = valgt }, 1, new ComponentType { Navn = "Motorlås" })
        ], []);
        var (t, _) = Fra(dor);
        Assert.True(t.Har(kode) && t.Har("karm"));
        Assert.Equal("mot", t.Laas[kode]);
        Assert.False(t.Laas.ContainsKey("laas1"));
    }

    [Fact]
    public void Dreielager_kan_komme_frem_naar_to_valgte_typer_er_sammen()
    {
        var d = Dor(false, "Dørautomatikk", "Glideskinne spesial");
        d.Komponenter[0].Component!.Type!.Id = 1;
        d.Komponenter[1].Component!.Type!.Id = 2;
        int[] ider = [1, 2];
        PrinsippskisseRegler.Regel[] regler = [new("drei", ider.ToDictionary(i => i, _ => 1))];
        var (t, m) = PrinsippskisseRegler.FraDor(d, new(), regler);
        Assert.True(t.Har("drei") && t.Har("auto"));
        Assert.DoesNotContain(m, x => x.Contains("ikke har en regel"));

        d.Komponenter = [.. d.Komponenter.Take(1)];
        Assert.False(PrinsippskisseRegler.FraDor(d, new(), regler).Tegning.Har("drei"));
    }

    [Fact]
    public void Koordinator_kjennes_igjen_paa_varenavnet()
    {
        var d = Dor(true, "Panikkbeslag/Skåte");
        d.Komponenter.Add(Beslag("Dørlukker arm/skinne", 9, "Glideskinne med koordinator"));
        Assert.Contains("koor", Fra(d).T.Deler);
    }

    [Theory]
    [InlineData(1, "Rømningsbeslag", "pad", false)]
    [InlineData(2, "Rømningsbeslag", "stang", true)]
    [InlineData(2, "Exit pad", "pad", true)]
    public void Panikkbeslag_paa_tofloyet(int antall, string vare, string type, bool aktiv)
    {
        var d = Dor(true);
        d.Komponenter = [Beslag("Panikkbeslag/Skåte", 1, vare, antall)];
        var t = Fra(d).T;
        Assert.Equal((type, aktiv), (t.Panikktype, t.Har("pana")));
        Assert.Equal("stang", Fra(d, new() { Panikk = "stang" }).T.Panikktype);
        d.ToFloyet = false;
        Assert.False(Fra(d).T.Har("pana"));
    }

    // Dørmiljø-tegningene 1.1-1.9: utvendig utstyr, innvendig utstyr og høydene som står på tegningen.
    [Theory]
    [InlineData("nokb:110 kinn:100 albi:85")]                   // 1.1 (tegningen sier 80 på albuebryteren, alle de andre 85)
    [InlineData("kinn:110 albu:85 node:110 impi:100 albi:85")]  // 1.2
    [InlineData("kinn:110 node:110 impi:100")]                  // 1.3
    [InlineData("albu:85 albi:85")]                             // 1.4
    [InlineData("kinn:110 node:110 kut:100")]                   // 1.5
    [InlineData("nokb:100 albi:85")]                            // 1.6
    [InlineData("port:130 kinn:100 albi:85")]                   // 1.7
    [InlineData("port:130 nokb:100 albi:85")]                   // 1.8
    [InlineData("kinn:110 impi:100")]                           // 1.9
    [InlineData("port:130 nokb:110 kinn:100")]                  // alle tre: over hverandre, ingen på samme høyde
    public void Hoydene_folger_dormiljo_tegningene(string utstyr)
    {
        var ventet = utstyr.Split(' ').Select(u => u.Split(':')).ToDictionary(u => u[0], u => int.Parse(u[1]));
        var t = new PrinsippskisseTegning();
        foreach (var kode in ventet.Keys)
        {
            PrinsippskisseRegler.Veksle(t, kode, true);
        }
        Assert.Equal(ventet.OrderBy(v => v.Key), t.AlleHoyder.OrderBy(v => v.Key));
    }

    [Fact]
    public void Egen_hoyde_gaar_foran_regelen_og_kan_fjernes()
    {
        var t = new PrinsippskisseTegning();
        PrinsippskisseRegler.Veksle(t, "kinn", true);
        PrinsippskisseRegler.SettHoyde(t, t.Hoyder, "kinn", "95");
        PrinsippskisseRegler.Veksle(t, "nokb", true);
        Assert.Equal(95, t.AlleHoyder["kinn"]);
        PrinsippskisseRegler.SettHoyde(t, t.Hoyder, "kinn", "");
        Assert.Equal(100, t.AlleHoyder["kinn"]);
    }

    [Fact]
    public void Valg_taaler_lagring_og_odelagt_tekst()
    {
        var v = PrinsippskisseValg.Les(new PrinsippskisseValg { Hengsler = "H", Hoyder = { ["kinn"] = 100 } }.TilJson());
        Assert.Equal("H", v.Hengsler);
        Assert.Equal(100, v.Hoyder["kinn"]);
        Assert.True(PrinsippskisseValg.Les("{ikke json").VisHoyder);
    }

    [Fact]
    public void Siden_retter_det_som_horer_sammen()
    {
        var t = new PrinsippskisseTegning { ToFloyet = true };
        PrinsippskisseRegler.Veksle(t, "esl", true);
        Assert.Contains("karmp", t.Deler);
        PrinsippskisseRegler.Veksle(t, "solen", true);
        Assert.Equal(["karm", "laas1", "slutt1"], t.Deler.Order());
        PrinsippskisseRegler.Veksle(t, "laas1", true);
        Assert.False(t.ErSolenoid);
        Assert.DoesNotContain("karm", t.Deler);
        PrinsippskisseRegler.Veksle(t, "vrider", true);
        PrinsippskisseRegler.Veksle(t, "handtak", true);
        Assert.DoesNotContain("vrider", t.Deler);
    }

    // Alle standardtypene i portalen er enten tegnet eller bevisst hoppet over, også etter migreringene.
    [Fact]
    public void Alle_komponenttypene_i_portalen_har_en_regel_og_nye_typer_blir_opprettet_en_gang()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(conn).Options);
        db.Database.Migrate();
        var typer = db.ComponentTypes.Select(t => t.Navn).ToList();

        Assert.Equal(typer.Count, typer.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Karmoverføring 1 aktiv fløy", typer);
        Assert.Contains("Magnetkontakt 1", typer);
        Assert.Contains("Magnetkontakt 2", typer);
        Assert.DoesNotContain("Magnetkontakt", typer);
        Assert.DoesNotContain("Karmoverføring aktiv fløy", typer);
        Assert.Contains("Låskasse 3", typer);
        Assert.Empty(Fra(Dor(true, [.. typer])).M.Where(m => m.StartsWith("Ikke tegnet")));
        // Alt som kan tegnes finnes som type, bortsett fra WC-skilt, som følger av varenavnet, og dreielager og utvendig håndtak til panikkbeslag, som kobles.
        Assert.Equal(["wc", "drei", "dreip", "panu"], PrinsippskisseRegler.Deler.Select(d => d.Kode).Except(typer.Select(PrinsippskisseRegler.Kode).OfType<string>()));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(36, true)]
    public void Pdf_faar_plass_paa_ett_ark_ogsaa_uten_egen_logo(int antallDeler, bool egenOrganisasjon)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        const string bilde = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
        var rot = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(rot, "PortalItlock.Web", "wwwroot")))
        {
            rot = Path.GetDirectoryName(rot.TrimEnd(Path.DirectorySeparatorChar))!;
        }
        var miljo = new Miljo { WebRootPath = Path.Combine(rot, "PortalItlock.Web", "wwwroot") };
        var org = RapportProfil.Fra(egenOrganisasjon ? new Tenant { Navn = "Låsmester Test AS", ConnectionString = "" } : null);
        Assert.Equal(!egenOrganisasjon, org.LogoTilSkjerm(new PdfLogo(miljo)) is not null);

        var innhold = new PrinsippskissePdf.Innhold(bilde, bilde, Enumerable.Range(1, antallDeler).Select(n => $"Del {n}").ToList(),
            ["Brann", "Rømning"], [new("Denne siden", bilde), new("Innfelt", bilde)]);
        var pdf = PrinsippskissePdf.Lag(innhold, "Prinsippskisse for dør 1", "Prosjekt", org, new PdfLogo(miljo), new DateTime(2026, 12, 28));
        Assert.Matches(@"/Count 1\b", System.Text.Encoding.Latin1.GetString(pdf));
    }

    [Fact]
    public void Filnavnet_taaler_skraastrek_i_doornummeret() =>
        Assert.Equal("Prinsippskisse for dør A-1-2.pdf", PrinsippskissePdf.Filnavn("Prinsippskisse for dør A/1:2"));

    [Theory]
    [InlineData("Flatscan HS og KS", null, "sen")]
    [InlineData("Flatscan HS", null, "senh")]
    [InlineData("Flatscan Lzr KS", null, "senk")]
    [InlineData("Min egen type", "senh", "senh")]
    [InlineData("Dørvrider", "handtak", "handtak")]
    [InlineData("Dørvrider", "ikke", null)]
    [InlineData("Dørvrider", "finnes ikke", "vrider")]
    [InlineData("Motorlås", null, "motor")]
    [InlineData("Kabel", null, null)]
    public void Komponenttypen_tegnes_som_valgt_ellers_etter_navnet(string navn, string? valgt, string? ventet) =>
        Assert.Equal(ventet, PrinsippskisseRegler.DelFor(navn, valgt));

    [Fact]
    public void Koblingen_paa_typen_styrer_skissen_paa_doora()
    {
        var dor = new Dor { Dornummer = "1" };
        void Legg(int id, string type, string? del) => dor.Komponenter.Add(new DorKomponent
        {
            ComponentId = id, Antall = 1, Component = new Component { Navn = $"Vare {id}", Type = new ComponentType { Navn = type, SkisseDel = del } }
        });
        Legg(1, "Flatscan HS og KS", null);
        Legg(2, "Vår spesialtype", "node");
        Legg(3, "Dørvrider", PrinsippskisseRegler.Ingen);
        Legg(4, "Noe ukjent", null);
        var (t, merknader) = PrinsippskisseRegler.FraDor(dor, new PrinsippskisseValg());
        Assert.True(t.Har("sen") && t.Har("node") && !t.Har("vrider"));
        var ikkeTegnet = Assert.Single(merknader, m => m.StartsWith("Ikke tegnet"));
        Assert.Contains("Noe ukjent", ikkeTegnet);
        Assert.DoesNotContain("Dørvrider", ikkeTegnet);
    }

    private sealed class Miljo : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ApplicationName { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }
}
