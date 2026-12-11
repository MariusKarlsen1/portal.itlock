using PortalItlock.Web.Data;

namespace PortalItlock.Web.Services;

// Sender ferdige arbeidsordre og akontoer til økonomisystemet organisasjonen
// bruker (Tripletex eller PowerOffice Go). Sidene kaller denne, så de ikke
// trenger å vite hvilket system det er.
//
// Valget og nøklene leses på nytt hver gang noe sendes, og tjenestene lages
// for akkurat den sendingen. Ellers ville en fane som var åpen da systemet ble
// byttet, fortsatt sende til det gamle.
public sealed class OkonomiOverforing(
    OkonomisystemService okonomi,
    ApplicationDbContext db,
    ITenantContext tenant,
    TripletexNokkelOppslag tripletexOppslag,
    PowerOfficeNokkelOppslag powerOfficeOppslag)
{
    public bool KanSende
    {
        get
        {
            okonomi.Oppdater();
            return okonomi.KanSende;
        }
    }

    // Tripletex når organisasjonen fakturerer der, ellers null (da registreres
    // krediteringer bare i portalen).
    public TripletexService? TripletexForKreditering()
    {
        okonomi.Oppdater();
        return okonomi is { Type: Models.OkonomisystemType.Tripletex, KanSende: true } ? tripletexOppslag.Lag(tenant.Current) : null;
    }

    private bool BrukerPowerOffice()
    {
        okonomi.Oppdater();
        return okonomi.Type == Models.OkonomisystemType.PowerOffice;
    }

    private TripletexSyncService Tripletex() => new(db, tripletexOppslag.Lag(tenant.Current));

    private PowerOfficeSyncService PowerOffice() => new(db, powerOfficeOppslag.Lag(tenant.Current));

    public Task<(bool Ok, string? Feilmelding)> SendArbeidsordreAsync(int arbeidsordreId,
        TripletexOverforingsType type = TripletexOverforingsType.AlleLinjer, decimal? akontoBelop = null,
        string? akontoKommentar = null, CancellationToken ct = default, decimal akontoInnestaaende = 0) =>
        BrukerPowerOffice()
            ? PowerOffice().SendArbeidsordreAsync(arbeidsordreId, type, akontoBelop, akontoKommentar, ct, akontoInnestaaende)
            : Tripletex().PushArbeidsordreTilTripletexAsync(arbeidsordreId, type, akontoBelop, akontoKommentar, ct, akontoInnestaaende);

    public Task<(bool Ok, string? Feilmelding)> SendAkontoAsync(int akontoId, decimal belop, decimal innestaaende = 0, CancellationToken ct = default) =>
        BrukerPowerOffice()
            ? PowerOffice().SendAkontoAsync(akontoId, belop, innestaaende, ct)
            : Tripletex().PushAkontoTilTripletexAsync(akontoId, belop, innestaaende, ct);
}
