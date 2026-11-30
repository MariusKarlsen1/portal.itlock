namespace PortalItlock.Web.Services;

// Sender ferdige arbeidsordre og akontoer til økonomisystemet organisasjonen
// bruker (Tripletex eller PowerOffice Go). Sidene kaller denne, så de ikke
// trenger å vite hvilket system det er.
public sealed class OkonomiOverforing(OkonomisystemService okonomi, TripletexSyncService tripletex, PowerOfficeSyncService powerOffice)
{
    public bool KanSende => okonomi.KanSende;

    public Task<(bool Ok, string? Feilmelding)> SendArbeidsordreAsync(int arbeidsordreId,
        TripletexOverforingsType type = TripletexOverforingsType.AlleLinjer, decimal? akontoBelop = null,
        string? akontoKommentar = null, CancellationToken ct = default) =>
        okonomi.Type == Models.OkonomisystemType.PowerOffice
            ? powerOffice.SendArbeidsordreAsync(arbeidsordreId, type, akontoBelop, akontoKommentar, ct)
            : tripletex.PushArbeidsordreTilTripletexAsync(arbeidsordreId, type, akontoBelop, akontoKommentar, ct);

    public Task<(bool Ok, string? Feilmelding)> SendAkontoAsync(int akontoId, decimal belop, decimal innestaaende = 0, CancellationToken ct = default) =>
        okonomi.Type == Models.OkonomisystemType.PowerOffice
            ? powerOffice.SendAkontoAsync(akontoId, belop, innestaaende, ct)
            : tripletex.PushAkontoTilTripletexAsync(akontoId, belop, innestaaende, ct);
}
