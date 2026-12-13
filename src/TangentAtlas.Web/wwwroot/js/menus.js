// The site's menus (the ⋯ item menus and "+ New"): native <details> disclosures.  This closes an open one when a choice is
// made, when the person clicks elsewhere or presses Esc, and when another opens; and moves through its items with the arrow
// keys, as a menu does.  A menu opens leftward from its button, unless that would put it past the left edge of what holds it
// (a tile in the first column of a scrolling holdings card): then rightward.
(() => {
    const menus = 'details.ta-item-menu, details.ta-add-menu';
    const choice = '[role="menuitem"], [role="menuitemradio"]';
    const items = (menu) => [...menu.querySelectorAll(`:is(${choice}):not([disabled]):not([aria-disabled="true"])`)];
    const scroller = (element) => {
        for (let parent = element.parentElement; parent; parent = parent.parentElement) {
            const style = getComputedStyle(parent);
            if (/(auto|scroll|hidden)/.test(style.overflowX + style.overflowY)) {
                return parent.getBoundingClientRect();
            }
        }

        return { left: 0 };
    };
    const place = (menu) => {
        const list = menu.querySelector('.ta-item-menu-list');
        if (!list) {
            return;
        }

        menu.classList.remove('ta-item-menu-rightward');
        if (list.getBoundingClientRect().left < Math.max(0, scroller(menu).left)) {
            menu.classList.add('ta-item-menu-rightward');
        }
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
            } else if (target.closest(choice)) {
                close(open, false);   // a choice made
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
        list[next].focus();
    });
})();
