// Tegner prinsippskissen av en dør: sett fra innsiden og fra utsiden.
// Reglene for hva som er med (komponenttype -> del) ligger i Services/PrinsippskisseRegler.cs.
// Her står bare hvordan hver del ser ut og hvor den sitter. Kodene er de samme begge steder.
window.prinsippskisse = (function () {
let S,nr=[],uid='',teller=0;
const esc=t=>String(t??'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'})[c]);
// høyder fra Dørmiljø-tegningene, i cm over ferdig gulv (sirene er ikke på tegningene)
const hoyde=k=>S.h[k],VI=['sir','node','kut','impi','albi'],VU=['port','nokb','kinn','impu','albu'];
const F={gra:['#a7a7a4','#8a8a87'],sh:['#fff','#111']};
const har=k=>S.k.has(k),el=k=>har(k)&&(k=='esl'||S.el.has(k)),SLU=['esl','slutt2','slutt3'],erSol=()=>el('laas1')&&S.typ.laas1=='sol',AUT={karms:'Liten karmoverføring til sikkerhetssensor',v24:'24 V fra brannalarm',knode:'Koblingsnode',stikk:'Stikkontakt 230 V, minst 15 cm over karmen',nett:'Nettverkspunkt med internett',drei:'Dreielager med glideskinne aktiv fløy',dreip:'Dreielager med glideskinne passiv fløy'},pad=()=>S.pt=='pad',PV={bort:'over',opp:'over og opp',stang:'over, opp og ned',pad:'exit pad, opp og ned'},navn=k=>AUT[k]||(k=='pana'?`Panikkbeslag aktiv fløy (${PV[S.pa]})`:k=='pan'&&S.fl=='2'?`Panikkbeslag passiv fløy (${PV[S.pt]})`:k=='pan'?`Panikkbeslag (${PV[S.pa]})`:k=='laas1'&&erSol()?'Solenoidlås':(S.navn[k]||k)+(el(k)&&k!='esl'?` (${S.typ[k]=='sol'?'solenoid':S.typ[k]=='mot'?'motor':'el'})`:''));
// «Vis bare døra»: dørbladet, karmen og det som sitter på dem. Ikke rør og utstyr på vegg
function tegn(v){if(!S.bare)return tegn0(v);const k=S.k,sn=S.sn,bort=[...VI,...VU,'styr','gren',...(S.fl=='1'?['medb','autop']:[])];
 S.sn=sn2()?'2':'1';S.k=new Set([...k].filter(x=>!bort.includes(x)));try{return tegn0(v)}finally{S.k=k;S.sn=sn}}
