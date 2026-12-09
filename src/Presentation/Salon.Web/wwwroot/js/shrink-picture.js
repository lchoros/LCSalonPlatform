// Making a photo smaller before it is sent (ADR 0121). A picture the salon uploads is at most 512 KB and is stored as
// sent (PictureRules); a photo straight from a phone camera is several megabytes. A file input marked
// `data-shrink-picture` (written by ShrinkPictureTagHelper) gets, when the chosen file is over the cap, a JPEG copy
// whose longest side is at most `data-shrink-side`, turned the way the camera noted, at the highest of a few qualities
// that fits, smaller still if none does. The copy takes the original's place in the same input, so the form posts as
// it always has. A file already under the cap is left exactly as chosen. Anything that goes wrong (a kind of file this
// browser cannot read, no room to draw it, no DataTransfer) leaves the original in the input, and the server answers
// as it does without this script. The numbers and the words come from the input's attributes; there are none here.
//
// While it works the form's submit buttons say they are busy, and a press is held until the copy is in place, then
// carried out. `data-shrink-state` on the input says where it is: working, shrunk or kept.
//
// A logo (`data-shrink-keep-clear`, ADR 0132) chosen as a PNG or a WebP keeps its see-through parts: it is drawn on a
// clear canvas and made a PNG, or a WebP where the PNG is still too large, never a JPEG laid on white.
const qualities = [0.85, 0.75, 0.65];
const step = 0.8;
const smallest = 320;
const clearKinds = ['image/png', 'image/webp'];
const extensions = { 'image/jpeg': '.jpg', 'image/png': '.png', 'image/webp': '.webp' };
const choices = new WeakMap();
const held = new WeakMap();

document.addEventListener('change', (event) => {
    const input = event.target;
    if (input instanceof HTMLInputElement && input.type === 'file' && input.hasAttribute('data-shrink-picture')) {
        choose(input);
    }
});

// Capture, so the press is held before anything else hears of it.
document.addEventListener('submit', (event) => {
    const form = event.target;
    if (form instanceof HTMLFormElement && working(form)) {
        event.preventDefault();
        held.set(form, event.submitter ?? null);
    }
}, true);

function working(form) {
    return [...form.elements].some(e => e instanceof HTMLInputElement && e.dataset.shrinkState === 'working');
}

function submitButtons(form) {
    return [...form.elements].filter(e => (e instanceof HTMLButtonElement || e instanceof HTMLInputElement) && e.type === 'submit');
}

function statusOf(input) {
    return input.dataset.shrinkStatus ? document.getElementById(input.dataset.shrinkStatus) : null;
}

function say(input, text) {
    const status = statusOf(input);
    if (status) {
        status.textContent = text;
    }
}

function fill(template, ...values) {
    return (template ?? '').replace(/\{(\d+)\}/g, (whole, index) => values[Number(index)] ?? whole);
}

