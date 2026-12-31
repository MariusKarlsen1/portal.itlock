namespace PortalItlock.Web.Services;

/// Sti til en mappe på PC-en eller en nettverksdisk, brukt som lenke på prosjektet.
public static class Mappesti
{
    /// Stien uten anførselstegn («Kopier som bane» i Filutforsker), eller null når teksten ikke er en sti.
    public static string? Les(string? tekst)
    {
        var s = (tekst ?? "").Trim().Trim('"').Trim();
        if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            s = Uri.TryCreate(s, UriKind.Absolute, out var u) ? u.LocalPath : "";
        }

        var disk = s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] is '\\' or '/';
        var nettverk = s.Length > 2 && s.StartsWith(@"\\") && s[2] != '\\';
        return (disk || nettverk) && !s.Any(char.IsControl) ? s.Replace('/', '\\') : null;
    }

    /// Navnet på den innerste mappen.
    public static string Navn(string sti) => sti.TrimEnd('\\').Split('\\')[^1] is { Length: > 0 } n ? n : sti;
}
