using Microsoft.EntityFrameworkCore;
using PortalItlock.Web.Data;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// Endringene som skal gjøres på flere varer samtidig. Det som er null, røres ikke.
public sealed class Masseendring
{
    public bool? Aktiv { get; set; }
    public bool? Lagervare { get; set; }
    public string? Status { get; set; }              // "komplett", "dobbelsjekk", "ikkekontrollert"
    public int? KomponenttypeId { get; set; }
    public List<int> EkstraTypeIder { get; set; } = [];   // legges til under «Kan også brukes som»
    public bool? Lasplan { get; set; }
    public bool? Forbruksvare { get; set; }
    public bool? IngenRabatt { get; set; }
    public int? MontasjeProsjekt { get; set; }
    public int? MontasjeArbeidsordre { get; set; }
    public string? Beslagslistenavn { get; set; }    // "varenummer" eller "tom"

    public bool Tom => Aktiv is null && Lagervare is null && Status is null && KomponenttypeId is null && EkstraTypeIder.Count == 0 && Lasplan is null
        && Forbruksvare is null && IngenRabatt is null && MontasjeProsjekt is null && MontasjeArbeidsordre is null && Beslagslistenavn is null;
}

public static class Masseoppdatering
{
    public static async Task<int> UtforAsync(ApplicationDbContext db, IReadOnlyCollection<int> ider, Masseendring e)
    {
        if (e.Tom || ider.Count == 0)
        {
            return 0;
        }

        // Alt eller ingenting, så man aldri står igjen med halvparten endret.
        await using var tx = await db.Database.BeginTransactionAsync();
        var antall = 0;
        foreach (var del in ider.Distinct().Chunk(500))
        {
            foreach (var c in await db.Components.Where(c => del.Contains(c.Id)).ToListAsync())
            {
                Endre(c, e);
                antall++;
            }
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return antall;
    }

    public static void Endre(Component c, Masseendring e)
    {
        c.Aktiv = e.Aktiv ?? c.Aktiv;
        if (e.Lagervare is { } lager)
        {
            // Samme som avkryssingen «Lagerstyring» på varen.
            (c.ILagerstyring, c.IkkePaLager) = (lager, !lager);
        }
        if (e.Status is { } status)
        {
            (c.ErKomplett, c.TrengerDobbelsjekk) = (status == "komplett", status == "dobbelsjekk");
        }
        c.ComponentTypeId = e.KomponenttypeId ?? c.ComponentTypeId;
        var nye = e.EkstraTypeIder.Where(t => t != c.ComponentTypeId).Except(c.AndreTyper).ToList();
        if (nye.Count > 0)
        {
            c.AndreTyper = [.. c.AndreTyper, .. nye];
        }
        c.ErSylinder = e.Lasplan ?? c.ErSylinder;
        c.ErForbruksvare = e.Forbruksvare ?? c.ErForbruksvare;
        c.IngenRabattTilgjengelig = e.IngenRabatt ?? c.IngenRabattTilgjengelig;
        c.MontasjeMinutterProsjekt = e.MontasjeProsjekt ?? c.MontasjeMinutterProsjekt;
        c.MontasjeMinutterArbeidsordre = e.MontasjeArbeidsordre ?? c.MontasjeMinutterArbeidsordre;
        if (e.Beslagslistenavn == "varenummer" && !string.IsNullOrWhiteSpace(c.Produktkode))
        {
            c.Beslagslistenavn = c.Produktkode.Trim();
        }
        else if (e.Beslagslistenavn == "tom")
        {
            c.Beslagslistenavn = null;
        }
    }
}