function tegn0(v){const bare=S.bare;
 const to=S.fl=='2',W=235,P=!to?0:har('pan')&&pad()?150:har('pan')||har('pana')?235:192,T=W+P,H=440,brann=S.fu.includes('Brann')&&(har('mag')||har('maga')||SLU.some(el)),sens=['sen','senh','senk'].some(har),rorNoen=sens||[...VI,...VU,'styr','gren','auto','autop','mag','maga','karm','karm2'].some(har)||SLU.some(el),Y=bare?44:!rorNoen?56:brann?160:138,nV=Math.max(VI.filter(har).length,VU.filter(har).length),rB=38,mH=bare?to?72:120:85,mV=bare?to?72:120:nV?rB+(nV-1)*7+30+(S.vh?to?S.mrk?134:106:S.mrk?122:96:S.mrk?48:20):85,CW=mH+T+mV,CH=Y+H+23,sp=(v=='inn')!=(S.he=='H'),x0=sp?mV:mH,X=u=>sp?x0+T-u:x0+u,far=F[S.st],id=v+uid;
 // magnetlåsen flyttes innover på fløyen når panikkbeslaget eller automatskåten har stang opp i samme hjørne
 // og litt inn når magnetkontakten sitter ytterst ved siden av den
 const mgP=har('skaate')&&har('mk2')?30:har('pan')&&S.pt!='bort'||har('skaate')?28:har('mk2')?17:10,mgA=har(to?'pana':'pan')&&S.pa!='bort'?28:10;
 const slag=S.sl==v,inne=v=='inn',HS=S.au=='HS',aS=HS?slag:!slag,lk1=har('luk')&&!har('auto')&&!har('drei'),lk2=to&&har('lukp')&&!har('autop')&&!har('dreip');let o='',cur='';const y1=214,y2=92,y3=.8*H,yk=250,yo=sens?66:56,koor=to&&har('koor'),pS=koor&&HS&&(har('auto')||har('autop'))?!slag:slag,drei=koor&&har('auto')||har('drei'),dreip=koor&&har('autop')||to&&har('dreip'),dS=HS&&(har('auto')||to&&har('autop'))?!slag:slag,stP=to&&har('pan')&&!pad(),panE=inne&&har(to?'pana':'pan'),snk=har('sen')?'sen':slag?'senh':'senk',her=har(snk),sy=pS&&(koor||lk1||lk2)||dS&&(drei||dreip)||slag&&HS&&(har('auto')||to&&har('autop'))?26:6,kp=k=>har(k)||har(k+'2'),opp=(k,l)=>har(k+'2')&&(l.endsWith('2')||!har(k)),topp2=har('karm2')||to&&har('karmp2');
 const fyll=s=>s=='m'?`url(#s${id})`:s=='i'?INN():far[0];
 const g=(k,f)=>{cur='';f();o+=`<g data-k="${k}"><title>${esc(navn(k))}</title>${cur}</g>`};
 const R=(u,y,w,h,s='d',rx=1.5,ex='')=>cur+=`<rect x="${Math.min(X(u),X(u+w))}" y="${Y+y}" width="${w}" height="${h}" rx="${rx}" fill="${s=='0'?'none':s[0]=='#'?s:fyll(s)}" stroke="#222" stroke-width="1.1" ${s=='i'?'stroke-dasharray="3.5 2.5"':''} ${ex}/>`;
 const C=(u,y,r,f)=>cur+=`<circle cx="${X(u)}" cy="${Y+y}" r="${r}" fill="${f||far[0]}" stroke="#222" stroke-width="1.1"/>`;
 const L=(p,st)=>cur+=`<polyline points="${p.map(q=>X(q[0])+','+(Y+q[1])).join(' ')}" fill="none" stroke="${st||'#222'}" stroke-width="1.2" ${st?'':'stroke-dasharray="5 4"'}/>`;
 // tall ved siden av delen; tynn strek bare når tallet må stå et stykke unna
 let tall='';const t=(k,u,y,p)=>{if(!S.mrk||!(har(k)||AUT[k]))return;let n=nr.indexOf(k);if(n<0)n=nr.push(k)-1;const x=X(u),yy=Y+y;
  tall+=`<g data-k="${k}">${p?`<path d="M${x} ${yy}L${X(p[0])} ${Y+p[1]}" stroke="#fff" stroke-width="3.4"/><path d="M${x} ${yy}L${X(p[0])} ${Y+p[1]}" stroke="#222" stroke-width=".9"/><circle cx="${X(p[0])}" cy="${Y+p[1]}" r="1.8" fill="#222"/>`:''}<circle cx="${x}" cy="${yy}" r="${to?11:9.5}" fill="#fff" stroke="#222" stroke-width="1.1"/><text x="${x}" y="${yy+(to?4.6:4)}" text-anchor="middle">${n+1}</text></g>`};
 // dør og karm
 // liten spalte (sp3) ved låskanten: mot karmen på enfløyet dør, mellom fløyene på tofløyet
 const sp3=3,xl=x0-(!to&&sp?sp3:0),xr=x0+T+(!to&&!sp?sp3:0),xa=xl-26,xb=xr,xc=xb+26,yb=Y+H,ton=(f)=>S.st=='sh'?'#fff':f; // tonet karm med skrå skjøter, hvitt dørblad og terskel
 o+=`<g stroke="#222" stroke-width="1.1"><path d="M${xa} ${yb}V${Y-26}H${xc}V${yb}H${xb}V${Y}H${xl}V${yb}Z" fill="${ton('#e9e6e0')}"/><path d="M${xa} ${Y-26}L${xl} ${Y}M${xc} ${Y-26}L${xb} ${Y}" stroke-width=".8"/><rect x="${xl}" y="${Y}" width="${xr-xl}" height="${H}" fill="#fff"/><path d="M${X(W)} ${Y}v${H}${to?`M${X(W+sp3)} ${Y}v${H}`:''}"/><rect x="${xl}" y="${yb-4}" width="${xr-xl}" height="4" fill="${ton('#c9c6bf')}" stroke-width=".9"/><path d="M${x0-70} ${yb}H${xb+70}" stroke-width="1.6"/></g>`;
 if(slag)for(const y of (sens?topp2?[174,H-80]:[62,108,H-80]:topp2?[6,171,H-80]:[36,82,H-80])){cur='';R(-4,y,8,40);if(to)R(T-4,y,8,40);o+=cur}
 // kabler
 const vegg=(inne?VI:VU).filter(har),us=T+rB+(nV-1)*7+30,hv=k=>k=='port'?23.5:k[0]=='a'?20:14.5,yP={};
 // alltid under hverandre, høyest øverst. Ligger høydene for tett, skyves de fra hverandre, mest nedover
 vegg.sort((a,b)=>hoyde(b)-hoyde(a));{const bl=[];for(const k of vegg){const y=H-hoyde(k)*H/210;let b={m:[[k,0,y]],h:0};b.y=y;bl.push(b);
  while(bl.length>1){const p=bl.at(-2),q=bl.at(-1),pk=p.m.at(-1),av=hv(pk[0])+hv(q.m[0][0])+6;if(p.y+p.h+av<=q.y)break;const d=p.h+av;q.m.forEach(x=>p.m.push([x[0],x[1]+d,x[2]]));p.h=d+q.h;p.y=Math.max(p.m.reduce((s,x)=>s+x[2]-x[1],0)/p.m.length,p.m[0][2]-16);bl.pop()}}
  bl.forEach(b=>b.m.forEach(x=>yP[x[0]]=b.y+x[1]))}
 cur='';const lEl=['laas1','laas2','laas3'].filter(el),yl={laas1:y1,laas2:y2,laas3:y3},mags=[har('mag')&&(to?W+38:W-38),har('maga')&&W-38].filter(Boolean),bokser=inne?['styr','gren'].filter(har):[];
 // hver karmoverføring har alltid kabel til en lås: de elektriske først, ellers låskassen/sluttstykket den hører til
 const kabler=(k,b,elk)=>{if(!kp(k))return[];const l=elk.map(x=>[x,opp(k,x)]);for(const op of [false,true])if(har(k+(op?'2':''))&&!l.some(x=>x[1]==op)){const m=(op?[2,1,3]:[1,3,2]).map(n=>b+n).find(har);if(m)l.push([m,op])}return l};
 const kA=kabler('karm','laas',lEl),karmer=kA.length,ys={esl:y1,slutt1:y1,slutt2:y2,slutt3:y3},sluttEl=SLU.filter(el),kP=to?kabler('karmp','slutt',sluttEl):[];
 if(karmer){kA.forEach(([k,op])=>{const m=W-45,y=yl[k]+(k=='laas3'?-26:op&&k=='laas2'?34:30),b=op?yl.laas2+34:yk+60;L([[9,b],[m,b],[m,y],[W-32,y]])})}
 kP.forEach(([k,op])=>{const y=ys[k]+(stP&&ys[k]==y1?37:22);const b=op?yo+50:yk+60;L([[W+17,y],[T-30,y],[T-30,b],[T-9,b]])});
 // rør: hvert utstyr har sitt eget rør til koblingsnoden over døra, som på Dørmiljø-tegningene
 const c0=T/2,cb=to?54:45,bu=k=>k=='styr'?(to?90:c0-38):(to?318:c0+38),mal=[];
 vegg.forEach((k,i)=>{const v=T+rB+(nV-1-i)*7;mal.push([v,[[v,yP[k]],[us,yP[k]]]])});
 // alt i døra og karmen får rør ned i hjørnet av dørutsparingen: 2 rør på hver side med dørautomatikk, ellers 2 på én side
 // (siden med karmoverføring eller sensor, ellers låssiden)
 const aut=har('auto')||to&&har('autop'),hjorner=aut?[0,1]:karmer||sens?[0]:kP.length||sluttEl.length||mags.length?[1]:[];
 hjorner.forEach(h=>[8,16].forEach(d=>{const u=h?T-d:d; // innenfor den loddrette karmen
  mal.push([u,[[u,-26]]])}));
 bokser.forEach(k=>mal.push([bu(k),[[bu(k),-60]]]));
 if(bare)mal.length=0;
 const rorL=p=>cur+=`<polyline points="${p.map(q=>X(q[0])+','+(Y+q[1])).join(' ')}" fill="none" stroke="#222" stroke-width="2.2" stroke-linejoin="round"/>`;
 if(mal.length){const side=[mal.filter(m=>m[0]<c0-cb).sort((a,b)=>a[0]-b[0]),mal.filter(m=>m[0]>c0+cb).sort((a,b)=>b[0]-a[0])];
  side.forEach((l,s)=>l.forEach(([u,p],i)=>{const y=-113+i*Math.min(7,34/Math.max(1,l.length-1));rorL([[c0+(s?cb:-cb),y],[u,y],...p])}));
  mal.filter(m=>Math.abs(m[0]-c0)<=cb).forEach(([u,p])=>rorL([[u,-74],...p]));
  if(brann){rorL([[c0,-118],[c0,-135]]);t('v24',c0,-146)}}
 o+=cur;
 if(mal.length){g('knode',()=>{R(c0-cb,-118,cb*2,44,S.st=='sh'?'#fff':'#d3d3d1',2);cur+=S.dok?`<text x="${X(c0)}" text-anchor="middle" style="font-size:16px"><tspan x="${X(c0)}" y="${Y-99}">Koblings-</tspan><tspan x="${X(c0)}" y="${Y-81}">node</tspan></text>`:`<text x="${X(c0)}" y="${Y-92}" text-anchor="middle">Koblingsnode</text>`});t('knode',c0-cb+2,-118);
  // stikkontakten hører til dørautomatikken og står på samme side som den
  if(aut&&aS){const q=-34;g('stikk',()=>{R(q-4,-90,28,17,'#fff',2);C(q+4,-81.5,4.2,'#fff');C(q+16,-81.5,4.2,'#fff')});t('stikk',q-16,-81.5)}
  if(inne&&har('port')){g('nett',()=>{R(51,-90,17,17,'#fff',2);R(56,-84,7,6,'#222',0)});t('nett',39,-81.5)}}
 cur='';
 o+=cur;
 // lås
 const ub=!inne&&har('panu'); // utvendig håndtak til panikkbeslaget: skilt med vrider og sylinder i ett
 const skL=har('skilt1')&&!ub&&(!har('laas1')||!har('handtak')&&!panE),wc=skL&&har('wc');
 const laas=(n,y,u2)=>{const a='laas'+n,s=n==1&&har('esl')?'esl':'slutt'+n;if(har(a))g(a,()=>{R(W-37,y-39,34,78,'i',1);R(W-4,y-44,4,88,'#5f5f5c',0);C(W-20,y-18,10,'#fff');if(n==1&&!har('handtak'))C(W-20,y+16,10,'#fff')});if(har(s))g(s,()=>R(W+4,y-44,13,88,'i',1));
  if(n==1&&har('stolpe1'))g('stolpe1',()=>R(W-4,y-42,4,84));
  // skilt til vrideren: langskilt bak vrideren. Blindt, men med rundt hull når døra også har sylinder
  if(n==1&&skL)g('skilt1',()=>{R(W-32,y-36,24,72,'d',4);if(!wc&&(har('syl1u')||har('syl1i')))C(W-20,y-18,9,'#fff')});
  // WC-skilt: ledig (grønn) og opptatt (rød) på utsiden, låsevrider på innsiden
  if(n==1&&wc)g('wc',()=>{const x=X(W-20),v=Y+y-18,sh=S.st=='sh';C(W-20,y-18,9,'#fff');
   cur+=inne?`<rect x="${x-2.4}" y="${v-7}" width="4.8" height="14" rx="2.4" fill="${sh?'#fff':'#5e5e5c'}" stroke="#222" stroke-width="1.1"/>`
    :`<path d="M${x} ${v-6.8}A6.8 6.8 0 0 0 ${x} ${v+6.8}Z" fill="${sh?'#fff':'#1f9d55'}"/><path d="M${x} ${v-6.8}A6.8 6.8 0 0 1 ${x} ${v+6.8}Z" fill="${sh?'#222':'#c8322b'}"/><circle cx="${x}" cy="${v}" r="6.8" fill="none" stroke="#222" stroke-width=".8"/>`});
  else if(n>1&&har('skilt'+n)&&!har(a))g('skilt'+n,()=>R(W-27,y-34,18,68,'d',4)); // skiltet skal ikke dekke låskassen
  const c='syl'+n+(inne?'i':'u');if(har(c)&&!((ub||wc)&&n==1))g(c,()=>n==1&&skL?C(W-20,y-18,9,'#fff'):C(W-20,y-18,10,har(a)?'#fff':0))};
 laas(1,y1);laas(2,y2);laas(3,y3);
 if(har('handtak')&&!panE&&!ub)g('handtak',()=>{ // bøylehåndtak: rundt rør med myke bøyer, festene på midtlinjen til sylinderhullet, med lik avstand over og under låskassen
  const m=X(W-21)-X(W-20),q=(u,v)=>`${X(u)} ${Y+y1+v}`,d=`M${q(W-20,-53)}L${q(W-56,-53)}Q${q(W-66,-53)} ${q(W-66,-43)}L${q(W-66,43)}Q${q(W-66,53)} ${q(W-56,53)}L${q(W-20,53)}`,sh=S.st=='sh';
  for(const [w,c] of sh?[[8.1,'#222'],[5.9,'#fff']]:[[8.1,'#222'],[5.9,'#6b6b69'],[4.7,'#a5a5a2'],[3.2,'#d9d9d7'],[1.5,'#f6f6f5']])cur+=`<path d="${d}" fill="none" stroke="${c}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`});
 if(har('vrider')&&!panE&&!ub)g('vrider',()=>{if(!inne&&har(to?'pana':'pan')&&!har('laas1')&&!har('skilt1'))R(W-31,y1-24,22,62,'d',3); // utvendig betjening på panikkbeslag uten låskasse
  const x=X(W-20),y=Y+y1+16,m=X(W-21)-x,sh=S.st=='sh',p=(u,v)=>`${(x+m*u).toFixed(1)} ${(y+v).toFixed(1)}`,
  gr=(n,l)=>`<linearGradient id="${n}${id}" x1="0" y1="0" x2="0" y2="1">${l.map(([o,c])=>`<stop offset="${o}" stop-color="${c}"/>`).join('')}</linearGradient>`;
  // rund, mørk rosett og et jevnt, rundt rør som buer svakt og har avrundet ende
  cur+=`<defs>${gr('vr',sh?[[0,'#fff']]:[[0,'#7c7c7a'],[1,'#5e5e5c']])}${gr('vh',sh?[[0,'#fff']]:[[0,'#7d7d7b'],[.2,'#d9d9d7'],[.38,'#f6f6f5'],[.62,'#a5a5a2'],[1,'#5a5a58']])}</defs>
<circle cx="${x}" cy="${y}" r="10" fill="url(#vr${id})" stroke="#222" stroke-width="1.1"/>${sh?'':`<circle cx="${x}" cy="${y}" r="8.7" fill="none" stroke="#9a9a97" stroke-width=".7"/>`}
<path d="M${p(0,-3.5)}C${p(15,-2.2)} ${p(30,-2.6)} ${p(46.6,-3.5)}A3.5 3.5 0 0 ${m<0?0:1} ${p(46.6,3.5)}C${p(30,4.5)} ${p(15,4.8)} ${p(0,3.5)}A3.5 3.5 0 0 ${m<0?0:1} ${p(0,-3.5)}Z" fill="url(#vh${id})" stroke="#222" stroke-width="1.1" stroke-linejoin="round"/>`});
 if(ub)g('panu',()=>{
  const m=X(W-21)-X(W-20),sh=S.st=='sh',p=(u,v)=>`${(X(W-20)+m*u).toFixed(1)} ${(Y+y1+v).toFixed(1)}`,f=n=>sh?'#fff':`url(#${n}${id})`,
   gr=(n,l,d)=>`<linearGradient id="${n}${id}" ${d}>${l.map(([o,c])=>`<stop offset="${o}" stop-color="${c}"/>`).join('')}</linearGradient>`;
  if(!sh)cur+=`<defs>${gr('us',[[0,'#8f8f8c'],[.18,'#e6e6e4'],[.6,'#cfcfcc'],[1,'#8a8a87']],'x1="0" y1="0" x2="1" y2="0"')}${gr('uh',[[0,'#8a8a87'],[.25,'#f4f4f2'],[.6,'#b4b4b1'],[1,'#6a6a67']],'x1="0" y1="0" x2="0" y2="1"')}</defs>`;
  cur+=`<rect x="${X(W-20)-12}" y="${Y+y1-34}" width="24" height="76" rx="4" fill="${f('us')}" stroke="#222" stroke-width="1.1"/>`;
  // flat vrider med svak bue, som går ut fra den øvre delen av skiltet og bøyer ned i enden
  cur+=`<path d="M${p(-7,-22)}Q${p(-7,-26)} ${p(-3,-26)}L${p(14,-25)}Q${p(36,-27)} ${p(52,-22)}Q${p(58,-20)} ${p(58,-15.5)}Q${p(58,-11.5)} ${p(54,-12.5)}Q${p(36,-17.5)} ${p(16,-14)}L${p(-3,-11)}Q${p(-7,-11)} ${p(-7,-15)}Z" fill="${f('uh')}" stroke="#222" stroke-width="1.1" stroke-linejoin="round"/>`;
  // profilsylinder nederst
  const x=X(W-20),y=Y+y1+17;cur+=`<path d="M${x-2.6} ${y+4.4}A5.2 5.2 0 1 1 ${x+2.6} ${y+4.4}V${y+13}A2.6 2.6 0 0 1 ${x-2.6} ${y+13}Z" fill="${sh?'#fff':'#5e5e5c'}" stroke="#222" stroke-width="1.1"/><path d="M${x} ${y-2.6}v5.2" stroke="${sh?'#222':'#e9e9e7'}" stroke-width="1.2" stroke-linecap="round"/>`});
 if(inne&&har('nodm'))g('nodm',()=>R(W-75,y1+1,71,30,'0',6,'stroke-dasharray="none"'));
 // panikkbeslag. Stang: hus ved låsekanten, stang tvers over døra og endestykke. e = låsekanten, m = retning inn på fløyen.
 // Bare aktiv fløy (m = -1) har falle som går over i karmen eller den andre fløyen
 const stang=(e,m,b)=>{const r=(a,y,w,h,s,rx)=>R(m>0?e+a:e-a-w,y,w,h,s,rx),q=(a,y)=>`${X(e+m*a)} ${Y+y}`;if(m<0)r(-6,y1+15.5,9,5,'d',1);r(26,y1+12,b-40,12,'d',1);r(b-18,y1+9,9,18,'d',2);
  cur+=`<path d="M${q(4,y1+1)}H${X(e+m*18)}L${q(32,y1+10)}V${Y+y1+26}L${q(18,y1+35)}H${X(e+m*4)}Z" fill="${far[0]}" stroke="#222" stroke-width="1.1" stroke-linejoin="round"/>`};
 // skåtestenger opp og ned med føringer
 // e = låsekanten, m = retning inn på fløyen. hva: bort = ingen, opp = bare opp fra huset, ellers begge veier
 const skaater=(e,m,hva)=>{if(hva=='bort')return;const ned=hva!='opp',r=(a,y,w,h,x)=>R(m>0?e+a:e-a-w,y,w,h,'d',x);r(17,2,6,ned?H-4:y1+12,1);if(S.st!='sh')cur+=`<path d="M${X(e+m*21)} ${Y+4}V${Y+(ned?H-4:y1+12)}" stroke="#e4e4e1" stroke-width="2"/>`;r(15,1,10,14,2);if(ned)r(15,H-16,10,14,2);for(const y of ned?[70,150,300,380]:[70,150])r(14,y,12,5,1.5)};
 // trykkpute på passiv fløy: plate bak låsen midt på fløyen, og en pute som peker bort fra den andre fløyen.
 // Delen snus en halv omgang etter slagretningen: puten er øverst når den peker mot venstre og nederst når den peker mot høyre
 const pc=har('pan')&&!pad()?y1+18:y1,pv=X(W+1)<X(W);
 if(to&&har('panp')&&inne)g('panp',()=>{const sh=S.st=='sh',f=n=>sh?'#fff':`url(#${n}${id})`,p=(d,c,w=1.1)=>cur+=`<path d="${d}" fill="${c}" stroke="#222" stroke-width="${w}" stroke-linejoin="round"/>`;
  if(!sh)cur+=`<defs><linearGradient id="pl${id}"><stop offset="0" stop-color="#b9b9b6"/><stop offset=".5" stop-color="#e4e4e2"/><stop offset="1" stop-color="#b0b0ad"/></linearGradient><linearGradient id="pk${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#a9a9a6"/><stop offset=".3" stop-color="#ededeb"/><stop offset=".7" stop-color="#dcdcda"/><stop offset="1" stop-color="#a3a3a0"/></linearGradient></defs>`;
  cur+=`<g transform="translate(${X(W+21)} ${Y+pc})${pv?'':' rotate(180)'}">`;
  p('M-14 -52H14V52H-8V38H-14Z',f('pl'));
  for(const [x,y] of [[8,-46],[8,46],[-3,46],[8,-28],[8,28]])cur+=`<circle cx="${x}" cy="${y}" r="1.8" fill="${sh?'#fff':'#5e5e5c'}" stroke="#222" stroke-width=".7"/>`;
  p('M-14 -56H2V-20H-14Z',sh?'#fff':'#777774');
  p('M-14 -56H-64Q-72 -56 -72 -48V-28Q-72 -20 -64 -20H-14Z',f('pk'));
  p('M-20 -28H-30L-34 -34H-50L-54 -28H-66','none',.7);
  cur+='</g>'});
 if(har('pan')&&inne)g('pan',()=>{if(!to){skaater(W,-1,S.pa);return stang(W,-1,W)}skaater(W,1,S.pt);if(!pad())return stang(W,1,P);
  // exit pad: sokkel på stangen, buet metallbue foran og en trykkplate som står skrått ut og ned
  const sh=S.st=='sh',q=(u,v)=>`${X(W+20+(u-20)*1.15).toFixed(1)} ${(Y+y1+v*1.15).toFixed(1)}`,ph=(d,f)=>cur+=`<path d="${d}" fill="${sh?'#fff':f}" stroke="#222" stroke-width="1" stroke-linejoin="round"/>`;
  if(!sh)cur+=`<defs><linearGradient id="ph${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#c4c4c1"/><stop offset=".45" stop-color="#f4f4f2"/><stop offset="1" stop-color="#b3b3b0"/></linearGradient><linearGradient id="pp${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#b9b9b6"/><stop offset="1" stop-color="#959592"/></linearGradient></defs>`;
  ph(`M${q(25,-1)}H${X(W+44).toFixed(1)}Q${q(43,-1)} ${q(43.7,.6)}L${q(53.6,23)}Q${q(54.6,26)} ${q(51.5,26)}L${q(37.5,27)}Q${q(35,27)} ${q(34,24.8)}Z`,`url(#pp${id})`);
  ph(`M${q(11,-24)}Q${q(11,-26)} ${q(13,-26)}L${q(19,-26)}Q${q(30,0)} ${q(19,26)}L${q(13,26)}Q${q(11,26)} ${q(11,24)}Z`,'#8d8d8a');
  ph(`M${q(18,-26)}L${q(23,-26)}Q${q(37,0)} ${q(23,26)}L${q(18,26)}Q${q(28,0)} ${q(18,-26)}Z`,`url(#ph${id})`)});
 if(to&&har('pana')&&inne)g('pana',()=>{skaater(W,-1,S.pa);stang(W,-1,W)});
 if(to&&har('skaate'))g('skaate',()=>{R(W+5,6,10,48,'i');har('slutt3')?R(W+5,H-40,10,34,'i'):R(W+5,H-54,10,48,'i')});
 if(to&&har('medb')&&inne)g('medb',()=>R(W-10,.17*H,26,8));
 // topp
 if(slag&&har('klemb'))g('klemb',()=>R(6,26,6,H-34));
 // dørlukkere og koordinator sitter på hengselsiden, men koordinatoren går til karmsiden når automatikken står på hengselsiden
 // Fløyen med dørautomatikk har aldri dørlukker, men kan ha dreielager med glideskinne på motsatt side av automatikken
 if(pS||dS){
  // dørkoordinator: én lang glideskinne over begge fløyene. Fløyen med dørautomatikk på andre siden får dreielager i stedet for dørlukker
  if(pS&&koor)g('koor',()=>{R(4,-13,T-8,7);R(4,-14,5,9);R(T-9,-14,5,9);L([[W,-13],[W,-6]],'#222')});
  // flat arm tett under skinnen: fra pumpa og langt forbi den, nesten vannrett
  const lukarm=(u,m,a,b)=>cur+=`<path d="M${X(u+m*a)} ${Y-3.6}L${X(u+m*b)} ${Y-6}V${Y-3.2}L${X(u+m*a)} ${Y+1.4}Z" fill="${S.st=='sh'?'#fff':'#c9c9c6'}" stroke="#222" stroke-width=".9" stroke-linejoin="round"/>`;
  // dreielager: som en dørlukker, bare mye mindre
  const lager=(u,m)=>{lukarm(u,m,16,92);R(m>0?u+10:u-36,2,26,12,'d',2)};
  if(dS&&drei)g('drei',()=>{if(!koor)R(4,-13,116,7);lager(0,1)});if(dS&&dreip)g('dreip',()=>{if(!koor)R(T-108,-13,104,7);lager(T,-1)});
  if(pS&&lk1)g('luk',()=>{if(!koor)R(4,-13,116,7);lukarm(0,1,22,112);R(10,2,58,17,'d',2)});
  if(pS&&lk2)g('lukp',()=>{if(!koor)R(T-108,-13,104,7);lukarm(T,-1,22,100);R(T-66,2,56,17,'d',2)});}
 // arm: kloss ned fra automatikken, nærmest hengslene uten å gå borti sensoren, flat arm og bolt.
 // KS: bolten går i et feste på dørbladet. HS: bolten går i en glideskinne
 const arm=(a,m)=>{const s0=sens&&her&&(m>0||sn2())?66:46,sh=S.st=='sh',n=id+(m>0?'a':'p'),V=sh?'#fff':`url(#av${n})`,Z=sh?'#fff':`url(#az${n})`,Pl=sh?'#fff':`url(#ap${n})`,
   x=u=>+X(a+m*u).toFixed(2),y=v=>+(Y+v).toFixed(2),B=(u,v,w,h,f,rx=0,sw=.9)=>cur+=`<rect x="${Math.min(x(u),x(u+w))}" y="${y(v)}" width="${w}" height="${h}" rx="${rx}" fill="${f}" stroke="#222" stroke-width="${sw}"/>`,
   D=(d,c='#222',sw=.6,f='none')=>cur+=`<path d="${d}" fill="${f}" stroke="${c}" stroke-width="${sw}" stroke-linecap="round" stroke-linejoin="round"/>`;
  if(!sh)cur+=`<defs><linearGradient id="av${n}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8f8f8c"/><stop offset=".3" stop-color="#f4f4f2"/><stop offset=".6" stop-color="#bcbcb9"/><stop offset="1" stop-color="#767673"/></linearGradient><linearGradient id="az${n}"><stop offset="0" stop-color="#7a7a77"/><stop offset=".35" stop-color="#f2f2f0"/><stop offset=".65" stop-color="#b5b5b2"/><stop offset="1" stop-color="#6f6f6c"/></linearGradient><linearGradient id="ap${n}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f3f3f1"/><stop offset="1" stop-color="#cfcfcc"/></linearGradient></defs>`;
  // HS: flat arm tett under automatikken og to bolter ned i en lang, slett skinne på dørbladet. Skinnen starter ved hengslene, og sensoren sitter under den
  if(HS){const q0=14,q1=Math.min(to&&har('mag')?123:134,m<0?P-(har('mag')?mgP+60:14):999),l=q1-q0,a0=q0+l*.2,a1=q0+l*.82;
   B(a1-9.6,3,3,10,Z,.3,.8);B(a1-5,3,3.6,10,Z,.3,.8);B(a0,-4,8,5.5,Z,.4,.8);
   B(a0-1.5,.8,a1-a0+1.5,3.6,V,1,.8);B(q0,12,l,6.8,Pl,.7,1);
   if(!sh)D(`M${x(q0+3.4)} ${y(13.6)}H${x(q1-1.4)}`,'#fff',1);B(q0,12,2.6,6.8,sh?'#fff':'#8d8d8a',.6,1);return}
  cur+=`<g transform="translate(${x(s0)} ${y(-4)}) scale(.7) translate(${-x(s0)} ${-y(-4)})">`; // hele armen i 70 %
  const c=s0+23;
  B(c-9,14.2,18,6.8,V,1.8); // glatt feste uten synlige skruer
  B(c-2.4,9.6,4.8,4.6,Z);
  B(s0,-4,9.6,10,Z,.6);
  // armen: bredest ved klossen, smalere mot bolten
  D(`M${x(s0)} ${y(4.8)}L${x(c+2)} ${y(5.6)}Q${x(c+4.8)} ${y(5.8)} ${x(c+4.8)} ${y(8.1)}Q${x(c+4.8)} ${y(10.4)} ${x(c+2)} ${y(10.6)}L${x(s0)} ${y(11.4)}Q${x(s0-2)} ${y(11.3)} ${x(s0-2)} ${y(9)}V${y(7.2)}Q${x(s0-2)} ${y(4.9)} ${x(s0)} ${y(4.8)}Z`,'#222',.9,V);
  cur+='</g>'};
 if(aS&&har('auto'))g('auto',()=>{const b=to&&har('autop');R(6,-25,b?T-12:164,21);if(b)R(136,-25,T-272,21);arm(0,1)});
 if(aS&&to&&har('autop'))g('autop',()=>{if(!har('auto'))R(T-136,-25,130,21);arm(T,-1)});
 // sikkerhetssensor øverst i hjørnet ved hengslene
 const sensor=(u,m)=>{const q=(a,b)=>X(u+m*a)+' '+(Y+sy+b),sh=S.st=='sh',l=(d,c,w)=>cur+=`<path d="${d}" fill="none" stroke="${c}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"/>`;
  cur+=`<path d="M${q(14,1)}Q${q(14,0)} ${q(15,0)}L${q(59,0)}Q${q(60,0)} ${q(60,1)}L${q(60,6)}C${q(59.5,19)} ${q(50,28)} ${q(37,28)}L${q(15,28)}Q${q(14,28)} ${q(14,27)}Z" fill="${sh?'#fff':`url(#f${id})`}" stroke="${sh?'#222':'#111'}" stroke-width="1.1" stroke-linejoin="round"/>`;
  l(`M${q(56.6,6)}C${q(56,17)} ${q(48,24.6)} ${q(37,25)}`,sh?'#222':'#8d8d8a',sh?.8:1.1); // vinduet langs buen
  l(`M${q(14.8,9.5)}Q${q(27,4)} ${q(39,3.4)}L${q(56.6,3.4)}`,sh?'#222':'#a3a3a0',.9);
  l(`M${q(25,6)}Q${q(22.5,14)} ${q(22.5,27.2)}`,sh?'#222':'#6b6b69',.8)};
 // liten, rund innfelt boks i karmen, nederst ved hver karmoverføring
 const rund=(u,y)=>cur+=`<circle cx="${X(u)}" cy="${Y+y}" r="5" fill="${INN()}" stroke="#222" stroke-width="1.1" stroke-dasharray="2.6 1.8"/>`;
 if(sens){const nb=to&&sn2();g('karms',()=>{for(const [u,m] of nb?[[0,1],[T,-1]]:[[0,1]]){R(m>0?u:u-7,3,7,52,'i',.5);rund(u-m*7,47);if(her)L([[u+m*7,sy+14],[u+m*14,sy+14]])}});
  if(her)g(snk,()=>{sensor(0,1);if(nb)sensor(T,-1)});
  const ly=her?sy+42:30;t('karms',22,ly);if(her)t(snk,49,ly);if(nb){t('karms',T-22,ly);if(her)t(snk,T-49,ly)}}
 if(har('klemf'))g('klemf',()=>{if(HS&&aS&&har('auto'))R(W*.5,22,48,7,'d',3);else R(W*.5,4,W*.45-24,7,'d',3)});
 // magnetkontakt sitter øverst og helt ute ved låskanten, men flyttes ned under låskasse 1 når døra har magnetlås: én del i dørbladet og én rett overfor
 const mkL=har('mag')||har('maga'),ym=har('panp')?y1+78:y1+52,mx=W-12;if(har('mk'))g('mk',()=>{if(mkL){R(W-11,ym,10,10,'i');R(W+4,ym,10,10,'i');return}R(mx,1,10,10,'i');R(mx,-11,10,10,'i')});const mx2=W+(har('skaate')?17:5);if(to&&har('mk2'))g('mk2',()=>{R(mx2,1,10,10,'i');R(mx2,-11,10,10,'i')});
 if(har('mag'))g('mag',()=>R(to?W+mgP:W-mgA-56,0,56,20,inne?'d':'m'));if(har('maga'))g('maga',()=>R(W-mgA-56,0,56,20,inne?'d':'m'));
 // karmoverføring: smal, innfelt list på hengselkanten, som i håndboken
 const kov=(u,y)=>{R(u?u-9:0,y,9,104,'i',.5);rund(u?u+7:-7,y+94)}; // i dørbladet, kant i kant med døra
 for(const [k,u,y] of [['karm',0,yk-24],['karm2',0,yo-4],['karmp',T,yk-24],['karmp2',T,yo-4]])if(har(k)&&(!u||to))g(k,()=>kov(u,y));
 if(har('kikk'))g('kikk',()=>{C(W*.5,.3*H,5,'#fff');C(W*.5,.3*H,1.5,'#222')});
 // vegg
 vegg.forEach((k,i)=>{const yc=yP[k];g(k,()=>{const u=us,y=yc-17,cx=X(u),cy=Y+yc;cur+=`<g transform="translate(${cx} ${cy}) scale(.84) translate(${-cx} ${-cy})">`;
  if(k=='port'){R(u-14,yc-28,28,56,'d',3);R(u-9,yc-15,18,27,'#fff',1);C(u,yc-21.5,2.6,'#222');R(u-6,yc+17,12,4,'#fff',1)}
  else if(k[0]=='a'){R(u-10,yc-24,20,48,'d',3);R(u-6,yc-20,12,40,'#fff',1.5);cur+=`<path d="M${X(u)-3.5} ${Y+yc-2}h7M${X(u)+.5} ${Y+yc-5}l3 3l-3 3" fill="none" stroke="#222" stroke-width="1.2"/>`}
  else{R(u-17,y,34,34,'d',3);
  if(k=='kinn'||k=='kut'){R(u-12,y+5,24,24,'#fff');for(let a=0;a<3;a++)for(let b=0;b<3;b++)R(u-8+a*6,y+9+b*6,3.5,3.5,'#222',0)}
  else if(k[0]=='i'){R(u-10,y+7,20,20,'#fff'); // åpneknapp med nøkkelsymbol
   const x=X(u),v=Y+y+17;cur+=`<circle cx="${x-4.2}" cy="${v}" r="2.9" fill="none" stroke="#222" stroke-width="1.6"/><path d="M${x-1.3} ${v}H${x+7}M${x+3.4} ${v}v3M${x+6.2} ${v}v3.6" fill="none" stroke="#222" stroke-width="1.6" stroke-linecap="round"/>`}else if(k=='node'){ // KAC: grønn boks med hvit trykkplate, piler inn mot et punkt i midten
   const sh=S.st=='sh',x=X(u),v=Y+y+17,ik=sh?'#222':'#1d1d1b';R(u-15,y+2,30,30,sh?'#fff':'#1f9d55',2.5);R(u-10.5,y+7,21,20,'#fff',1.2);
   cur+=`<path d="M${x-8.5} ${v-3.2}L${x-3.6} ${v}L${x-8.5} ${v+3.2}ZM${x+8.5} ${v-3.2}L${x+3.6} ${v}L${x+8.5} ${v+3.2}Z" fill="${ik}"/><circle cx="${x}" cy="${v}" r="2" fill="${ik}"/><path d="M${x-7} ${v-6.8}h14M${x-7} ${v+6.8}h14" stroke="${ik}" stroke-width=".8"/>`}else if(k=='nokb'){C(u,y+17,10,'#fff');L([[u,y+12],[u,y+22]],'#222')}
  else cur+=`<path d="M${X(u)-9} ${Y+y+13}h6l8-6v20l-8-6h-6z" fill="#fff" stroke="#222"/>`}
  cur+='</g>';if(S.vh)cur+=`<text x="${X(us+20)}" y="${Y+yc}" dy=".36em" text-anchor="${sp?'end':'start'}" style="font-size:${S.dok?to?25:20:to?12.5:11}px;font-weight:500">${hoyde(k)} cm${S.dok?'':' senter'}</text>`});t(k,us+(S.vh?to?118:107:to?32:28),yc)});
 bokser.forEach(k=>g(k,()=>{const u=bu(k);R(u-35,-60,70,20);t(k,u+20,-50)}));
 // merking
 const hb=har('handtak'),hh=hb&&!panE,ov=-51;
 for(const [n,y] of [[1,y1],[2,y2],[3,y3]]){const b=0;t(n==1&&har('esl')?'esl':'slutt'+n,W+16,y-55);t('laas'+n,W-20,hh||n>1?y+14:y+ov);
  if(n==1&&wc)t('wc',W-50,y-18);else t('syl'+n+(inne?'i':'u'),b?W-72:W-50,ub&&n==1?y+20:y-18,b&&[W-27,y-18]);if(n==1?skL:!har('laas'+n))t('skilt'+n,b?W-72:W-50,n==1?y+(hh?7:panE?41:38):y+22,b&&[W-24,y+31])}
 if(ub)t('panu',W-92,y1-18);if(!panE&&!ub)t('vrider',W-84,y1+16);if(!panE&&!ub)t('handtak',W-83,y1-36);if(inne)t('nodm',hb?W-94:W-80,hb?y1-11:y1-13,hb&&[W-74,y1+3]);if(hh)t('stolpe1',W-50,y1+33,[W-2,y1+33]);else t('stolpe1',har('slutt3')||har('laas3')?W-50:W-2,y1+(har('slutt3')||har('laas3')?65:55),(har('slutt3')||har('laas3'))&&[W-2,y1+41]);
 if(inne&&to)t('panp',W+106,pc+(pv?-38:38));if(inne){if(!to)t('pan',W*.45,y1+40);else if(pad())t('pan',W+40,365);else t('pan',W+P*.55,y1+40);if(to)t('pana',W*.45,y1+40);t('medb',W+37,.17*H+4)}if(aS){{const b=to&&har('auto')&&har('autop');t('auto',b?100:182,-14.5);if(to)t('autop',b?T-100:T-148,-14.5)}}
 if(dS){if(drei)t('drei',50,9);if(dreip)t('dreip',T-50,9)}if(pS){if(koor)t('koor',W-95,-9.5);if(lk1)t('luk',80,11);if(lk2)t('lukp',T-30,11);}if(slag)t('klemb',24,H-60);
 t('klemf',W*.6,HS&&aS&&har('auto')?41:24);if(mkL)t('mk',W-24,ym+5);else t('mk',W-14,24);if(to)t('mk2',har('skaate')?W+22:W+17,24);t('mag',to?W+mgP+30:W-mgA-28,32);t('maga',W-mgA-28,32);if(to)t('skaate',W+24,H-26);t('kikk',W*.5-17,.3*H);
 t('karm',23,yk-10);t('karm2',23,sens?yo+90:yo+8);if(to){t('karmp',T-23,yk-10);t('karmp2',T-23,sens?yo+90:yo+8)}
 o+=tall;
 return `<svg class="ps${id}" viewBox="0 0 ${CW} ${CH}" role="img" aria-label="Skisse sett fra ${inne?'innsiden':'utsiden'}"><defs>${monstre(id,far)}</defs><style>.ps${id} text{font:600 ${to?13:11}px "Inter Tight","Segoe UI",sans-serif;fill:#222}</style>${o}</svg>`}
// innfelt: lys flate med stiplet omriss
const INN=()=>S.st=='sh'?'#fff':'#ececea';
const monstre=(id,far)=>`<linearGradient id="f${id}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#565654"/><stop offset=".35" stop-color="#2e2e2d"/><stop offset="1" stop-color="#1a1a19"/></linearGradient><pattern id="s${id}" width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><rect width="6" height="6" fill="#fff"/><path d="M0 0V6" stroke="${far[1]}" stroke-width="3"/></pattern>`;
// sensor på én eller begge fløyer. Følger antall automatikker til noe annet er valgt
function sn2(){return S.sn=='2'}

function bygg(t,merke) {
  S={k:new Set(t.deler),el:new Set(t.elektriske),typ:t.laas||{},fu:t.funksjoner||[],h:t.alleHoyder||{},navn:t.navn||{},fl:t.toFloyet?'2':'1',he:t.hengsler,sl:t.slaar,
    st:t.svartHvitt?'sh':'gra',au:t.automatikkside,pt:t.panikktype||'pad',pa:t.panikkAktiv||'bort',sn:t.sensorPaaBegge?'2':'1',mrk:!!t.merking,vh:!!t.visHoyder,bare:!!t.bareDora,dok:!!t.dokument};
  uid=merke;nr=[];
  let inn=tegn('inn'),ut=tegn('ut');
  if(S.mrk){const o=Object.keys(S.navn),ix=k=>{const i=o.indexOf(k);return i<0?999:i};nr.sort((a,b)=>ix(a)-ix(b));inn=tegn('inn');ut=tegn('ut')}
  return {inn,ut};
}

function forklaring() {
  const far=F[S.st],leg='leg'+uid;
  return S.fu.map(f=>`<span class="ps-fu">${esc(f)}</span>`).join('')
    +[['Denne siden',far[0]],['Motsatt side',`url(#s${leg})`],['Innfelt',INN()]].map(([t,f],j)=>`<span class="ps-tn"><svg viewBox="0 0 30 18"><defs>${monstre(leg,far)}</defs><rect x=".6" y=".6" width="28.8" height="16.8" fill="${f}" stroke="#222" ${j==2?'stroke-dasharray="3.5 2.5"':''}/></svg>${t}</span>`).join('')
    +[...S.bare?[]:[['Rør 20 mm','stroke-width="2.2"']],['Kabel i dørbladet','stroke-width="1.2" stroke-dasharray="5 4"']].map(([t,a])=>`<span class="ps-tn"><svg viewBox="0 0 30 18"><path d="M1 9H29" stroke="#222" ${a}/></svg>${t}</span>`).join('');
}

function innhold(t,merke,liten) {
  const s=bygg(t,merke);
  return `<div class="ps-sk"><figure><figcaption>Sett fra innsiden</figcaption>${s.inn}</figure><figure><figcaption>Sett fra utsiden</figcaption>${s.ut}</figure></div>`
    +(liten?'':(S.mrk&&nr.length?`<ol class="ps-tl">${nr.map((k,i)=>`<li><i>${i+1}</i>${esc(navn(k))}</li>`).join('')}</ol>`:'')+`<div class="ps-bunn">${forklaring()}</div>`);
}

const STIL=`*{box-sizing:border-box}@page{size:A4 landscape;margin:12mm}body{margin:0;color:#292927;font:12px/1.4 "Inter Tight","Segoe UI",sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}
header{display:flex;justify-content:space-between;align-items:flex-end;border-bottom:1px solid #bbb;padding-bottom:8px;margin-bottom:10px}h1{margin:0;font-size:18px}header p{margin:2px 0 0;color:#666}header div:last-child{text-align:right}header img{max-height:38px;max-width:180px;display:block;margin-left:auto}
.ps-sk{display:grid;grid-template-columns:1fr 1fr;gap:10px}figure{margin:0}figcaption{text-align:center;font-weight:600;margin-bottom:4px}figure svg{display:block;width:100%;height:auto;max-height:118mm}
.ps-tl{list-style:none;margin:8px 0 0;padding:8px 0 0;border-top:1px solid #ddd;columns:4;font-size:11px}.ps-tl li{display:flex;gap:6px;align-items:center;margin-bottom:3px;break-inside:avoid}.ps-tl i{flex:none;width:18px;height:18px;border:1px solid #222;border-radius:50%;display:grid;place-items:center;font-style:normal;font-size:10px;font-weight:600}
.ps-bunn{display:flex;flex-wrap:wrap;gap:6px 16px;align-items:center;margin-top:8px;padding-top:8px;border-top:1px solid #ddd;font-size:11px}.ps-tn{display:inline-flex;gap:6px;align-items:center}.ps-tn svg{width:26px;height:15px}.ps-fu{border:1px solid #bbb;border-radius:5px;padding:1px 7px;font-weight:600}`;

// SVG -> PNG i høy oppløsning, så PDF-en blir helt lik skjermen.
async function png(svg, hoyde) {
  const s = svg.cloneNode(true), vb = svg.viewBox.baseVal, h = Math.round(hoyde), b = Math.round(hoyde * vb.width / vb.height);
  s.setAttribute('xmlns', 'http://www.w3.org/2000/svg'); s.setAttribute('width', b); s.setAttribute('height', h);
  const url = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(s)], { type: 'image/svg+xml' }));
  try {
    const im = new Image(); im.src = url; await im.decode();
    const c = document.createElement('canvas'); c.width = b; c.height = h;
    const g = c.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, b, h); g.drawImage(im, 0, 0, b, h);
    return c.toDataURL('image/png').split(',')[1];
  } finally { URL.revokeObjectURL(url); }
}

