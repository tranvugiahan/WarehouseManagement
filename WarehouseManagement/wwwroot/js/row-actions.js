(() => {
    const VIEWPORT_MARGIN = 8;
    const MENU_OFFSET = 6;
    let activeDropdown = null;

    function getMenuItems(menu) {
        if (!menu) return [];
        return Array.from(menu.querySelectorAll('[role="menuitem"]:not([disabled])'));
    }

    function positionMenu(trigger, menu) {
        const rect = trigger.getBoundingClientRect();
        const menuWidth = menu.offsetWidth || 190;
        const menuHeight = menu.offsetHeight || 120;
        const vw = window.innerWidth || 1280;
        const vh = window.innerHeight || 720;

        let left = rect.right - menuWidth;
        if (left + menuWidth > vw - VIEWPORT_MARGIN) left = vw - menuWidth - VIEWPORT_MARGIN;
        if (left < VIEWPORT_MARGIN) left = VIEWPORT_MARGIN;

        let top = rect.bottom + MENU_OFFSET;
        if (top + menuHeight > vh - VIEWPORT_MARGIN) {
            const aboveTop = rect.top - menuHeight - MENU_OFFSET;
            if (aboveTop >= VIEWPORT_MARGIN) {
                top = aboveTop;
            } else {
                top = Math.max(VIEWPORT_MARGIN, vh - menuHeight - VIEWPORT_MARGIN);
            }
        }

        menu.style.left = `${Math.round(left)}px`;
        menu.style.top = `${Math.round(top)}px`;
    }

    function closeActiveMenu(restoreFocus = false) {
        if (!activeDropdown) return;
        const dropdown = activeDropdown;
        const trigger = dropdown.querySelector('.row-action-more');
        const menu = dropdown.querySelector('.row-action-menu');
        activeDropdown = null;

        dropdown.classList.remove('is-open');
        if (trigger) trigger.setAttribute('aria-expanded', 'false');
        if (menu) {
            menu.hidden = true;
            menu.style.left = '';
            menu.style.top = '';
        }
        if (restoreFocus && trigger && typeof trigger.focus === 'function') {
            trigger.focus();
        }
    }

    function openMenu(dropdown, focusFirst = false) {
        const trigger = dropdown.querySelector('.row-action-more');
        const menu = dropdown.querySelector('.row-action-menu');
        if (!trigger || !menu) return;

        if (activeDropdown && activeDropdown !== dropdown) {
            closeActiveMenu(false);
        }

        activeDropdown = dropdown;
        dropdown.classList.add('is-open');
        trigger.setAttribute('aria-expanded', 'true');
        menu.hidden = false;
        positionMenu(trigger, menu);

        if (focusFirst) {
            const firstItem = getMenuItems(menu)[0];
            if (firstItem && typeof firstItem.focus === 'function') firstItem.focus();
        }
    }

    document.addEventListener('click', event => {
        const trigger = event.target?.closest?.('.row-action-more');
        if (trigger) {
            const dropdown = trigger.closest('[data-row-action-dropdown]');
            if (!dropdown) return;
            event.preventDefault();
            if (activeDropdown === dropdown) {
                closeActiveMenu(false);
            } else {
                openMenu(dropdown, false);
            }
            return;
        }

        const menuItem = event.target?.closest?.('.row-action-menu [role="menuitem"]');
        if (menuItem) {
            // Close menu right after invoking action (item remains inside <tr> so closest('tr') works).
            closeActiveMenu(false);
            return;
        }

        if (activeDropdown && !activeDropdown.contains(event.target)) {
            closeActiveMenu(false);
        }
    });

    document.addEventListener('keydown', event => {
        if (!activeDropdown) {
            const trigger = event.target?.closest?.('.row-action-more');
            if (trigger && (event.key === 'ArrowDown' || event.key === 'Enter' || event.key === ' ')) {
                const dropdown = trigger.closest('[data-row-action-dropdown]');
                if (!dropdown) return;
                event.preventDefault();
                openMenu(dropdown, true);
            }
            return;
        }

        const menu = activeDropdown.querySelector('.row-action-menu');
        if (event.key === 'Escape') {
            event.preventDefault();
            closeActiveMenu(true);
            return;
        }

        if (event.key === 'Tab') {
            closeActiveMenu(false);
            return;
        }

        const items = getMenuItems(menu);
        if (!items.length) return;
        const currentIndex = items.indexOf(document.activeElement);

        if (event.key === 'ArrowDown') {
            event.preventDefault();
            items[(currentIndex + 1 + items.length) % items.length].focus();
        } else if (event.key === 'ArrowUp') {
            event.preventDefault();
            items[(currentIndex - 1 + items.length) % items.length].focus();
        } else if (event.key === 'Home') {
            event.preventDefault();
            items[0].focus();
        } else if (event.key === 'End') {
            event.preventDefault();
            items[items.length - 1].focus();
        }
    });

    document.addEventListener('scroll', event => {
        if (!activeDropdown) return;
        const menu = activeDropdown.querySelector('.row-action-menu');
        if (menu && menu.contains(event.target)) return;
        closeActiveMenu(false);
    }, true);

    window.addEventListener('resize', () => {
        if (activeDropdown) closeActiveMenu(false);
    });
})();
