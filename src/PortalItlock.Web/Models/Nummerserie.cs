namespace PortalItlock.Web.Models;

// Felles nummerserie for tilbud og ordre (én rad). Neste = neste ledige nummer.
public class Nummerserie
{
    public int Id { get; set; }
    public int Neste { get; set; }
}

// Avdeling en ordre føres på («Kredittsalg Kristiansand»). Organisasjonen lager sine
// egne. Salg i kassa er alltid «Salg over disk».
public class Avdeling
{
    public int Id { get; set; }
    public required string Navn { get; set; }
    // Fjernet, men brukt på ordre: kan ikke velges, men står fortsatt i rapporten.
    public bool Fjernet { get; set; }
}
