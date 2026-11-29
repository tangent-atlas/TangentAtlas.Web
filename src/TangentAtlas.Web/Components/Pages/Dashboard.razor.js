// The dashboard's cards, dragged into order by their grips (founder, November 28): SortableJS (MIT, lib/sortablejs), the
// library Microsoft's Blazor Sortable and Fluent UI Blazor's sortable list are built on.  While a card is dragged, the
// others slide aside and the gap shows where it will land; on release the page is told the new order, once.  The cards
// stay Blazor's: the moved card is put back where Blazor left it, and Blazor re-renders them in the order saved.

export function attach(list, page) {
    let home = null;              // the node the dragged card was before, to put it back
    let suppressClick = false;    // the click a browser may send after a drag, which would open the grip's menu
    const sortable = Sortable.create(list, {
        handle: '.ta-card-grip',
        draggable: '.ta-card-draggable',
        animation: 150,
        forceFallback: true,      // pointer events, not the browser's own drag image: the card itself follows the pointer
        fallbackOnBody: true,
        fallbackTolerance: 4,     // a press that doesn't move is a click (the grip's menu), not a drag
        ghostClass: 'ta-card-ghost',
        chosenClass: 'ta-card-chosen',
        dragClass: 'ta-card-lifted',
        onStart(event) {
            home = event.item.nextSibling;
            document.documentElement.classList.add('ta-dragging');
            for (const open of list.querySelectorAll('details[open]')) {
                open.removeAttribute('open');
            }
        },
        onEnd(event) {
            document.documentElement.classList.remove('ta-dragging');
            suppressClick = true;
            setTimeout(() => { suppressClick = false; }, 0);
            if (event.oldIndex === event.newIndex) {
                return;
            }

            const order = [...list.querySelectorAll(':scope > .ta-card-draggable')].map((card) => card.dataset.card);
            list.insertBefore(event.item, home);
            page.invokeMethodAsync('MoveCards', order);
        },
    });

    const click = (event) => {
        if (suppressClick && event.target instanceof Element && event.target.closest('.ta-card-grip')) {
            event.preventDefault();
            event.stopPropagation();
        }
    };
    list.addEventListener('click', click, true);

    return {
        dispose() {
            list.removeEventListener('click', click, true);
            sortable.destroy();
        },
    };
}
