using Microsoft.AspNetCore.Components.Forms;
using PortalItlock.Web.Services;

namespace PortalItlock.Web.Components.Elektro;

public static class ElektroFilLeser
{
    public static async Task<(ElektroService.Vedlegg? Fil, string? Feil)> LesAsync(IBrowserFile f, bool bareBilder)
    {
        if (f.Size > ElektroVedlegg.MaksStorrelse)
        {
            return (null, $"«{f.Name}» er for stor. Filen kan være på 20 MB.");
        }
        try
        {
            await using var inn = f.OpenReadStream(ElektroVedlegg.MaksStorrelse);
            using var minne = new MemoryStream();
            await inn.CopyToAsync(minne);
            var data = minne.ToArray();
            return await Task.Run(() => ElektroVedlegg.Klargjor(f.Name, data, bareBilder));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or Microsoft.JSInterop.JSException)
        {
            return (null, $"«{f.Name}» kunne ikke leses. Prøv igjen.");
        }
    }
}
