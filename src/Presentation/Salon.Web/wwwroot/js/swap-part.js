// Swapping the part that changed (ADR 0103). A list's category tiles, its search, its pages, a day's arrows: each is a
// plain link or GET form to the same page with another address, and without this script that is what it stays. With
// it, a link or a GET form inside an element marked `data-swap` (or marked itself) fetches that address, and only the
// parts of <main> that came back different are put in place: no blank page on a slow host, no jump to the top, the
// tiles and the heading hold still. The address and the back button behave as before (a step in the history per
// change). The server still renders the whole page; this only moves what changed. Anything unexpected — no network,
// a redirect, a page of another shape — falls back to following the link.
//
// Search as you type (ADR 0114): in a search form marked `is-live` the list follows the field a short pause after the
// last key, without Enter. The address follows too, without a step in the history per pause. The field is never
// replaced by what comes back, so it keeps the focus, the caret and whatever was typed while the answer was on its
// way; a newer question always wins over an older answer. Its "clear" empties the field and leaves the focus in it.
const fields = 'input, textarea, select';
const pause = 300;
const said = document.querySelector('script[data-swap-said]')?.dataset.swapSaid ?? '';
let shown = location.pathname + location.search;
let swapped = false;
let inflight = null;
let typing = 0;
// The one element the swap in progress must leave where it is (the live search field), or null.
let keeping = null;

// The same page with another view: same origin, same path, another query. Anything else is the browser's business.
function sameList(url) {
    return url.origin === location.origin && url.pathname === location.pathname;
}

function sameAttributes(a, b) {
    if (a.attributes.length !== b.attributes.length) {
        return false;
    }

    for (const { name, value } of a.attributes) {
        if (b.getAttribute(name) !== value) {
            return false;
        }
    }

    return true;
}

// How children are matched between the page and what came back: by element and its id or test id, so a part that
// appears or goes away (a pager, an empty state) does not shift every part after it.
function key(node) {
    if (node.nodeType !== Node.ELEMENT_NODE) {
        return node.nodeName;
    }

    return node.tagName + '#' + (node.id || node.dataset.testid || '');
}

function marked(node, changed) {
    if (node.nodeType === Node.ELEMENT_NODE) {
        changed.push(node);
    } else if (node.nodeType === Node.TEXT_NODE && node.textContent.trim() !== '' && node.parentElement) {
        changed.push(node.parentElement);
    }
}

// Puts `fresh` where `old` is unless they are the same; an element with the same attributes is kept and only its
// children are compared, so what did not change is never taken out and put back and cannot blink. Returns the node
// that is in the page afterwards.
function patch(old, fresh, changed) {
    // The live search field holds what is being typed: newer than anything the server could answer.
    if (old === keeping) {
        return old;
    }

    // A field the same on paper may hold what was typed or picked since; the page must show what the server answered.
    if (old.isEqualNode(fresh) && !(old.nodeType === Node.ELEMENT_NODE && old.matches(fields)
        && (old.value !== fresh.value || old.checked !== fresh.checked))) {
        return old;
    }

    if (old.nodeType === Node.ELEMENT_NODE && fresh.nodeType === Node.ELEMENT_NODE && old.tagName === fresh.tagName
        && sameAttributes(old, fresh) && !old.matches(fields)) {
        patchChildren(old, fresh, changed);
        return old;
    }

    old.replaceWith(fresh);
    marked(fresh, changed);
    return fresh;
}

function patchChildren(parent, freshParent, changed) {
    const olds = [...parent.childNodes];
    const freshes = [...freshParent.childNodes];
    // Each new child takes the next old one with the same key; old ones nobody took go, new ones without a match come.
    let cursor = 0;
    const plan = freshes.map(fresh => {
        for (let at = cursor; at < olds.length; at++) {
            if (key(olds[at]) === key(fresh)) {
                cursor = at + 1;
                return olds[at];
            }
        }

        return null;
    });
    const kept = new Set(plan);
    for (const old of olds) {
        if (!kept.has(old)) {
            old.remove();
        }
    }

    let previous = null;
    plan.forEach((old, at) => {
        let node = freshes[at];
        if (old) {
            node = patch(old, node, changed);
        } else {
            if (previous) {
                previous.after(node);
            } else {
                parent.prepend(node);
            }

            marked(node, changed);
        }

        previous = node;
    });
}

// What had the focus, described so its counterpart can be found when the element itself was replaced.
function describe(element) {
    if (!element || element === document.body || element.matches(fields)) {
        // A field keeps the focus where it is kept; where it is replaced the keyboard goes away, as after a page load.
        return null;
    }

    return { id: element.id, testid: element.dataset.testid, key: element.dataset.key };
}

function counterpart(main, focus) {
    if (focus.id) {
        return document.getElementById(focus.id);
    }

    if (!focus.testid) {
        return null;
    }

    const testid = CSS.escape(focus.testid);
    return (focus.key && main.querySelector(`[data-testid="${testid}"][data-key="${CSS.escape(focus.key)}"]`))
        || main.querySelector(`[data-testid="${testid}"]`);
}

// One polite status line, kept in the page so a screen reader hears each change ("Updated", and where the list says
// it, which part of it is shown, or how much it holds when it has no pager: `data-swap-summary`, ADR 0114).
function announce(main) {
    let status = document.querySelector('[data-swap-status]');
    if (!status) {
        status = document.createElement('p');
        status.setAttribute('role', 'status');
        status.className = 'sr-only';
        status.dataset.swapStatus = '';
        document.body.append(status);
    }

    const summary = (main.querySelector('[data-testid="pager-summary"]') ?? main.querySelector('[data-swap-summary]'))?.textContent.trim();
    status.textContent = '';
    requestAnimationFrame(() => {
        status.textContent = summary ? `${said} ${summary}` : said;
    });
}

