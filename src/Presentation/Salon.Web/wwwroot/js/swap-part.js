// Swapping the part that changed (ADR 0103). A list's category tiles, its search, its pages, a day's arrows: each is a
// plain link or GET form to the same page with another address, and without this script that is what it stays. With
// it, a link or a GET form inside an element marked `data-swap` (or marked itself) fetches that address, and only the
// parts of <main> that came back different are put in place: no blank page on a slow host, no jump to the top, the
// tiles and the heading hold still. The address and the back button behave as before (a step in the history per
// change). The server still renders the whole page; this only moves what changed. Anything unexpected — no network,
// a redirect, a page of another shape — falls back to following the link.
const fields = 'input, textarea, select';
const said = document.querySelector('script[data-swap-said]')?.dataset.swapSaid ?? '';
let shown = location.pathname + location.search;
let swapped = false;
let inflight = null;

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
// it, which part of it is shown).
function announce(main) {
    let status = document.querySelector('[data-swap-status]');
    if (!status) {
        status = document.createElement('p');
        status.setAttribute('role', 'status');
        status.className = 'sr-only';
        status.dataset.swapStatus = '';
        document.body.append(status);
    }

    const summary = main.querySelector('[data-testid="pager-summary"]')?.textContent.trim();
    status.textContent = '';
    requestAnimationFrame(() => {
        status.textContent = summary ? `${said} ${summary}` : said;
    });
}

async function swap(url, control, push) {
    const main = document.querySelector('main');
    if (!main) {
        fallBack(url, push);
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
                fallBack(url, push);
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
        patchChildren(main, fresh, changed);
        document.title = next.title;
        // A new view is a step in the history, as a page load was; asking again for the same view is not.
        if (push && url.pathname + url.search !== location.pathname + location.search) {
            history.pushState({ swap: true }, '', url.pathname + url.search);
        }

        shown = url.pathname + url.search;
        swapped = true;
        for (const element of changed) {
            element.setAttribute('data-swap-arrived', '');
        }

        if (focus && !active.isConnected) {
            counterpart(main, focus)?.focus({ preventScroll: true });
        }

        // A page link at the foot of a long list: bring the new list into sight, as a page load would have.
        const first = changed[0];
        const anchor = first?.closest('ul, ol, table') ?? first;
        if (anchor && anchor.getBoundingClientRect().top < 0) {
            anchor.scrollIntoView({ block: 'start' });
        }

        announce(main);
    } catch (error) {
        if (error?.name !== 'AbortError') {
            fallBack(url, push);
        }
    } finally {
        if (ours === inflight) {
            inflight = null;
            main.removeAttribute('aria-busy');
        }

        control?.removeAttribute('data-swap-pending');
    }
}

function fallBack(url, push) {
    if (push) {
        location.assign(url);
    } else {
        location.reload();
    }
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
    swap(url, link, true);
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
    swap(url, form, true);
});

// Back and forward between the views of a list: the address changed under the page, so bring the page to it. Only once
// this script has swapped something here; a page that never did (or the booking's time page, which writes its own
// address) is left to the browser.
window.addEventListener('popstate', () => {
    if (swapped && location.pathname + location.search !== shown) {
        swap(new URL(location.href), null, false);
    }
});
