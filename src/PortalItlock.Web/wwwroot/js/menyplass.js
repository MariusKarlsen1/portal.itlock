// Nedtrekksmenyer («Nytt», «⋯» o.l.) ligger inne i kort som klipper det som stikker
// utenfor (overflow: hidden/auto). Da ble menyen kuttet når det var lite innhold under
// knappen. Her flyttes en meny som blir klippet (eller går utenfor skjermen) til en fast
// plass over alt annet, rett under knappen - eller over knappen når det ikke er plass under.
// Gjelder alle menyer: absolutt plassert med z-index 20 eller høyere (menyene i portalen
// ligger på 41 over et usynlig bakteppe på 40).
(function () {
    const aktive = new Set();

    function erMeny(el) {
        if (!(el instanceof HTMLElement) || el.dataset.menyplass === 'fast') return false;
        const s = getComputedStyle(el);
        if (s.position !== 'absolute') return false;
        const z = parseInt(s.zIndex, 10);
        if (isNaN(z) || z < 20 || el.offsetWidth <= 40 || el.offsetHeight <= 24) return false;
        if (s.visibility === 'hidden' || s.opacity === '0') return false;
        // Bare menyer som nettopp er åpnet: knappen ved siden av står som åpen,
        // eller menyen har et usynlig bakteppe rett foran seg.
        const anker = el.parentElement;
        if (anker && anker.querySelector(':scope > [aria-expanded="true"], :scope > * > [aria-expanded="true"]')) return true;
        const forrige = el.previousElementSibling;
        return !!forrige && getComputedStyle(forrige).position === 'fixed';
    }

    function klippes(el) {
        const r = el.getBoundingClientRect();
        if (r.bottom > window.innerHeight - 4 || r.right > window.innerWidth || r.left < 0) return true;
        for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
            const s = getComputedStyle(p);
            if (s.overflowX !== 'visible' || s.overflowY !== 'visible') {
                const pr = p.getBoundingClientRect();
                if (r.top < pr.top - 1 || r.bottom > pr.bottom + 1 || r.left < pr.left - 1 || r.right > pr.right + 1) return true;
            }
        }
        return false;
    }

    function plasser(el) {
        const anker = el.parentElement;
        if (!anker || !el.isConnected) return;
        const knapp = anker.querySelector('button[aria-expanded], button') || anker;
        const k = knapp.getBoundingClientRect();
        const b = el.offsetWidth, h = el.offsetHeight;
        const vw = window.innerWidth, vh = window.innerHeight;
        // Høyrekant mot knappens høyrekant, som menyene står i dag; innenfor skjermen.
        let left = Math.min(Math.max(8, k.right - b), vw - b - 8);
        let top = k.bottom + 6;
        if (top + h > vh - 8 && k.top - h - 6 >= 8) top = k.top - h - 6;
        top = Math.max(8, Math.min(top, vh - h - 8));
        el.style.position = 'fixed';
        el.style.left = left + 'px';
        el.style.top = top + 'px';
        el.style.right = 'auto';
        el.style.bottom = 'auto';
        el.style.maxHeight = (vh - 16) + 'px';
        el.style.overflowY = 'auto';
        // En forelder med transform gjør «fixed» relativ til den: rett opp forskjellen.
        const r = el.getBoundingClientRect();
        if (Math.abs(r.left - left) > 1 || Math.abs(r.top - top) > 1) {
            el.style.left = (2 * left - r.left) + 'px';
            el.style.top = (2 * top - r.top) + 'px';
        }
    }

    function sjekk(el) {
        if (aktive.has(el) || !erMeny(el) || !klippes(el)) return;
        aktive.add(el);
        plasser(el);
    }

    function gjennomga(node) {
        if (!(node instanceof HTMLElement)) return;
        sjekk(node);
        node.querySelectorAll('[role="menu"], [class*="meny"], [class*="menu"], [class*="dropdown"]').forEach(sjekk);
    }

    new MutationObserver(function (endringer) {
        for (const e of endringer) {
            e.addedNodes.forEach(gjennomga);
        }
        for (const el of aktive) {
            if (!el.isConnected) aktive.delete(el);
        }
    }).observe(document.documentElement, { childList: true, subtree: true });

    function flyttAlle() {
        for (const el of aktive) {
            if (el.isConnected) plasser(el); else aktive.delete(el);
        }
    }
    window.addEventListener('scroll', flyttAlle, true);
    window.addEventListener('resize', flyttAlle);
})();
