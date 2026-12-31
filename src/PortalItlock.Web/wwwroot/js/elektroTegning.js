// Tegneflaten i Elektro: symboler, kabler og rom på en plantegning.
// Siden (ElektroTegningSide.razor) eier lagring, pris, forslag og tilbud.
window.elektroTegning = (() => {
    let t = null;
    const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const tall = (n, d = 1) => (+n || 0).toLocaleString('nb-NO', { maximumFractionDigits: d });
    const kr = n => Math.round(n).toLocaleString('nb-NO') + ' kr';
    const farge = f => /^#[0-9a-f]{6}$/i.test(f) ? f : '#194783';
    const ik = p => `<svg class="tg-i" viewBox="0 0 24 24" aria-hidden="true">${p}</svg>`;
    const I = {
        pek: '<path d="m5 3 14 8-6 2-3 6z"/>', kabel: '<path d="M5 6h6v12h8"/><circle cx="4" cy="6" r="1"/><circle cx="20" cy="18" r="1"/>', rom: '<path d="M4 4h16v16H4zM4 11h7V4"/>',
        vegg: '<path d="M3 5h18v14H3zM3 12h18M9 5v7M15 12v7"/>', mal: '<path d="M3 16 16 3l5 5L8 21zM7 12l2 2M11 8l2 2"/>', angre: '<path d="M9 7 4 12l5 5M4 12h11a5 5 0 0 1 0 10"/>', igjen: '<path d="m15 7 5 5-5 5M20 12H9a5 5 0 0 0 0 10"/>', ok: '<path d="m5 12 5 5 9-10"/>', kopi: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 4H6a2 2 0 0 0-2 2v10"/>', slett: '<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/>'
    };

    class Flate {
        constructor(el, net, d) {
            Object.assign(this, { el, net, bilde: d.bilde, D: JSON.parse(d.innhold), O: JSON.parse(d.oppsett), P: JSON.parse(d.produkter), K: JSON.parse(d.kategorier), IK: JSON.parse(d.ikoner), RT: JSON.parse(d.romtyper), timepris: +d.timepris, paslag: +d.paslag, laast: d.laast });
            this.sym = Object.fromEntries(this.O.symboler.map(s => [s.id, s]));
            this.kat = Object.fromEntries(this.K.map(k => [k.id, k]));
            this.kab = Object.fromEntries(this.O.kabler.map(k => [k.id, k]));
            this.prod = Object.fromEntries(this.P.map(p => [p.id, p]));
            Object.assign(this, { valgt: null, modus: 'velg', plass: null, fra: null, pkt: [], hist: [], frem: [], vis: 'alt', visKab: true, visRom: true, autoKabel: true, pek: new Map(), feil: false });
            this.D.vegger ||= [];
            this.bygg();
            this.hele();
            this.alt();
        }
        q(s) { return this.el.querySelector(s); }
        U(id) { return this.D.utstyr.find(u => u.id === id); }

        bygg() {
            this.el.innerHTML = `<aside class="tg-pal" aria-label="Utstyr"><div class="tg-sok"><input class="el-inp" type="search" placeholder="Søk utstyr" aria-label="Søk utstyr"><select class="mini" aria-label="Type utstyr"><option value="">Alt utstyr</option>${this.K.filter(k => this.O.symboler.some(s => s.kat === k.id)).map(k => `<option value="${k.id}">${esc(k.navn)}</option>`).join('')}</select><label class="tg-auto"><input type="checkbox" checked>Trekk kabel automatisk</label></div><div class="tg-sym"></div></aside>
<div class="tg-fl"><svg role="application" aria-label="Plantegning. Velg utstyr og trykk på tegningen."><g><rect class="papir" x="0" y="0" width="${this.D.b}" height="${this.D.h}"/><image href="${esc(this.bilde)}" x="0" y="0" width="${this.D.b}" height="${this.D.h}" preserveAspectRatio="none"/></g><g class="lag"></g></svg>
<div class="tg-verk"></div><div class="tg-hint" role="status"></div><div class="tg-zoom"><button type="button" class="el-kn ik" data-g="ut" aria-label="Zoom ut">−</button><button type="button" class="el-kn ik" data-g="inn" aria-label="Zoom inn">+</button><button type="button" class="el-kn s" data-g="hele">Hele</button></div></div>
<aside class="tg-pan" aria-label="Opplysninger"></aside>`;
            this.svg = this.q('.tg-fl>svg');
            this.lag = this.q('.lag');
            const sok = this.q('.tg-sok input'), kat = this.q('.tg-sok select');
            sok.oninput = kat.onchange = () => this.palett();
            this.q('.tg-auto input').onchange = e => this.autoKabel = e.target.checked;
            if (this.laast) this.q('.tg-pal').hidden = true;
            this.el.classList.toggle('laast', !!this.laast);
            this.el.addEventListener('click', e => { const b = e.target.closest('[data-g]'); if (b && !b.disabled) this.gjor(b.dataset.g, b.dataset.v); });
            this.q('.tg-pan').addEventListener('change', e => this.felt(e.target, true));
            this.q('.tg-pan').addEventListener('input', e => { if (e.target.type === 'range') this.felt(e.target, false); });
            this.q('.tg-verk').addEventListener('change', e => { this.vis = e.target.value; this.tegn(); });
            this.svg.addEventListener('wheel', e => { e.preventDefault(); this.zoom(e.deltaY > 0 ? 1.13 : 0.885, this.p(e)); }, { passive: false });
            this.svg.addEventListener('pointerdown', e => this.ned(e));
            this.svg.addEventListener('pointermove', e => this.flytt(e));
            this.svg.addEventListener('pointerup', e => this.opp(e));
            this.svg.addEventListener('pointercancel', e => this.opp(e));
            this.taster = e => this.tast(e);
            addEventListener('keydown', this.taster);
            this.palett();
        }
        slutt() { removeEventListener('keydown', this.taster); clearTimeout(this.vent); this.el.innerHTML = ''; }

        // ---- lagring ----
        json() { return JSON.stringify(this.D); }
        husk() { this.hist.push(this.json()); if (this.hist.length > 60) this.hist.shift(); this.frem = []; }
        endret() { this.nr = (this.nr || 0) + 1; clearTimeout(this.vent); this.status('Lagrer …'); this.vent = setTimeout(() => this.lagre(), 500); }
        status(s) { const e = document.getElementById('tg-status'); if (e) e.textContent = s; }
        lagre() {
            clearTimeout(this.vent);
            // Én lagring om gangen, i rekkefølge.
            return this.ko = (this.ko || Promise.resolve()).then(async () => {
                if (this.lagretNr === this.nr || this.feil || this.laast) return;
                const nr = this.nr;
                try {
                    const svar = await this.net.invokeMethodAsync('LagreTegning', this.json());
                    if (!svar.ok) { this.feil = true; this.status('Ikke lagret'); return; }
                    this.lagretNr = nr;
                    const s = document.getElementById('tg-sum'); if (s) s.textContent = svar.sum;
                    if (this.nr === nr) this.status('Lagret');
                } catch { this.status('Ikke lagret. Prøver igjen …'); this.vent = setTimeout(() => this.lagre(), 3000); }
            });
        }
        sett(json) { this.husk(); this.D = JSON.parse(json); this.lagretNr = this.nr; this.valgt = null; this.alt(); }
        angre(frem) { const a = frem ? this.frem : this.hist, b = frem ? this.hist : this.frem; if (!a.length) return; b.push(this.json()); this.D = JSON.parse(a.pop()); this.valgt = this.fra = null; this.endret(); this.alt(); }

        // ---- regning (bare til visning, prisen i tilbudet regnes på serveren) ----
        produkt(u) { return this.prod[u.p] || (this.sym[u.s]?.produkter || []).map(i => this.prod[i]).find(Boolean); }
        pris(u) { if (u.st === 'Finnes') return 0; if (u.st === 'Fjernes') return .5 * this.timepris; const p = this.produkt(u); return p ? p.kost * (1 + this.paslag / 100) + p.timer * this.timepris : 0; }
        strekk(k) { const a = this.U(k.a), b = this.U(k.b), m = this.D.m, h = +this.O.takhoyde; return !a || !b || !(m > 0) ? 0 : (Math.abs(a.y - k.y) + Math.abs(a.x - b.x) + Math.abs(b.y - k.y)) / m + Math.max(0, h - a.hoyde) + Math.max(0, h - b.hoyde); }
        meter(k) { return (this.strekk(k) * (1 + this.O.svinn / 100) + +k.ex) * k.ant; }
        rom(u) { return this.D.rom.filter(r => u.x >= r.x && u.x <= r.x + r.b && u.y >= r.y && u.y <= r.y + r.h).sort((a, b) => a.b * a.h - b.b * b.h)[0]; }
        areal(r) { return r.m2 ?? (this.D.m > 0 ? r.b * r.h / this.D.m ** 2 : null); }
        mal(u) { const til = this.sym[u.s]?.til; return til && this.D.utstyr.filter(x => x.s === til && x.id !== u.id && x.st !== 'Fjernes').sort((a, b) => Math.abs(a.x - u.x) + Math.abs(a.y - u.y) - Math.abs(b.x - u.x) - Math.abs(b.y - u.y))[0]; }
        harKabel(u) { return this.D.kabler.some(k => k.a === u.id || k.b === u.id); }
        utenKabel() { return this.D.utstyr.filter(u => (u.st === 'Ny' || u.st === 'Byttes') && this.sym[u.s]?.til && !this.harKabel(u)); }
        utenPris() { return this.D.utstyr.filter(u => (u.st === 'Ny' || u.st === 'Byttes') && !this.produkt(u)); }

        // ---- endringer ----
        nytt(s, x, y) {
            const S = this.sym[s], nr = Math.max(0, ...this.D.utstyr.filter(u => u.s === s).map(u => parseInt(u.kode.split('-').pop()) || 0)) + 1;
            const u = { id: this.D.neste++, s, x: Math.min(this.D.b, Math.max(0, x)), y: Math.min(this.D.h, Math.max(0, y)), kode: `${S.kode}-${String(nr).padStart(2, '0')}`, navn: '', p: null, st: 'Ny', hoyde: S.hoyde, rot: 90, r: 8, v: 80, merknad: null };
            this.D.utstyr.push(u); return u;
        }
        koble(a, b) {
            if (!a || !b || a.id === b.id || this.D.kabler.some(k => (k.a === a.id && k.b === b.id) || (k.a === b.id && k.b === a.id))) return null;
            const type = (this.sym[b.s]?.til === a.s ? this.sym[b.s] : this.sym[a.s])?.kabel || this.O.kabler[0]?.id;
            if (!type) return null;
            const k = { id: this.D.neste++, a: a.id, b: b.id, t: type, y: (a.y + b.y) / 2, ex: 0, ant: 1 };
            this.D.kabler.push(k); return k;
        }
        kobleAlle() { this.husk(); let n = 0; for (const u of this.utenKabel()) if (this.koble(u, this.mal(u))) n++; if (n) this.endret(); else this.hist.pop(); this.alt(); if (!n) this.melding('Sett ut sentralen utstyret skal kobles til først'); }
        slettValgt() {
            const v = this.valgt; if (!v || this.laast) return; this.husk();
            if (v.t === 'u') { this.D.utstyr = this.D.utstyr.filter(u => u.id !== v.id); this.D.kabler = this.D.kabler.filter(k => k.a !== v.id && k.b !== v.id); }
            else if (v.t === 'k') this.D.kabler = this.D.kabler.filter(k => k.id !== v.id);
            else if (v.t === 'v') this.D.vegger = this.D.vegger.filter(x => x.id !== v.id);
            else this.D.rom = this.D.rom.filter(r => r.id !== v.id);
            this.valgt = null; this.endret(); this.alt();
        }
        objekt() { const v = this.valgt; return !v ? null : (v.t === 'u' ? this.D.utstyr : v.t === 'k' ? this.D.kabler : v.t === 'v' ? this.D.vegger : this.D.rom).find(x => x.id === v.id) || null; }
        felt(e, ferdig) {
            const f = e.dataset.f, o = this.objekt(); if (!f || (!o && f !== 'str')) return;
            if (!this.midt) this.husk(); this.midt = !ferdig;
            let v = e.value;
            if (e.type === 'range' || e.type === 'number') { v = parseFloat(String(v).replace(',', '.')); const d = v; v = Math.min(+e.max || 1e6, Math.max(+e.min || 0, isFinite(v) ? v : +e.min || 0)); if (d !== v) e.value = v; }
            if (f === 'p') v = +v || null;
            if (f === 'm2') v = v > 0 ? v : null;
            if (f === 'kode') v = v.trim() || o.kode;
            if (f === 'str') this.D.str = +v; else o[f] = v;
            this.tegn(); if (ferdig) { this.endret(); this.panel(); }
        }
        gjor(g, v) {
            const u = this.valgt?.t === 'u' ? this.objekt() : null;
            if (g === 'inn' || g === 'ut') this.zoom(g === 'inn' ? .75 : 1.33);
            else if (g === 'hele') { this.hele(); this.tegn(); }
            else if (g === 'modus') this.sett_modus(v);
            else if (g === 'sym') { const s = this.plass === v ? null : v; this.sett_modus('velg'); this.plass = s; this.alt(); this.palett(); }
            else if (g === 'angre') this.angre(false);
            else if (g === 'igjen') this.angre(true);
            else if (g === 'kab') { this.visKab = !this.visKab; this.alt(); }
            else if (g === 'visrom') { this.visRom = !this.visRom; this.alt(); }
            else if (g === 'koble') this.kobleAlle();
            else if (g === 'slett') this.slettValgt();
            else if (g === 'lukk') { this.valgt = null; this.alt(); }
            else if (g === 'velg') { this.valgt = { t: v[0], id: +v.slice(1) }; this.vis = 'alt'; this.alt(); this.tilValgt(); }
            else if (g === 'fra' && u) { this.sett_modus('kabel'); this.fra = u.id; this.alt(); }
            else if (g === 'auto' && u) { const m = this.mal(u); if (!m) return this.melding(`Sett ut ${(this.sym[this.sym[u.s].til]?.navn || 'sentralen').toLowerCase()} først`); this.husk(); this.koble(u, m); this.endret(); this.alt(); }
            else if (g === 'kopi' && u) { this.husk(); const n = this.nytt(u.s, u.x + 42 * this.D.str, u.y); Object.assign(n, { p: u.p, st: u.st, hoyde: u.hoyde, rot: u.rot, r: u.r, v: u.v, skap: u.skap }); if (this.autoKabel && this.harKabel(u)) this.koble(n, this.mal(n)); this.valgt = { t: 'u', id: n.id }; this.endret(); this.alt(); }
            else if (g === 'maal') { const m = parseFloat(String(this.q('#tg-m').value).replace(',', '.')); if (m > 0) { this.husk(); const forste = !(this.D.m > 0); this.D.m = this.maalt / m; if (forste) for (const r of this.D.rom) if (r.m2) { const s = Math.sqrt(r.m2) * this.D.m; r.x += (r.b - s) / 2; r.y += (r.h - s) / 2; r.b = r.h = s; } this.D.skala = 0; this.sett_modus('velg'); this.endret(); this.alt(); } }
            else if (g === 'foresla' || g === 'oppsett') this.net.invokeMethodAsync('Apne', g);
        }
        sett_modus(m) { this.modus = m; this.plass = this.fra = null; this.pkt = []; this.maalt = 0; if (m !== 'velg') this.valgt = null; if (m === 'rom') this.visRom = true; this.alt(); this.palett(); }
        tast(e) {
            if (/INPUT|SELECT|TEXTAREA/.test(e.target.tagName) || document.querySelector('.el-slor')) return;
            if (e.key === 'Escape') { if (this.plass || this.modus !== 'velg') this.sett_modus('velg'); else { this.valgt = null; this.alt(); } }
            else if (this.laast) return;
            else if (e.key === 'Delete' || e.key === 'Backspace') { if (this.valgt) { e.preventDefault(); this.slettValgt(); } }
            else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') { e.preventDefault(); this.angre(e.shiftKey); }
            else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') { e.preventDefault(); this.angre(true); }
            else if (/^Arrow/.test(e.key) && this.valgt?.t === 'u') { e.preventDefault(); const u = this.objekt(), d = e.shiftKey ? 10 : 2; this.husk(); if (e.key === 'ArrowLeft') u.x -= d; if (e.key === 'ArrowRight') u.x += d; if (e.key === 'ArrowUp') u.y -= d; if (e.key === 'ArrowDown') u.y += d; this.endret(); this.tegn(); }
        }

        // ---- mus og berøring ----
        k() { const r = this.svg.getBoundingClientRect(); return Math.max(this.Z.w / r.width, this.Z.h / r.height); }
        p(e) { const r = this.svg.getBoundingClientRect(), k = this.k(); return { x: this.Z.x + this.Z.w / 2 + (e.clientX - r.left - r.width / 2) * k, y: this.Z.y + this.Z.h / 2 + (e.clientY - r.top - r.height / 2) * k }; }
        hele() { const m = 20; this.Z = { x: -m, y: -m, w: this.D.b + 2 * m, h: this.D.h + 2 * m }; }
        zoom(f, c) { const Z = this.Z, w = Math.min(this.D.b * 3, Math.max(60, Z.w * f)); f = w / Z.w; const x = c ? c.x : Z.x + Z.w / 2, y = c ? c.y : Z.y + Z.h / 2; this.Z = { x: x - (x - Z.x) * f, y: y - (y - Z.y) * f, w, h: Z.h * f }; this.tegn(); }
        tilValgt() { const o = this.objekt(); if (!o) return; const a = this.valgt.t === 'k' ? this.U(o.a) : o, w = Math.min(this.Z.w, 700); this.Z = { x: a.x - w / 2, y: a.y - w * this.Z.h / this.Z.w / 2, w, h: w * this.Z.h / this.Z.w }; this.tegn(); }
        ned(e) {
            if (e.button > 0) return;
            e.preventDefault(); document.activeElement?.blur?.();
            const p = this.p(e); this.pek.set(e.pointerId, e); try { this.svg.setPointerCapture(e.pointerId); } catch { }
            if (this.pek.size === 2) { const [a, b] = [...this.pek.values()]; this.knip = { d: Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY) }; if (this.d?.husket) { this.D = JSON.parse(this.hist.pop()); } this.d = null; return; }
            const ta = s => { const x = e.target.closest?.(s); return x ? +Object.values(x.dataset)[0] : null; };
            this.d = { sx: e.clientX, sy: e.clientY, x: p.x, y: p.y, Z: { ...this.Z }, k: this.k() };
            const d = this.d;
            if (this.laast) { d.u = ta('[data-u]'); d.kb = ta('[data-k]'); d.r = ta('[data-r]'); d.t = 'pan'; return; }
            if (this.plass || this.modus === 'mal') { d.t = 'trykk'; return; }
            if (this.modus === 'kabel') { d.t = 'kabel'; d.u = ta('[data-u]'); return; }
            if (this.modus === 'rom') { d.t = 'nyttrom'; return; }
            if (ta('[data-ve]') !== null) { d.t = 'vende'; d.o = this.objekt(); d.e = ta('[data-ve]') + 1; return; }
            if (this.modus === 'vegg') { d.t = 'nyvegg'; d.v = ta('[data-vg]'); d.a = this.feste(p); return; }
            if (ta('[data-h]') !== null) { d.t = 'knekk'; d.o = this.objekt(); }
            else if (ta('[data-hj]') !== null) { d.t = 'hjorne'; d.o = this.objekt(); }
            else if (ta('[data-u]') !== null) { d.t = 'u'; d.u = ta('[data-u]'); d.o = this.U(d.u); }
            else if (ta('[data-k]') !== null) { d.t = 'pan'; d.kb = ta('[data-k]'); }
            else if (ta('[data-r]') !== null) { d.r = ta('[data-r]'); d.t = this.valgt?.t === 'r' && this.valgt.id === d.r ? 'rom' : 'pan'; d.o = this.D.rom.find(r => r.id === d.r); }
            else d.t = 'pan';
        }
        flytt(e) {
            if (this.pek.has(e.pointerId)) this.pek.set(e.pointerId, e);
            if (this.knip && this.pek.size === 2) { const [a, b] = [...this.pek.values()], n = Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY); if (n > 10) { this.zoom(this.knip.d / n, this.p({ clientX: (a.clientX + b.clientX) / 2, clientY: (a.clientY + b.clientY) / 2 })); this.knip.d = n; } return; }
            const d = this.d; if (!d) return;
            if (!d.m) { if (Math.hypot(e.clientX - d.sx, e.clientY - d.sy) < 5) return; d.m = true; if (['u', 'knekk', 'rom', 'hjorne', 'vende'].includes(d.t)) { this.husk(); d.husket = true; } }
            const p = this.p(e), o = d.o;
            if (d.t === 'u' || d.t === 'rom') { o.x += p.x - d.x; o.y += p.y - d.y; d.x = p.x; d.y = p.y; }
            else if (d.t === 'knekk') o.y = p.y;
            else if (d.t === 'hjorne') { o.b = Math.max(12, p.x - o.x); o.h = Math.max(12, p.y - o.y); o.m2 = null; }
            else if (d.t === 'nyvegg') this.strek = [d.a, this.feste(p, d.a)];
            else if (d.t === 'vende') { const q = this.feste(p, { x: o['x' + (3 - d.e)], y: o['y' + (3 - d.e)] }, o); o['x' + d.e] = q.x; o['y' + d.e] = q.y; }
            else if (d.t === 'nyttrom') this.utkast = { x: Math.min(p.x, d.x), y: Math.min(p.y, d.y), b: Math.abs(p.x - d.x), h: Math.abs(p.y - d.y) };
            else { this.Z = { ...d.Z, x: d.Z.x - (e.clientX - d.sx) * d.k, y: d.Z.y - (e.clientY - d.sy) * d.k }; }
            this.snart();
        }
        snart() { this.ramme ||= requestAnimationFrame(() => { this.ramme = 0; this.tegn(); }); }
        opp(e) {
            this.pek.delete(e.pointerId);
            if (this.knip) { if (!this.pek.size) this.knip = null; return; }
            const d = this.d; this.d = null; if (!d) return;
            const p = this.p(e);
            if (e.type === 'pointercancel') { if (d.husket) this.endret(); this.utkast = this.strek = null; return this.alt(); }
            if (d.t === 'nyvegg') {
                const l = this.strek; this.strek = null;
                if (l && Math.hypot(l[0].x - l[1].x, l[0].y - l[1].y) > 4) {
                    if (this.D.vegger.length >= 1000) return this.melding('Tegningen har for mange vegger (1000)');
                    this.husk(); const n = { id: this.D.neste++, x1: l[0].x, y1: l[0].y, x2: l[1].x, y2: l[1].y }; this.D.vegger.push(n); this.valgt = { t: 'v', id: n.id }; this.endret();
                } else this.valgt = d.v != null ? { t: 'v', id: d.v } : null;
                return this.alt();
            }
            if (d.t === 'nyttrom') {
                const r = this.utkast; this.utkast = null;
                if (r && r.b > 8 && r.h > 8) { this.husk(); const n = { id: this.D.neste++, navn: `Rom ${this.D.rom.length + 1}`, type: 'annet', ...r, m2: null }; this.D.rom.push(n); this.sett_modus('velg'); this.valgt = { t: 'r', id: n.id }; this.endret(); }
                this.alt(); this.q('.tg-pan [data-f=navn]')?.select(); return;
            }
            if (d.m) { if (d.husket) this.endret(); if (d.t === 'u') this.valgt = { t: 'u', id: d.u }; return this.alt(); }
            if (d.t === 'trykk' && this.plass) {
                if (this.D.utstyr.length >= 2000) return this.melding('Tegningen er full (2000 symboler)');
                this.husk(); const u = this.nytt(this.plass, p.x, p.y); if (this.autoKabel) this.koble(u, this.mal(u)); this.valgt = { t: 'u', id: u.id }; this.endret(); return this.alt();
            }
            if (d.t === 'trykk') { if (this.pkt.length === 2) this.pkt = []; this.pkt.push(p); this.maalt = this.pkt.length === 2 ? Math.hypot(this.pkt[0].x - p.x, this.pkt[0].y - p.y) : 0; this.alt(); this.q('#tg-m')?.focus(); return; }
            if (d.t === 'kabel') {
                if (d.u === null) return;
                if (!this.fra) this.fra = d.u;
                else { this.husk(); const k = this.koble(this.U(this.fra), this.U(d.u)); if (k) { this.endret(); this.fra = null; this.valgt = { t: 'k', id: k.id }; } else { this.hist.pop(); this.fra = null; } }
                return this.alt();
            }
            this.valgt = d.u != null ? { t: 'u', id: d.u } : d.kb != null ? { t: 'k', id: d.kb } : d.r != null ? { t: 'r', id: d.r } : null;
            this.alt();
        }

        // ---- vegger som stopper kamerasynet ----
        // Fester enden til en vegg i nærheten, og retter opp streker som nesten er vannrette eller loddrette.
        feste(p, fra, unnta) {
            const n = 9 * this.k();
            for (const v of this.D.vegger) if (v !== unnta) for (const e of [{ x: v.x1, y: v.y1 }, { x: v.x2, y: v.y2 }]) if (Math.hypot(e.x - p.x, e.y - p.y) < n) return e;
            if (!fra) return { x: p.x, y: p.y };
            const dx = Math.abs(p.x - fra.x), dy = Math.abs(p.y - fra.y);
            return { x: dx < dy * .09 ? fra.x : p.x, y: dy < dx * .09 ? fra.y : p.y };
        }
        // Dekningen som flate. Samme regning som Dekning i ElektroTegningPdf.cs.
        dekning(u) {
            const g = Math.PI / 180, R = u.r * (this.D.m > 0 ? this.D.m : 40), fra = (u.rot - u.v / 2) * g, bue = u.v * g, V = this.D.vegger, vinkler = [];
            for (let i = 0, n = Math.max(2, Math.ceil(u.v / 3)); i <= n; i++) vinkler.push(bue * i / n);
            for (const v of V) for (const [x, y] of [[v.x1, v.y1], [v.x2, v.y2]]) { const a = Math.atan2(y - u.y, x - u.x) - fra; for (const e of [-.0005, .0005]) { const t = (((a + e) % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI); if (t < bue) vinkler.push(t); } }
            return `M${u.x.toFixed(1)} ${u.y.toFixed(1)}` + vinkler.sort((a, b) => a - b).map(t => {
                const cx = Math.cos(fra + t), cy = Math.sin(fra + t); let l = R;
                for (const v of V) { const ex = v.x2 - v.x1, ey = v.y2 - v.y1, n = cx * ey - cy * ex; if (Math.abs(n) < 1e-9) continue; const ax = v.x1 - u.x, ay = v.y1 - u.y, s = (ax * ey - ay * ex) / n, w = (ax * cy - ay * cx) / n; if (s > .01 && s < l && w >= 0 && w <= 1) l = s; }
                return `L${(u.x + l * cx).toFixed(1)} ${(u.y + l * cy).toFixed(1)}`;
            }).join('') + 'Z';
        }

        // ---- visning ----
        alt() { this.tegn(); this.verktoy(); this.panel(); }
        palett() {
            const s = this.q('.tg-sok input').value.trim().toLowerCase(), kat = this.q('.tg-sok select').value;
            this.q('.tg-sym').innerHTML = this.K.map(k => { const l = this.O.symboler.filter(x => x.kat === k.id && (!kat || kat === k.id) && (!s || `${x.navn} ${k.navn} ${x.kode}`.toLowerCase().includes(s))); return l.length ? `<h3>${esc(k.navn)}</h3>` + l.map(x => `<button type="button" class="${this.plass === x.id ? 'pa' : ''}" aria-pressed="${this.plass === x.id}" data-g="sym" data-v="${esc(x.id)}"><span class="tg-rd" style="background:${k.farge}">${ik(this.IK[x.ikon] || this.IK.punkt)}</span>${esc(x.navn)}</button>`).join('') : ''; }).join('') || '<p>Fant ikke noe utstyr</p>';
        }
        verktoy() {
            const kn = (g, v, i, n, pa, av) => `<button type="button" class="el-kn s ${pa ? 'pa' : ''}" data-g="${g}" ${v ? `data-v="${v}"` : ''} ${av ? 'disabled' : ''} title="${n}" aria-label="${n}">${ik(I[i])}<span>${n}</span></button>`;
            this.q('.tg-verk').innerHTML = (this.laast ? '' : `<div>${kn('modus', 'velg', 'pek', 'Velg', this.modus === 'velg' && !this.plass)}${kn('modus', 'kabel', 'kabel', 'Kabel', this.modus === 'kabel')}${kn('modus', 'rom', 'rom', 'Rom', this.modus === 'rom')}${kn('modus', 'vegg', 'vegg', 'Kameravegg', this.modus === 'vegg')}${kn('modus', 'mal', 'mal', 'Målestokk', this.modus === 'mal')}</div><div class="bare-i">${kn('angre', '', 'angre', 'Angre', false, !this.hist.length)}${kn('igjen', '', 'igjen', 'Gjør om', false, !this.frem.length)}</div>`)
                + `<select class="mini" aria-label="Vis på tegningen"><option value="alt">Vis: Alt</option>${this.K.filter(k => this.D.utstyr.some(u => this.sym[u.s]?.kat === k.id)).map(k => `<option value="${k.id}" ${this.vis === k.id ? 'selected' : ''}>Vis: ${esc(k.navn)}</option>`).join('')}</select><div><button type="button" class="el-kn s ${this.visKab ? 'pa2' : ''}" aria-pressed="${this.visKab}" data-g="kab">Kabler</button><button type="button" class="el-kn s ${this.visRom ? 'pa2' : ''}" aria-pressed="${this.visRom}" data-g="visrom">Rom</button></div>`;
            const S = this.plass && this.sym[this.plass], h = this.q('.tg-hint');
            const tekst = S ? `Trykk der ${esc(S.navn.toLowerCase())} skal stå. Du kan sette ut flere.` : this.modus === 'kabel' ? (this.fra ? 'Trykk på utstyret kabelen skal til' : 'Trykk på utstyret kabelen skal gå fra') : this.modus === 'vegg' ? 'Dra en strek langs veggen der kameraet ikke skal se gjennom' : this.modus === 'rom' ? 'Dra en firkant rundt rommet' : this.modus === 'mal' ? (this.maalt ? 'Skriv lengden mellom punktene' : this.pkt.length ? 'Trykk på det andre punktet' : 'Trykk på to punkter du vet avstanden mellom, for eksempel en vegg') : '';
            h.innerHTML = tekst ? `<span>${tekst}</span>${this.maalt ? '<input id="tg-m" inputmode="decimal" aria-label="Lengde i meter" placeholder="Meter"><button type="button" data-g="maal">Lagre</button>' : ''}<button type="button" data-g="modus" data-v="velg">${S || this.modus === 'vegg' ? 'Ferdig' : 'Avbryt'}</button>` : '';
            h.hidden = !tekst;
            const m = this.q('#tg-m'); if (m) m.onkeydown = e => { if (e.key === 'Enter') this.gjor('maal'); if (e.key === 'Escape') this.sett_modus('velg'); };
            this.svg.classList.toggle('sikte', !!this.plass || this.modus !== 'velg');
        }
        melding(s) { const h = this.q('.tg-hint'); h.hidden = false; h.innerHTML = `<span>${esc(s)}</span>`; clearTimeout(this.mt); this.mt = setTimeout(() => this.verktoy(), 3000); }
        tegn() {
            const D = this.D, Z = this.Z, s = D.str, f = v => v.toFixed(1); let h = '';
            this.svg.setAttribute('viewBox', `${f(Z.x)} ${f(Z.y)} ${f(Z.w)} ${f(Z.h)}`);
            const px = this.k() || 1, vist = u => this.vis === 'alt' || this.sym[u.s]?.kat === this.vis, V = this.valgt;
            if (this.visRom) for (const r of D.rom) { const v = V?.t === 'r' && V.id === r.id; h += `<g data-r="${r.id}" class="rom ${v ? 'v' : ''}"><rect x="${f(r.x)}" y="${f(r.y)}" width="${f(r.b)}" height="${f(r.h)}" stroke-width="${f((v ? 2.5 : 1.2) * px)}"/>${v ? `<text x="${f(r.x + 6 * px)}" y="${f(r.y + 16 * px)}" font-size="${f(13 * px)}">${esc(r.navn)}</text>` : ''}</g>`; if (v && !this.laast) h += `<circle data-hj="1" class="hand" cx="${f(r.x + r.b)}" cy="${f(r.y + r.h)}" r="${f(8 * px)}" stroke-width="${f(3 * px)}"/>`; }
            if (this.utkast) h += `<g class="rom v"><rect x="${f(this.utkast.x)}" y="${f(this.utkast.y)}" width="${f(this.utkast.b)}" height="${f(this.utkast.h)}" stroke-width="${f(2.5 * px)}"/></g>`;
            for (const u of D.utstyr) if (this.sym[u.s]?.dekning && vist(u)) { h += `<path pointer-events="none" d="${this.dekning(u)}" fill="${this.kat[this.sym[u.s].kat]?.farge}" fill-opacity="${V?.t === 'u' && V.id === u.id ? .28 : .14}"/>`; }
            if (!this.laast && (this.modus === 'vegg' || V?.t === 'v' || (V?.t === 'u' && this.sym[this.U(V.id)?.s]?.dekning))) {
                for (const w of D.vegger) { const v = V?.t === 'v' && V.id === w.id, d = `M${f(w.x1)} ${f(w.y1)}L${f(w.x2)} ${f(w.y2)}`; h += `<path data-vg="${w.id}" class="treff" d="${d}" stroke-width="${f(14 * px)}"/><path pointer-events="none" d="${d}" stroke="#A33A1E" stroke-linecap="round" stroke-width="${f((v ? 5 : 3) * px)}"/>`; if (v) for (const e of [0, 1]) h += `<circle data-ve="${e}" class="hand" cx="${f(e ? w.x2 : w.x1)}" cy="${f(e ? w.y2 : w.y1)}" r="${f(8 * px)}" stroke-width="${f(3 * px)}"/>`; }
                if (this.strek) h += `<path pointer-events="none" d="M${f(this.strek[0].x)} ${f(this.strek[0].y)}L${f(this.strek[1].x)} ${f(this.strek[1].y)}" stroke="#A33A1E" stroke-linecap="round" stroke-width="${f(4 * px)}"/>`;
            }
            if (this.visKab) for (const k of D.kabler) { const a = this.U(k.a), b = this.U(k.b); if (!a || !b || (!vist(a) && !vist(b))) continue; const v = V?.t === 'k' && V.id === k.id, d = `M${f(a.x)} ${f(a.y)}L${f(a.x)} ${f(k.y)}L${f(b.x)} ${f(k.y)}L${f(b.x)} ${f(b.y)}`, c = farge(this.kab[k.t]?.farge), mx = (a.x + b.x) / 2; h += `<path data-k="${k.id}" class="treff" d="${d}" stroke-width="${f(12 * px)}"/><path pointer-events="none" fill="none" stroke-linejoin="round" d="${d}" stroke="${c}" stroke-width="${f((v ? 4 : 2) * s)}" ${a.st !== 'Ny' && b.st !== 'Ny' ? `stroke-dasharray="${f(7 * s)} ${f(5 * s)}"` : ''}/>`; if (v) { if (!this.laast) h += `<circle data-h="1" class="hand" cx="${f(mx)}" cy="${f(k.y)}" r="${f(8 * px)}" stroke-width="${f(3 * px)}"/>`; if (D.m > 0) h += `<g pointer-events="none" transform="translate(${f(mx)} ${f(k.y - 24 * px)}) scale(${px.toFixed(3)})"><rect x="-34" y="-12" width="68" height="22" rx="7" fill="#0F1B33"/><text y="4" text-anchor="middle" font-size="13" font-weight="600" fill="#fff">${tall(this.meter(k))} m</text></g>`; } }
            for (const u of D.utstyr) { const S = this.sym[u.s]; if (!S || !vist(u)) continue; const v = (V?.t === 'u' && V.id === u.id) || this.fra === u.id, w = u.kode.length * 6.8 + 8; h += `<g data-u="${u.id}" class="utst" transform="translate(${f(u.x)} ${f(u.y)}) scale(${s})" ${u.st === 'Finnes' ? 'opacity=".55"' : ''}>${v ? '<circle r="21" fill="none" stroke="#5B8DEF" stroke-width="3.500"/>' : ''}<circle r="15.500" fill="${this.kat[S.kat]?.farge}" stroke="#fff" stroke-width="2"/><g class="sy" transform="translate(-9.600 -9.600) scale(.8)">${this.IK[S.ikon] || this.IK.punkt}</g>${u.st === 'Fjernes' ? '<path d="M-13-13 13 13M13-13-13 13" stroke="#A33A1E" stroke-width="3"/>' : ''}<rect x="${f(-w / 2)}" y="17" width="${f(w)}" height="14" rx="4" fill="#fff" fill-opacity=".92"/><text y="28" text-anchor="middle" font-size="11" font-weight="600" fill="#14213D">${esc(u.kode)}</text><title>${esc(S.navn)}${u.navn ? ': ' + esc(u.navn) : ''}</title></g>`; }
            for (const p of this.pkt) h += `<circle cx="${f(p.x)}" cy="${f(p.y)}" r="${f(6 * px)}" fill="#A33A1E"/>`;
            if (this.pkt.length === 2) h += `<path d="M${f(this.pkt[0].x)} ${f(this.pkt[0].y)}L${f(this.pkt[1].x)} ${f(this.pkt[1].y)}" stroke="#A33A1E" stroke-width="${f(2.5 * px)}"/>`;
            this.lag.innerHTML = h;
        }
        panel() {
            const p = this.q('.tg-pan'), o = this.objekt(), v = this.valgt, av = this.laast ? 'disabled' : '';
            const opt = (l, x) => l.map(([a, b]) => `<option value="${esc(a)}" ${String(a) === String(x) ? 'selected' : ''}>${esc(b)}</option>`).join('');
            const hode = (i, n, u) => `<header>${i}<div><b>${n}</b><small>${u}</small></div><button type="button" class="el-kn ik" data-g="lukk" aria-label="Lukk">×</button></header>`;
            const ln = (a, b) => `<p class="ln"><span>${a}</span><b>${b}</b></p>`;
            this.el.classList.toggle('valgt', !!o);
            if (o && v.t === 'u') {
                const S = this.sym[o.s], K = this.kat[S.kat], pr = this.produkt(o), ks = this.D.kabler.filter(k => k.a === o.id || k.b === o.id), eg = S.produkter.map(i => this.prod[i]).filter(Boolean), andre = this.P.filter(x => !eg.includes(x));
                p.innerHTML = hode(`<span class="tg-rd" style="background:${K.farge}">${ik(this.IK[S.ikon] || this.IK.punkt)}</span>`, esc(S.navn), `${esc(o.kode)}${this.rom(o) ? ' · ' + esc(this.rom(o).navn) : ''}`)
                    + `<section><label class="el-felt">Produkt<select class="el-inp" data-f="p" ${av}>${pr ? '' : '<option value="">Velg produkt</option>'}${eg.length ? `<optgroup label="Koblet til symbolet">${opt(eg.map(x => [x.id, x.navn]), pr?.id)}</optgroup>` : ''}${andre.length ? `<optgroup label="Andre i biblioteket">${opt(andre.map(x => [x.id, x.navn]), pr?.id)}</optgroup>` : ''}</select></label>${pr || this.laast ? '' : '<p class="gul">Uten produkt får dette ingen pris. <button type="button" data-g="oppsett">Koble symbolet til et produkt</button></p>'}
<label class="el-felt">Merking<input class="el-inp" data-f="kode" maxlength="20" value="${esc(o.kode)}" ${av}></label><div class="el-to"><label class="el-felt">Sikringsskap<input class="el-inp" data-f="skap" list="tg-skap" maxlength="60" value="${esc(o.skap)}" placeholder="F.eks. UF1" ${av}></label><label class="el-felt">Kurs / sikring<input class="el-inp" data-f="kurs" maxlength="60" value="${esc(o.kurs)}" placeholder="F.eks. 12, C16" ${av}></label></div><datalist id="tg-skap">${[...new Set(this.D.utstyr.map(x => x.skap).filter(Boolean))].map(x => `<option value="${esc(x)}">`).join('')}</datalist>
<label class="el-felt">Plassering<input class="el-inp" data-f="navn" maxlength="120" value="${esc(o.navn)}" placeholder="F.eks. Hovedinngang" ${av}></label><div class="el-to"><label class="el-felt">Status<select class="el-inp" data-f="st" ${av}>${opt([['Ny', 'Ny'], ['Finnes', 'Finnes fra før'], ['Byttes', 'Byttes ut'], ['Fjernes', 'Fjernes']], o.st)}</select></label><label class="el-felt">Høyde, m<input class="el-inp" type="number" step="0.1" min="0" max="30" data-f="hoyde" value="${o.hoyde}" ${av}></label></div>
${S.dekning ? `<label class="el-felt">Retning<input type="range" min="0" max="359" data-f="rot" value="${o.rot}" ${av}></label><div class="el-to"><label class="el-felt">Rekkevidde<input type="range" min="1" max="40" data-f="r" value="${o.r}" ${av}></label><label class="el-felt">Vinkel<input type="range" min="20" max="360" data-f="v" value="${o.v}" ${av}></label></div>${this.laast ? '' : '<button type="button" class="el-kn m s" data-g="modus" data-v="vegg">Tegn vegg som stopper synet</button>'}` : ''}<label class="el-felt">Merknad til montøren<input class="el-inp" data-f="merknad" maxlength="300" value="${esc(o.merknad)}" ${av}></label></section>
<section>${ln('Arbeid', tall(o.st === 'Fjernes' ? .5 : o.st === 'Finnes' ? 0 : pr?.timer, 2) + ' t')}${ln('Pris til kunden', kr(this.pris(o)))}</section>
<section><h3>Kabler</h3>${ks.map(k => { const b = this.U(k.a === o.id ? k.b : k.a); return `<button type="button" class="rad" data-g="velg" data-v="k${k.id}"><i style="background:${farge(this.kab[k.t]?.farge)}"></i><span>Til ${esc(b?.kode)}<small>${esc(this.kab[k.t]?.navn)}</small></span><b>${this.D.m > 0 ? tall(this.meter(k)) + ' m' : ''}</b></button>`; }).join('') || '<p class="mut">Ingen kabel ennå</p>'}${this.laast ? '' : `<div class="kns">${S.til && !ks.length ? '<button type="button" class="el-kn m s" data-g="auto">Koble til nærmeste</button>' : ''}<button type="button" class="el-kn s" data-g="fra">Trekk kabel herfra</button></div>`}</section>
${this.laast ? '' : `<section class="kns"><button type="button" class="el-kn s" data-g="kopi">${ik(I.kopi)}Kopier</button><button type="button" class="el-kn s rod" data-g="slett">${ik(I.slett)}Slett</button></section>`}`;
            } else if (o && v.t === 'k') {
                const K = this.kab[o.t] || {}, m = this.meter(o);
                p.innerHTML = hode(`<span class="tg-rd" style="background:${farge(K.farge)}">${ik(I.kabel)}</span>`, `${esc(this.U(o.a)?.kode)} til ${esc(this.U(o.b)?.kode)}`, 'Kabel')
                    + `<section><label class="el-felt">Kabeltype<select class="el-inp" data-f="t" ${av}>${opt(this.O.kabler.map(k => [k.id, k.navn]), o.t)}</select></label><div class="el-to"><label class="el-felt">Antall kabler<input class="el-inp" type="number" min="1" max="500" step="1" data-f="ant" value="${o.ant}" ${av}></label><label class="el-felt">Ekstra meter<input class="el-inp" type="number" min="0" max="10000" data-f="ex" value="${o.ex}" ${av}></label></div></section>
<section>${this.D.m > 0 ? ln('Målt, med høyde', tall(this.strekk(o)) + ' m') + ln(`Med ${tall(this.O.svinn)} % svinn og ekstra`, tall(m) + ' m') + ln('Pris til kunden', kr(m * ((K.kost || 0) * (1 + this.paslag / 100) + (K.timer || 0) * this.timepris))) : '<p class="gul">Sett målestokk for å få lengden. <button type="button" data-g="modus" data-v="mal">Sett målestokk</button></p>'}${this.laast ? '' : '<p class="mut">Dra i punktet på kabelen for å flytte den.</p>'}</section>${this.laast ? '' : `<section class="kns"><button type="button" class="el-kn s rod" data-g="slett">${ik(I.slett)}Slett kabel</button></section>`}`;
            } else if (o && v.t === 'v') {
                p.innerHTML = hode(`<span class="tg-rd" style="background:#A33A1E">${ik(I.vegg)}</span>`, 'Kameravegg', this.D.m > 0 ? tall(Math.hypot(o.x1 - o.x2, o.y1 - o.y2) / this.D.m) + ' m' : 'Stopper synet')
                    + `<section><p class="mut">Kameraene ser ikke gjennom denne streken. Dra i endene for å flytte den. La det være åpent der det er dør eller glass.</p></section>${this.laast ? '' : `<section class="kns"><button type="button" class="el-kn s rod" data-g="slett">${ik(I.slett)}Slett vegg</button></section>`}`;
            } else if (o) {
                const m2 = this.areal(o), her = this.D.utstyr.filter(u => this.rom(u) === o);
                p.innerHTML = hode(`<span class="tg-rd" style="background:#5C667C">${ik(I.rom)}</span>`, esc(o.navn || 'Rom'), m2 ? tall(m2) + ' m²' : 'Rom')
                    + `<section><label class="el-felt">Navn<input class="el-inp" data-f="navn" maxlength="80" value="${esc(o.navn)}" ${av}></label><label class="el-felt">Type rom<select class="el-inp" data-f="type" ${av}>${opt(this.RT.map(r => [r.id, r.navn]), o.type)}</select></label><p class="mut">Typen bestemmer hvilke regler som brukes når du trykker «Foreslå utstyr». Dra rommet for å flytte det, og dra i hjørnet for å endre størrelsen.</p></section><section>${ln('Utstyr i rommet', her.length + ' stk')}</section>${this.laast ? '' : `<section class="kns"><button type="button" class="el-kn s rod" data-g="slett">${ik(I.slett)}Fjern rommet</button></section>`}`;
            } else {
                const D = this.D, uk = this.utenKabel(), up = this.utenPris(), n = D.utstyr.length, steg = (ok, a, b, kn = '') => `<li class="${ok ? 'ok' : ''}"><i>${ok ? ik(I.ok) : ''}</i><div><b>${a}</b><small>${b}</small></div>${this.laast ? '' : kn}</li>`, kn = (g, t, v = '') => `<button type="button" class="el-kn s" data-g="${g}" data-v="${v}">${t}</button>`;
                const antall = {}; for (const u of D.utstyr) antall[u.s] = (antall[u.s] || 0) + 1;
                p.innerHTML = `<section><h3>Slik blir du ferdig</h3><ol class="steg">${steg(D.m > 0, 'Målestokk', D.skala ? `1:${D.skala}, lest fra tegningen. Kontroller gjerne.` : D.m > 0 ? 'Satt' : 'Trengs for kabellengde og areal', kn('modus', D.m > 0 ? 'Endre' : 'Sett', 'mal'))}${steg(D.rom.length > 0, 'Rom', D.rom.length ? `${D.rom.length} rom på tegningen` : 'Dra opp rommene, eller hopp over', kn('modus', 'Nytt', 'rom'))}${steg(n > 0, 'Utstyr', n ? `${n} på tegningen` : 'Velg i listen, eller få forslag', kn('foresla', 'Foreslå'))}${steg(n > 0 && !uk.length, 'Kabler', uk.length ? `${uk.length} uten kabel` : n ? `${D.m > 0 ? tall(D.kabler.reduce((a, k) => a + this.meter(k), 0), 0) + ' m' : D.kabler.length + ' strekk'}` : 'Trekkes automatisk', uk.length ? kn('koble', 'Koble') : '')}${steg(n > 0 && !up.length, 'Produkter og pris', up.length ? `${up.length} uten produkt` : n ? 'Alt har produkt' : 'Kommer fra symbolene', up.length ? kn('velg', 'Vis', 'u' + up[0].id) : '')}</ol></section>
${n ? `<section><h3>På tegningen</h3>${this.O.symboler.filter(s => antall[s.id]).map(s => `<p class="ln"><span><i class="pr" style="background:${this.kat[s.kat].farge}"></i>${esc(s.navn)}</span><b>${antall[s.id]}</b></p>`).join('')}</section>` : ''}<section><label class="el-felt">Størrelse på symbolene<input type="range" min="0.4" max="2.5" step="0.1" data-f="str" value="${D.str}"></label></section>`;
            }
        }
    }
    return {
        start(el, net, d) { t?.slutt(); t = new Flate(el, net, d); },
        // Lagrer det som venter, før siden leser tegningen fra databasen.
        async flush() { await t?.lagre(); return !t?.feil; },
        sett(json) { t?.sett(json); },
        stopp() { t?.slutt(); t = null; }
    };
})();
