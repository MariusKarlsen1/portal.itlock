// Skanner strekkoder på varer med kameraet i nettleseren. Tre lesere i samme løkke:
// 1. egen EAN-13/EAN-8-leser (lesEan), som virker i alle nettlesere, også på iPhone og uten nett
// 2. nettleserens BarcodeDetector der den finnes (Chrome/Edge på Android og desktop)
// 3. html5-qrcode (ZXing) når 2 mangler, for andre kodetyper enn EAN. Lastes i bakgrunnen.
window.eanSkanner = (function () {
    const BIBLIOTEK = 'https://unpkg.com/html5-qrcode@2.3.8/html5-qrcode.min.js';

    const FORMATER = ['ean_13', 'ean_8', 'upc_a', 'upc_e', 'code_128', 'code_39', 'itf'];

    let stream = null;
    let oktNr = 0;
    let aktivRef = null;

    // ---------- Egen EAN-leser ----------

    // Bredden på de fire strekene/mellomrommene i hvert siffer (L-koden). G er den samme baklengs.
    const SIFFER = [[3, 2, 1, 1], [2, 2, 2, 1], [2, 1, 2, 2], [1, 4, 1, 1], [1, 1, 3, 2], [1, 2, 3, 1], [1, 1, 1, 4], [1, 3, 1, 2], [1, 2, 1, 3], [3, 1, 1, 2]];
    const PARITET = ['LLLLLL', 'LLGLGG', 'LLGGLG', 'LLGGGL', 'LGLLGG', 'LGGLLG', 'LGGGLL', 'LGLGLG', 'LGLGGL', 'LGGLGL'];

    // Kantene langs en linje: annenhver topp og bunn i lysstyrken, og kanten midt mellom dem.
    // Tåler uskarpt bilde og ujevnt lys bedre enn en fast grense mellom svart og hvitt.
    function strek(linje) {
        const n = linje.length;
        let min = 255, maks = 0;
        for (let i = 0; i < n; i++) { if (linje[i] < min) min = linje[i]; if (linje[i] > maks) maks = linje[i]; }
        const terskel = Math.max(9, (maks - min) * 0.12);
        const topper = [];
        let ned = true, best = 0;
        for (let i = 1; i < n; i++) {
            if (ned ? linje[i] > linje[best] : linje[i] < linje[best]) best = i;
            else if (Math.abs(linje[i] - linje[best]) > terskel) { topper.push(best); ned = !ned; best = i; }
        }
        topper.push(best);
        const kanter = [];
        for (let t = 1; t < topper.length; t++) {
            const a = topper[t - 1], b = topper[t], midt = (linje[a] + linje[b]) / 2, faller = linje[a] > linje[b];
            let k = a;
            while (k < b && (faller ? linje[k + 1] > midt : linje[k + 1] < midt)) k++;
            const d = linje[k + 1] - linje[k];
            kanter.push(k + (d ? (midt - linje[k]) / d : 0.5));
        }
        // Første kant går fra lyst til mørkt, så bredde 0, 2, 4 ... er svarte streker.
        const bredder = [];
        for (let i = 1; i < kanter.length; i++) bredder.push(kanter[i] - kanter[i - 1]);
        return bredder;
    }

    // Beste siffer for fire bredder. vekst = hvor mye strekene er for brede (uskarpt eller mørkt bilde).
    function siffer(b, i, modul, vekst, forstSvart, medG) {
        const w = [];
        let sum = 0;
        for (let j = 0; j < 4; j++) {
            w.push(b[i + j] + ((j % 2 === 0) === forstSvart ? -vekst : vekst));
            sum += w[j];
        }
        if (sum < modul * 5.4 || sum > modul * 8.6) return null;
        let best = null, nest = 9;
        for (let d = 0; d < 10; d++) {
            for (const g of medG ? [false, true] : [false]) {
                let feil = 0;
                for (let j = 0; j < 4; j++) feil += Math.abs(w[j] * 7 / sum - SIFFER[d][g ? 3 - j : j]);
                if (!best || feil < best.feil) { nest = best ? best.feil : 9; best = { d, g, feil }; } else if (feil < nest) nest = feil;
            }
        }
        return best.feil < 1.7 && nest - best.feil > 0.15 ? best : null;
    }

    function gyldig(kode) {
        let sum = 0;
        for (let i = kode.length - 2, v = 3; i >= 0; i--, v = 4 - v) sum += +kode[i] * v;
        return (10 - sum % 10) % 10 === +kode[kode.length - 1];
    }

    function tolk(b, start, halv) {
        const antall = 11 + halv * 8;
        if (start + antall > b.length) return null;
        let sum = 0;
        for (let i = 0; i < antall; i++) sum += b[start + i];
        const modul = sum / (11 + halv * 14);
        const midt = start + 3 + halv * 4, slutt = midt + 5 + halv * 4;
        for (const i of [start, start + 1, start + 2, midt, midt + 1, midt + 2, midt + 3, midt + 4, slutt, slutt + 1, slutt + 2]) {
            if (b[i] < modul * 0.3 || b[i] > modul * 2) return null;
        }
        // Lys marg på minst én side.
        if (start > 0 && b[start - 1] < modul * 3 && slutt + 3 < b.length && b[slutt + 3] < modul * 3) return null;
        const svart = (b[start] + b[start + 2] + b[midt + 1] + b[midt + 3] + b[slutt] + b[slutt + 2]) / 6;
        const lys = (b[start + 1] + b[midt] + b[midt + 2] + b[midt + 4] + b[slutt + 1]) / 5;
        const vekst = (svart - lys) / 2;
        let kode = '', par = '';
        for (let i = 0; i < halv; i++) {
            const s = siffer(b, start + 3 + i * 4, modul, vekst, false, halv === 6);
            if (!s) return null;
            kode += s.d; par += s.g ? 'G' : 'L';
        }
        for (let i = 0; i < halv; i++) {
            const s = siffer(b, midt + 5 + i * 4, modul, vekst, true, false);
            if (!s) return null;
            kode += s.d;
        }
        if (halv === 6) {
            const forste = PARITET.indexOf(par);
            if (forste < 0) return null;
            kode = forste + kode;
        }
        return gyldig(kode) ? kode : null;
    }

    function lesLinje(linje) {
        const b = strek(linje);
        for (const r of [b, null]) {
            // Opp ned: samme streker lest baklengs. Må fortsatt begynne med en svart.
            const x = r || (b.length % 2 ? [...b].reverse() : b.slice(0, -1).reverse());
            for (let i = 0; i + 43 <= x.length; i += 2) {
                const kode = tolk(x, i, 6) || tolk(x, i, 4);
                if (kode) return kode;
            }
        }
        return null;
    }

    // Gjør en uskarp linje skarpere: trekker fra et utjevnet bilde av den.
    function skarp(linje, r, styrke) {
        const n = linje.length, ut = new Float32Array(n);
        let jevn = linje;
        for (let runde = 0; runde < 2; runde++) {
            const ny = new Float32Array(n);
            let sum = 0;
            for (let i = -r; i <= r; i++) sum += jevn[Math.max(0, i)];
            for (let i = 0; i < n; i++) {
                ny[i] = sum / (2 * r + 1);
                sum += jevn[Math.min(n - 1, i + r + 1)] - jevn[Math.max(0, i - r)];
            }
            jevn = ny;
        }
        for (let i = 0; i < n; i++) ut[i] = Math.max(0, Math.min(255, linje[i] + styrke * (linje[i] - jevn[i])));
        return ut;
    }

    // Først vanlige linjer. Gir det ingenting: snitt av flere rader mot støy, og skarpgjøring mot uskarpt bilde.
    const FORSOK = [
        { rader: 1, linjer: 44 }, { rader: 5, linjer: 24 }, { rader: 4, linjer: 20, r: 2, styrke: 3 },
        { rader: 5, linjer: 20, r: 4, styrke: 4 }, { rader: 6, linjer: 20, r: 7, styrke: 5 }
    ];

    // Leser linjer på tvers og på langs. To linjer må gi samme kode, så en feillesing slipper ikke gjennom.
    function lesEan(bilde) {
        const { data, width: b, height: h } = bilde;
        const graa = new Uint8Array(b * h);
        for (let i = 0, j = 0; i < graa.length; i++, j += 4) graa[i] = (data[j] * 77 + data[j + 1] * 151 + data[j + 2] * 28) >> 8;
        const funn = {};
        for (const { rader, linjer, r, styrke } of FORSOK) for (const paaLangs of [false, true]) {
            const lengde = paaLangs ? h : b, bredde = paaLangs ? b : h, steg = paaLangs ? b : 1, tvers = paaLangs ? 1 : b;
            for (let n = 0; n < linjer; n++) {
                // Fra midten og utover.
                const y = Math.round(bredde / 2 + (n % 2 ? -1 : 1) * Math.ceil(n / 2) * bredde * 0.92 / linjer);
                if (y < rader || y > bredde - 1 - rader) continue;
                let linje = new Float32Array(lengde);
                for (let rad = -rader; rad <= rader; rad++) {
                    for (let x = 0, p = (y + rad) * tvers; x < lengde; x++, p += steg) linje[x] += graa[p];
                }
                for (let x = 0; x < lengde; x++) linje[x] /= 2 * rader + 1;
                if (r) linje = skarp(linje, r, styrke);
                const kode = lesLinje(linje);
                if (kode && (funn[kode] = (funn[kode] || 0) + 1) >= (kode.length === 8 ? 3 : 2)) return kode;
            }
        }
        return null;
    }

    // Tegner bildet (video eller foto) på lerretet, høyst maks piksler på langsiden.
    function tilBilde(kilde, b, h, lerret, maks) {
        const skala = Math.min(1, maks / Math.max(b, h));
        lerret.width = Math.round(b * skala);
        lerret.height = Math.round(h * skala);
        const g = lerret.getContext('2d', { willReadFrequently: true });
        g.drawImage(kilde, 0, 0, lerret.width, lerret.height);
        return g.getImageData(0, 0, lerret.width, lerret.height);
    }

    function stotter() {
        return true;
    }

    function harInnebygd() {
        return 'BarcodeDetector' in window;
    }

    function lastBibliotek() {
        if (window.Html5Qrcode) {
            return Promise.resolve();
        }
        return new Promise((ok, feil) => {
            const s = document.createElement('script');
            s.src = BIBLIOTEK;
            s.onload = () => ok();
            s.onerror = () => feil(new Error('Kunne ikke laste skanneren. Sjekk nettforbindelsen.'));
            document.head.appendChild(s);
        });
    }

    // Samme strekkode meldes én gang så lenge den er i bildet. Ta den bort og hold den fram igjen for å telle én til.
    function lagMelder(dotNetRef, videoEl, hoppOver) {
        let sisteKode = hoppOver || null;
        let sisteTid = hoppOver ? Date.now() + 1500 : 0; // tid til å starte kameraet
        return async kode => {
            const naa = Date.now();
            const ny = kode !== sisteKode || naa - sisteTid > 1200;
            sisteKode = kode;
            sisteTid = naa;
            if (!ny) return;
            if (navigator.vibrate) navigator.vibrate(60);
            const ramme = videoEl.parentElement;
            ramme.style.boxShadow = '0 0 0 5px #2B7A4B'; // iPhone kan ikke vibrere: vis at koden er lest
            setTimeout(() => { ramme.style.boxShadow = ''; }, 700);
            try {
                await dotNetRef.invokeMethodAsync('OnStrekkodeSkannet', kode);
            } catch (err) {
                console.error(err);
                await dotNetRef.invokeMethodAsync('OnSkannerFeil', 'Leste ' + kode + ', men fikk ikke slått opp varen. Prøv igjen.').catch(() => { });
            }
            sisteTid = Date.now();
        };
    }

    // Forklarer hvorfor kameraet ikke startet, så montøren vet hva som må gjøres.
    function kameraFeil(err) {
        const navn = err && err.name ? err.name : '';
        const tekst = String(err && err.message ? err.message : err || '');
        if (!window.isSecureContext || !navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
            return 'Kameraet er blokkert: siden må åpnes over en sikker tilkobling (https).';
        }
        if (navn === 'NotAllowedError' || navn === 'SecurityError' || /notallowed|permission|denied|not allowed/i.test(tekst)) {
            return 'Kameraet er blokkert for denne siden. Slå på kameratilgang i telefonens innstillinger, eller ta bilde av strekkoden.';
        }
        if (navn === 'NotFoundError' || navn === 'OverconstrainedError' || /notfound|no camera|requested device not found/i.test(tekst)) {
            return 'Fant ikke noe kamera på enheten. Ta bilde av strekkoden eller skriv inn varenummeret.';
        }
        if (navn === 'NotReadableError' || navn === 'AbortError' || /notreadable|could not start|in use/i.test(tekst)) {
            return 'Kameraet brukes av en annen app. Lukk den og prøv igjen.';
        }
        return 'Fikk ikke startet kameraet (' + (navn || tekst) + '). Ta bilde av strekkoden eller skriv inn varenummeret.';
    }

    // Nettleserens egen leser, når den finnes OG faktisk kan lese strekkoder. Noen
    // nettlesere har BarcodeDetector uten støtte for en eneste kodetype.
    async function lagInnebygd() {
        if (!harInnebygd()) return null;
        try {
            const kan = await BarcodeDetector.getSupportedFormats();
            const bruk = FORMATER.filter(f => kan.includes(f));
            return bruk.includes('ean_13') ? new BarcodeDetector({ formats: bruk }) : null;
        } catch {
            return null;
        }
    }

    // Reserveleseren (iPhone): leser ett stillbilde om gangen i full oppløsning.
    async function lagReserve() {
        await lastBibliotek();
        let holder = document.getElementById('ean-bilde-holder');
        if (!holder) {
            holder = document.createElement('div');
            holder.id = 'ean-bilde-holder';
            holder.style.display = 'none';
            document.body.appendChild(holder);
        }
        const F = window.Html5QrcodeSupportedFormats;
        return new window.Html5Qrcode(holder.id, {
            formatsToSupport: [F.EAN_13, F.EAN_8, F.UPC_A, F.UPC_E, F.CODE_128, F.CODE_39, F.ITF], verbose: false
        });
    }

    async function lesFil(leser, fil) {
        try {
            return await leser.scanFile(fil, false);
        } catch {
            return null;
        }
    }

    // Midten av kamerabildet, der streken på skjermen er.
    function utsnitt(video, lerret) {
        const b = video.videoWidth, h = video.videoHeight;
        if (!b || !h) return Promise.resolve(null);
        const ub = Math.round(b * 0.96), uh = Math.round(Math.min(h * 0.6, ub * 0.6));
        const skala = Math.min(1, 1280 / ub);
        lerret.width = Math.round(ub * skala);
        lerret.height = Math.round(uh * skala);
        lerret.getContext('2d').drawImage(video, (b - ub) / 2, (h - uh) / 2, ub, uh, 0, 0, lerret.width, lerret.height);
        return new Promise(ok => lerret.toBlob(x => ok(x ? new File([x], 'ramme.png', { type: 'image/png' }) : null), 'image/png'));
    }

    // hoppOver: koden som nettopp er behandlet. Den meldes ikke før den har vært ute av bildet.
    async function start(videoEl, dotNetRef, hoppOver) {
        stop();
        aktivRef = dotNetRef;
        const okt = ++oktNr;
        const meld = lagMelder(dotNetRef, videoEl, hoppOver);

        let ny = null;
        try {
            // Høy oppløsning: med standardbildet (640 px) blir strekene for grove til å leses.
            ny = await navigator.mediaDevices.getUserMedia({
                video: { facingMode: { ideal: 'environment' }, width: { ideal: 1920 }, height: { ideal: 1080 } }, audio: false
            });
            if (okt !== oktNr) {
                ny.getTracks().forEach(t => t.stop());
                return;
            }
            stream = ny;
            const spor = ny.getVideoTracks()[0];
            const kan = spor && spor.getCapabilities ? spor.getCapabilities() : {};
            if (kan.focusMode && kan.focusMode.includes('continuous')) {
                spor.applyConstraints({ advanced: [{ focusMode: 'continuous' }] }).catch(() => { });
            }
            // Nye iPhoner får ikke skarpt bilde på nært hold. Med zoom kan telefonen holdes litt lenger unna.
            if (!harInnebygd() && kan.zoom && kan.zoom.max >= 2) {
                spor.applyConstraints({ advanced: [{ zoom: 2 }] }).catch(() => { });
            }
            videoEl.setAttribute('playsinline', '');
            videoEl.muted = true;
            videoEl.srcObject = ny;
            await videoEl.play();
        } catch (err) {
            if (okt !== oktNr) return;
            stop();
            await dotNetRef.invokeMethodAsync('OnSkannerFeil', kameraFeil(err));
            return;
        }

        const innebygd = await lagInnebygd();
        let reserve = null;
        if (!innebygd) {
            // Bare for andre kodetyper enn EAN, så skanningen venter ikke på den.
            lagReserve().then(l => { reserve = l; }).catch(() => { });
        }

        const lerret = document.createElement('canvas'), lerret2 = document.createElement('canvas');
        const startet = Date.now();
        let lest = false, tips = false;
        for (let runde = 1; okt === oktNr && stream; runde++) {
            let kode = null;
            try {
                if (videoEl.videoWidth) {
                    if (innebygd) {
                        const koder = await innebygd.detect(videoEl);
                        kode = koder.length > 0 ? koder[0].rawValue : null;
                    }
                    kode = kode || lesEan(tilBilde(videoEl, videoEl.videoWidth, videoEl.videoHeight, lerret, 1600));
                    if (!kode && reserve && runde % 5 === 0) {
                        const fil = await utsnitt(videoEl, lerret2);
                        kode = fil ? await lesFil(reserve, fil) : null;
                    }
                }
            } catch {
                // Enkeltbilder som ikke lar seg lese hoppes over.
            }
            if (okt !== oktNr) return;
            if (kode) {
                lest = true;
                await meld(kode);
            } else if (!lest && !tips && Date.now() - startet > 8000) {
                tips = true;
                await dotNetRef.invokeMethodAsync('OnSkannerFeil', 'Får ikke lest strekkoden ennå. Hold telefonen 15–20 cm unna, rett forfra og med godt lys, eller ta bilde av den.').catch(() => { });
            }
            await new Promise(ok => setTimeout(ok, 90));
        }
    }

    function stop() {
        oktNr++;
        if (stream) {
            stream.getTracks().forEach(t => t.stop());
            stream = null;
        }
    }

    // Leser strekkoden fra et bilde tatt med telefonens vanlige kamera. Det
    // trenger ingen kameratillatelse i nettleseren, så det virker også når
    // kameraet er blokkert for siden.
    async function lesBilde(input) {
        const fil = input && input.files && input.files[0];
        const ref = aktivRef;
        if (input) input.value = '';
        if (!fil || !ref) {
            return;
        }

        let kode = null;
        try {
            const bilde = await createImageBitmap(fil), innebygd = await lagInnebygd(), lerret = document.createElement('canvas');
            if (innebygd) {
                const funn = await innebygd.detect(bilde);
                kode = funn.length > 0 ? funn[0].rawValue : null;
            }
            for (const maks of [1600, 3000, 900]) {
                kode = kode || lesEan(tilBilde(bilde, bilde.width, bilde.height, lerret, maks));
            }
            if (!kode) {
                kode = await lesFil(await lagReserve(), fil);
            }
        } catch {
            kode = null;
        }

        if (kode) {
            await ref.invokeMethodAsync('OnStrekkodeSkannet', kode);
        } else {
            await ref.invokeMethodAsync('OnSkannerFeil', 'Fant ingen strekkode i bildet. Ta bildet nærmere, rett forfra og med godt lys.');
        }
    }

    return { start, stop, stotter, lesBilde, lesEan };
})();
