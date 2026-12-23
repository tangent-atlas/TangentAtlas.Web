// Opens the dialog over the page.  Escape does what its × does, so what was typed is saved first.
export function open(dialog) {
    dialog.addEventListener('cancel', event => {
        event.preventDefault();
        document.activeElement?.blur();   // hands over what is still being typed
        dialog.querySelector('[data-close]').click();
    });
    dialog.addEventListener('close', () => {
        if (dialog.isConnected && !dialog.dataset.closing) {
            dialog.showModal();   // a browser may close it at a second Escape, whatever the page says
        }
    });
    dialog.showModal();
}

export function close(dialog) {
    dialog.dataset.closing = 'true';
    dialog.close();
}