// Bilde av én del: tegner en dør med bare den, og klipper til delen.
function del(el, kode, t) {
  const pv = /^pana?-/.test(kode);
  const s = bygg(t, 'k' + (++teller)), k = kode === 'solen' || kode === 'motor' ? 'laas1' : kode, sel = pv ? 'g[data-k="pan"],g[data-k="pana"]' : `g[data-k="${k}"]`, sider = [s.ut, s.inn].map(h => { const d = document.createElement('div'); d.innerHTML = h; return d.firstElementChild; });
  const med = sider.filter(x => x.querySelector(sel)), v = med.find(x => !x.querySelector(sel).innerHTML.includes('url(#s')) || med[0] || sider[0];
  el.replaceChildren(v);
  const g = [...v.querySelectorAll(sel)].map(x => x.getBBox()).filter(b => b.width);
  if (!g.length) return;
  const x0 = Math.min(...g.map(b => b.x)), y0 = Math.min(...g.map(b => b.y)), x1 = Math.max(...g.map(b => b.x + b.width));
  let y1 = Math.max(...g.map(b => b.y + b.height));
  if (y1 - y0 > 220 && !pv) y1 = y0 + 110; // Lange deler: vis den øverste enden, ellers blir de for små.
  const h = Math.max(54, (y1 - y0) * 1.3, (x1 - x0) * 1.3 / 1.5), b = h * 1.5;
  v.setAttribute('viewBox', `${(x0 + x1 - b) / 2} ${(y0 + y1 - h) / 2} ${b} ${h}`);
}

