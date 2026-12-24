// The site's menus (the ⋯ item menus, "+ New" and the signed-in person's menu): native <details> disclosures.  This closes an open one when a choice is
// made, when the person clicks elsewhere or presses Esc, when what it sits in scrolls, and when another opens; and moves
// through its items with the arrow keys, as a menu does.  An open menu is placed against the window, not the card, so a
// scrolling card never cuts it off: below its button, its right edge at the button's; above it, or from its left edge, where
// there is no room.
(() => {
    const menus = 'details.ta-item-menu, details.ta-add-menu, details.ta-app-person';
    const choice = '[role="menuitem"], [role="menuitemradio"]';
    const items = (menu) => [...menu.querySelectorAll(`:is(${choice}):not([disabled]):not([aria-disabled="true"])`)];
    const place = (menu) => {
        const list = menu.querySelector('.ta-item-menu-list');
        const button = menu.querySelector('summary');
        if (!list || !button || menu.classList.contains('ta-card-grip-menu')) {
            return;   // the dashboard's grip menu opens beside its grip (app.css)
        }

        const gap = 4;
        const edge = 8;
        const at = button.getBoundingClientRect();
        list.style.position = 'fixed';
        list.style.right = 'auto';
        const { width, height } = list.getBoundingClientRect();
        const left = at.right - width >= edge ? at.right - width : at.left;
        const below = at.bottom + gap;
        const above = at.top - gap - height;
        const top = below + height <= window.innerHeight - edge || above < edge ? below : above;
        list.style.left = `${Math.max(edge, Math.min(left, window.innerWidth - edge - width))}px`;
        list.style.top = `${Math.max(edge, Math.min(top, window.innerHeight - edge - height))}px`;
    };
    const close = (menu, focus) => {
        menu.removeAttribute('open');
        if (focus) {
            menu.querySelector('summary')?.focus();
        }
    };

    document.addEventListener('click', (event) => {
        const target = event.target instanceof Element ? event.target : null;
        for (const open of document.querySelectorAll(`${menus}[open]`)) {
            if (!target || !open.contains(target)) {
                close(open, false);   // a click elsewhere
            } else if (target.closest(`${choice}, a[href]`)) {
                close(open, false);   // a choice made, or a link followed (the page around it stays as it was)
            }
        }
    });

    document.addEventListener('toggle', (event) => {
        const menu = event.target;
        if (menu instanceof HTMLDetailsElement && menu.matches(menus) && menu.open) {
            place(menu);
            for (const other of document.querySelectorAll(`${menus}[open]`)) {
                if (other !== menu) {
                    close(other, false);   // one open at a time
                }
            }
        }
    }, true);

    document.addEventListener('keydown', (event) => {
        const menu = event.target instanceof Element ? event.target.closest(menus) : null;
        if (!menu) {
            return;
        }

        if (event.key === 'Escape' && menu.open) {
            event.preventDefault();
            close(menu, true);
            return;
        }

        if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') {
            return;
        }

        event.preventDefault();
        menu.open = true;
        const list = items(menu);
        if (list.length === 0) {
            return;
        }

        const at = list.indexOf(document.activeElement);
        const next = event.key === 'ArrowDown' ? (at + 1) % list.length : (at <= 0 ? list.length - 1 : at - 1);
        list[next].focus({ preventScroll: true });
    });

    // The button moves away from its menu: the menu closes, as a desktop menu does.
    document.addEventListener('scroll', (event) => {
        for (const open of document.querySelectorAll(`${menus}[open]`)) {
            if (event.target.contains(open)) {
                close(open, false);
            }
        }
    }, { capture: true, passive: true });
    window.addEventListener('resize', () => document.querySelectorAll(`${menus}[open]`).forEach((open) => close(open, false)));
})();
