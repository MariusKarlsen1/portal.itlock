namespace PortalItlock.Web.Models;

// Den opprinnelige PDF-en til en plantegning. Tegningen vises som bilde (PNG), men
// «Finn dører» trenger teksten og strekene i PDF-en (PlanDorLeser). Egen tabell, så
// PDF-en aldri lastes når tegningen bare skal vises. Bare nyeste revisjon har PDF.
public class PlantegningPdf
{
    public int PlantegningId { get; set; }
    public required byte[] Data { get; set; }
}
