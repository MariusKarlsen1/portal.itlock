namespace PortalItlock.Web.Models;

public class Dor
{
    public int Id { get; set; }
    public int ProsjektId { get; set; }
    public Prosjekt? Prosjekt { get; set; }

    public int? PlantegningId { get; set; }
    public Plantegning? Plantegning { get; set; }

    public required string Dornummer { get; set; }
    public string? Romnr { get; set; }
    public string? DorTil { get; set; }

    // Posisjon på plantegningen, i prosent (0-100) av bildets bredde/høyde.
    // Satt først når døren er plassert på en tegning.
    public double? PosX { get; set; }
    public double? PosY { get; set; }

    public string? Etasje { get; set; }

    // GlobalId til døra i prosjektets BIM-modell (IFC), så den kan vises og
    // åpnes i 3D. Settes ved import fra modellen.
    public string? IfcGuid { get; set; }
    public string? Sone { get; set; }
    public string? Dortype { get; set; }
    public string? AluProfil { get; set; }
    public bool ToFloyet { get; set; }
    // Holdes lik Bredde x Hoyde (settes når de lagres); vises ikke som eget felt lenger.
    public string? BxH { get; set; }

    // Målene til visning: bredde × høyde, eller det gamle B x H-feltet om de mangler.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string? MalTekst => Bredde is not null || Hoyde is not null
        ? $"{Bredde?.ToString() ?? "-"} × {Hoyde?.ToString() ?? "-"}"
        : string.IsNullOrWhiteSpace(BxH) ? null : BxH;

    // Kalles når Bredde/Hoyde endres, så B x H-feltet (brukt i eldre eksporter) stemmer.
    public void SynkBxH()
    {
        if (Bredde is not null && Hoyde is not null)
        {
            BxH = $"{Bredde}x{Hoyde}";
        }
    }
    public string? Slagretning { get; set; }
    public string? Notater { get; set; }

    // Beskjed til montøren (vises øverst på beslag, på oversikten og i montørappen),
    // f.eks. hvordan døra skal kobles.
    public string? MontorInfo { get; set; }

    public string? Brann { get; set; }
    public string? Lyd { get; set; }
    public string? Energi { get; set; }
    public bool? FriBredde086 { get; set; }
    public int? Bredde { get; set; }
    public int? Hoyde { get; set; }

    public int? DorIdMalId { get; set; }
    public DorIdMal? DorIdMal { get; set; }

    public MontasjeStatus Status { get; set; } = MontasjeStatus.IkkeStartet;
    public DateTime? MontertDato { get; set; }

    public int? MontertAvBrukerId { get; set; }
    public Bruker? MontertAvBruker { get; set; }

    public DateTime OpprettetDato { get; set; } = DateTime.Now;
    public DateTime? OppdatertDato { get; set; }
    public int? OppdatertAvBrukerId { get; set; }
    public Bruker? OppdatertAvBruker { get; set; }

    public List<DorKomponent> Komponenter { get; set; } = [];
    public List<DorFunksjon> Funksjoner { get; set; } = [];

    // Pakken døren har fått, og hvilke varer (komponent-id-er) og dørfunksjoner
    // som kom fra den (kommalister). Brukes når pakken oppdateres eller byttes,
    // så det gamle fjernes og ingenting blir dobbelt.
    public int? PakkeId { get; set; }
    public string? PakkeKomponentIder { get; set; }
    public string? PakkeFunksjonIder { get; set; }

    // Dørfunksjonene døren får hvis opsjonen tas inn (kommaliste med id-er).
    // Når opsjonsvarene flyttes til beslag, blir de dørens funksjoner.
    public string? OpsjonFunksjonIder { get; set; }

    // Prosjektleder/admin kan frigi døren for montasje selv om tilbudet den ligger i
    // ikke er godkjent ennå (f.eks. muntlig godkjent). Se TilbudDorFordeling.
    public DateTime? FrigittForMontasjeDato { get; set; }
    public string? FrigittForMontasjeAv { get; set; }

    // Valgene på prinsippskissen (JSON, se PrinsippskisseValg). Null = skissen er ikke
    // generert. Selve skissen lagres ikke - den tegnes ut fra beslagene hver gang.
    public string? PrinsippskisseValg { get; set; }
}