return {
  // Bilder av delene. liste: [{ kode, tegning }], tegnes i elementene med data-del = koden.
  deler: function (rot, liste) { for (const { kode, tegning } of liste) { for (const el of rot?.querySelectorAll(`[data-del="${kode}"]`) ?? []) if (!el.firstChild) del(el, kode, tegning); } },
  // Bildene og tekstene til PDF-en (Services/PrinsippskissePdf.cs).
  tilPdf: async function (tegning) {
    const d = document.createElement('div'); d.innerHTML = innhold(tegning, 'd' + (++teller), false);
    const [inn, ut] = d.querySelectorAll('figure svg');
    const tegn = [...d.querySelectorAll('.ps-tn')].map(async x => ({ navn: x.textContent.trim(), bilde: await png(x.querySelector('svg'), 108) }));
    return { inn: await png(inn, 1900), ut: await png(ut, 1900), deler: [...d.querySelectorAll('.ps-tl li')].map(x => x.lastChild.textContent), funksjoner: [...d.querySelectorAll('.ps-fu')].map(x => x.textContent), forklaring: await Promise.all(tegn) };
  },
  // Skissene som står i dørskjemaet og på dørkortene (Services/DorSkisser.cs). Mindre bilder,
  // uten tall, og med større tekst så høydene kan leses på utskrift.
  tilDokument: async function (tegninger) {
    const ut = [];
    for (const t of tegninger) {
      const d = document.createElement('div'); d.innerHTML = innhold({ ...t, merking: false, dokument: true }, 'd' + (++teller), true);
      const [a, b] = d.querySelectorAll('figure svg');
      ut.push({ inn: await png(a, 760), ut: await png(b, 760) });
    }
    return ut;
  },
  forklaringTilDokument: async function () {
    const d = document.createElement('div'); d.innerHTML = innhold({ deler: ['laas1'], funksjoner: [] }, 'd' + (++teller), false);
    return Promise.all([...d.querySelectorAll('.ps-tn')].map(async x => ({ navn: x.textContent.trim(), bilde: await png(x.querySelector('svg'), 72) })));
  },
  // Listen over dørpakker: innside og utside i hvert [data-skisse], bare selve døra. Hele skissen
  // med utstyret på veggen vises stort når musen holdes over (forstorrBilde.js).
  pakkeliste: function (rot, tegninger) {
    if (!rot) return;
    if (tegninger) rot._skisser = tegninger;
    for (const el of rot.querySelectorAll('[data-skisse]')) {
      const t = rot._skisser?.[el.dataset.skisse];
      if (!t || el.firstChild) continue;
      const s = bygg({ ...t, bareDora: true }, 'l' + (++teller));
      el.innerHTML = [['Innside', s.inn], ['Utside', s.ut]].map(([n, x]) => `<figure>${el.dataset.tekst ? `<figcaption>${n}</figcaption>` : ''}${x}</figure>`).join('');
      for (const v of el.querySelectorAll('svg')) {
        const b = v.viewBox.baseVal, m = (t.toFloyet ? 72 : 120) - 34;
        v.setAttribute('viewBox', `${m} 20 ${b.width - 2 * m} ${b.height - 24}`);
        v.querySelectorAll('title').forEach(x => x.remove());
      }
      el.dataset.forstorr = '';
      el._stor = () => `<b>${esc(t.tittel)}</b>${innhold(t, 'z' + (++teller), true)}${t.merknad ? `<p>${esc(t.merknad)}</p>` : ''}`;
    }
  },
  vis: function (el, tegning, liten) { if (el) el.innerHTML = innhold(tegning, 'p' + (++teller), liten); },
  // Skriver ut eller lagrer som PDF via nettleseren. topp: tittel, under, firma, logo (data-URL), dato
  skrivUt: function (tegning, topp) {
    const f = document.createElement('iframe');
    f.style.cssText = 'position:fixed;width:0;height:0;border:0;visibility:hidden';
    f.srcdoc = `<!DOCTYPE html><html lang="nb"><head><meta charset="utf-8"><title>${esc(topp.tittel)}</title><style>${STIL}</style></head><body><header><div><h1>${esc(topp.tittel)}</h1><p>${esc(topp.under)}</p></div><div>${topp.logo ? `<img src="${esc(topp.logo)}" alt="">` : `<b>${esc(topp.firma)}</b>`}<p>${esc(topp.dato)}</p></div></header>${innhold(tegning, 'u' + (++teller), false)}</body></html>`;
    f.onload = function () { f.contentWindow.onafterprint = () => setTimeout(() => f.remove(), 500); f.contentWindow.focus(); f.contentWindow.print(); };
    document.body.appendChild(f);
  },
  innhold: innhold
};
})();
