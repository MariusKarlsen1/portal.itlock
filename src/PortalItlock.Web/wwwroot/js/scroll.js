// Blazor fanger opp klikk på <a href="#id"> og ruter dem gjennom
// NavigationManager, som ikke scroller til fragmentet når man allerede står
// på siden. Knapper som skal hoppe til en seksjon kaller derfor denne i
// stedet. Ligger i egen fil fordi <script> inne i en komponent ikke kjøres
// når komponenten rendres av Blazor.
// Servicerunden: på mobil hopper siden ned til døren når man trykker på den
// på plantegningen eller går til neste dør (dørpanelet ligger under tegningen).
window.servicerundeTilDor = function () {
    if (window.innerWidth > 1000) return;
    var el = document.querySelector('.srk-hoyre');
    if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
};

// Ruller bare så langt som trengs for at hele elementet skal synes.
window.scrollTilSynlig = function (id) {
    var el = document.getElementById(id);
    if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }
};

// Pakkevelgeren på døren: klikk hvor som helst utenfor lukker listen.
document.addEventListener('click', function (e) {
    var velger = document.querySelector('.pakke-velger-anker');
    if (!velger || !(e.target instanceof Element) || e.target.closest('.pakke-velger-anker, [data-pakkeknapp]')) return;
    var lukk = velger.querySelector('.pakke-velger-lukk');
    if (lukk) {
        lukk.click();
    }
}, true);

window.scrollTilElement = function (id) {
    var el = document.getElementById(id);
    if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
};

// Nedtrekk med [data-utenfor]: klikk utenfor eller Esc lukker (trykker på den skjulte lukkeknappen).
function lukkUtenfor() {
    var kn = document.querySelector('[data-utenfor] [data-utenfor-lukk]');
    if (kn) {
        kn.click();
    }
}
document.addEventListener('click', function (e) {
    if (e.target instanceof Element && !e.target.closest('[data-utenfor], [data-utenfor-knapp]')) {
        lukkUtenfor();
    }
}, true);
document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') {
        lukkUtenfor();
    }
});

// Hopper til en del på tilbudet i Elektro.
window.scrollTilId = function (id) {
    requestAnimationFrame(function () {
        const e = document.getElementById(id);
        if (e) { e.scrollIntoView({ behavior: 'smooth', block: 'start' }); }
    });
};
