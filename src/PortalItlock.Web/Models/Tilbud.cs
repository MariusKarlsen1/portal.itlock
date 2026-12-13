using System.ComponentModel.DataAnnotations.Schema;

namespace PortalItlock.Web.Models;

public class Tilbud
{
    public int Id { get; set; }
    // Nummeret fra nummerserien (se Services/Ordrenummer.cs). Tomt på tilbud fra før serien.
    public int? Nummer { get; set; }
    [NotMapped] public string Nr => Nummer?.ToString() ?? $"T-{OpprettetDato.Year}-{Id:000}";
    [NotMapped] public string KortNr => Nummer?.ToString() ?? $"#{Id}";

    public int ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    // Kunden tilbudet er til. Null = prosjektets kunde. Flere kunder kan få tilbud
    // på samme prosjekt (se Services/TilbudKunder.cs).
    public int? KundeId { get; set; }
    public Kunde? Kunde { get; set; }

    [NotMapped] public Kunde? ForKunde => KundeId is null ? Prosjekt?.Kunde : Kunde;
    [NotMapped] public int? ForKundeId => KundeId ?? Prosjekt?.KundeId;

    // Avslått fordi en annen kunde på prosjektet godkjente. Vises som «Ikke valgt».
    public bool IkkeValgt { get; set; }
    [NotMapped] public string StatusNavn => IkkeValgt ? "Ikke valgt" : Status.Visningsnavn();

    public required string Tittel { get; set; }
    public string? ForesporselBeskrivelse { get; set; }
    public string? KontaktpersonNavn { get; set; }
    public string? KontaktpersonTelefon { get; set; }
    public string? KontaktpersonEpost { get; set; }
    public DateTime? GyldigTil { get; set; }
    public string? Leveringstid { get; set; }
    public TilbudType Type { get; set; } = TilbudType.Tilbud;
    public int? OpprinneligTilbudId { get; set; }
    public Tilbud? OpprinneligTilbud { get; set; }
    public EndringsmeldingStatus Status { get; set; } = EndringsmeldingStatus.Utkast;
    public TilbudPrisType PrisType { get; set; } = TilbudPrisType.Dekningsgrad;
    public decimal Prosentsats { get; set; }
    public decimal Timepris { get; set; }
    public decimal? EstimertTimerOverride { get; set; }
    public decimal? RiggDriftProsent { get; set; }
    public decimal? Montasjekost { get; set; }
    public decimal? MontasjeInnpris { get; set; }
    public string? Forside { get; set; }

    // PDF-visningsvalg
    public bool VisEnhetspris { get; set; } = true;
    public bool SummerAlleBeslag { get; set; } = true;
    public bool VisAlleDorerFraBeslagsliste { get; set; }
    public bool SkjulVarenummerISammendrag { get; set; }
    public bool VisPrisPerDor { get; set; }
    // Teksten i «Forespørsel / beskrivelse» (Info) står øverst på side 2 i PDF-en.
    public bool VisForesporselIPdf { get; set; } = true;

    // Oppsettet på PDF-en: «Enkelt tilbud» uten forside, eller med forside som før.
    public bool PdfEnkel { get; set; }
    // Egen forside på dette tilbudet (id fra TilbudForsider). Null = organisasjonens valg.
    public string? PdfForside { get; set; }
    public bool EnkelVisMva { get; set; } = true;
    public bool EnkelVisDelsum { get; set; } = true;
    // Enkelt tilbud med forsiden fra Maler først.
    public bool EnkelMedForside { get; set; }
    public bool EnkelVisBelop { get; set; } = true;
    // Egne valg, så det som er valgt for PDF-en med forside ikke følger med.
    public bool EnkelVisVarenr { get; set; }
    public bool EnkelVisDorer { get; set; }

    // Hvem som står under «Til» på forsiden av PDF-en. Kunde = prosjektets kunde
    // (som før). Tilbud sendes ofte til mange, så det kan være en annen kunde,
    // fritekst eller ingen mottaker.
    public TilbudMottaker PdfMottaker { get; set; } = TilbudMottaker.Kunde;
    public int? PdfMottakerKundeId { get; set; }
    public string? PdfMottakerNavn { get; set; }
    public string? PdfMottakerAdresse { get; set; }

    // Montasjetid fra varene: true = prosjekt-tiden, false = arbeidsordre-tiden.
    // Null = som før: arbeidsordre på servicetilbud, prosjekt ellers.
    public bool? TidFraProsjekt { get; set; }

