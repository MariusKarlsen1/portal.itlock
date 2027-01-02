namespace PortalItlock.Web.Models;

// Elektro (tilleggsmodul): tilbud som sendes til kunden med en lenke, der kunden
// kan velge tillegg, skrive meldinger og signere. Se Services/ElektroService.

public enum ElektroStatus { Kladd, Sendt, Signert }

public class ElektroTilbud
{
    public int Id { get; set; }
    public int Nummer { get; set; }
    public string Navn { get; set; } = "";

    // Kunden kopieres inn, så tilbudet står som det var selv om kundekortet endres eller slettes.
    public int? KundeId { get; set; }
    public Kunde? Kunde { get; set; }
    public string KundeNavn { get; set; } = "";
    public string? KundeEpost { get; set; }
    public string? KundeTelefon { get; set; }
    public string? KundeAdresse { get; set; }
    public bool ErPrivat { get; set; }

    public int? KontaktId { get; set; }
    public string? KontaktNavn { get; set; }
    public string? KontaktEpost { get; set; }

    public ElektroStatus Status { get; set; }

    /// JSON: ElektroInnhold. Med kostpriser - skal aldri til kunden.
    public string Innhold { get; set; } = "{}";
    /// Sum eks. mva, lagret så listene slipper å regne.
    public decimal Sum { get; set; }

    public string? Beskrivelse { get; set; }
    public string? Melding { get; set; }
    public string? Forbehold { get; set; }
    public int GyldigDager { get; set; } = 30;
    public bool VisPriser { get; set; } = true;
    public bool MedForbehold { get; set; } = true;
    public bool MedAngrerett { get; set; } = true;

    public DateTime OpprettetDato { get; set; }
    public DateTime EndretDato { get; set; }
    public DateTime? SendtDato { get; set; }
    public DateTime? GyldigTil { get; set; }
    public string? Token { get; set; }

    /// Innholdet slik det var da det ble sendt, og det kunden ser (ElektroKundeTilbud, uten kostpriser).
    /// Endringer etterpå når ikke kunden før tilbudet sendes på nytt.
    public string? SendtInnhold { get; set; }
    public string? KundeVisning { get; set; }

    public int AntallApnet { get; set; }
    public DateTime? SistApnet { get; set; }
    /// Kunden har åpnet tilbudet, og ingen hos oss har sett det under Meldinger ennå.
    public bool UsettApning { get; set; }

    public DateTime? SignertDato { get; set; }
    public string? SignertAv { get; set; }
    /// PNG som data-URL.
    public string? Signatur { get; set; }
    public string? Oppstart { get; set; }
    public bool StartForFrist { get; set; }

    public int? ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    public List<ElektroMelding> Meldinger { get; set; } = [];
}

public class ElektroMelding
{
    public int Id { get; set; }
    public int TilbudId { get; set; }
    public ElektroTilbud? Tilbud { get; set; }
    public bool FraKunde { get; set; }
    public string Tekst { get; set; } = "";
    public string? Avsender { get; set; }
    public DateTime Tid { get; set; }
    /// Fra kunden: om noen hos oss har åpnet samtalen. Fra oss: om kunden har sett svaret.
    public bool Lest { get; set; }
    /// Når kunden så meldingen på siden sin. Bare meldinger fra oss.
    public DateTime? KundeLest { get; set; }
    /// Sendt til kunden på e-post, eller kommet inn som svar på e-post.
    public bool PaEpost { get; set; }
    /// Id-en til e-posten som kom inn, så samme e-post ikke lagres to ganger.
    public string? EpostId { get; set; }
    /// Vedlegg i svaret fra kunden: id og navn. Hentes for seg, uten selve filene.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<(int Id, string Navn)> Filer { get; set; } = [];
}

public class ElektroProdukt
{
    public int Id { get; set; }
    public string Navn { get; set; } = "";
    public string? Beskrivelse { get; set; }
    public decimal Timer { get; set; }
    /// JSON: liste med ElektroMateriell.
    public string Materiell { get; set; } = "[]";
    /// Bildet kunden ser (ElektroFil).
    public int? BildeId { get; set; }
}

public class ElektroPakke
{
    public int Id { get; set; }
    public string Navn { get; set; } = "";
    /// JSON: ElektroInnhold.
    public string Innhold { get; set; } = "{}";
}

public class ElektroOppsett
{
    public int Id { get; set; }
    public decimal Timepris { get; set; }
    public decimal Timekost { get; set; }
    public decimal Paslag { get; set; }
    public int GyldigDager { get; set; } = 30;
    public string? Forbehold { get; set; }
    public string? Beskrivelse { get; set; }
    public string? Melding { get; set; } = "Hei! Her er tilbudet vi snakket om. Åpne lenken for å se innholdet, stille spørsmål eller godta.";
    public string? ForsteMelding { get; set; } = "Hei, skriv gjerne til meg her hvis du har spørsmål til tilbudet.";
    public string? Svartid { get; set; }
    /// Nye tilbud får moderne oppsett på kundens side.
    public bool Moderne { get; set; }
}