// `step` says what the address does: 'push' a step in the history, 'replace' the current one, or null to stay as it is
// (back and forward, which already moved it). `keep` is an element left in place whatever comes back.
async function swap(url, control, step, keep = null) {
    // Whatever asked last wins: a tile, a page or Enter while a pause was still counting cancels the typed question.
    clearTimeout(typing);
    const main = document.querySelector('main');
    if (!main) {
        fallBack(url, step);
        return;
    }

    inflight?.abort();
    const ours = new AbortController();
    inflight = ours;
    main.setAttribute('aria-busy', 'true');
    control?.setAttribute('data-swap-pending', '');
    try {
        const response = await fetch(url, { headers: { Accept: 'text/html' }, credentials: 'same-origin', signal: ours.signal });
        const type = response.headers.get('Content-Type') ?? '';
        const next = response.ok && !response.redirected && type.startsWith('text/html')
            ? new DOMParser().parseFromString(await response.text(), 'text/html')
            : null;
        const fresh = next?.querySelector('main');
        if (!fresh || ours !== inflight) {
            if (ours === inflight) {
                fallBack(url, step);
            }

            return;
        }

        const active = document.activeElement;
        const focus = describe(active);
        // The page's own marks go before it is compared, or every marked element would look changed.
        control?.removeAttribute('data-swap-pending');
        for (const old of main.querySelectorAll('[data-swap-arrived]')) {
            old.removeAttribute('data-swap-arrived');
        }

        const changed = [];
        keeping = keep;
        try {
            patchChildren(main, fresh, changed);
        } finally {
            keeping = null;
        }

        document.title = next.title;
        // A new view is a step in the history, as a page load was; asking again for the same view is not. Typing
        // replaces the address it is at, so back leaves the search rather than stepping through every pause.
        if (step && url.pathname + url.search !== location.pathname + location.search) {
            history[step === 'replace' ? 'replaceState' : 'pushState']({ swap: true }, '', url.pathname + url.search);
        }

        shown = url.pathname + url.search;
        swapped = true;
        for (const element of changed) {
            element.setAttribute('data-swap-arrived', '');
        }

        if (focus && !active.isConnected) {
            counterpart(main, focus)?.focus({ preventScroll: true });
        }

        // A page link at the foot of a long list: bring the new list into sight, as a page load would have. Never while
        // someone is typing: the page holds still under the field.
        const first = changed[0];
        const anchor = first?.closest('ul, ol, table') ?? first;
        if (!keep && anchor && anchor.getBoundingClientRect().top < 0) {
            anchor.scrollIntoView({ block: 'start' });
        }

        announce(main);
        // For a page's own script that has something to do with what arrived (the change page's row of days).
        document.dispatchEvent(new Event('salon:swapped'));
    } catch (error) {
        if (error?.name !== 'AbortError') {
            fallBack(url, step);
        }
    } finally {
        if (ours === inflight) {
            inflight = null;
            main.removeAttribute('aria-busy');
        }

        control?.removeAttribute('data-swap-pending');
    }
}

function fallBack(url, step) {
    if (step === 'push') {
        location.assign(url);
    } else if (step === 'replace') {
        location.replace(url);
    } else {
        location.reload();
    }
}

// The search field of a live search form (ADR 0114), or null for anything else.
function liveField(element) {
    return element instanceof HTMLInputElement && element.type === 'search' && element.form?.classList.contains('is-live')
        && element.form.closest('[data-swap]') ? element : null;
}

// What the form would send, without the empty fields: the address carries no bare "q=" while the field is empty.
function filled(form) {
    const query = new URLSearchParams();
    for (const [name, value] of new FormData(form)) {
        if (typeof value === 'string' && value.trim() !== '') {
            query.append(name, value);
        }
    }

    return query.toString();
}

document.addEventListener('click', event => {
    const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
    if (!link || !link.closest('[data-swap]') || event.defaultPrevented || event.button !== 0
        || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || link.target || link.hasAttribute('download')) {
        return;
    }

    const url = new URL(link.href);
    if (!sameList(url) || url.search === location.search) {
        return;
    }

    event.preventDefault();
    // "Clear" of a live search empties the field at once and leaves the focus in it, ready for the next word.
    const field = liveField(link.closest('form')?.querySelector('input[type="search"]'));
    if (field) {
        field.value = '';
        field.focus();
    }

    swap(url, link, 'push', field);
});

document.addEventListener('submit', event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.closest('[data-swap]') || event.defaultPrevented
        || form.method.toLowerCase() !== 'get' || form.target) {
        return;
    }

    const url = new URL(form.action);
    if (!sameList(url)) {
        return;
    }

    // What the browser would send: the fields as a query in place of the action's own.
    url.search = new URLSearchParams(new FormData(form, event.submitter)).toString();
    event.preventDefault();
    swap(url, form, 'push');
});

// Typing in a live search: ask a short pause after the last key. The same question as the one shown is not asked
// again, unless an older one is still on its way and must not have the last word.
document.addEventListener('input', event => {
    const field = liveField(event.target);
    if (!field) {
        return;
    }

    clearTimeout(typing);
    typing = setTimeout(() => {
        const url = new URL(field.form.action);
        url.search = filled(field.form);
        if (sameList(url) && (url.pathname + url.search !== shown || inflight)) {
            swap(url, null, 'replace', field);
        }
    }, pause);
});

// Back and forward between the views of a list: the address changed under the page, so bring the page to it. Only once
// this script has swapped something here; a page that never did (or the booking's time page, which writes its own
// address) is left to the browser.
window.addEventListener('popstate', () => {
    if (swapped && location.pathname + location.search !== shown) {
        swap(new URL(location.href), null, null);
    }
});
