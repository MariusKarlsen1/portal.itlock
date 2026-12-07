namespace PortalItlock.Web.Services;

// Felles oppsett for PDF-motoren (QuestPDF). Fra 2026.9 bruker QuestPDF bare egne
// skrifter og stopper ved manglende tegn; vi beholder den gamle oppførselen så
// PDF-ene ser ut som før og ikke feiler på tegn som mangler i Lato.
public static class PdfOppsett
{
    public static void Init()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true;
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        QuestPDF.Settings.EnableDetailedLayoutErrors = false;
    }
}