// ---- Innholdet i et tilbud (JSON) ----

public class ElektroInnhold
{
    public List<ElektroDel> Deler { get; set; } = [];
    /// Tillegg kunden kan krysse av selv.
    public List<ElektroDel> Tillegg { get; set; } = [];

    // Satsene følger tilbudet, så gamle tilbud ikke endres når innstillingene gjør det.
    public decimal Timepris { get; set; }
    public decimal Timekost { get; set; }
    public decimal Paslag { get; set; }
    public decimal Rabatt { get; set; }

    /// Hva kunden ser på linjene. Null = ikke valgt ennå, følger VisPriser på tilbudet.
    public ElektroVis? Vis { get; set; }
}

/// Valgene i «Send tilbud», de samme som under «Enkelt tilbud» i Lås og beslag.
public class ElektroVis
{
    public bool Enhetspris { get; set; }
    public bool Belop { get; set; }
    public bool Mva { get; set; }
    public bool Delsum { get; set; }
    public bool Rabatt { get; set; } = true;
    public bool Tekst { get; set; } = true;
    /// Bildene på tilbudet.
    public bool Bilder { get; set; } = true;
    /// Nettside med kort og bilder. Ellers vises tilbudet som på PDF-en.
    public bool Moderne { get; set; }

    public static ElektroVis Standard(bool priser) => new() { Enhetspris = priser, Belop = priser, Mva = priser, Delsum = priser };
}

public class ElektroDel
{
    public string Id { get; set; } = NyId();
    public string Navn { get; set; } = "";
    public List<ElektroLinje> Linjer { get; set; } = [];
    public List<ElektroDel> Rom { get; set; } = [];
    /// Laget fra en tegning. Byttes ut når tilbudet oppdateres fra tegningen.
    public int? TegningId { get; set; }

    public static string NyId() => Guid.NewGuid().ToString("N")[..10];
}

public class ElektroLinje
{
    public string Id { get; set; } = ElektroDel.NyId();
    public int? ProduktId { get; set; }
    public string Navn { get; set; } = "";
    public string? Beskrivelse { get; set; }
    public decimal Antall { get; set; } = 1;
    /// Kostpris for materiell og timer per stykk.
    public decimal Materiell { get; set; }
    public decimal Timer { get; set; }
    /// Bare på tillegg: valgt av kunden.
    public bool Valgt { get; set; }
    /// Bare på tillegg: kunden kan selv velge hvor mange.
    public bool VelgAntall { get; set; }
    public int? BildeId { get; set; }
}

public class ElektroMateriell
{
    public string Navn { get; set; } = "";
    public string? Varenr { get; set; }
    public decimal Kost { get; set; }
    public decimal Antall { get; set; } = 1;
}

// ---- Det kunden ser (JSON). Bare priser ut, ingen kost, timer eller påslag. ----

// Enhet er prisen per stk uten avrunding. Den er bare med når kunden kan velge antall.
public sealed record ElektroKundeLinje(string Id, string Navn, string? Beskrivelse, decimal Antall, decimal Pris, int? BildeId = null, decimal? Enhet = null, string? AntallTekst = null);
public sealed record ElektroKundeDel(string Id, string Navn, decimal Sum, List<ElektroKundeLinje> Linjer, List<ElektroKundeDel> Rom);
public sealed record ElektroKundeTilbud(
    int Nummer, string Navn, string? Beskrivelse, string KundeNavn, string? KundeAdresse, bool ErPrivat,
    string? Kontakt, string? KontaktEpost, DateTime? Dato, DateTime? GyldigTil, bool VisPriser, bool Angrerett, decimal Rabatt,
    List<string> Forbehold, List<ElektroKundeDel> Deler, List<ElektroKundeDel> Tillegg, ElektroVis? Vis = null, List<int>? Bilder = null)
{
    // Tilbud sendt før valgene kom, vises som de ble sendt. Privatkunder får alltid se beløp med mva.
    [System.Text.Json.Serialization.JsonIgnore]
    public ElektroVis Valg
    {
        get
        {
            var x = Vis ?? ElektroVis.Standard(VisPriser);
            return new() { Enhetspris = x.Enhetspris, Belop = x.Belop, Mva = (x.Mva || ErPrivat) && (x.Belop || x.Delsum), Delsum = x.Delsum, Rabatt = x.Rabatt && Rabatt > 0, Tekst = x.Tekst, Bilder = x.Bilder, Moderne = x.Moderne };
        }
    }
}
