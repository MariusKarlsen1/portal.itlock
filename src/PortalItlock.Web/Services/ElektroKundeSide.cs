using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Kundens side for et elektrotilbud (/e/{organisasjon}-{token}). Ren HTML med
/// litt JavaScript, laget for mobil først. Kunden er ikke innlogget. Siden får
/// bare det som ligger i ElektroKundeTilbud: priser ut, aldri kost eller påslag.
/// Samme side brukes som forhåndsvisning i portalen (forhandsvis = true).
/// </summary>
public static class ElektroKundeSide
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    // Standard koder <, > og &, så teksten ikke kan bryte ut av skriptet.
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.Default };

    public static string Melding(string org, string tittel, string tekst) =>
        Ramme(tittel, $"<main class=\"papir\"><p class=\"mut\">{E(org)}</p><h1>{E(tittel)}</h1><p>{E(tekst)}</p></main>", "");

    /// Toppen av arket, lik «Enkelt tilbud» på PDF: kunden til venstre, firmaet til høyre, så tittel og fakta.
    internal static string Topp(RapportProfil org, PdfLogo? logo, string tittel, IEnumerable<string?> kunde, (string Navn, string? Verdi)[] venstre, (string Navn, string? Verdi)[] hoyre)
    {
        var bilde = logo is null ? null : org.LogoTilSkjerm(logo);
        string Linjer(IEnumerable<string?> l) => string.Concat(l.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => $"<div>{E(s!.Trim())}</div>"));
        string Fakta((string Navn, string? Verdi)[] f) => "<dl>" + string.Concat(f.Where(x => !string.IsNullOrWhiteSpace(x.Verdi)).Select(x => $"<dt>{E(x.Navn)}</dt><dd>{E(x.Verdi)}</dd>")) + "</dl>";
        var telefon = string.IsNullOrWhiteSpace(org.Telefon) ? "" : $"<div>Telefon <a href=\"tel:{E(org.Telefon.Replace(" ", ""))}\">{E(org.Telefon)}</a></div>";
        var epost = string.IsNullOrWhiteSpace(org.Epost) ? "" : $"<div><a href=\"mailto:{E(org.Epost)}\">{E(org.Epost)}</a></div>";
        return $"""
<style>:root{"{"}--pri:{org.TemaHex};--navy:{org.TemaHex}{"}"}</style>
<header class="hode"><div class="til">{Linjer(kunde)}</div><div class="fra">{(bilde is null ? "" : $"<img class=\"logo\" alt=\"{E(org.Navn)}\" src=\"{E(bilde)}\">")}<b>{E(org.Navn)}</b>{Linjer([org.Adresse, org.OrgNr is null ? null : $"Org.nr {org.OrgNr}"])}{telefon}{epost}{Linjer([org.Nettside])}</div></header>
<h1>{E(tittel)}</h1>
<div class="fakta">{Fakta(venstre)}{Fakta(hoyre)}</div>
""";
    }

    /// Toppen i det moderne oppsettet: logoen, og den som har laget tilbudet, med bilde, stilling, telefon og e-post.
    private static string Helt(RapportProfil org, PdfLogo? logo, KundeKontakt? k)
    {
        var l = logo is null ? null : org.LogoTilSkjerm(logo);
        k ??= new(org.Navn, null, org.Telefon, org.Epost, null);
        var tlf = (string.IsNullOrWhiteSpace(k.Telefon) ? org.Telefon : k.Telefon)?.Trim();
        var epost = (string.IsNullOrWhiteSpace(k.Epost) ? org.Epost : k.Epost)?.Trim();
        var initialer = string.Concat(k.Navn.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0])));
        return $"""
<style>:root{"{"}--pri:{org.TemaHex};--navy:{org.TemaHex}{"}"}</style>
<header class="helt"><div class="firma">{(l is null ? $"<b>{E(org.Navn)}</b>" : $"<img alt=\"{E(org.Navn)}\" src=\"{E(l)}\">")}</div>
<div class="person">{(k.Bilde is null ? $"<span class=\"foto\" aria-hidden=\"true\">{E(initialer)}</span>" : $"<img class=\"foto\" alt=\"{E(k.Navn)}\" src=\"{E(k.Bilde)}\">")}<div><b>{E(k.Navn)}</b>{(string.IsNullOrWhiteSpace(k.Stilling) ? "" : $"<span>{E(k.Stilling)}</span>")}{(string.IsNullOrWhiteSpace(tlf) ? "" : $"<a href=\"tel:{E(tlf.Replace(" ", ""))}\">{E(tlf)}</a>")}{(string.IsNullOrWhiteSpace(epost) ? "" : $"<a href=\"mailto:{E(epost)}\">{E(epost)}</a>")}</div></div></header>
""";
    }

    internal static IEnumerable<string?> KundeLinjer(string? navn, string? adresse) => new[] { navn }.Concat((adresse ?? "").Split([',', '\n']));

    public static object Meldinger(ElektroTilbud t) => t.Meldinger.Select(m => new { kunde = m.FraKunde, tekst = m.Tekst, tid = m.Tid.ToString("dd.MM.yyyy HH:mm"), ny = !m.FraKunde && !m.Lest,
        filer = m.Filer.Select(f => new { id = f.Id, navn = f.Navn, bilde = ElektroVedlegg.ErBilde(f.Navn) }) });

    /// Signaturen på et tilbud som er godtatt.
    public sealed record Godtatt(string? Av, DateTime? Dato, string? Oppstart, string? Signatur, IEnumerable<string> Valgte);

    /// Alt siden trenger utenom innholdet. Brukes både av Elektro og av Lås og beslag.
    public sealed record Oppsett(string Nr, string Versjon, Godtatt? Signert, object Meldinger, string? Svartid, bool Utlopt, KundeKontakt? Kontakt,
        string? PdfUrl, bool Ore = false, bool Vedlegg = true, string? Stengt = null);

    public static string Side(Tenant? tenant, ElektroTilbud t, ElektroKundeTilbud v, string? svartid, string sti, bool forhandsvis, PdfLogo? pdfLogo = null, KundeKontakt? kontakt = null)
    {
        var valgte = ElektroBeregning.Les<ElektroInnhold>(t.Innhold).Tillegg.SelectMany(ElektroBeregning.AlleLinjer).Where(l => l.Valgt).Select(l => l.Id);
        return Vis(tenant, v, new(v.Nummer.ToString(), ElektroService.Versjon(t),
            t.Status == ElektroStatus.Signert ? new(t.SignertAv, t.SignertDato, t.Oppstart, t.Signatur, valgte) : null,
            Meldinger(t), svartid, ElektroBeregning.ErUtlopt(t.Status, v.GyldigTil, NorskTid.Idag), kontakt, forhandsvis ? null : $"{sti}/pdf"), sti, forhandsvis, pdfLogo);
    }

    public static string Vis(Tenant? tenant, ElektroKundeTilbud v, Oppsett o, string sti, bool forhandsvis, PdfLogo? pdfLogo = null)
    {
        var org = RapportProfil.Fra(tenant);
        // Når fristen er ute, er tilbudet stengt. Kunden kan fortsatt skrive, og fristen kan forlenges.
        var stengt = o.Utlopt && !forhandsvis;
        if (stengt)
        {
            v = v with { Deler = [], Tillegg = [], Forbehold = [], Bilder = null, Beskrivelse = null };
        }
        var moderne = v.Valg.Moderne;
        var signert = o.Signert;
        var data = JsonSerializer.Serialize(new
        {
            v, vis = v.Valg, sti, forhandsvis, utlopt = o.Utlopt, stengt, laast = o.Stengt, versjon = o.Versjon, ore = o.Ore, vedlegg = o.Vedlegg,
            signert = signert is null ? null : new { av = signert.Av, dato = signert.Dato?.ToString("dd.MM.yyyy"), oppstart = signert.Oppstart, valgte = signert.Valgte },
            meldinger = o.Meldinger, svartid = o.Svartid
        }, Json);
        var topp = moderne ? Helt(org, pdfLogo, o.Kontakt ?? (string.IsNullOrWhiteSpace(v.Kontakt) ? null : new(v.Kontakt, null, null, v.KontaktEpost, null)))
            : Topp(org, pdfLogo, signert is not null ? "Tilbud · signert" : "Tilbud", KundeLinjer(v.KundeNavn, v.KundeAdresse),
                [("Tilbudsnummer", o.Nr), ("Gjelder", v.Navn), ("Vår kontakt", string.IsNullOrWhiteSpace(v.Kontakt) ? org.Navn : v.Kontakt), ("E-post", v.KontaktEpost)],
                [("Dato", (v.Dato ?? NorskTid.Idag).ToString("dd.MM.yyyy")), ("Gyldig til", v.GyldigTil?.ToString("dd.MM.yyyy"))]);
        var tittel = moderne ? $"<h1>{E(v.Navn)}</h1><p class=\"mut under\">{string.Join(" · ", new[] { $"Tilbud {E(o.Nr)}", string.IsNullOrWhiteSpace(v.KundeNavn) ? null : $"til {E(v.KundeNavn)}", v.GyldigTil is { } g ? $"gyldig til {g:dd.MM.yyyy}" : null }.Where(x => x is not null))}</p>" : "";
        var ned = $"<a class=\"kn ned\" {(o.PdfUrl is null ? "" : $"href=\"{E(o.PdfUrl)}\" target=\"_blank\" rel=\"noopener\"")} aria-label=\"Last ned PDF\"><svg viewBox=\"0 0 24 24\"><path d=\"M12 4v11m0 0 4-4m-4 4-4-4M5 20h14\"/></svg><span>Last ned PDF</span></a>";
        var html = $"""
<div id="status"></div>
{(moderne ? topp : "")}<main class="papir{(moderne ? " mod" : "")}">
{(moderne ? tittel : topp)}
  {(string.IsNullOrWhiteSpace(v.Beskrivelse) ? "" : $"<p class=\"tekst\">{E(v.Beskrivelse.Trim())}</p>")}
  <div id="deler"></div><div class="sum" id="sum"></div><div id="tillegg"></div><div id="bilder"></div><div id="forbehold"></div>
  {(signert is not null && !string.IsNullOrWhiteSpace(signert.Signatur) ? $"<h3>Godtatt av kunden</h3><img class=\"signatur\" alt=\"Underskriften til {E(signert.Av)}\" src=\"{E(signert.Signatur)}\"><p><b>{E(signert.Av)}, {signert.Dato:dd.MM.yyyy}</b></p>{(string.IsNullOrWhiteSpace(signert.Oppstart) ? "" : $"<p class=\"mut\">Ønsket oppstart: {E(signert.Oppstart)}</p>")}" : "")}
  <footer>{E(org.Bunntekst)}</footer>
</main>
<div class="bunn"><b id="total"></b>{ned}<button type="button" class="kn" id="aapneChat"><svg viewBox="0 0 24 24"><path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/></svg><span id="chatTekst">Still spørsmål</span><i class="nytt" id="nytt" hidden></i></button><button type="button" class="kn p" id="godta">{(moderne ? "Godta tilbudet" : "Godta")}</button></div>
<div id="lag"></div>
<script type="application/json" id="data">{data}</script>
""";
        return Ramme($"{v.Navn} – {org.Navn}", html, Skript);
    }

    internal static string Ramme(string tittel, string innhold, string skript) => $$"""
<!doctype html>
<html lang="no"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover"><meta name="robots" content="noindex, nofollow"><meta name="referrer" content="no-referrer">
<title>{{E(tittel)}}</title>
<style>
:root{--navy:#1E2430;--ink:#1E2430;--mut:#5B6680;--pri:#194783;--kant:#D9DDE3;--lys:#F7F7F8}
*{box-sizing:border-box}body{margin:0;font:16px/1.5 "Inter Tight","Segoe UI",system-ui,sans-serif;color:var(--ink);background:#ECEDEF}
h1,h2,h3,p{margin:0}button,input,textarea{font:inherit;color:inherit}button{cursor:pointer}:focus-visible{outline:2px solid #5B8DEF;outline-offset:2px}
.mut,small{color:var(--mut);font-size:14px}a{color:var(--pri)}
.papir{max-width:820px;margin:24px auto 120px;background:#fff;padding:52px 56px 34px;box-shadow:0 1px 3px rgba(30,36,48,.12),0 10px 34px rgba(30,36,48,.1);font-size:15px;line-height:1.45;overflow-wrap:anywhere}
.hode{display:flex;justify-content:space-between;gap:24px}.til{padding-top:44px;font-size:16px;min-width:0}.fra{text-align:right;font-size:14px;max-width:55%}.fra b{display:block;font-size:15px}.fra a{color:inherit;text-decoration:none}.logo{display:block;max-width:220px;max-height:56px;margin:0 0 12px auto}
.papir h1{font-size:32px;line-height:1.2;margin:38px 0 12px}.fakta{display:flex;gap:8px 30px;border-left:3px solid var(--pri);padding-left:14px}.fakta dl{display:grid;grid-template-columns:auto 1fr;gap:4px 18px;margin:0;align-content:start}.fakta dl:first-child{flex:1.5}.fakta dl:last-child{flex:1}.fakta dt{color:var(--mut)}.fakta dd{margin:0;font-weight:600;min-width:0}
.tgr{margin:12px 0 6px}.tekst{white-space:pre-line;margin-top:26px}
.tab{width:100%;border-collapse:collapse;margin-top:30px}.tab th,.tab td{text-align:right;padding:5px 0 5px 12px;vertical-align:top;white-space:nowrap}.tab th:first-child,.tab td:first-child{text-align:left;padding-left:0;white-space:normal}.tab th{font-size:14px;border-bottom:1.5px solid var(--ink);padding-bottom:6px}.tab th small,.tab td small{display:block;font-weight:400;font-size:12px}.tab .gr td{font-weight:700;font-size:16px;padding-top:16px}.tab .ds td{border-top:1px solid var(--kant);font-weight:600}.tab .tot td{border-top:1.5px solid var(--ink);font-weight:700;padding-top:9px}.tab .luft td{padding:7px}
h3{font-size:16px;margin:28px 0 8px}.sum{margin-top:16px;border-top:1.5px solid var(--ink)}.sum p{display:flex;justify-content:space-between;gap:10px;padding:6px 0}.sum p:last-child{border-top:1.5px solid var(--ink);font-size:17px;font-weight:700}.medtab{display:none}
.papir ul{margin:4px 0 0;padding-left:20px}.signatur{display:block;max-width:280px;width:100%;margin:8px 0;border-bottom:1px solid var(--ink)}.lastned{margin-top:26px}footer{border-top:1px solid var(--kant);padding-top:12px;margin-top:30px;font-size:12px;color:var(--mut)}.boks{border:1px solid var(--kant);border-radius:12px;padding:14px;margin-bottom:16px}
@media(max-width:640px){.papir{margin:0 0 84px;padding:22px 18px 28px;box-shadow:none}.hode{flex-direction:column-reverse;gap:22px}.til{padding-top:0}.fra{text-align:left;max-width:none}.logo{margin-left:0}.papir h1{font-size:28px;margin-top:24px}.fakta{flex-direction:column}.fakta dl{grid-template-columns:108px 1fr}.pc{display:none!important}.bunn{flex-wrap:wrap}#total{flex:1 1 calc(100% - 60px)!important}#aapneChat,#godta{flex:1 1 40%!important;white-space:nowrap}.ned{width:46px;padding:0!important}.ned span{display:none}.bunn button{flex:1}.papir{margin-bottom:136px!important}.medtab{display:block} }
.valg{display:flex;gap:12px;align-items:center;border:1px solid var(--kant);border-radius:12px;padding:13px;margin-bottom:8px;cursor:pointer}.valg.pa{border-color:var(--pri);box-shadow:0 0 0 1px var(--pri);background:#f5f8fd}.valg input{width:20px;height:20px;accent-color:var(--pri);flex:none;margin:0}.valg div{flex:1;min-width:0}.valg small{display:block}.valg b:last-child{white-space:nowrap}
.boks ul{margin:8px 0 0;padding-left:20px}
.bunn{position:fixed;left:0;right:0;bottom:0;background:#fff;border-top:1px solid var(--kant);padding:11px max(16px,calc(50vw - 410px)) calc(11px + env(safe-area-inset-bottom));display:flex;gap:10px;align-items:center}.bunn b{flex:1;line-height:1.25}.bunn b small{font-weight:500;display:block}
.kn{height:44px;border:1px solid #c3c8d1;border-radius:11px;background:#fff;padding:0 17px;font-weight:600;display:inline-flex;align-items:center;justify-content:center;gap:8px;text-decoration:none;color:var(--ink)}.kn.p{background:var(--pri);border-color:var(--pri);color:#fff}.kn:disabled{opacity:.45;cursor:default}.kn.ik{width:44px;padding:0;position:relative}.kn svg{width:21px;height:21px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.stripe{padding:13px 16px;text-align:center;font-weight:700}.stripe.ok{background:#E6F3EB;color:#1F6B41}.stripe.ut{background:#FBEAE5;color:#A33A1E}.stripe.fv{background:#E7EEF8;color:var(--pri);font-weight:600;font-size:14px}
.lag{position:fixed;inset:0;background:rgba(15,27,51,.5);display:flex;justify-content:center;align-items:flex-end}.ark{background:#fff;width:min(560px,100%);height:min(720px,100dvh);display:flex;flex-direction:column;border-radius:16px 16px 0 0;overflow:hidden}@media(min-width:600px){.lag{align-items:center}.ark{border-radius:16px} }
.ark header{background:var(--navy);color:#fff;padding:13px 16px;display:flex;justify-content:space-between;align-items:center;gap:10px}.ark header b{display:block}.ark header small{color:#c5cee0}.ark header button{border:0;background:none;color:#fff;font-size:28px;line-height:1;width:40px;height:40px}
.rull{flex:1;overflow:auto;padding:16px}.steg{display:flex;justify-content:center;gap:26px;margin-bottom:16px;font-size:14px;color:var(--mut);text-align:center}.steg i{display:grid;place-items:center;font-style:normal;width:29px;height:29px;border-radius:50%;border:1px solid var(--kant);margin:0 auto 3px;font-weight:700}.steg .na{color:var(--ink);font-weight:700}.steg .na i{background:var(--navy);color:#fff}
.rull .sum{margin:0 0 14px}.ark .knapper{display:flex;justify-content:space-between;gap:10px;border-top:1px solid var(--kant);padding:12px 16px calc(12px + env(safe-area-inset-bottom))}.bo{max-width:82%;width:fit-content;padding:10px 14px;border-radius:14px;background:#eceff4;margin-bottom:10px;white-space:pre-line;overflow-wrap:anywhere}.bo.meg{background:var(--navy);color:#fff;margin-left:auto}.bo small{display:block;font-size:12px;margin-top:3px}.bo.meg small{color:#c5cee0}
.helt .firma img{width:190px;box-sizing:border-box;object-fit:contain}.helt{background:var(--navy);color:#fff;padding:22px max(20px,calc(50vw - 410px)) 64px;display:flex;justify-content:space-between;align-items:center;gap:20px}.firma{font-size:18px;min-width:0}.firma img{display:block;background:#fff;border-radius:12px;padding:10px 14px;max-width:220px;max-height:66px}
.person{display:flex;gap:16px;align-items:center;min-width:0}.person b,.person span,.person a{display:block}.person b{font-size:18px;line-height:1.3}.person div>span{opacity:.85;font-size:14.5px;margin-bottom:3px}.person a{color:#fff;text-decoration:none;font-size:14.5px;overflow-wrap:anywhere}.person a:hover{text-decoration:underline}.person .foto{width:92px;height:92px;border-radius:50%;object-fit:cover;flex:none;border:3px solid rgba(255,255,255,.9);display:grid;place-items:center;font-size:30px;font-weight:700;background:rgba(255,255,255,.16)}
.papir.mod{margin-top:-36px;border-radius:20px;padding:34px 38px 26px;position:relative}.papir.mod h1{font-size:30px;margin:0}.mod .under{margin-top:5px}.mod .tekst{margin:18px 0 0;font-size:16px}.mod #deler{margin-top:24px}.mod h3{margin:30px 0 8px;font-size:18px}
.del{border:1px solid var(--kant);border-radius:14px;margin-bottom:9px;overflow:hidden;background:#fff}.del summary{display:flex;gap:12px;align-items:center;padding:15px 17px;cursor:pointer;font-weight:700;font-size:16.5px;list-style:none;background:var(--lys)}.del summary::-webkit-details-marker{display:none}.del summary:before{content:"";width:8px;height:8px;border:solid var(--mut);border-width:0 2px 2px 0;transform:rotate(-45deg);transition:transform .15s;flex:none}.del[open]>summary:before{transform:rotate(45deg)}.del summary span{flex:1;min-width:0}.del summary b{white-space:nowrap}
.del .rom{padding:12px 17px 2px;color:var(--mut);font-weight:700;font-size:14px}.del .li{display:flex;gap:12px;align-items:center;padding:11px 17px;border-top:1px solid #eef0f3}.del .li>div{flex:1;min-width:0}.li small{display:block}.del .li>span{color:var(--mut);white-space:nowrap}.del .li>b{white-space:nowrap;min-width:92px;text-align:right}
.li>img,.tv>img{width:46px;height:46px;border-radius:10px;object-fit:cover;flex:none;background:var(--lys)}.mod .sum{border-top:0;margin-top:18px}.mod .medtab{display:block}
.tg summary>span:last-child{flex:none;text-align:right;font-weight:700}.tg summary small{display:block;font-weight:500}.tv{display:flex;gap:13px;align-items:center;padding:13px 15px;border:1.5px solid transparent;border-top-color:#eef0f3}.tv.pa{border-color:var(--pri);border-radius:12px;background:color-mix(in srgb,var(--pri) 5%,#fff);margin:5px}.tv>div{flex:1;min-width:0}.tv small{display:block}.tv .ps{white-space:nowrap;font-size:14.5px;margin-top:3px}
.tv .h{flex:none;display:grid;gap:7px;justify-items:end}.ant{display:flex;align-items:center;border:1px solid #c3c8d1;border-radius:10px;height:40px;background:#fff;font-size:14.5px}.ant button{border:0;background:none;width:38px;height:38px;font-size:20px;line-height:1}.ant button:disabled{opacity:.35}.ant span{min-width:46px;text-align:center;white-space:nowrap}
.lt{display:flex;gap:10px;align-items:center;min-width:138px;border:1.5px solid #c3c8d1;border-radius:11px;background:#fff;padding:7px 12px;cursor:pointer;line-height:1.25;font-size:14px;text-align:left}.lt b{display:block;font-size:15px;white-space:nowrap}.lt i{width:20px;height:20px;border:1.5px solid #9aa4b5;border-radius:5px;flex:none;display:grid;place-items:center}.lt[aria-pressed=true]{border-color:var(--pri)}.lt[aria-pressed=true] i{background:var(--pri);border-color:var(--pri)}.lt svg{width:14px;height:14px;fill:none;stroke:#fff;stroke-width:3}.lt:disabled{cursor:default}
.ark .tit{text-align:center;font-size:21px;margin:4px 0 18px}.steg{gap:0!important}.steg span{position:relative;flex:0 1 130px}.steg span+span:before{content:"";position:absolute;right:calc(50% + 24px);left:calc(-50% + 24px);top:17px;height:2px;background:var(--kant)}.steg span.ok+span:before{background:var(--pri)}.steg i{width:34px!important;height:34px!important}.steg .na{color:var(--ink);font-weight:700}.steg .ok i{border-color:var(--pri);color:var(--pri)}.ark .del{margin-bottom:12px}
@media(max-width:640px){.helt{flex-direction:column;align-items:flex-start;gap:18px;padding:18px 18px 52px}.firma img{max-width:170px;max-height:52px;padding:8px 11px}.person .foto{width:76px;height:76px;font-size:25px}.papir.mod{margin:-30px 0 0;border-radius:20px 20px 0 0;padding:24px 16px 24px}.papir.mod h1{font-size:25px;margin:0}.del summary,.del .li{padding-left:13px;padding-right:13px}.del .li>b{min-width:0}.tv{flex-wrap:wrap;padding:12px}.tv .h{flex:1 1 100%;display:flex;justify-content:flex-end;flex-wrap:wrap}.steg span{flex:1} }
.nytt{font-style:normal;font-size:12.5px;min-width:21px;height:21px;border-radius:11px;background:#C0392B;color:#fff;display:grid;place-items:center;padding:0 6px}.nytt[hidden]{display:none}#aapneChat.ny{border-color:#C0392B}
.bo .fil{display:flex;gap:7px;align-items:center;margin-top:7px;color:inherit;font-weight:600;font-size:14.5px}.bo .fil svg{width:18px;height:18px;flex:none;fill:none;stroke:currentColor;stroke-width:1.8}.bo .fil img{max-width:100%;max-height:220px;border-radius:9px;display:block;background:#dfe3ea}.valgte{display:flex;flex-wrap:wrap;gap:6px;padding:0 12px}.valgte button{border:1px solid var(--kant);background:var(--lys);border-radius:9px;padding:5px 10px;font-size:14px;max-width:100%;overflow-wrap:anywhere}.vedlegg{position:relative;flex:none;overflow:hidden}.vedlegg input{position:absolute;inset:0;opacity:0;width:100%!important;height:100%!important;cursor:pointer}.vedlegg:focus-within{outline:2px solid #5B8DEF}
.bilder{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:9px}.bilder a,.bilder span{display:grid;place-items:center;border-radius:10px;overflow:hidden;background:var(--lys);border:1px solid var(--kant);aspect-ratio:4/3;color:var(--mut);font-size:14px}.bilder img{width:100%;height:100%;object-fit:cover}
.skriv{display:flex;gap:9px;padding:12px;border-top:1px solid var(--kant)}.skriv #ny,.felt input{flex:1;width:100%;height:46px;border:1px solid #bfc5cf;border-radius:11px;padding:0 12px;min-width:0}.felt{display:block;font-weight:600;font-size:14.5px;margin-bottom:12px}.felt input{display:block;margin-top:5px;font-weight:400;font-size:16px}
canvas{width:100%;height:150px;border:1px dashed #9aa4b5;border-radius:12px;touch-action:none;display:block;margin:6px 0 4px}.lenk{border:0;background:none;color:var(--pri);padding:4px 0 12px;text-decoration:underline;font-size:14px}.feil{color:#A33A1E;font-weight:600}.kryss{display:flex;gap:10px;margin-top:10px;font-size:14.5px}.kryss input{width:20px;height:20px;flex:none;margin:1px 0 0;accent-color:var(--pri)}
</style></head><body>{{innhold}}{{skript}}</body></html>
""";

    private const string Skript = """
<script>
(function(){
var d=JSON.parse(document.getElementById('data').textContent),v=d.v,vis=d.vis,kol=vis.belop||vis.delsum,$=function(i){return document.getElementById(i)},valgt={},steg=0,oppstart='',datoer=['','',''],navn='',frist=false,tegnet=null,mf=v.erPrivat?1.25:1;
var laast=!!d.signert||d.utlopt;
if(d.laast)laast=true;
if(d.signert)d.signert.valgte.forEach(function(i){valgt[i]=1});
function e(s){return String(s==null?'':s).replace(/[&<>"']/g,function(c){return{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]})}
function kr(n){return Math.round(n).toLocaleString('nb-NO')+' kr'}
function ant(n){return n.toLocaleString('nb-NO')}
function stk(y){return y.antallTekst==null?ant(y.antall)+' stk':e(y.antallTekst)}
function bilde(y){return y.bildeId?'<img alt="" loading="lazy" src="'+(d.forhandsvis?'/elektro':d.sti)+'/fil/'+y.bildeId+'" onerror="this.remove()">':''}
function linjer(x){return x.linjer.concat.apply(x.linjer,x.rom.map(linjer))}
function runde(n){return d.ore?Math.round(n*100+1e-6)/100:Math.floor(n+.5)}
function total(){var s=0;v.deler.forEach(function(x){s+=x.sum});v.tillegg.forEach(function(x){linjer(x).forEach(function(l){if(valgt[l.id])s+=l.pris})});return runde(s*(1-v.rabatt/100))}
function kr2(n){return n.toLocaleString('nb-NO',{minimumFractionDigits:2,maximumFractionDigits:2})}
function r2(n){return Math.round(n*100+1e-6)/100}
// Samme tabell og valg som på PDF-en. På mobil skjules kolonnene som ikke får plass (pc).
var EKS=v.erPrivat&&vis.mva?'pc':'',INK=v.erPrivat?'':'pc';
function belop(t){var l=[],b={},s=0,st=null;v.deler.forEach(function(x){l=l.concat(linjer(x))});v.tillegg.forEach(function(x){l=l.concat(linjer(x).filter(function(y){return valgt[y.id]}))});
 l.forEach(function(y){b[y.id]=r2(y.pris*(1-v.rabatt/100));s+=b[y.id];if(!st||y.pris>st.pris)st=y});if(st)b[st.id]=r2(b[st.id]+t-s);return b}
function rad(k,navn,a,enh,rab,b,under){var p=function(x){return x===''?'':kr2(x)},c=function(x,y){return '<td class="'+(y||'')+'">'+x+'</td>'};
 return '<tr class="'+k+'"><td>'+e(navn)+(under&&vis.tekst?'<small>'+e(under)+'</small>':'')+'</td>'+c(a)+(vis.enhetspris?c(p(enh),kol?'pc':''):'')+(vis.rabatt?c(rab,kol?'pc':''):'')+(kol?c(p(b),EKS):'')+(vis.mva?c(k==='ds'||b===''?'':p(r2(b*.25)),'pc')+c(p(b===''?'':b+r2(b*.25)),INK):'')+'</tr>'}
function gruppe(x,over,med,bl){var n=over?over+' – '+x.navn:x.navn,l=x.linjer.filter(med),s=0,h='';
 if(l.length){h='<tr class="gr"><td colspan="7">'+e(n)+'</td></tr>'+l.map(function(y){var b=bl[y.id];s+=b;return rad('',y.navn,ant(y.antall)+' stk',y.antall?r2((vis.rabatt?y.pris:b)/y.antall):'',ant(v.rabatt)+' %',vis.belop?b:'',y.beskrivelse)}).join('')+(vis.delsum?rad('ds','Delsum','','','',s):'')}
 return h+x.rom.map(function(y){return gruppe(y,n,med,bl)}).join('')}
function tabell(t){var bl=belop(t),k=function(a,b,c){return '<th class="'+(c||'')+'">'+a+'<small>'+(b||'&nbsp;')+'</small></th>'};
 return '<table class="tab"><thead><tr><th>Beskrivelse</th>'+k('Antall')+(vis.enhetspris?k('Enh.pris','eks. mva',kol?'pc':''):'')+(vis.rabatt?k('Rabatt','',kol?'pc':''):'')+(kol?k('Beløp','eks. mva',EKS):'')+(vis.mva?k('Mva','25 %','pc')+k('Beløp','inkl. mva',INK):'')+'</tr></thead><tbody>'
 +v.deler.map(function(x){return gruppe(x,'',function(){return 1},bl)}).join('')+v.tillegg.map(function(x){return gruppe(x,'Tillegg',function(l){return valgt[l.id]},bl)}).join('')
 +(vis.mva?'<tr class="luft pc"><td></td></tr>'+rad('tot pc','Sum','','','',t):'')+'</tbody></table>'}
// Moderne oppsett: én rute per del som kan åpnes og lukkes. Privatkunder ser pris inkl. mva.
var lukket={};
document.addEventListener('toggle',function(ev){var g=ev.target.dataset&&ev.target.dataset.g;if(g)lukket[g]=!ev.target.open},true);
function rute(k,start){return 'data-g="'+k+'"'+((k in lukket?!lukket[k]:start)?' open':'')}
function kort(t){var bl=belop(t),p=function(b){return (d.ore?kr2(v.erPrivat?b+r2(b*.25):b):Math.round(v.erPrivat?b*1.25:b).toLocaleString('nb-NO'))+' kr'};
 function li(x,med){return x.linjer.filter(med).map(function(y){var b=bl[y.id],u=(vis.enhetspris&&y.antall&&y.antall!==1?p(r2((vis.rabatt?y.pris:b)/y.antall))+' per stk':''),t2=y.beskrivelse&&vis.tekst?e(y.beskrivelse):'';return '<div class="li">'+bilde(y)+'<div>'+e(y.navn)+(u||t2?'<small>'+[u,t2].filter(Boolean).join(' · ')+'</small>':'')+'</div><span>'+stk(y)+'</span>'+(vis.belop?'<b>'+p(b)+'</b>':'')+'</div>'}).join('')+x.rom.map(function(r){var h=li(r,med);return h?'<div class="rom">'+e(r.navn)+'</div>'+h:''}).join('')}
 var nr=0;
 function del(x,med,navn){var h=li(x,med),s=0;if(!h)return '';linjer(x).filter(med).forEach(function(y){s+=bl[y.id]});return '<details class="del" '+rute('d'+x.id,nr++===0||!(vis.belop||vis.delsum))+'><summary><span>'+e(navn)+'</span>'+(vis.belop||vis.delsum?'<b>'+p(s)+'</b>':'')+'</summary>'+h+'</details>'}
 return v.deler.map(function(x){return del(x,function(){return 1},x.navn)}).join('')+(d.signert?v.tillegg.map(function(x){return del(x,function(l){return valgt[l.id]},'Tillegg: '+x.navn)}).join(''):'')+(vis.belop||vis.delsum||vis.enhetspris?'<p class="mut">Prisene er '+(v.erPrivat?'inkl.':'eks.')+' mva.</p>':'')}
function tp(l){return l.pris*mf*(1-v.rabatt/100)}
function tillegg(hvor){return v.tillegg.map(function(x){var al=linjer(x),sa=0,sv=0;al.forEach(function(l){sa+=tp(l);if(valgt[l.id])sv+=tp(l)});
 return '<details class="del tg" '+rute(hvor+x.id,true)+'><summary><span>'+e(x.navn)+'</span><span>'+kr(sv)+'<small>av '+kr(sa)+'</small></span></summary>'+al.map(function(l){var pa=!!valgt[l.id],i=e(l.id);
  return '<div class="tv '+(pa?'pa':'')+'">'+bilde(l)+'<div><b>'+e(l.navn)+'</b>'+(l.beskrivelse?'<small>'+e(l.beskrivelse)+'</small>':'')+'<p class="ps">'+kr(tp(l)/(l.antall||1))+' per stk'+(l.enhet==null?' · '+ant(l.antall)+' stk':'')+'</p></div><div class="h">'
  +(l.enhet==null?'':'<div class="ant"><button type="button" data-pm="-1" data-l="'+i+'" aria-label="Færre" '+(laast||l.antall<=1?'disabled':'')+'>−</button><span>'+ant(l.antall)+' stk</span><button type="button" data-pm="1" data-l="'+i+'" aria-label="Flere" '+(laast||l.antall>=999?'disabled':'')+'>+</button></div>')
  +'<button type="button" class="lt" data-valg="'+i+'" aria-pressed="'+pa+'" '+(laast?'disabled':'')+'><i>'+(pa?'<svg viewBox="0 0 24 24"><path d="m5 12 5 5L20 7"/></svg>':'')+'</i><span>'+(pa?'Lagt til':'Legg til')+'<b>'+kr(tp(l))+'</b></span></button></div></div>'}).join('')+'</details>'}).join('')}
function tegn(){
 if(d.stengt){$('status').innerHTML='<p class="stripe ut">Tilbudet gikk ut '+new Date(v.gyldigTil).toLocaleDateString('nb-NO')+'</p>';$('deler').innerHTML='<div class="boks" style="margin-top:22px"><h3 style="margin-top:0">Tilbudet er ikke lenger gyldig</h3><p>Er du fortsatt interessert? Skriv til oss, så kan vi åpne det igjen eller lage et nytt.</p></div>';$('sum').style.display='none';$('godta').style.display='none';document.querySelector('.ned').style.display='none';return}
 var t=total();
 $('deler').innerHTML=vis.moderne?kort(t):tabell(t);
 $('sum').className='sum'+(vis.mva?' medtab':'');
 $('sum').innerHTML='<p><span>Sum eks. mva</span><span>'+kr2(t)+'</span></p><p><span>Mva 25 %</span><span>'+kr2(r2(t*.25))+'</span></p><p><span>Sum inkl. mva</span><span>'+kr2(t+r2(t*.25))+'</span></p>';
 $('tillegg').innerHTML=v.tillegg.length&&!d.signert?'<h3>Tillegg du kan velge</h3><p class="mut">Kryss av det du vil ha med, så endres summen. Prisene er '+(v.erPrivat?'inkl.':'eks.')+' mva.</p>'+tillegg('s'):'';
 var bi=vis.bilder===false?[]:(v.bilder||[]);$('bilder').innerHTML=bi.length?'<h3>Bilder</h3><div class="bilder">'+bi.map(function(x,n){return d.forhandsvis?'<span>Bilde '+(n+1)+'</span>':'<a href="'+d.sti+'/fil/'+x+'" target="_blank" rel="noopener"><img loading="lazy" alt="Bilde '+(n+1)+'" src="'+d.sti+'/fil/'+x+'" onerror="this.parentNode.remove()"></a>'}).join('')+'</div>':'';
 $('forbehold').innerHTML=v.forbehold.length?(d.ore?'<h3>Forbehold og betingelser</h3>'+v.forbehold.map(function(f){return '<p>'+e(f)+'</p>'}).join(''):'<h3>Tilbudet forutsetter</h3><ul>'+v.forbehold.map(function(f){return '<li>'+e(f)+'</li>'}).join('')+'</ul>'):'';
 var nt=Object.keys(valgt).length;$('total').innerHTML=kr(t*1.25)+'<small>inkl. mva'+(nt?' og '+nt+' tillegg':'')+'</small>';
 $('status').innerHTML=d.forhandsvis?'<p class="stripe fv">Forhåndsvisning. Slik ser kunden tilbudet.</p>':d.signert?'<p class="stripe ok">Signert av '+e(d.signert.av)+' '+e(d.signert.dato)+'</p>':d.laast?'<p class="stripe ut">'+e(d.laast)+'</p>':d.utlopt?'<p class="stripe ut">Tilbudet har gått ut. Skriv til oss hvis du vil ha det likevel.</p>':'';
 $('godta').style.display=laast?'none':'';
}
// Endrer tillegget, og tegner på nytt uten at siden hopper.
function oppdater(){var r=document.querySelector('.ark .rull'),y=r&&r.scrollTop;tegn();if(steg){godta();document.querySelector('.ark .rull').scrollTop=y}}
document.addEventListener('click',function(ev){var k=ev.target.closest&&ev.target.closest('[data-valg],[data-pm]');if(!k||laast)return;var i=k.dataset.valg||k.dataset.l;
 if(k.dataset.pm)v.tillegg.forEach(function(x){linjer(x).forEach(function(l){if(l.id===i){l.antall=Math.min(999,Math.max(1,l.antall+ +k.dataset.pm));l.pris=Math.floor(l.antall*l.enhet+.5)}})});
 else if(valgt[i])delete valgt[i];else valgt[i]=1;
 var f=(k.dataset.pm?'[data-pm="'+k.dataset.pm+'"][data-l="':'[data-valg="')+i+'"]',ia=!!k.closest('.ark');oppdater();var n=document.querySelector((ia?'.ark ':'#tillegg ')+f);if(n)n.focus({preventScroll:true})});
function lukk(){steg=0;chat=false;$('lag').innerHTML='';document.body.style.overflow=''}
function ark(h,u,inn){document.body.style.overflow='hidden';$('lag').innerHTML='<div class="lag"><div class="ark" role="dialog" aria-modal="true" aria-label="'+e(h)+'"><header><div><b>'+e(h)+'</b>'+(u?'<small>'+e(u)+'</small>':'')+'</div><button type="button" id="lukk" aria-label="Lukk">×</button></header>'+inn+'</div></div>';$('lukk').onclick=lukk}
document.addEventListener('keydown',function(ev){if(ev.key==='Escape')lukk()});
function post(hva,data){return fetch(d.sti+'/'+hva+location.search,data instanceof FormData?{method:'POST',body:data}:{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)}).then(function(r){if(r.status===429)return{ok:false,melding:'Litt for mange forsøk. Vent et minutt og prøv igjen.'};if(!r.ok)throw 0;return r.json()}).catch(function(){return{ok:false,melding:'Fikk ikke kontakt. Sjekk nettet og prøv igjen.'}})}
var chat=false,filer=[],runde30=0;
function visChat(){chat=true;
 ark('Meldinger',d.svartid,'<div class="rull" id="bobler"></div><div class="valgte" id="valgte"></div><form class="skriv"><label class="kn ik vedlegg"'+(d.vedlegg?'':' hidden')+'><svg viewBox="0 0 24 24"><path d="m20.5 11.5-8.4 8.4a5.5 5.5 0 0 1-7.8-7.8l8.4-8.4a3.7 3.7 0 0 1 5.2 5.2l-8.4 8.4a1.8 1.8 0 0 1-2.6-2.6l7.7-7.7"/></svg><input type="file" id="fl" multiple accept="image/jpeg,image/png,image/webp,application/pdf" aria-label="Legg ved bilde eller PDF"></label><input id="ny" maxlength="2000" autocomplete="off" placeholder="Skriv en melding" aria-label="Skriv en melding"><button class="kn p">Send</button></form><p class="feil" id="cf" role="alert" style="padding:0 14px 8px"></p>');bobler();valgte();sett();
 $('fl').onchange=function(){var f=[].slice.call(this.files);this.value='';$('cf').textContent='';f.forEach(function(x){if(x.size>2e7)$('cf').textContent=x.name+' er for stor. Filen kan være på 20 MB.';else if(filer.length>=5)$('cf').textContent='Du kan sende 5 filer om gangen.';else filer.push(x)});valgte()};
 document.querySelector('.skriv').onsubmit=function(ev){ev.preventDefault();var t=$('ny').value.trim();if(!t&&!filer.length)return;if(d.forhandsvis){$('cf').textContent='Kan ikke sende fra forhåndsvisningen.';return}var k=ev.target.querySelector('button');k.disabled=true;k.textContent='Sender';
  var s;if(filer.length){s=new FormData;s.append('tekst',t);filer.forEach(function(x){s.append('filer',x,x.name)})}
  post(s?'vedlegg':'melding',s||{tekst:t}).then(function(r){k.disabled=false;k.textContent='Send';if(!r.ok){if($('cf'))$('cf').textContent=r.melding;return}filer=[];if(chat){$('cf').textContent='';$('ny').value='';valgte()}hent()})}}
function valgte(){var b=$('valgte');if(!b)return;b.innerHTML=filer.map(function(x,n){return '<button type="button" data-n="'+n+'" aria-label="Fjern '+e(x.name)+'">'+e(x.name)+' ×</button>'}).join('');b.querySelectorAll('button').forEach(function(k){k.onclick=function(){filer.splice(+k.dataset.n,1);valgte()}})}
function fil(f){var u=d.sti+'/fil/'+f.id;return '<a class="fil" target="_blank" rel="noopener" href="'+u+'">'+(f.bilde?'<img alt="'+e(f.navn)+'" src="'+u+'">':'<svg viewBox="0 0 24 24"><path d="M14 3H6v18h12V7zM14 3v4h4"/></svg>'+e(f.navn))+'</a>'}
function bobler(){var b=$('bobler');if(!b)return;b.innerHTML=d.meldinger.map(function(m){return '<div class="bo '+(m.kunde?'meg':'')+'">'+(m.fra?'<b>'+e(m.fra)+'</b><br>':'')+e(m.tekst)+m.filer.map(fil).join('')+'<small>'+e(m.tid)+'</small></div>'}).join('')||'<p class="mut">Har du et spørsmål til tilbudet? Skriv det her. '+(d.vedlegg?'Du kan også sende bilder.':'')+'</p>';b.scrollTop=1e6}
function merke(){var n=d.forhandsvis?0:d.meldinger.filter(function(m){return m.ny}).length;$('nytt').hidden=!n;$('nytt').textContent=n;$('aapneChat').className='kn'+(n?' ny':'');$('chatTekst').textContent=n?'Nytt svar':d.meldinger.some(function(m){return m.kunde})?'Meldinger':'Still spørsmål'}
// Kunden har sett svarene når samtalen står åpen.
function sett(){if(!d.forhandsvis&&d.meldinger.some(function(m){return m.ny})){d.meldinger.forEach(function(m){m.ny=false});post('lest',{})}merke()}
function hent(){if(d.forhandsvis)return;fetch(d.sti+'/meldinger').then(function(r){return r.ok?r.json():null}).then(function(m){if(m&&m.length!==d.meldinger.length){d.meldinger=m;bobler();chat?sett():merke()}}).catch(function(){})}
setInterval(function(){if(!document.hidden&&(chat||++runde30%3===0))hent()},10000);
var valg=['Så snart som mulig','Kontakt meg for å avtale','Jeg vil foreslå tre datoer'];
function antall(){var a={};v.tillegg.forEach(function(x){linjer(x).forEach(function(l){if(valgt[l.id]&&l.enhet!=null)a[l.id]=l.antall})});return a}
function trinn(){return v.tillegg.length?['Tidspunkt','Tillegg','Signer']:['Tidspunkt','Signer']}
function naar(){if(oppstart!==valg[2])return oppstart;var x=datoer.filter(Boolean).map(function(s){return s.split('-').reverse().join('.')});return x.length?'Forslag: '+x.join(', '):''}
function godta(){
 var s=trinn(),na=s[steg-1],inn='';
 if(na==='Tidspunkt')inn=valg.map(function(x){return '<label class="valg '+(oppstart===x?'pa':'')+'"><input type="radio" name="nar" value="'+e(x)+'" '+(oppstart===x?'checked':'')+'><div>'+e(x)+'</div></label>'}).join('')+(oppstart===valg[2]?datoer.map(function(x,i){return '<label class="felt">Dato '+(i+1)+'<input type="date" data-dato="'+i+'" value="'+e(x)+'"></label>'}).join(''):'');
 else if(na==='Tillegg')inn='<p class="mut" style="text-align:center;margin-bottom:14px">Velg det du vil ha med. Summen endres med én gang.</p>'+tillegg('a')+'<div class="sum"><p><span>Totalt inkl. mva</span><span>'+kr(total()*1.25)+'</span></p></div>';
 else inn='<div class="sum" style="margin-top:0"><p><span>Ønsket oppstart</span><span>'+e(naar())+'</span></p><p><span>Totalt inkl. mva</span><span>'+kr(total()*1.25)+'</span></p></div>'+(v.angrerett?'<div class="boks"><b>Angrerett</b><p class="mut">Du kan angre avtalen innen 14 dager. Angreskjemaet ligger i PDF-en av tilbudet. Du kan også skrive til oss her på siden.</p><label class="kryss"><input type="checkbox" id="fr" '+(frist?'checked':'')+'> <span>Jeg ønsker at arbeidet starter før angrefristen er ute, og forstår at jeg må betale for det som er utført hvis jeg angrer. (Valgfritt)</span></label></div>':'')+'<b>Skriv under med fingeren eller musa</b><canvas id="sig" width="900" height="300" aria-label="Felt for underskrift"></canvas><button type="button" class="lenk" id="tomsig">Tøm feltet</button><label class="felt">Fullt navn<input id="fn" maxlength="120" autocomplete="name" value="'+e(navn)+'"></label><p class="feil" id="sf" role="alert"></p>';
 ark('Godta tilbudet','','<div class="rull"><h3 class="tit">'+(na==='Tidspunkt'?'Når skal jobben gjøres?':na==='Tillegg'?'Velg tillegg':'Signer tilbudet')+'</h3><div class="steg">'+s.map(function(x,i){return '<span class="'+(i+1===steg?'na':i+1<steg?'ok':'')+'"><i>'+(i+1<steg?'✓':i+1)+'</i>'+x+'</span>'}).join('')+'</div>'+inn+'</div><div class="knapper"><button type="button" class="kn" id="tb">Tilbake</button><button type="button" class="kn p" id="nx">'+(na==='Signer'?'Godta og signer':'Neste')+'</button></div>');
 $('tb').onclick=function(){steg--;steg?godta():lukk()};
 if(na==='Signer')sign();else{$('nx').disabled=na==='Tidspunkt'&&!naar();$('nx').onclick=function(){steg++;godta()};
  document.querySelectorAll('[name=nar]').forEach(function(r){r.onchange=function(){oppstart=r.value;godta()}});
  document.querySelectorAll('[data-dato]').forEach(function(r){r.oninput=function(){datoer[r.dataset.dato]=r.value;$('nx').disabled=!naar()}})}
}
function sign(){var c=$('sig'),x=c.getContext('2d'),p=false;x.lineWidth=5;x.lineCap='round';x.lineJoin='round';x.strokeStyle='#14213D';
 if(tegnet){var im=new Image;im.onload=function(){x.drawImage(im,0,0)};im.src=tegnet}
 function pos(ev){var r=c.getBoundingClientRect();return[(ev.clientX-r.left)*c.width/r.width,(ev.clientY-r.top)*c.height/r.height]}
 c.onpointerdown=function(ev){p=true;c.setPointerCapture(ev.pointerId);x.beginPath();var q=pos(ev);x.moveTo(q[0],q[1])};c.onpointermove=function(ev){if(!p)return;var q=pos(ev);x.lineTo(q[0],q[1]);x.stroke();c.dataset.ja=1};c.onpointerup=c.onpointercancel=function(){p=false;if(c.dataset.ja)tegnet=c.toDataURL('image/png')};
 $('tomsig').onclick=function(){x.clearRect(0,0,c.width,c.height);tegnet=null;delete c.dataset.ja};
 $('fn').oninput=function(){navn=this.value};if($('fr'))$('fr').onchange=function(){frist=this.checked};
 $('nx').onclick=function(){var f=$('sf');if(!tegnet){f.textContent='Skriv under i feltet først.';return}if(navn.trim().length<3){f.textContent='Skriv inn fullt navn.';$('fn').focus();return}if(d.forhandsvis){f.textContent='Kan ikke signeres fra forhåndsvisningen.';return}
  var k=this;k.disabled=true;f.textContent='';post('signer',{navn:navn,oppstart:naar(),signatur:tegnet,startForFrist:frist,tillegg:Object.keys(valgt),antall:antall(),versjon:d.versjon}).then(function(r){if(r.ok)location.reload();else{k.disabled=false;f.textContent=r.melding}})}
}
$('aapneChat').onclick=visChat;$('godta').onclick=function(){steg=1;godta()};
tegn();merke();if(!d.forhandsvis&&/[?&]chat=1/.test(location.search))visChat();if(!d.meldinger.length)hent();if(!d.forhandsvis)post('apnet',{});else{scrollTo(0,+window.name||0);addEventListener('scroll',function(){window.name=String(scrollY)})}
})();
</script>
""";
}
