// The Securities card on the portfolio page (stock-picker-design.md §6).  The card (on the server) decides what everything
// does; this only does what the browser must: keeps the list's keys from scrolling the page, opens the menu on a long-press
// (iPhone and iPad Safari fire no contextmenu of their own), says where a row is so its menu can open there, and moves
// through an open menu with the arrow keys.
window.taSecurities = (() => {
    const list = '.ta-securities-results';
    const menuItems = () => [...document.querySelectorAll('.ta-context-menu [role="menuitem"]:not([disabled])')];

    document.addEventListener('keydown', (event) => {
        const target = event.target instanceof Element ? event.target : null;
        if (target?.matches(list) && ['ArrowDown', 'ArrowUp', 'Home', 'End', ' '].includes(event.key)) {
            event.preventDefault();   // the card moves through the list; the page stays put
        }

        if (target?.closest('.ta-context-menu') && (event.key === 'ArrowDown' || event.key === 'ArrowUp')) {
            event.preventDefault();
            const items = menuItems();
            const at = items.indexOf(document.activeElement);
            const next = event.key === 'ArrowDown' ? (at + 1) % items.length : (at <= 0 ? items.length - 1 : at - 1);
            items[next]?.focus();
        }
    });

    // A long-press (half a second without moving) is a right-click.  The click that lifting the finger then makes is
    // swallowed, or it would land on the menu's backdrop and close the menu it just opened.
    let press = null;
    let swallowClick = false;
    window.addEventListener('click', (event) => {
        if (swallowClick) {
            swallowClick = false;
            event.stopPropagation();
            event.preventDefault();
        }
    }, true);
    document.addEventListener('touchstart', (event) => {
        swallowClick = false;
        const row = event.target instanceof Element ? event.target.closest('.ta-security-row') : null;
        if (!row || event.touches.length !== 1) {
            return;
        }

        const touch = event.touches[0];
        press = setTimeout(() => {
            press = null;
            swallowClick = true;
            row.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: touch.clientX, clientY: touch.clientY }));
        }, 500);
    }, { passive: true });
    for (const name of ['touchend', 'touchmove', 'touchcancel']) {
        document.addEventListener(name, () => { clearTimeout(press); press = null; }, { passive: true });
    }

    return {
        // The active row in view, within the list, as the keys move it.
        showActive: () => document.querySelector(`${list} .ta-security-active`)?.scrollIntoView({ block: 'nearest' }),
        // Where a row's menu opens: under its ⋯, kept inside the window.
        menuPoint: (id) => {
            const row = document.getElementById(id);
            const rect = (row?.querySelector('.ta-security-more') ?? row)?.getBoundingClientRect();
            return rect ? [Math.max(8, Math.min(rect.right - 232, window.innerWidth - 248)), rect.bottom + 4] : [16, 16];
        },
        // The open menu's first item takes the focus, and the menu stays inside the window.
        focusMenu: () => {
            const menu = document.querySelector('.ta-context-menu');
            if (!menu) {
                return;
            }

            const rect = menu.getBoundingClientRect();
            if (rect.right > window.innerWidth - 8) {
                menu.style.left = `${Math.max(8, window.innerWidth - rect.width - 8)}px`;
            }

            if (rect.bottom > window.innerHeight - 8) {
                menu.style.top = `${Math.max(8, window.innerHeight - rect.height - 8)}px`;
            }

            menuItems()[0]?.focus();
        },
    };
})();
