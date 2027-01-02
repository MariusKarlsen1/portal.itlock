namespace PortalItlock.Web.Models;

// Utstyr på tegning i Elektro: symboler på en plantegning som er koblet til
// produkter, med kabler mellom. Se Services/ElektroTegningService.

public class ElektroTegning
{
    public int Id { get; set; }
    public string Navn { get; set; } = "";
    public int? TilbudId { get; set; }
    public ElektroTilbud? Tilbud { get; set; }
    /// JSON: TegningInnhold.
    public string Innhold { get; set; } = "{}";
    public int AntallUtstyr { get; set; }
    public decimal Sum { get; set; }
    public DateTime OpprettetDato { get; set; }
    public DateTime EndretDato { get; set; }
    /// Øker ved hver lagring, så to som tegner samtidig ikke overskriver hverandre.
    public int Versjon { get; set; }
}

/// Tegningsfilen (TegningId) eller et dokument for hele organisasjonen (uten TegningId).
public class ElektroFil
{
    public int Id { get; set; }
    public int? TegningId { get; set; }
    public ElektroTegning? Tegning { get; set; }
    /// Vedlegg i en e-post fra kunden.
    public int? MeldingId { get; set; }
    /// Bilde på tilbudet, for eksempel fra befaringen.
    public int? TilbudId { get; set; }
    /// Bilde av et produkt i biblioteket. Blir liggende når produktet slettes, fordi sendte tilbud viser det.
    public bool Produktbilde { get; set; }
    public string Navn { get; set; } = "";
    public string ContentType { get; set; } = "";
    public byte[] Data { get; set; } = [];
    public long Storrelse { get; set; }
    public DateTime Dato { get; set; }
}

/// Én rad per organisasjon. JSON: TegneOppsett.
public class ElektroTegneoppsett
{
    public int Id { get; set; }
    public string Innhold { get; set; } = "{}";
}

// ---- Innholdet på en tegning (JSON, camelCase, deles med js/elektroTegning.js) ----

public class TegningInnhold
{
    /// Tegningen er alltid 1400 enheter bred.
    public double B { get; set; } = 1400;
    public double H { get; set; } = 900;
    /// Enheter per meter. 0 = målestokk er ikke satt.
    public double M { get; set; }
    /// Målestokken som er lest fra tegningen, f.eks. 100 for 1:100. 0 = satt for hånd.
    public int Skala { get; set; }
    /// Størrelsen på symbolene.
    public double Str { get; set; } = 1;
    public int Neste { get; set; } = 1;
    public List<TegningUtstyr> Utstyr { get; set; } = [];
    public List<TegningKabel> Kabler { get; set; } = [];
    public List<TegningRom> Rom { get; set; } = [];
    public List<TegningDor> Dorer { get; set; } = [];
    /// Streker som kameraene ikke ser gjennom.
    public List<TegningVegg> Vegger { get; set; } = [];
}

public class TegningUtstyr
{
    public int Id { get; set; }
    public string S { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public string Kode { get; set; } = "";
    public string Navn { get; set; } = "";
    /// Produktet i biblioteket. Null = symbolets standardprodukt.
    public int? P { get; set; }
    public string St { get; set; } = "Ny";
    /// Høyde over gulv i meter.
    public double Hoyde { get; set; }
    public double Rot { get; set; } = 90;
    public double R { get; set; } = 8;
    public double V { get; set; } = 80;
    public string? Merknad { get; set; }
    /// Sikringsskapet utstyret får strøm fra.
    public string? Skap { get; set; }
    public string? Kurs { get; set; }
}

public class TegningVegg
{
    public int Id { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

public class TegningKabel
{
    public int Id { get; set; }
    public int A { get; set; }
    public int B { get; set; }
    public string T { get; set; } = "";
    /// Der kabelen går på tvers (y på tegningen).
    public double Y { get; set; }
    public decimal Ex { get; set; }
    public int Ant { get; set; } = 1;
}

public class TegningRom
{
    public int Id { get; set; }
    public string Navn { get; set; } = "";
    public string Type { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double B { get; set; }
    public double H { get; set; }
    /// Arealet som står på tegningen. Null = regnes ut fra målene.
    public double? M2 { get; set; }
}

public class TegningDor
{
    public double X { get; set; }
    public double Y { get; set; }
    public string Navn { get; set; } = "";
}

// ---- Oppsettet for organisasjonen (JSON) ----

public class TegneOppsett
{
    public List<TegneSymbol> Symboler { get; set; } = [];
    public List<TegneKabel> Kabler { get; set; } = [];
    public List<TegneRegel> Regler { get; set; } = [];
    public decimal Svinn { get; set; } = 10;
    public decimal Takhoyde { get; set; } = 2.7m;
}

public class TegneSymbol
{
    public string Id { get; set; } = "";
    public string Kat { get; set; } = "";
    public string Navn { get; set; } = "";
    public string Kode { get; set; } = "";
    public string Ikon { get; set; } = "";
    public double Hoyde { get; set; }
    public string? Kabel { get; set; }
    /// Symbolet dette kobles til. Null = kobles ikke automatisk.
    public string? Til { get; set; }
    public bool Dekning { get; set; }
    /// Produkter i biblioteket. Det første brukes når ikke noe annet er valgt.
    public List<int> Produkter { get; set; } = [];
}

public class TegneKabel
{
    public string Id { get; set; } = "";
    public string Navn { get; set; } = "";
    public string Farge { get; set; } = "#194783";
    /// Per meter.
    public decimal Kost { get; set; }
    public decimal Timer { get; set; }
}

public class TegneRegel
{
    public string Rom { get; set; } = "";
    public string Symbol { get; set; } = "";
    /// «m2» = én per Tall m², «rom» = Tall per rom, «dor» = Tall per dør.
    public string Per { get; set; } = "rom";
    public decimal Tall { get; set; } = 1;
    public string? Kilde { get; set; }
}
