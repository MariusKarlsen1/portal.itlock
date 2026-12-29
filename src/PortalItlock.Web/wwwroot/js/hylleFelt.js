// Enter eller pil i et hyllefelt i varelisten går til samme felt på neste vare.
document.addEventListener('keydown', e => {
    const felt = e.target;
    if (!(felt instanceof HTMLInputElement) || !('hylle' in felt.dataset) || !['Enter', 'ArrowDown', 'ArrowUp'].includes(e.key)) return;
    e.preventDefault();
    const alle = [...felt.closest('table').querySelectorAll('input[data-hylle]')];
    const neste = alle[alle.indexOf(felt) + (e.key === 'ArrowUp' ? -1 : 1)];
    if (neste) {
        neste.focus();
        neste.select();
    } else {
        felt.blur();
    }
});
