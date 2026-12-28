// The time page of a booking (ADR 0094, stage 6). Every day, arrow, time and person on it is a plain link to the same
// page with another address, and without this script that is what they stay. With it, a tap on one of them fetches
// that page and puts its content in place: no loading bar across the top of a phone, no screen that jumps to its top
// and back (the owner, 2026-11-25). The server still decides everything; this only moves what it sent into the page.
// Anything that goes wrong — no network, an answer that is not this page — falls back to following the link.
const page = document.querySelector('[data-booking]');

// On a phone the days and the times of one part of the day each run in a single line; bring what is chosen into sight.
// A row of whole days (ADR 0130) snaps to a day's edge, so the browser settles the centred day on whole days.
function showChosen(root) {
    for (const chosen of root.querySelectorAll('.day-fit [aria-current="date"], .slot-row .is-chosen')) {
        const row = chosen.closest('.day-fit, .slot-row');
        if (!row || row.scrollWidth <= row.clientWidth) {
            continue;
        }

        const box = row.getBoundingClientRect();
        const item = chosen.getBoundingClientRect();
        if (item.left < box.left || item.right > box.right) {
            row.scrollLeft += item.left - box.left - (box.width - item.width) / 2;
        }
    }
}

// The same days as before (a day or a time was tapped, not an arrow): the line of days stays where the finger left it.
function keepDays(before, root) {
    const after = root.querySelector('.day-strip');
    if (before && after && before.first === after.querySelector('a')?.getAttribute('href')?.split('?')[1]?.split('&')[1]) {
        after.scrollLeft = before.left;
    }
}

// Puts the fetched content into the page. A tapped time changes neither the days nor the list of times, so those stay
// exactly as they are — the same elements, never taken out and put back, so they cannot blink (the owner, 2026-11-26)
// — and only the mark on the chosen time moves; everything else (the cards, the total, the staff sheets) is replaced.
// Anything unexpected — another shape of page, a time that was gone after all — replaces the lot, as before.
function swap(next) {
    const now = [...page.children];
    const then = [...next.children];
    if (page.dataset.change !== 'time' || now.length !== then.length) {
        page.replaceChildren(...next.childNodes);
        return;
    }

    now.forEach((old, at) => {
        const fresh = then[at];
        if (old.matches('.book-top, .day-strip') && fresh.className === old.className) {
            return;
        }

        if (old.matches('.vt-times') && markChosen(old, fresh)) {
            return;
        }

        old.replaceWith(fresh);
    });
}

// Moves the mark of the chosen time inside the list that is already on the page; false when the lists differ.
function markChosen(old, fresh) {
    const chosen = fresh.querySelector('.slot.is-chosen')?.getAttribute('href');
    const slots = [...old.querySelectorAll('.slot')];
    if (!chosen || slots.length !== fresh.querySelectorAll('.slot').length || !slots.some(slot => slot.getAttribute('href') === chosen)) {
        return false;
    }

    for (const slot of slots) {
        const on = slot.getAttribute('href') === chosen;
        slot.classList.toggle('is-chosen', on);
        if (on) {
            slot.setAttribute('aria-current', 'true');
        } else {
            slot.removeAttribute('aria-current');
        }
    }

    return true;
}

async function go(link) {
    const url = new URL(link.href);
    const strip = page.querySelector('.day-strip');
    // The second value of a day's address is the first day of the window ("from"): the same one means the same days.
    const before = strip && { first: strip.querySelector('a')?.getAttribute('href')?.split('?')[1]?.split('&')[1], left: strip.scrollLeft };
    // Only what the tap changes goes pale and comes back (the owner, 2026-11-26): a day changes the times, an arrow
    // the days and the times, a time or a person neither.
    page.dataset.change = link.closest('.slot-row') ? 'time' : link.closest('.day-strip') ? 'day' : link.classList.contains('strip-arrow') ? 'window' : 'other';
    page.setAttribute('aria-busy', 'true');
    try {
        const response = await fetch(url, { headers: { Accept: 'text/html' }, credentials: 'same-origin' });
        const next = response.ok && !response.redirected
            ? new DOMParser().parseFromString(await response.text(), 'text/html').querySelector('[data-booking]')
            : null;
        if (!next) {
            location.assign(url);
            return;
        }

        const fromSheet = location.hash.startsWith('#who');
        swap(next);
        page.dataset.arrived = 'true';
        history.replaceState(null, '', url.pathname + url.search);
        if (fromSheet) {
            // An answer given in the sheet closes it: the address has to stop pointing at it for the browser to see that.
            location.replace('#days');
        }

        keepDays(before, page);
        showChosen(page);
    } catch {
        location.assign(url);
    } finally {
        page.removeAttribute('aria-busy');
    }
}

// The client's change page has the same row of days and no time page around it: only the chosen day is shown there.
showChosen(page ?? document);

// There swap-part.js puts the days in place after a tap and says so: another two weeks may have their chosen day out of sight.
if (!page) {
    document.addEventListener('salon:swapped', () => showChosen(document));
}

// Again when the page changes width: a phone was turned, or got its own width only after this ran. A change of height
// alone is the browser's bar coming and going, and must not move a row somebody has just swiped.
let shownAt = document.documentElement.clientWidth;
addEventListener('resize', () => {
    const width = document.documentElement.clientWidth;
    if (width !== shownAt) {
        shownAt = width;
        showChosen(page ?? document);
    }
});
if (page) {
    page.addEventListener('click', event => {
        const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
        if (!link || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || link.target) {
            return;
        }

        const url = new URL(link.href);
        // Only this page with another choice. Another page (the details, the service list) and a link that only
        // opens or closes something here (#who, #discard) are the browser's own business.
        if (url.origin !== location.origin || url.pathname !== location.pathname || url.search === location.search) {
            return;
        }

        event.preventDefault();
        go(link);
    });
}
