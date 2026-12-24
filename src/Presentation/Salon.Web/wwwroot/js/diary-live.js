// The diary keeps itself current (ADR 0147). A reception screen stays open all day; a visit booked online or at another
// desk should appear without anyone pressing reload. Every half minute, while the tab is in sight, the page asks the
// server for the stamp of what it draws (the same view, day and person) and compares it with the stamp it was drawn
// with. Only when they differ does it load the page again, and only at a calm moment: nobody has pointed, typed or
// scrolled for a few seconds, no visit is being dragged and no field has the focus, so the page never changes under
// someone's hand. The browser keeps the scroll position on a reload. Without this file the diary is as it was.

const grid = document.querySelector('[data-testid="calendar-grid"][data-stamp][data-stamp-path]');
if (grid) {
    watch(grid.dataset.stamp, grid.dataset.stampPath);
}

function watch(drawn, path) {
    const EVERY = 30_000; // ms between looks while nothing has changed
    const CALM = 5_000; // ms without a touch before the page may reload
    let touched = Date.now();
    let changed = false;
    let next = 0;

    for (const type of ['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart', 'scroll']) {
        addEventListener(type, () => { touched = Date.now(); }, { capture: true, passive: true });
    }

    function calm() {
        const active = document.activeElement;
        return Date.now() - touched >= CALM
            && !document.querySelector('.is-dragging, dialog[open]')
            && !(active && active.matches('input, select, textarea'));
    }

    async function look() {
        clearTimeout(next);
        if (!document.hidden) {
            if (!changed) {
                try {
                    const response = await fetch(path, { credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/plain' } });
                    // Signed out, or a page of another kind: leave the diary as it is; the next look tries again.
                    if (response.ok && !response.redirected && (response.headers.get('Content-Type') ?? '').startsWith('text/plain')) {
                        const stamp = (await response.text()).trim();
                        changed = stamp !== '' && stamp !== drawn;
                    }
                } catch {
                    // No network for a moment: the next look tries again.
                }
            }

            if (changed && calm()) {
                location.reload();
                return;
            }
        }

        // Something new but someone is busy: look again soon rather than in half a minute.
        next = setTimeout(look, changed ? CALM : EVERY);
    }

    next = setTimeout(look, EVERY);
    // Back to the tab after a while: look at once rather than show an old day until the next turn.
    document.addEventListener('visibilitychange', () => {
        if (!document.hidden) {
            look();
        }
    });
}
