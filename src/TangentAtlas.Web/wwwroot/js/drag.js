// Dragging on the portfolio page: the page decides what a drop does (on the server); the browser needs only to be told what
// is being dragged, which Firefox requires before it starts a drag at all.  Anything marked data-drag can be dragged.
document.addEventListener('dragstart', (event) => {
    const source = event.target instanceof Element ? event.target.closest('[data-drag]') : null;
    if (source && event.dataTransfer) {
        event.dataTransfer.setData('text/plain', source.getAttribute('data-drag') || '');
        event.dataTransfer.effectAllowed = source.getAttribute('data-drag-effect') || 'move';
    }
});