    // Prisøkning i prosent lagt på innpris og veiledende pris for alle varene
    // (f.eks. for jobber neste år). Null = ingen.
    public decimal? PrisokningProsent { get; set; }
    public string? ByggetrinnFilter { get; set; }

    // Egendefinerte dører: kommaliste med dør-id-er tilbudet gjelder. null = alle
    // dørene (som før). Styrer sammendraget, summen og dørlisten i PDF-en, sammen
    // med byggetrinnfilteret.
    public string? EgendefinerteDorer { get; set; }

    // Opsjonstilbud (TilbudType.Opsjon): hvilke dører som er med (kommaliste
    // med dør-id-er, null = alle dører med opsjoner), og om varelinjene
    // grupperes per dør med pris per dør inkl. montering, eller står samlet.
    public string? OpsjonDorer { get; set; }
    public bool OpsjonPerDor { get; set; } = true;

    // Rekkefølge, gruppering og overskrift på dørene (se Services/OpsjonDorOrden.cs).
    public string? OpsjonSortering { get; set; }
    public string? OpsjonGruppering { get; set; }
    public string? OpsjonOverskrift { get; set; }

    public DateTime OpprettetDato { get; set; } = DateTime.UtcNow;

    // Hvem som opprettet den. Settes automatisk ved lagring (ApplicationDbContext)
    // fra den innloggede brukeren, og kan ikke endres i portalen.
    public int? OpprettetAvBrukerId { get; set; }
    public string? OpprettetAvNavn { get; set; }
    public DateTime? OppdatertDato { get; set; }

    // Settes automatisk når Status endres til SendtTilKunde (se
    // TilbudSkjema.razor/StatusEndret) - fryser dato og sum på
    // sendetidspunktet til bruk i Tilbudsreserve-rapporten.
    public DateTime? SendtDato { get; set; }

    // Settes når status endres til Godkjent (TilbudSkjema/StatusEndret), og
    // nullstilles hvis tilbudet settes tilbake fra Godkjent.
    public DateTime? GodkjentDato { get; set; }

    // Rabatten (rabatt på veiledende / kunderabatt) vises i PDF-en bare når dette er huket av.
    public bool VisRabattIPdf { get; set; }
    // Sum under hver overskrift i varelisten på PDF.
    public bool VisDelsumPerOverskrift { get; set; }
    public decimal? SendtSum { get; set; }

    // Settes automatisk når Status endres til Avslatt (se
    // TilbudSkjema.razor/StatusEndret) - brukes til å styre hvor lenge et
    // avslått tilbud vises i Avslått-kolonnen på /tilbud-service (7 dager)
    // før det kun vises på arkivsiden /tilbud-service/avslatt. Nullstilles
    // hvis status endres bort fra Avslatt igjen.
    public DateTime? AvslattDato { get; set; }

    // Påminnelse på e-post om å følge opp tilbudet, et antall dager etter
    // SendtDato. Null = ingen påminnelse. Sendes én gang, og bare mens
    // tilbudet fortsatt står som sendt til kunden.
    public int? OppfolgingDager { get; set; }
    public int? OppfolgingBrukerId { get; set; }
    public bool OppfolgingSendt { get; set; }

    // Endringsmeldinger: dager overleveringen flyttes når endringen godkjennes,
    // og hvilke andre fag den berører.
    public int? FristforlengelseDager { get; set; }
    public string? BerorteFag { get; set; }

    public List<TilbudLinje> Linjer { get; set; } = [];
    public List<TilbudHendelse> Hendelser { get; set; } = [];

    // Arbeid og tillegg som linjer med kode (se PrisKode). Når BrukerKodelinjer
    // er på, regnes Timepris, EstimertTimerOverride, Montasjekost og
    // MontasjeInnpris ut fra linjene, så resten av portalen virker som før.
    public bool BrukerKodelinjer { get; set; }
    public bool VisKodelinjerIPdf { get; set; } = true;

    // Når en kodelinje er flyttet blant varene (dra og slipp), deler varelinjene
    // og kodelinjene samme Rekkefolge. Før det står kodelinjene under varene.
    public bool FellesRekkefolge { get; set; }
    public List<TilbudKodeLinje> KodeLinjer { get; set; } = [];
}

public enum TilbudMottaker
{
    Kunde = 0,
    Ingen = 1,
    AnnenKunde = 2,
    Fritekst = 3
}
