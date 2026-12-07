using System.Runtime.CompilerServices;

namespace PortalItlock.Web.Tests;

// Samme PDF-oppsett i testene som i appen.
internal static class PdfOppsettInit
{
    [ModuleInitializer]
    internal static void Init() => PortalItlock.Web.Services.PdfOppsett.Init();
}
