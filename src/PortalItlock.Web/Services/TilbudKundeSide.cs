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

    public static string Lag(Tenant? tenant, TilbudSendService.Side s, string sti, string pdf, bool forhandsvis)
    {
        var (org, u) = (RapportProfil.Fra(tenant), s.Utsending);
        var kontakt = string.IsNullOrWhiteSpace(u.SendtAvNavn) ? org.Navn : u.SendtAvNavn;
        var telefon = org.Telefon;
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
<main>
  <header class="topp">{ElektroKundeSide.Logo(tenant, org.Navn)}<small>Tilbud fra</small><h1>{E(org.Navn)}</h1><p><b>{E(u.KundeNavn)}</b></p></header>
  {(stripe.Item1 == "" ? "" : $"<p class=\"stripe {stripe.Item1}\">{E(stripe.Item2)}</p>")}
  <section class="inn">
    <div class="kontakt"><span class="av">{E(ElektroKundeSide.Initialer(kontakt))}</span><div><b>{E(kontakt)}</b><small>Din kontaktperson</small>
      {(string.IsNullOrWhiteSpace(telefon) ? "" : $"<a href=\"tel:{E(telefon.Replace(" ", ""))}\">{E(telefon)}</a>")}
      {(string.IsNullOrWhiteSpace(s.KontaktEpost) ? "" : $"<a href=\"mailto:{E(s.KontaktEpost)}\">{E(s.KontaktEpost)}</a>")}</div></div>
    <p class="mut midt">Tilbud {E(s.Nr)}{(u.GyldigTil is { } g ? $" · gyldig til {g:dd.MM.yyyy}" : "")}</p>
    <h2>{E(u.Tittel)}</h2>
    {(u.Sum > 0 ? $"<div class=\"sum\"><p><span>Sum eks. mva</span><span>{ElektroService.Kr(u.Sum)}</span></p><p><span>Mva 25 %</span><span>{ElektroService.Kr(u.Sum * 1.25m - u.Sum)}</span></p><p><span>Totalt</span><span>{ElektroService.Kr(u.Sum * 1.25m)}</span></p></div>" : "")}
    {(vis ? $"<p><a class=\"kn p hel\" href=\"{E(pdf)}\" target=\"_blank\" rel=\"noopener\">Les hele tilbudet (PDF)</a></p><iframe class=\"pdf\" title=\"Tilbudet\" src=\"{E(pdf)}\" loading=\"lazy\"></iframe>" : "")}
    {(u.Signatur is { } sig && u.SignertDato is { } sd ? $"<div class=\"boks\"><b>Underskrift</b><img class=\"signatur\" alt=\"Underskriften til {E(u.SignertAv)}\" src=\"{E(sig)}\"><p class=\"mut\">{E(u.SignertAv)}, {sd:dd.MM.yyyy}</p></div>" : "")}
    <footer class="mut"><b>{E(org.Navn)}</b><br>{E(org.Bunntekst)}</footer>
  </section>
</main>
<div class="bunn"><b>{(u.Sum > 0 ? $"{ElektroService.Kr(u.Sum * 1.25m)}<small>inkl. mva</small>" : "")}</b><button type="button" class="kn" id="skriv">Spør oss</button>{(kan ? "<button type=\"button\" class=\"kn p\" id=\"godta\">Godta</button>" : "")}</div>
<div id="lag"></div>
<style>.hel{"{"}width:100%{"}"}.pdf{"{"}display:none;width:100%;height:80vh;border:1px solid var(--kant);border-radius:12px;margin-top:14px{"}"}@media(min-width:800px){"{"}.pdf{"{"}display:block{"}"}{"}"}.pdf+.boks{"{"}margin-top:16px{"}"}.signatur{"{"}display:block;max-width:280px;width:100%;margin:8px 0{"}"}.skrivfelt{"{"}width:100%;min-height:130px;border:1px solid #bfc5cf;border-radius:11px;padding:10px 12px;resize:vertical{"}"}</style>
<script>var STI="{E(sti)}",FV={(forhandsvis ? "true" : "false")};</script>
""";
        return ElektroKundeSide.Ramme($"{u.Tittel} – {org.Navn}", html, Skript);
    }

    private const string Skript = """
<script>
(function(){
var $=function(i){return document.getElementById(i)},tegnet=null,navn='';
function lukk(){$('lag').innerHTML='';document.body.style.overflow=''}
function ark(h,inn,knapp){document.body.style.overflow='hidden';$('lag').innerHTML='<div class="lag"><div class="ark" role="dialog" aria-modal="true" aria-label="'+h+'"><header><b>'+h+'</b><button type="button" id="lukk" aria-label="Lukk">×</button></header><div class="rull">'+inn+'<p class="feil" id="sf" role="alert"></p></div><div class="knapper"><button type="button" class="kn" id="tb">Tilbake</button><button type="button" class="kn p" id="nx">'+knapp+'</button></div></div></div>';$('lukk').onclick=$('tb').onclick=lukk}
document.addEventListener('keydown',function(ev){if(ev.key==='Escape')lukk()});
function post(hva,data){return fetch(STI+'/'+hva,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)}).then(function(r){if(r.status===429)return{ok:false,melding:'Litt for mange forsøk. Vent et minutt og prøv igjen.'};if(!r.ok)throw 0;return r.json()}).catch(function(){return{ok:false,melding:'Fikk ikke kontakt. Sjekk nettet og prøv igjen.'}})}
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
function skriv(){
 ark('Spør oss','<label><b>Hva lurer du på?</b><textarea class="skrivfelt" id="ny" maxlength="2000"></textarea></label><p class="mut">Vi svarer deg på e-post.</p>','Send');
 $('ny').focus();
 $('nx').onclick=function(){var f=$('sf'),t=$('ny').value.trim();if(!t){f.textContent='Skriv en melding først.';return}if(FV){f.textContent='Kan ikke sende fra forhåndsvisningen.';return}
  var k=this;k.disabled=true;f.textContent='';post('melding',{tekst:t}).then(function(r){if(!r.ok){k.disabled=false;f.textContent=r.melding;return}document.querySelector('.rull').innerHTML='<h3>Takk! Meldingen er sendt.</h3><p class="mut">Vi svarer deg på e-post.</p>';k.remove();$('tb').textContent='Lukk'})}
}
$('skriv').onclick=skriv;if($('godta'))$('godta').onclick=godta;
if(!FV)post('apnet',{});
})();
</script>
""";
}
