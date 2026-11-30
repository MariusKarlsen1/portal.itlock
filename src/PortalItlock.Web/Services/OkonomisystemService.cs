using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

// Hvilket økonomisystem organisasjonen fakturerer i, og hva det betyr for
// sidene. Sidene spør denne i stedet for å nevne Tripletex direkte:
//  - Navn: «Tripletex», eller navnet på eget system («Fiken») / «økonomisystemet»
//  - KanSende: ordre og akontoer sendes automatisk (Tripletex eller PowerOffice Go)
//  - ErManuell: fakturaen lages for hånd, og portalen spør om det er fakturert
// Visma legges til her når koblingen er klar.
public sealed class OkonomisystemService(PlatformDbContext platformDb, ITenantContext tenant,
    TripletexNokkelOppslag tripletexOppslag, PowerOfficeNokkelOppslag powerOfficeOppslag)
{
    // En side kan stå åpen lenge (Blazor-kretsen lever så lenge fanen er åpen).
    // Valget og nøklene leses derfor på nytt etter kort tid, så et bytte av
    // økonomisystem gjelder med en gang, også i faner som allerede er åpne.
    private static readonly TimeSpan Levetid = TimeSpan.FromSeconds(15);
    private DateTime _lestUtc = DateTime.MinValue;
    private OkonomisystemType? _valgt;
    private string? _egetNavn;
    private bool _harTripletex;
    private bool _harPowerOffice;

    private void Les(bool tving = false)
    {
        if (!tving && DateTime.UtcNow - _lestUtc < Levetid)
        {
            return;
        }

        _lestUtc = DateTime.UtcNow;
        if (tenant.Current is not { } t)
        {
            return;
        }

        var inn = platformDb.TenantInnstillinger.AsNoTracking()
            .Where(i => i.TenantId == t.Id)
            .Select(i => new { i.Okonomisystem, i.OkonomisystemNavn })
            .FirstOrDefault();
        _valgt = inn?.Okonomisystem;
        _egetNavn = string.IsNullOrWhiteSpace(inn?.OkonomisystemNavn) ? null : inn!.OkonomisystemNavn!.Trim();
        _harTripletex = tripletexOppslag.For(t) is not null;
        _harPowerOffice = powerOfficeOppslag.For(t) is { KlientNokkel.Length: > 0 };
    }

    // Leser valget på nytt nå (rett før noe sendes).
    public void Oppdater() => Les(tving: true);

    public OkonomisystemType Type
    {
        get
        {
            Les();
            return _valgt ?? (_harTripletex ? OkonomisystemType.Tripletex : OkonomisystemType.Ingen);
        }
    }

    // Ordre og akontoer kan sendes rett til systemet.
    public bool KanSende => Type switch
    {
        OkonomisystemType.Tripletex => _harTripletex,
        OkonomisystemType.PowerOffice => _harPowerOffice,
        _ => false
    };

    public bool ErManuell => !KanSende;

    // Kunder og varer kan hentes/synkes fra systemet.
    // (PowerOffice: kundene hentes i bakgrunnen, se PowerOfficeSynkBackgroundService.)
    public bool KanSynke => Type == OkonomisystemType.Tripletex && KanSende;

    public string Navn
    {
        get
        {
            Les();
            return Type switch
            {
                OkonomisystemType.Tripletex => "Tripletex",
                OkonomisystemType.PowerOffice => "PowerOffice",
                OkonomisystemType.Visma => "Visma",
                _ => _egetNavn ?? "økonomisystemet"
            };
        }
    }

    // «i Tripletex», «i Fiken», «i økonomisystemet».
    public string INavn => "i " + Navn;

    public static string Visningsnavn(OkonomisystemType t) => t switch
    {
        OkonomisystemType.Tripletex => "Tripletex",
        OkonomisystemType.PowerOffice => "PowerOffice Go",
        OkonomisystemType.Visma => "Visma",
        _ => "Ingen, fakturerer selv"
    };
}