function size(input, bytes) {
    const language = document.documentElement.lang || undefined;
    if (bytes >= 1024 * 1024) {
        const megabytes = new Intl.NumberFormat(language, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
        return fill(input.dataset.shrinkMb, megabytes.format(bytes / (1024 * 1024)));
    }

    const kilobytes = new Intl.NumberFormat(language, { maximumFractionDigits: 0 });
    return fill(input.dataset.shrinkKb, kilobytes.format(Math.max(1, Math.round(bytes / 1024))));
}

function hold(input) {
    input.dataset.shrinkState = 'working';
    for (const button of submitButtons(input.form)) {
        button.setAttribute('aria-busy', 'true');
        button.setAttribute('aria-disabled', 'true');
    }

    say(input, input.dataset.shrinkWorking ?? '');
}

function release(input, state) {
    input.dataset.shrinkState = state;
    const form = input.form;
    if (!form || working(form)) {
        return;
    }

    for (const button of submitButtons(form)) {
        button.removeAttribute('aria-busy');
        button.removeAttribute('aria-disabled');
    }

    if (held.has(form)) {
        const submitter = held.get(form);
        held.delete(form);
        form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
    }
}

async function choose(input) {
    const choice = (choices.get(input) ?? 0) + 1;
    choices.set(input, choice);
    const file = input.files?.[0];
    const limit = Number(input.dataset.shrinkMaxBytes);
    const side = Number(input.dataset.shrinkSide);
    const keepClear = input.dataset.shrinkKeepClear === 'true' && clearKinds.includes(file?.type);
    if (!file || !(limit > 0) || !(side > 0) || file.size <= limit || !input.form) {
        say(input, '');
        release(input, 'kept');
        return;
    }

    hold(input);
    let smaller = null;
    try {
        smaller = await shrink(file, limit, side, keepClear);
    } catch {
        smaller = null;
    }

    // The owner chose again while this one was being drawn: the newer choice decides.
    if (choices.get(input) !== choice) {
        return;
    }

    if (smaller && put(input, smaller)) {
        say(input, fill(input.dataset.shrinkSaid, size(input, file.size), size(input, smaller.size)));
        release(input, 'shrunk');
    } else {
        say(input, '');
        release(input, 'kept');
    }
}

// The copy goes into the same input; a browser without DataTransfer keeps the original there.
function put(input, file) {
    const original = input.files;
    try {
        const transfer = new DataTransfer();
        transfer.items.add(file);
        input.files = transfer.files;
        if (input.files?.length === 1 && input.files[0].size === file.size) {
            return true;
        }
    } catch {
        // Fall through: the original goes back.
    }

    try {
        input.files = original;
    } catch {
        // Nothing was replaced.
    }

    return false;
}

async function decode(file) {
    if (typeof createImageBitmap === 'function') {
        try {
            const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
            return { source: bitmap, width: bitmap.width, height: bitmap.height, close: () => bitmap.close() };
        } catch {
            // An older browser that does not know the option, or cannot read the file this way: try an image.
        }
    }

    // An <img> is turned the way the photo's EXIF says in every current browser, and so is what is drawn from it.
    const address = URL.createObjectURL(file);
    const image = new Image();
    image.src = address;
    try {
        await image.decode();
    } catch (problem) {
        URL.revokeObjectURL(address);
        throw problem;
    }

    return { source: image, width: image.naturalWidth, height: image.naturalHeight, close: () => URL.revokeObjectURL(address) };
}

function encode(canvas, type, quality) {
    return new Promise(resolve => canvas.toBlob(resolve, type, quality));
}

function renamed(name, type) {
    const stem = name.replace(/\.[^.]*$/, '');
    return (stem || 'photo') + extensions[type];
}

async function shrink(file, limit, side, keepClear) {
    // What is tried at each size, best first: a JPEG for a photo; for a logo that must stay clear, a PNG, then a WebP.
    const attempts = keepClear
        ? [['image/png', undefined], ...qualities.map(quality => ['image/webp', quality])]
        : qualities.map(quality => ['image/jpeg', quality]);
    const picture = await decode(file);
    try {
        const { width, height } = picture;
        if (!width || !height) {
            return null;
        }

        const canvas = document.createElement('canvas');
        let longest = Math.min(side, Math.max(width, height));
        do {
            const scale = longest / Math.max(width, height);
            canvas.width = Math.max(1, Math.round(width * scale));
            canvas.height = Math.max(1, Math.round(height * scale));
            const g = canvas.getContext('2d');
            if (!g) {
                return null;
            }

            if (!keepClear) {
                // A JPEG has no see-through parts: what was clear in a PNG is laid on white, like the page behind it.
                g.fillStyle = '#fff';
                g.fillRect(0, 0, canvas.width, canvas.height);
            }

            g.imageSmoothingEnabled = true;
            g.imageSmoothingQuality = 'high';
            g.drawImage(picture.source, 0, 0, canvas.width, canvas.height);
            for (const [type, quality] of attempts) {
                // A browser that cannot write a kind gives a PNG instead; that is not what was asked for here.
                const blob = await encode(canvas, type, quality);
                if (blob && blob.type === type && blob.size <= limit) {
                    return new File([blob], renamed(file.name, type), { type, lastModified: file.lastModified });
                }
            }

            longest = Math.floor(longest * step);
        } while (longest >= smallest);

        return null;
    } finally {
        picture.close();
    }
}
