using System.ComponentModel.DataAnnotations.Schema;

namespace PortalItlock.Web.Models;

public class Bruker
{
    public int Id { get; set; }
    public required string Navn { get; set; }
    public required string Epost { get; set; }
    public string? PasswordHash { get; set; }
    public string? Stilling { get; set; }
    // Står på tilbudene kunden får, sammen med navnet og bildet.
    public string? Telefon { get; set; }
    // Når bildet sist ble byttet (null = ikke noe bilde). Selve bildet ligger i BrukerBilder.
    public DateTime? BildeDato { get; set; }
    public BrukerRolle Rolle { get; set; } = BrukerRolle.Montor;
    public bool Aktiv { get; set; } = true;
    // Skjult eier-/supportbruker: vises ikke i organisasjonens portal (brukerlister,
    // velgere, tilstede osv.) for andre enn brukeren selv. Synlig i adminportalen.
    public bool ErSkjult { get; set; }

    // Sist brukeren logget inn med e-post og passord. Vises i adminportalen.
    public DateTime? SistInnlogget { get; set; }

    // Tofaktor med autentiseringsapp (TOTP, se Services/Tofaktor.cs). Hemmeligheten
    // lagres kryptert (HemmelighetService). Reservekodene lagres bare som hash.
    public string? TofaktorHemmelighet { get; set; }
    public DateTime? TofaktorPaDato { get; set; }
    public string? TofaktorReservekoder { get; set; }
    // Siste tidssteg som ble brukt, så samme kode ikke kan brukes to ganger.
    public long? TofaktorSisteSteg { get; set; }
    // Byttes når husket enheter skal glemmes (eller tofaktor tilbakestilles).
    public string? TofaktorStempel { get; set; }

    public bool TofaktorPa => TofaktorPaDato is not null && !string.IsNullOrEmpty(TofaktorHemmelighet);

    // Satt når brukeren er slettet, men har timer, arbeidsordre o.l. som må
    // bli liggende. Personen er da fjernet (ingen innlogging, ingen e-post),
    // og vises ikke i brukerlistene, men registreringene står fortsatt på navnet.
    public DateTime? SlettetDato { get; set; }

    public int FerieKvote { get; set; } = 25;
    public int? SisteNyhetSettId { get; set; }
    public int? SisteKunngjoringSettId { get; set; }
    public string? SkjulteNavLenker { get; set; }
    public string? TopplinjeSnarveier { get; set; }
    public string? EkstraNavLenker { get; set; }

    // Moduler gitt i tillegg til det rollen gir, f.eks. «komponentprismodul»
    // for en montør som hjelper til med oppsett (se ModulTildeling).
    public string? TildelteModuler { get; set; }

    // Husker sist valgte visning (f.eks. "kanban"/"liste"/"kart") pr. modul,
    // lagret som ett JSON-objekt {"prosjekter":"kart","befaring":"rutenett",...}
    // - se VisningPreferanseService. På eksplisitt ønske 2026-10-09: valgt
    // visning skal være standard igjen neste gang man åpner modulen, til man
    // bytter tilbake.
    public string? VisningsPreferanser { get; set; }

    // Styrer hvilken av de tre Hjem-layoutene brukeren ser - velges via
    // "Layout N"-knappen i Tilpass meny (se TopBar.razor). Layout 3 (Fjord)
    // er standard: det er forsiden nye organisasjoner og nye brukere møter ved
    // første innlogging. Eksisterende brukere ble satt til den samme én gang
    // (migreringen SettFjordSomHjemLayoutForAlle); etterpå beholder alle sitt
    // eget valg. Layout 1 og 2 kan velges i Tilpass meny for den som vil.
    // Bilde-layouten er ikke lenger valgbar i bryteren, men rendres fortsatt.
    public HjemLayout HjemLayoutValg { get; set; } = HjemLayout.Fjord;

    public int? KundeId { get; set; }
    public Kunde? Kunde { get; set; }

    public List<Arbeidsordre> Arbeidsordre { get; set; } = [];
    public List<Timeregistrering> Timeregistreringer { get; set; } = [];
    public List<DorKomponent> MonterteKomponenter { get; set; } = [];
    public List<Prosjekt> Prosjekter { get; set; } = [];

    [NotMapped]
    public string Initialer => string.Concat(
        Navn.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(del => char.ToUpperInvariant(del[0])));
}
