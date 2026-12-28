using System.ComponentModel.DataAnnotations.Schema;

namespace PortalItlock.Web.Models;

public class Component
{
    public int Id { get; set; }
    public int? ComponentTypeId { get; set; }
    public ComponentType? Type { get; set; }

    public required string Navn { get; set; }
    public string? Navn2 { get; set; }

    // Det som skal stå på beslagslisten i stedet for varenavnet. Tomt = varenavnet.
    public string? Beslagslistenavn { get; set; }

    // Andre komponenttyper varen kan brukes som, f.eks. «12,15» (Låskasse 2 og 3 for en
    // LK411 som vanligvis er Låskasse 1). Kan velges på hver dør, se DorKomponent.Type.
    public string? AndreTypeIder { get; set; }

    [NotMapped]
    public List<int> AndreTyper
    {
        get => (AndreTypeIder ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0 && id != ComponentTypeId).Distinct().ToList();
        set => AndreTypeIder = value.Count == 0 ? null : string.Join(",", value.Distinct());
    }

    // STEP-stolper heter det samme i hele serien; det er varenummeret (ST4002-15) som sier hvilken det er.
    [NotMapped]
    public bool ErStepStolpe => !string.IsNullOrWhiteSpace(Produktkode)
        && Navn.Contains("stolpe", StringComparison.OrdinalIgnoreCase)
        && (new[] { Navn, Produsent, Leverandor, Konsept }.Any(x => x is not null && System.Text.RegularExpressions.Regex.IsMatch(x, @"\bstep\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            || System.Text.RegularExpressions.Regex.IsMatch(Produktkode, @"^\s*ST\s?\d{3,}", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    [NotMapped]
    public string NavnPaaBeslagsliste => !string.IsNullOrWhiteSpace(Beslagslistenavn) ? Beslagslistenavn.Trim()
        : ErStepStolpe ? Produktkode!.Trim() : Navn;
    public string? Produsent { get; set; }
    public string? Konsept { get; set; }
    public string? ProdusentAdresse { get; set; }
    public string? ProdusentPostnr { get; set; }
    public string? ProdusentSted { get; set; }
    public string? ProdusentLand { get; set; }
    public string? ProdusentOrgnr { get; set; }
    public string? Produktkode { get; set; }
    public string? Gtin { get; set; }
    public string? Beskrivelse { get; set; }
    public string? Overflate { get; set; }
    public bool ErSylinder { get; set; }

    // Forbruksvare (skruer, plugger, silikon o.l. som ligger i bilen): med på
    // tilbud og faktura, men ikke på plukklisten.
    public bool ErForbruksvare { get; set; }

    public string? Leverandor { get; set; }
    public string? Varegruppe { get; set; }
    public decimal? PrisNetto { get; set; }
    public decimal? PrisVeiledende { get; set; }
    public int? GarantitidManeder { get; set; }

    public int? RabattgruppeId { get; set; }
    public Rabattgruppe? Rabattgruppe { get; set; }

    // Sperrer kunderabatt (KundeRabatt) på denne varen i tilbud - både
    // auto-utfylling og manuell inntasting av TilbudLinje.RabattProsent.
    // Se TilbudSkjema.razor: HentKundeRabattProsent/OppdaterLinjePris.
    public bool IngenRabattTilgjengelig { get; set; }
    public List<Produktgruppe> Produktgrupper { get; set; } = [];
    public int? MontasjeMinutterProsjekt { get; set; }
    public int? MontasjeMinutterArbeidsordre { get; set; }
    public int? MontasjeMinutterService { get; set; }

    // Kun relevant for varer med programmerbar elektronikk (låser,
    // adgangskontroll o.l.) - vises derfor skjult bak en "+"-knapp på
    // varekortet i stedet for å ligge synlig på alle varer, se
    // KomponentPanel.razor.
    public int? ProgrammeringstidMinutter { get; set; }

    // Vises som en avkrysning på varekortet - krysses den av vises Batteritype
    // og AntallBatterier slik at montør vet hva som må tas med/skiftes.
    public bool KreverBatterier { get; set; }
    public string? Batteritype { get; set; }
    public int? AntallBatterier { get; set; }

    public string? Enhet { get; set; }
    public bool Aktiv { get; set; } = true;
    // Plassholder for en komponenttype uten valgt produkt, f.eks. «Dørautomatikk –
    // ikke spesifisert». Brukes på befaring/tilbud av serviceavtaler: prisreglene ser
    // bare på typen, og produktet velges senere (Spesifiser komponenter / runden).
    public bool ErPlassholder { get; set; }

    // Egendefinert vare lagt rett på en dør (fritekst). Hører bare til den
    // døra og vises ikke i komponentregisteret eller i varesøket.
    public bool ErEgendefinert { get; set; }

    public bool ILagerstyring { get; set; }
    // Telles aldri på lager (frakt, gebyr o.l.), selv om den selges på en ordre.
    public bool IkkePaLager { get; set; }
    public int Lagerantall { get; set; }
    public int? Minimumsbeholdning { get; set; }

    // Veid snittkost for lagerverdi (lagermodulen). Null = bruk PrisNetto.
    public decimal? Snittkost { get; set; }

    // Selve filene (FDV, montasjeblad, datablad og bilde) ligger i samme tabell,
    // men er skilt ut i ComponentFiler slik at de IKKE lastes hver gang en vare
    // hentes (dører, beslagslister, tilbud osv. - det gjorde sidene trege).
    // Der filene faktisk trengs må spørringen ha .Include(c => c.Filer), ellers
    // er egenskapene under null. Endres de uten at Filer er lastet, nullstilles
    // de andre filene på varen - så Include(c => c.Filer) også ved lagring.
    public ComponentFiler? Filer { get; set; }

    private ComponentFiler SikreFiler() => Filer ??= new ComponentFiler { Id = Id };

    [NotMapped] public byte[]? FdvData { get => Filer?.FdvData; set => SikreFiler().FdvData = value; }
    public string? FdvFilnavn { get; set; }
    public string? FdvContentType { get; set; }

    // Flere FDV-dokumenter utover hoveddokumentet over - se
    // Models/ComponentFdvDokument.cs.
    public List<ComponentFdvDokument> FdvDokumenter { get; set; } = [];

    [NotMapped] public byte[]? MontasjebladData { get => Filer?.MontasjebladData; set => SikreFiler().MontasjebladData = value; }
    public string? MontasjebladFilnavn { get; set; }
    public string? MontasjebladContentType { get; set; }

    // Flere montasjeblad utover hoveddokumentet over - se
    // Models/ComponentMontasjebladDokument.cs.
    public List<ComponentMontasjebladDokument> MontasjebladDokumenter { get; set; } = [];

    [NotMapped] public byte[]? DatabladData { get => Filer?.DatabladData; set => SikreFiler().DatabladData = value; }
    public string? DatabladFilnavn { get; set; }
    public string? DatabladContentType { get; set; }

    // Flere datablad utover hoveddokumentet over - se
    // Models/ComponentDatabladDokument.cs.
    public List<ComponentDatabladDokument> DatabladDokumenter { get; set; } = [];

    // Vist på vare-panelet og som hover-forhåndsvisning i tilbud, se
    // /komponent/{id}/bilde. BildeStorrelse er brukerens ønskede
    // visningsstørrelse i piksler (høyeste/breddeste kant) - null gir
    // standardstørrelsen definert i CSS.
    [NotMapped] public byte[]? BildeData { get => Filer?.BildeData; set => SikreFiler().BildeData = value; }
    public string? BildeFilnavn { get; set; }
    public string? BildeContentType { get; set; }
    public int? BildeStorrelse { get; set; }

    // Inntektskontoen varen skal bokføres på ved salg - portalens eget
    // kontoregister (Models/Inntektskonto.cs), ikke hentet fra Tripletex.
    // Brukes av ArbeidsordreOkonomiBeregner til å gruppere Resultatrapporten.
    public int? InntektskontoId { get; set; }
    public Inntektskonto? Inntektskonto { get; set; }

    // Manuelt satt via "Komplett"/"Dobbelsjekk"-knappene på varekortet - gir
    // grønn/oransj sirkel foran Rediger-knappen på vareregisteret, se
    // Komponenter.razor. Rent visuelt hjelpemiddel, brukes ikke i logikk.
    public bool ErKomplett { get; set; }
    public bool TrengerDobbelsjekk { get; set; }

    public List<PackageComponent> Pakker { get; set; } = [];

    // Leverandørene som selger denne varen, hver med sitt eget varenummer og
    // pris - se Models/ComponentLeverandor.cs og Services/LeverandorSync.cs.
    // Leverandor/Produktkode/PrisNetto over speiler alltid den som har
    // ErStandard=true her.
    public List<ComponentLeverandor> Leverandorer { get; set; } = [];
}
