// Kopierer tekst til utklippstavlen. Er den nye måten sperret i nettleseren, brukes den gamle.
window.kopierTekst = async function (tekst) {
    try {
        await navigator.clipboard.writeText(tekst);
        return true;
    } catch {
        const felt = document.createElement('textarea');
        felt.value = tekst;
        felt.style.cssText = 'position:fixed;opacity:0';
        document.body.appendChild(felt);
        felt.select();
        try { return document.execCommand('copy'); } catch { return false; } finally { felt.remove(); }
    }
};
