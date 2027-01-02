namespace PortalItlock.Web.Models;

// ---------- Lagerstyring (tilleggsmodul, fase 1) ----------
//
// Beholdningen regnes alltid ut fra LagerBevegelser - ingen skriver over et
// antall direkte. Feil rettes med en ny bevegelse (korrigering), så hele
// historikken er med. Component.Lagerantall holdes oppdatert som summen over
// alle lagre (se LagerService), slik at eksisterende kode som leser det
// (varsel om lav beholdning, komponentregisteret) fortsatt virker.

public enum LagerType
{
    Hovedlager = 0,
    Bil = 1,
    Prosjektlager = 2
}

public class Lager
{
    public int Id { get; set; }
    public required string Navn { get; set; }
    public LagerType Type { get; set; }

    // Montøren som har bilen, eller ansvarlig for prosjektlageret.
    public int? AnsvarligBrukerId { get; set; }
    public int? ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    // Avdelingen (hovedlageret) en bil eller et prosjektlager hører til. Tom = det første hovedlageret.
    public int? AvdelingId { get; set; }

    public bool Aktiv { get; set; } = true;
    public DateTime Opprettet { get; set; } = DateTime.Now;
}

public enum LagerBevegelseType
{
    Inngaende = 0,      // startbeholdning da lagermodulen ble tatt i bruk
    Tilgang = 1,        // manuelt lagt til (f.eks. funnet, kjøpt kontant)
    Uttak = 2,          // manuelt tatt ut (f.eks. ødelagt, svinn)
    FlyttUt = 3,        // flyttet til et annet lager (motpart: FlyttInn)
    FlyttInn = 4,
    Telling = 5,        // avvik fra varetelling
    Korrigering = 6,    // retting av feil registrering
    Mottak = 7,         // varemottak fra leverandør (InnkjopsordreId)
    Forbruk = 8,        // brukt på prosjekt/arbeidsordre (fase 4)
    Retur = 9           // retur fra montør/prosjekt (fase 4)
}

public class LagerBevegelse
{
    public int Id { get; set; }
    public DateTime Tidspunkt { get; set; } = DateTime.Now;

    public int ComponentId { get; set; }
    public Component? Component { get; set; }

    public int LagerId { get; set; }
    public Lager? Lager { get; set; }

    public LagerBevegelseType Type { get; set; }

    // Positivt inn, negativt ut.
    public int Antall { get; set; }

    // Kost per stk på tidspunktet (snittkost ved uttak, innpris ved tilgang).
    public decimal KostPerStk { get; set; }

    // Samme id på FlyttUt og FlyttInn, så de to radene hører sammen.
    public Guid? FlyttId { get; set; }

    public int? ProsjektId { get; set; }
    public int? ArbeidsordreId { get; set; }
    public int? VaretellingId { get; set; }
    public int? InnkjopsordreId { get; set; }

    public int? BrukerId { get; set; }
    public string? BrukerNavn { get; set; }
    public string? Notat { get; set; }
}

// Hylleplass for en vare på et bestemt lager (A-02, Reol 3 hylle 1 ...).
public class VareLagerplass
{
    public int Id { get; set; }
    public int ComponentId { get; set; }
    public Component? Component { get; set; }
    public int LagerId { get; set; }
    public Lager? Lager { get; set; }
    public string? Hylle { get; set; }

    // Standardbeholdning på dette lageret (brukes for montørbiler: påfyll
    // foreslås når bilen har mindre enn dette, utenom det som er plukket til jobber).
    // Med flere avdelinger har hvert hovedlager sitt eget minimum her.
    public int? Minimum { get; set; }

    // «Fyll opp til» på et hovedlager. Tom = to ganger minimum.
    public int? Maksimum { get; set; }
}

public enum VaretellingStatus
{
    Pagar = 0,
    Godkjent = 1,
    Avbrutt = 2
}

public class Varetelling
{
    public int Id { get; set; }
    public int LagerId { get; set; }
    public Lager? Lager { get; set; }
    public VaretellingStatus Status { get; set; }
    public DateTime Startet { get; set; } = DateTime.Now;
    public DateTime? Godkjent { get; set; }
    public string? StartetAv { get; set; }
    public string? GodkjentAv { get; set; }
    public string? Notat { get; set; }
    public List<VaretellingLinje> Linjer { get; set; } = [];
}

public class VaretellingLinje
{
    public int Id { get; set; }
    public int VaretellingId { get; set; }
    public Varetelling? Varetelling { get; set; }
    public int ComponentId { get; set; }
    public Component? Component { get; set; }

    // Beholdningen da tellingen startet. Avviket som føres er Talt minus
    // Registrert, så bevegelser som skjer mens man teller ikke telles dobbelt.
    public int Registrert { get; set; }
    public int? Talt { get; set; }
}

// ---------- Fase 3: reservasjoner til prosjekt og arbeidsordre ----------
//
// Én rad per vare og behovskilde (prosjekt ELLER arbeidsordre). Antall er
// satt av fra hovedlageret (trekkes fra «ledig»), Venter er det som mangler
// og må kjøpes inn - det går inn i innkjøpsforslaget, og varemottak flytter
// Venter over til Antall automatisk. Behovet hentes fra dørenes varer
// (Levert av F, ikke montert) og arbeidsordrenes varer (ikke plukket).
public class LagerReservasjon
{
    public int Id { get; set; }

    public int ComponentId { get; set; }
    public Component? Component { get; set; }

    public int LagerId { get; set; }
    public Lager? Lager { get; set; }

    public int? ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    public int? ArbeidsordreId { get; set; }
    public Arbeidsordre? Arbeidsordre { get; set; }

    public int Antall { get; set; }
    public int Venter { get; set; }

    // Fase 4: hvor mye av Antall som er plukket og flyttet ut av hovedlageret
    // (til montørbil eller prosjektlager) - fortsatt reservert til kilden.
    public int Plukket { get; set; }
    public int? PlukketLagerId { get; set; }

    public DateTime Opprettet { get; set; } = DateTime.Now;
    public DateTime SistEndret { get; set; } = DateTime.Now;
    public string? OpprettetAv { get; set; }
}

// Lagerinnstillinger for organisasjonen (én rad).
public class LagerInnstillinger
{
    public int Id { get; set; }

    // På: varene på en arbeidsordre settes av på lageret med en gang.
    // Av: de reserveres med «Reserver»-knappen på arbeidsordren.
    public bool ReserverAutomatisk { get; set; } = true;

    // På: antall kan telles og rettes i mobilappen. Av (standard): antallet på
    // lageret kan bare endres i portalen.
    public bool RegistrerIApp { get; set; }

    // Fra da varene på en ordre står som reservert til ordren er fakturert.
    // Varer som ble plukket før dette, er alt trukket fra lageret.
    public DateTime? ReservertTilFakturertFra { get; set; }
}
