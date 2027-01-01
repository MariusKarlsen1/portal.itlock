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
        Ramme(tittel, $"<main><header class=\"topp\"><h1>{E(org)}</h1></header><section class=\"inn\"><h2>{E(tittel)}</h2><p class=\"mut\">{E(tekst)}</p></section></main>", "");

    internal static string Logo(Tenant? tenant, string navn) => tenant?.LogoData is { Length: > 0 and < 400_000 } l
        ? $"<img class=\"logo\" alt=\"{E(navn)}\" src=\"data:{E(FilSikkerhet.TryggContentType(tenant.LogoContentType ?? "image/png"))};base64,{Convert.ToBase64String(l)}\">"
        : "";

    public static object Meldinger(ElektroTilbud t) => t.Meldinger.Select(m => new { kunde = m.FraKunde, tekst = m.Tekst, tid = m.Tid.ToString("dd.MM.yyyy HH:mm") });

    public static string Side(Tenant? tenant, ElektroTilbud t, ElektroKundeTilbud v, string? svartid, string sti, bool forhandsvis)
    {
        var org = RapportProfil.Fra(tenant);
        var utlopt = ElektroBeregning.ErUtlopt(t.Status, v.GyldigTil, NorskTid.Idag);
        var valgte = ElektroBeregning.Les<ElektroInnhold>(t.Innhold).Tillegg.SelectMany(ElektroBeregning.AlleLinjer).Where(l => l.Valgt).Select(l => l.Id);
        var data = JsonSerializer.Serialize(new
        {
            v, sti, forhandsvis, utlopt, versjon = ElektroService.Versjon(t),
            signert = t.Status == ElektroStatus.Signert ? new { av = t.SignertAv, dato = t.SignertDato?.ToString("dd.MM.yyyy"), oppstart = t.Oppstart, valgte } : null,
            meldinger = Meldinger(t), svartid
        }, Json);
        var logo = Logo(tenant, org.Navn);
        var kontakt = string.IsNullOrWhiteSpace(v.Kontakt) ? org.Navn : v.Kontakt;
        var epost = string.IsNullOrWhiteSpace(v.KontaktEpost) ? org.Epost : v.KontaktEpost;
        var html = $"""
<main>
  <header class="topp">{logo}<small>Tilbud fra</small><h1>{E(org.Navn)}</h1><p><b>{E(v.KundeNavn)}</b></p><p class="svak">{E(v.KundeAdresse)}</p></header>
  <div id="status"></div>
  <section class="inn">
    <div class="kontakt"><span class="av">{E(Initialer(kontakt))}</span><div><b>{E(kontakt)}</b><small>Din kontaktperson</small>
      {(string.IsNullOrWhiteSpace(org.Telefon) ? "" : $"<a href=\"tel:{E(org.Telefon.Replace(" ", ""))}\">{E(org.Telefon)}</a>")}
      {(string.IsNullOrWhiteSpace(epost) ? "" : $"<a href=\"mailto:{E(epost)}\">{E(epost)}</a>")}</div></div>
    <p class="mut midt">Tilbud {v.Nummer}{(v.GyldigTil is { } g ? $" · gyldig til {g:dd.MM.yyyy}" : "")}{(forhandsvis ? "" : $" · <a href=\"{E(sti)}/pdf\">Last ned PDF</a>")}</p>
    <h2>{E(v.Navn)}</h2>
    <p class="tekst">{E(v.Beskrivelse)}</p>
    <p class="mut" id="mva"></p>
    <div id="deler"></div><div id="tillegg"></div><div class="sum" id="sum"></div><div id="forbehold"></div>
    <footer class="mut"><b>{E(org.Navn)}</b><br>{E(org.Bunntekst)}</footer>
  </section>
</main>
<div class="bunn"><b id="total"></b><button type="button" class="kn ik" id="aapneChat" aria-label="Meldinger"><svg viewBox="0 0 24 24"><path d="M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z"/></svg></button><button type="button" class="kn p" id="godta">Godta</button></div>
<div id="lag"></div>
<script type="application/json" id="data">{data}</script>
""";
        return Ramme($"{v.Navn} – {org.Navn}", html, Skript);
    }

    internal static string Initialer(string navn) => string.Concat(navn.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => char.ToUpperInvariant(s[0])));

    internal static string Ramme(string tittel, string innhold, string skript) => $$"""
<!doctype html>
<html lang="no"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover"><meta name="robots" content="noindex, nofollow"><meta name="referrer" content="no-referrer">
<title>{{E(tittel)}}</title>
<style>
:root{--navy:#0F1B33;--ink:#14213D;--mut:#5C667C;--pri:#194783;--kant:#DADDE3;--lys:#F7F7F8}
*{box-sizing:border-box}body{margin:0;font:16px/1.5 "Inter Tight","Segoe UI",system-ui,sans-serif;color:var(--ink);background:#fff}
h1,h2,h3,p{margin:0}button,input,textarea{font:inherit;color:inherit}button{cursor:pointer}:focus-visible{outline:2px solid #5B8DEF;outline-offset:2px}
main{max-width:760px;margin:0 auto;padding-bottom:110px}.mut,small{color:var(--mut);font-size:14px}.midt{text-align:center}a{color:var(--pri)}
.topp{background:linear-gradient(140deg,var(--navy),var(--pri));color:#fff;text-align:center;padding:34px 18px 26px;overflow-wrap:anywhere}.topp h1{font-size:27px;margin-bottom:12px}.topp small,.svak{color:#c5cee0;font-size:14px}
.logo{display:block;max-width:200px;max-height:64px;margin:0 auto 14px;background:#fff;border-radius:10px;padding:8px}
.inn{padding:16px;overflow-wrap:anywhere}.inn h2{font-size:23px;margin:14px 0 4px}.tekst{white-space:pre-line;margin-bottom:12px}
.kontakt{display:flex;gap:14px;align-items:center;background:var(--navy);color:#fff;border-radius:14px;padding:15px;margin-bottom:14px}.kontakt small{display:block;color:#c5cee0}.kontakt a{color:#fff;display:block;font-size:14.5px}.kontakt>div{min-width:0}
.av{width:50px;height:50px;border-radius:50%;background:#E7EEF8;color:var(--pri);display:grid;place-items:center;font-weight:700;flex:none}
.del{border:1px solid var(--kant);border-radius:12px;margin:8px 0;overflow:hidden}.del>button{width:100%;border:0;background:#fff;padding:13px;display:flex;gap:9px;align-items:center;font-weight:700;text-align:left}.del>button:before{content:"";width:8px;height:8px;border:solid;border-width:0 2px 2px 0;transform:rotate(-45deg);flex:none;transition:.15s}.del>button[aria-expanded=true]:before{transform:rotate(45deg)}
.del>button span:last-child,.linje>span:last-child{margin-left:auto;white-space:nowrap}.del>div{padding:2px 13px 10px}.linje{display:flex;gap:12px;padding:9px 0;border-top:1px solid #e8eaee}.linje:first-child{border:0}.linje small{display:block}
.valg{display:flex;gap:12px;align-items:center;border:1px solid var(--kant);border-radius:12px;padding:13px;margin-bottom:8px;cursor:pointer}.valg.pa{border-color:var(--pri);box-shadow:0 0 0 1px var(--pri);background:#f5f8fd}.valg input{width:20px;height:20px;accent-color:var(--pri);flex:none;margin:0}.valg div{flex:1;min-width:0}.valg small{display:block}.valg b:last-child{white-space:nowrap}
h3{font-size:17px;margin:16px 0 8px}.sum{margin:18px 0}.sum p{display:flex;justify-content:space-between;gap:10px;padding:7px 0;border-bottom:1px solid #e8eaee}.sum p:last-child{border:0;font-size:20px;font-weight:800}
.boks{border:1px solid var(--kant);border-radius:12px;padding:14px;margin-bottom:16px}.boks ul{margin:8px 0 0;padding-left:20px}footer{border-top:1px solid var(--kant);padding-top:14px;margin-top:20px}
.bunn{position:fixed;left:0;right:0;bottom:0;background:#fff;border-top:1px solid var(--kant);padding:11px max(16px,calc(50vw - 364px)) calc(11px + env(safe-area-inset-bottom));display:flex;gap:10px;align-items:center}.bunn b{flex:1;line-height:1.25}.bunn b small{font-weight:500;display:block}
.kn{height:44px;border:1px solid #c3c8d1;border-radius:11px;background:#fff;padding:0 17px;font-weight:600;display:inline-flex;align-items:center;justify-content:center;gap:8px;text-decoration:none;color:var(--ink)}.kn.p{background:var(--pri);border-color:var(--pri);color:#fff}.kn:disabled{opacity:.45;cursor:default}.kn.ik{width:44px;padding:0;position:relative}.kn svg{width:21px;height:21px;fill:none;stroke:currentColor;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}
.stripe{padding:13px 16px;text-align:center;font-weight:700}.stripe.ok{background:#E6F3EB;color:#1F6B41}.stripe.ut{background:#FBEAE5;color:#A33A1E}.stripe.fv{background:#E7EEF8;color:var(--pri);font-weight:600;font-size:14px}
.lag{position:fixed;inset:0;background:rgba(15,27,51,.5);display:flex;justify-content:center;align-items:flex-end}.ark{background:#fff;width:min(560px,100%);height:min(720px,100dvh);display:flex;flex-direction:column;border-radius:16px 16px 0 0;overflow:hidden}@media(min-width:600px){.lag{align-items:center}.ark{border-radius:16px} }
.ark header{background:var(--navy);color:#fff;padding:13px 16px;display:flex;justify-content:space-between;align-items:center;gap:10px}.ark header b{display:block}.ark header small{color:#c5cee0}.ark header button{border:0;background:none;color:#fff;font-size:28px;line-height:1;width:40px;height:40px}
.rull{flex:1;overflow:auto;padding:16px}.steg{display:flex;justify-content:center;gap:26px;margin-bottom:16px;font-size:14px;color:var(--mut);text-align:center}.steg i{display:grid;place-items:center;font-style:normal;width:29px;height:29px;border-radius:50%;border:1px solid var(--kant);margin:0 auto 3px;font-weight:700}.steg .na{color:var(--ink);font-weight:700}.steg .na i{background:var(--navy);color:#fff}
.ark .knapper{display:flex;justify-content:space-between;gap:10px;border-top:1px solid var(--kant);padding:12px 16px calc(12px + env(safe-area-inset-bottom))}.bo{max-width:82%;width:fit-content;padding:10px 14px;border-radius:14px;background:#eceff4;margin-bottom:10px;white-space:pre-line;overflow-wrap:anywhere}.bo.meg{background:var(--navy);color:#fff;margin-left:auto}.bo small{display:block;font-size:12px;margin-top:3px}.bo.meg small{color:#c5cee0}
.skriv{display:flex;gap:9px;padding:12px;border-top:1px solid var(--kant)}.skriv input,.felt input{flex:1;width:100%;height:46px;border:1px solid #bfc5cf;border-radius:11px;padding:0 12px;min-width:0}.felt{display:block;font-weight:600;font-size:14.5px;margin-bottom:12px}.felt input{display:block;margin-top:5px;font-weight:400;font-size:16px}
canvas{width:100%;height:150px;border:1px dashed #9aa4b5;border-radius:12px;touch-action:none;display:block;margin:6px 0 4px}.lenk{border:0;background:none;color:var(--pri);padding:4px 0 12px;text-decoration:underline;font-size:14px}.feil{color:#A33A1E;font-weight:600}.kryss{display:flex;gap:10px;margin-top:10px;font-size:14.5px}.kryss input{width:20px;height:20px;flex:none;margin:1px 0 0;accent-color:var(--pri)}
</style></head><body>{{innhold}}{{skript}}</body></html>
""";

    private const string Skript = """
<script>
(function(){
var d=JSON.parse(document.getElementById('data').textContent),v=d.v,$=function(i){return document.getElementById(i)},valgt={},aapen={},steg=0,oppstart='',datoer=['','',''],navn='',frist=false,tegnet=null,mf=v.erPrivat?1.25:1;
var laast=!!d.signert||d.utlopt;
if(d.signert)d.signert.valgte.forEach(function(i){valgt[i]=1});
function e(s){return String(s==null?'':s).replace(/[&<>"']/g,function(c){return{'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]})}
function kr(n){return Math.round(n).toLocaleString('nb-NO')+' kr'}
function ant(n){return n.toLocaleString('nb-NO')}
function linjer(x){return x.linjer.concat.apply(x.linjer,x.rom.map(linjer))}
function runde(n){return Math.floor(n+.5)}
function total(){var s=0;v.deler.forEach(function(x){s+=x.sum});v.tillegg.forEach(function(x){linjer(x).forEach(function(l){if(valgt[l.id])s+=l.pris})});return runde(s*(1-v.rabatt/100))}
function pris(n){return v.visPriser?kr(n*mf):''}
function del(x){var o=aapen[x.id];return '<div class="del"><button type="button" aria-expanded="'+!!o+'" data-del="'+e(x.id)+'"><span>'+e(x.navn)+'</span><span>'+pris(x.sum)+'</span></button>'+(o?'<div>'+x.rom.map(del).join('')+x.linjer.map(function(l){return '<div class="linje"><span>'+e(l.navn)+'<small>'+ant(l.antall)+' stk'+(l.beskrivelse?' · '+e(l.beskrivelse):'')+'</small></span><span>'+pris(l.pris)+'</span></div>'}).join('')+'</div>':'')+'</div>'}
function tillegg(){return v.tillegg.map(function(x){return '<h3>'+e(x.navn)+'</h3>'+linjer(x).map(function(l){return '<label class="valg '+(valgt[l.id]?'pa':'')+'"><input type="checkbox" data-valg="'+e(l.id)+'" '+(valgt[l.id]?'checked ':'')+(laast?'disabled':'')+'><div>'+e(l.navn)+'<small>'+ant(l.antall)+' stk'+(l.beskrivelse?' · '+e(l.beskrivelse):'')+'</small></div><b>'+kr(l.pris*mf*(1-v.rabatt/100))+'</b></label>'}).join('')}).join('')}
function tegn(){
 var t=total();
 $('mva').textContent=v.visPriser||v.tillegg.length?(v.erPrivat?'Prisene er inkl. mva.':'Prisene er eks. mva.'):'';
 $('deler').innerHTML=v.deler.map(del).join('');
 $('tillegg').innerHTML=v.tillegg.length?'<h2>Tillegg du kan velge</h2><p class="mut">Summen endres med en gang.</p>'+tillegg():'';
 $('sum').innerHTML=(v.rabatt?'<p><span>Rabatt</span><span>'+ant(v.rabatt)+' %</span></p>':'')+'<p><span>Sum eks. mva</span><span>'+kr(t)+'</span></p><p><span>Mva 25 %</span><span>'+kr(t*1.25-t)+'</span></p><p><span>Totalt</span><span>'+kr(t*1.25)+'</span></p>';
 $('forbehold').innerHTML=v.forbehold.length?'<div class="boks"><b>Tilbudet forutsetter</b><ul>'+v.forbehold.map(function(f){return '<li>'+e(f)+'</li>'}).join('')+'</ul></div>':'';
 $('total').innerHTML=kr(t*1.25)+'<small>inkl. mva</small>';
 $('status').innerHTML=d.forhandsvis?'<p class="stripe fv">Forhåndsvisning. Slik ser kunden tilbudet.</p>':d.signert?'<p class="stripe ok">Signert av '+e(d.signert.av)+' '+e(d.signert.dato)+'</p>':d.utlopt?'<p class="stripe ut">Tilbudet har gått ut. Skriv til oss hvis du vil ha det likevel.</p>':'';
 $('godta').style.display=laast?'none':'';
}
document.addEventListener('click',function(ev){var b=ev.target.closest('[data-del]');if(b){aapen[b.dataset.del]=!aapen[b.dataset.del];tegn()}});
document.addEventListener('change',function(ev){var i=ev.target.dataset;if(i&&i.valg){if(ev.target.checked)valgt[i.valg]=1;else delete valgt[i.valg];tegn();if(steg)godta()}});
function lukk(){steg=0;chat=false;$('lag').innerHTML='';document.body.style.overflow=''}
function ark(h,u,inn){document.body.style.overflow='hidden';$('lag').innerHTML='<div class="lag"><div class="ark" role="dialog" aria-modal="true" aria-label="'+e(h)+'"><header><div><b>'+e(h)+'</b>'+(u?'<small>'+e(u)+'</small>':'')+'</div><button type="button" id="lukk" aria-label="Lukk">×</button></header>'+inn+'</div></div>';$('lukk').onclick=lukk}
document.addEventListener('keydown',function(ev){if(ev.key==='Escape')lukk()});
function post(hva,data){return fetch(d.sti+'/'+hva,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)}).then(function(r){if(r.status===429)return{ok:false,melding:'Litt for mange forsøk. Vent et minutt og prøv igjen.'};if(!r.ok)throw 0;return r.json()}).catch(function(){return{ok:false,melding:'Fikk ikke kontakt. Sjekk nettet og prøv igjen.'}})}
var chat=false;
function visChat(){chat=true;
 ark('Meldinger',d.svartid,'<div class="rull" id="bobler"></div><form class="skriv"><input id="ny" maxlength="2000" autocomplete="off" placeholder="Skriv en melding" aria-label="Skriv en melding"><button class="kn p">Send</button></form><p class="feil" id="cf" role="alert" style="padding:0 14px 8px"></p>');bobler();
 document.querySelector('.skriv').onsubmit=function(ev){ev.preventDefault();var t=$('ny').value.trim();if(!t)return;if(d.forhandsvis){$('cf').textContent='Kan ikke sende fra forhåndsvisningen.';return}var k=ev.target.querySelector('button');k.disabled=true;post('melding',{tekst:t}).then(function(r){k.disabled=false;if(!r.ok){$('cf').textContent=r.melding;return}$('cf').textContent='';$('ny').value='';hent()})}}
function bobler(){var b=$('bobler');if(!b)return;b.innerHTML=d.meldinger.map(function(m){return '<div class="bo '+(m.kunde?'meg':'')+'">'+e(m.tekst)+'<small>'+e(m.tid)+'</small></div>'}).join('')||'<p class="mut">Har du et spørsmål til tilbudet? Skriv det her.</p>';b.scrollTop=1e6}
function hent(){if(d.forhandsvis)return;fetch(d.sti+'/meldinger').then(function(r){return r.ok?r.json():null}).then(function(m){if(m&&m.length!==d.meldinger.length){d.meldinger=m;bobler()}}).catch(function(){})}
setInterval(function(){if(chat&&!document.hidden)hent()},10000);
var valg=['Så snart som mulig','Kontakt meg for å avtale','Jeg vil foreslå tre datoer'];
function trinn(){return v.tillegg.length?['Tidspunkt','Tillegg','Signer']:['Tidspunkt','Signer']}
function naar(){if(oppstart!==valg[2])return oppstart;var x=datoer.filter(Boolean).map(function(s){return s.split('-').reverse().join('.')});return x.length?'Forslag: '+x.join(', '):''}
function godta(){
 var s=trinn(),na=s[steg-1],inn='';
 if(na==='Tidspunkt')inn='<h3>Når skal jobben gjøres?</h3>'+valg.map(function(x){return '<label class="valg '+(oppstart===x?'pa':'')+'"><input type="radio" name="nar" value="'+e(x)+'" '+(oppstart===x?'checked':'')+'><div>'+e(x)+'</div></label>'}).join('')+(oppstart===valg[2]?datoer.map(function(x,i){return '<label class="felt">Dato '+(i+1)+'<input type="date" data-dato="'+i+'" value="'+e(x)+'"></label>'}).join(''):'');
 else if(na==='Tillegg')inn='<p class="mut">Velg det du vil ha med. Totalt nå: <b>'+kr(total()*1.25)+'</b> inkl. mva</p>'+tillegg();
 else inn='<div class="sum" style="margin-top:0"><p><span>Ønsket oppstart</span><span>'+e(naar())+'</span></p><p><span>Totalt inkl. mva</span><span>'+kr(total()*1.25)+'</span></p></div>'+(v.angrerett?'<div class="boks"><b>Angrerett</b><p class="mut">Du kan angre avtalen innen 14 dager. Angreskjemaet ligger i PDF-en av tilbudet. Du kan også skrive til oss her på siden.</p><label class="kryss"><input type="checkbox" id="fr" '+(frist?'checked':'')+'> <span>Jeg ønsker at arbeidet starter før angrefristen er ute, og forstår at jeg må betale for det som er utført hvis jeg angrer. (Valgfritt)</span></label></div>':'')+'<b>Skriv under med fingeren eller musa</b><canvas id="sig" width="900" height="300" aria-label="Felt for underskrift"></canvas><button type="button" class="lenk" id="tomsig">Tøm feltet</button><label class="felt">Fullt navn<input id="fn" maxlength="120" autocomplete="name" value="'+e(navn)+'"></label><p class="feil" id="sf" role="alert"></p>';
 ark('Godta tilbudet','','<div class="rull"><div class="steg">'+s.map(function(x,i){return '<span class="'+(i+1===steg?'na':'')+'"><i>'+(i+1)+'</i>'+x+'</span>'}).join('')+'</div>'+inn+'</div><div class="knapper"><button type="button" class="kn" id="tb">Tilbake</button><button type="button" class="kn p" id="nx">'+(na==='Signer'?'Godta og signer':'Neste')+'</button></div>');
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
  var k=this;k.disabled=true;f.textContent='';post('signer',{navn:navn,oppstart:naar(),signatur:tegnet,startForFrist:frist,tillegg:Object.keys(valgt),versjon:d.versjon}).then(function(r){if(r.ok)location.reload();else{k.disabled=false;f.textContent=r.melding}})}
}
$('aapneChat').onclick=visChat;$('godta').onclick=function(){steg=1;godta()};
tegn();if(!d.forhandsvis)post('apnet',{});
})();
</script>
""";
}
