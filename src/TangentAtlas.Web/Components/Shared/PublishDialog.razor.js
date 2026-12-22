// Opens the dialog over the page, which can't be reached until it closes, and says when the browser closes it (Esc).
export function open(dialog, component) {
    dialog.addEventListener('close', () => component.invokeMethodAsync('Closed'));
    dialog.showModal();
}
