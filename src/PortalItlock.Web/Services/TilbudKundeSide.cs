using System.Net;
using PortalItlock.Web.Models;

namespace PortalItlock.Web.Services;

/// <summary>
/// Kundens side for et tilbud i Lås og beslag (/t/{organisasjon}-{token}): PDF-en som ble
/// sendt, og «Godta» med signatur. Samme utseende som i Elektro. Brukes også som forhåndsvisning.
/// </summary>
public static class TilbudKundeSide
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Kr(decimal d) => d.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("nb-NO"));

    public static string Lag(Tenant? tenant, TilbudSendService.Side s, string sti, string pdf, bool forhandsvis, PdfLogo? pdfLogo = null, KundeKontakt? person = null)
    {
        var (org, u) = (RapportProfil.Fra(tenant), s.Utsending);
        if (ElektroBeregning.LesVisning(u.KundeVisning) is { } v && (forhandsvis || u.Aktiv))
        {
            return ElektroKundeSide.Vis(tenant, v, new(s.Nr, "", u.SignertDato is null ? null : new(u.SignertAv, u.SignertDato, u.Oppstart, u.Signatur, []), Array.Empty<object>(), null,
                s.Utlopt, person ?? new(u.SendtAvNavn ?? org.Navn, null, null, s.KontaktEpost, null), s.Utlopt && !forhandsvis ? null : pdf, Ore: true, Vedlegg: false,
                Stengt: forhandsvis || u.SignertDato is not null || s.KanSigneres || s.Utlopt ? null : s.Status == EndringsmeldingStatus.Godkjent ? "Tilbudet er godkjent." : "Tilbudet kan ikke godtas lenger. Ta kontakt hvis du lurer på noe."), sti, forhandsvis, pdfLogo);
        }
        var kontakt = string.IsNullOrWhiteSpace(u.SendtAvNavn) ? org.Navn : u.SendtAvNavn;
        var kan = forhandsvis || s.KanSigneres;
        var stripe = forhandsvis ? ("fv", "Forhåndsvisning. Slik ser kunden tilbudet.")
            : u.SignertDato is { } d ? ("ok", $"Godtatt av {u.SignertAv} {d:dd.MM.yyyy}")
            : !u.Aktiv ? ("ut", "Tilbudet er sendt på nytt. Bruk lenken i den nyeste e-posten.")
            : s.Status == EndringsmeldingStatus.Godkjent ? ("ok", "Tilbudet er godkjent.")
            : s.Utlopt ? ("ut", "Tilbudet har gått ut. Skriv til oss hvis du vil ha det likevel.")
            : !kan ? ("ut", "Tilbudet kan ikke godtas lenger. Ta kontakt hvis du lurer på noe.") : ("", "");
        // Gamle utsendinger har ikke PDF lenger.
        var vis = forhandsvis || u.Aktiv;
        var html = $"""
{(stripe.Item1 == "" ? "" : $"<p class=\"stripe {stripe.Item1}\">{E(stripe.Item2)}</p>")}
<main class="papir">
{ElektroKundeSide.Topp(org, pdfLogo, u.SignertDato is null ? "Tilbud" : "Tilbud · signert", ElektroKundeSide.KundeLinjer(u.KundeNavn, null),
    [("Tilbudsnummer", s.Nr), ("Gjelder", u.Tittel), ("Vår kontakt", kontakt), ("E-post", s.KontaktEpost)],
    [("Dato", u.SendtDato.ToString("dd.MM.yyyy")), ("Gyldig til", u.GyldigTil?.ToString("dd.MM.yyyy"))])}
  {(u.Sum > 0 ? $"<div class=\"sum luftig\"><p><span>Sum eks. mva</span><span>{Kr(u.Sum)}</span></p><p><span>Mva 25 %</span><span>{Kr(Math.Round(u.Sum * 0.25m, 2))}</span></p><p><span>Sum inkl. mva</span><span>{Kr(u.Sum + Math.Round(u.Sum * 0.25m, 2))}</span></p></div>" : "")}
  {(vis ? $"<p class=\"lastned\"><a class=\"kn p hel\" href=\"{E(pdf)}\" target=\"_blank\" rel=\"noopener\">Les hele tilbudet (PDF)</a></p><iframe class=\"pdf\" title=\"Tilbudet\" src=\"{E(pdf)}\" loading=\"lazy\"></iframe>" : "")}
  {(u.Signatur is { } sig && u.SignertDato is { } sd ? $"<h3>Godtatt av kunden</h3><img class=\"signatur\" alt=\"Underskriften til {E(u.SignertAv)}\" src=\"{E(sig)}\"><p><b>{E(u.SignertAv)}, {sd:dd.MM.yyyy}</b></p>" : "")}
  <footer>{E(org.Bunntekst)}</footer>
</main>
<div class="bunn"><b>{(u.Sum > 0 ? $"{ElektroService.Kr(u.Sum * 1.25m)}<small>inkl. mva</small>" : "")}</b><button type="button" class="kn" id="aapneChat"><svg viewBox="0 0 24 24"><path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/></svg><span>Meldinger</span><i class="nytt" id="nytt" hidden></i></button>{(kan ? "<button type=\"button\" class=\"kn p\" id=\"godta\">Godta</button>" : "")}</div>
<div id="lag"></div>
<style>.hel{"{"}width:100%{"}"}.pdf{"{"}display:none;width:100%;height:80vh;border:1px solid var(--kant);border-radius:12px;margin-top:14px{"}"}@media(min-width:800px){"{"}.pdf{"{"}display:block{"}"}{"}"}.luftig{"{"}margin-top:28px{"}"}.skriv{"{"}align-items:flex-end{"}"}.skriv textarea{"{"}flex:1;min-width:0;height:72px;border:1px solid #bfc5cf;border-radius:11px;padding:10px 12px;resize:none;font:inherit{"}"}.bo b{"{"}display:block;font-size:13px{"}"}</style>
<script>var STI="{E(sti)}",FV={(forhandsvis ? "true" : "false")};</script>
""";
        return ElektroKundeSide.Ramme($"{u.Tittel} – {org.Navn}", html, Skript);
    }

    private const string Skript = """
<script>
(function(){
var $=function(i){return document.getElementById(i)},tegnet=null,navn='';
function lukk(){chat=false;$('lag').innerHTML='';document.body.style.overflow=''}
function ark(h,inn,knapp){document.body.style.overflow='hidden';$('lag').innerHTML='<div class="lag"><div class="ark" role="dialog" aria-modal="true" aria-label="'+h+'"><header><b>'+h+'</b><button type="button" id="lukk" aria-label="Lukk">×</button></header><div class="rull">'+inn+'<p class="feil" id="sf" role="alert"></p></div><div class="knapper"><button type="button" class="kn" id="tb">Tilbake</button><button type="button" class="kn p" id="nx">'+knapp+'</button></div></div></div>';$('lukk').onclick=$('tb').onclick=lukk}
document.addEventListener('keydown',function(ev){if(ev.key==='Escape')lukk()});
function post(hva,data){return fetch(STI+'/'+hva+location.search,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)}).then(function(r){if(r.status===429)return{ok:false,melding:'Litt for mange forsøk. Vent et minutt og prøv igjen.'};if(!r.ok)throw 0;return r.json()}).catch(function(){return{ok:false,melding:'Fikk ikke kontakt. Sjekk nettet og prøv igjen.'}})}
function godta(){
 ark('Godta tilbudet','<p class="mut">Du godtar tilbudet slik det står i PDF-en.</p><br><b>Skriv under med fingeren eller musa</b><canvas id="sig" width="900" height="300" aria-label="Felt for underskrift"></canvas><button type="button" class="lenk" id="tomsig">Tøm feltet</button><label class="felt">Fullt navn<input id="fn" maxlength="120" autocomplete="name"></label>','Godta og signer');
 $('fn').value=navn;
 var c=$('sig'),x=c.getContext('2d'),p=false;x.lineWidth=5;x.lineCap='round';x.lineJoin='round';x.strokeStyle='#14213D';
 if(tegnet){var im=new Image;im.onload=function(){x.drawImage(im,0,0)};im.src=tegnet}
 function pos(ev){var r=c.getBoundingClientRect();return[(ev.clientX-r.left)*c.width/r.width,(ev.clientY-r.top)*c.height/r.height]}
 c.onpointerdown=function(ev){p=true;c.setPointerCapture(ev.pointerId);x.beginPath();var q=pos(ev);x.moveTo(q[0],q[1])};c.onpointermove=function(ev){if(!p)return;var q=pos(ev);x.lineTo(q[0],q[1]);x.stroke();c.dataset.ja=1};c.onpointerup=c.onpointercancel=function(){p=false;if(c.dataset.ja)tegnet=c.toDataURL('image/png')};
 $('tomsig').onclick=function(){x.clearRect(0,0,c.width,c.height);tegnet=null;delete c.dataset.ja};
 $('fn').oninput=function(){navn=this.value};
 $('nx').onclick=function(){var f=$('sf');if(!tegnet){f.textContent='Skriv under i feltet først.';return}if(navn.trim().length<3){f.textContent='Skriv inn fullt navn.';$('fn').focus();return}if(FV){f.textContent='Kan ikke signeres fra forhåndsvisningen.';return}
  var k=this;k.disabled=true;f.textContent='';post('signer',{navn:navn,signatur:tegnet}).then(function(r){if(r.ok)location.reload();else{k.disabled=false;f.textContent=r.melding}})}
}
var chat=false,ms=[],runde=0;
function e(t){var x=document.createElement('i');x.textContent=t==null?'':t;return x.innerHTML.replace(/"/g,'&quot;')}
function fil(f){var u=STI+'/fil/'+f.id;return '<a class="fil" target="_blank" rel="noopener" href="'+u+'">'+(f.bilde?'<img alt="'+e(f.navn)+'" src="'+u+'">':'<svg viewBox="0 0 24 24"><path d="M14 3H6v18h12V7zM14 3v4h4"/></svg>'+e(f.navn))+'</a>'}
function bobler(){var b=$('bobler');if(!b)return;b.innerHTML=ms.map(function(m){return '<div class="bo '+(m.kunde?'meg':'')+'">'+(m.fra?'<b>'+e(m.fra)+'</b>':'')+e(m.tekst)+(m.filer||[]).map(fil).join('')+'<small>'+e(m.tid)+'</small></div>'}).join('')||'<p class="mut">Har du et spørsmål til tilbudet? Skriv det her. Du får også svaret på e-post.</p>';b.scrollTop=1e6}
function merke(){var n=ms.filter(function(m){return m.ny}).length;$('nytt').hidden=!n;$('nytt').textContent=n;$('aapneChat').className='kn'+(n?' ny':'')}
function sett(){if(ms.some(function(m){return m.ny})){ms.forEach(function(m){m.ny=false});post('lest',{})}merke()}
function hent(){if(FV)return;fetch(STI+'/meldinger').then(function(r){return r.ok?r.json():null}).then(function(m){if(m&&m.length!==ms.length){ms=m;bobler();chat?sett():merke()}}).catch(function(){})}
function visChat(){chat=true;document.body.style.overflow='hidden';
 $('lag').innerHTML='<div class="lag"><div class="ark" role="dialog" aria-modal="true" aria-label="Meldinger"><header><b>Meldinger</b><button type="button" id="lukk" aria-label="Lukk">×</button></header><div class="rull" id="bobler"></div><form class="skriv"><textarea id="ny2" maxlength="2000" placeholder="Skriv en melding" aria-label="Skriv en melding"></textarea><button class="kn p">Send</button></form><p class="feil" id="cf" role="alert" style="padding:0 14px 8px"></p></div></div>';
 $('lukk').onclick=lukk;bobler();sett();
 document.querySelector('.skriv').onsubmit=function(ev){ev.preventDefault();var t=$('ny2').value.trim(),k=ev.target.querySelector('button');if(!t)return;if(FV){$('cf').textContent='Kan ikke sende fra forhåndsvisningen.';return}
  k.disabled=true;k.textContent='Sender';post('melding',{tekst:t}).then(function(r){k.disabled=false;k.textContent='Send';if($('cf'))$('cf').textContent=r.ok?'':r.melding;if(r.ok){if($('ny2'))$('ny2').value='';hent()}})}
}
setInterval(function(){if(!document.hidden&&(chat||++runde%3===0))hent()},10000);
$('aapneChat').onclick=visChat;if(/[?&]chat=1/.test(location.search))visChat();hent();if($('godta'))$('godta').onclick=godta;
if(!FV)post('apnet',{});
})();
</script>
""";
}
