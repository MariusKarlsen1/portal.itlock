// Dra og slipp i lister (plantegninger i byggetrinn): markerer elementet som dras
// ([data-dra]) og målet man holder over ([data-slipp]) med klassene .drar og
// .slipp-mal. Selve flyttingen gjøres av Blazor (@ondragstart / @ondrop), så dette
// er bare det visuelle - uten et kall til serveren for hver musebevegelse.
(function () {
    function rydd() {
        document.querySelectorAll('.drar, .slipp-mal').forEach(function (el) {
            el.classList.remove('drar', 'slipp-mal');
        });
    }

    document.addEventListener('dragstart', function (e) {
        var el = e.target.closest && e.target.closest('[data-dra]');
        if (!el || el.getAttribute('draggable') !== 'true') return;
        // Firefox starter ikke dra uten data.
        if (e.dataTransfer) {
            e.dataTransfer.setData('text/plain', el.dataset.dra);
            e.dataTransfer.effectAllowed = 'move';
        }
        var kort = el.dataset.dra === 'gruppe' ? el.closest('[data-slipp]') : el;
        if (kort) setTimeout(function () { kort.classList.add('drar'); }, 0);
    });

    document.addEventListener('dragover', function (e) {
        var mal = e.target.closest && e.target.closest('[data-slipp]');
        document.querySelectorAll('.slipp-mal').forEach(function (el) {
            if (el !== mal) el.classList.remove('slipp-mal');
        });
        if (mal && !mal.classList.contains('drar')) mal.classList.add('slipp-mal');
    });

    // Filer fra PC-en over Vedlegg: body.drar-filer slår på filvelgeren som ligger usynlig over hver mappe,
    // så nettleseren legger filene rett i den. Utenfor en mappe skjer ingenting (ellers åpnes filen i fanen).
    function filer(e) {
        return e.dataTransfer && Array.prototype.indexOf.call(e.dataTransfer.types, 'Files') >= 0 && document.querySelector('.vm-slipp');
    }
    ['dragenter', 'dragover', 'drop'].forEach(function (navn) {
        document.addEventListener(navn, function (e) {
            if (!filer(e)) return;
            document.body.classList.toggle('drar-filer', navn !== 'drop');
            if (!(e.target.matches && e.target.matches('input[type=file]'))) e.preventDefault();
        });
    });
    document.addEventListener('dragleave', function (e) {
        if (!e.relatedTarget) { document.body.classList.remove('drar-filer'); rydd(); }
    });

    document.addEventListener('drop', rydd);
    document.addEventListener('dragend', rydd);
})();
