// Opens the dialog over the page, its weight selected to type over.  Escape does what Cancel does.
export function open(dialog) {
    dialog.addEventListener('cancel', event => {
        event.preventDefault();
        dialog.querySelector('[data-close]').click();
    });
    dialog.showModal();
    dialog.querySelector('input').select();
}

export function close(dialog) {
    dialog.close();
}
