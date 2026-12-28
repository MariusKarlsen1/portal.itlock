// Lar montøren åpne kameraet og skanne EAN/GTIN-strekkoder på varer som skal
// plukkes på en arbeidsordre, i stedet for å måtte hake av manuelt for hver
// vare - raskere når man står og pakker fysiske varer. Bruker nettleserens
// innebygde BarcodeDetector der den finnes (Chrome/Edge på Android og
// desktop). Mangler den (bl.a. Safari på iPhone og Firefox), lastes
// html5-qrcode (ZXing) inn første gang og leser strekkoden fra kameraet i
// stedet, så skanningen virker i alle nettlesere.
window.eanSkanner = (function () {
    const BIBLIOTEK = 'https://unpkg.com/html5-qrcode@2.3.8/html5-qrcode.min.js';

    const FORMATER = ['ean_13', 'ean_8', 'upc_a', 'upc_e', 'code_128', 'code_39', 'itf'];

    let stream = null;
    let oktNr = 0;
    let aktivRef = null;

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

    // Samme strekkode meldes ikke flere ganger i sekundet mens den er i bildet.
    function lagMelder(dotNetRef) {
        let sisteKode = null;
        let sisteTid = 0;
        return async kode => {
            const naa = Date.now();
            if (kode !== sisteKode || naa - sisteTid > 1500) {
                sisteKode = kode;
                sisteTid = naa;
                if (navigator.vibrate) navigator.vibrate(60);
                await dotNetRef.invokeMethodAsync('OnStrekkodeSkannet', kode);
            }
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

    async function start(videoEl, dotNetRef) {
        stop();
        aktivRef = dotNetRef;
        const okt = ++oktNr;
        const meld = lagMelder(dotNetRef);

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
            try {
                reserve = await lagReserve();
            } catch (err) {
                if (okt !== oktNr) return;
                stop();
                await dotNetRef.invokeMethodAsync('OnSkannerFeil', err.message);
                return;
            }
        }

        const lerret = document.createElement('canvas');
        while (okt === oktNr && stream) {
            let kode = null;
            try {
                if (innebygd) {
                    const koder = await innebygd.detect(videoEl);
                    kode = koder.length > 0 ? koder[0].rawValue : null;
                } else {
                    const fil = await utsnitt(videoEl, lerret);
                    kode = fil ? await lesFil(reserve, fil) : null;
                }
            } catch {
                // Enkeltbilder som ikke lar seg lese hoppes over.
            }
            if (okt !== oktNr) return;
            if (kode) await meld(kode);
            await new Promise(ok => setTimeout(ok, innebygd ? 80 : 120));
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
            const innebygd = await lagInnebygd();
            if (innebygd) {
                const funn = await innebygd.detect(await createImageBitmap(fil));
                kode = funn.length > 0 ? funn[0].rawValue : null;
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

    return { start, stop, stotter, lesBilde };
})();
