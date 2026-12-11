document.addEventListener('click', function(e) {
    if (!(e.target instanceof Element))
        return;

    const fileAction = e.target.closest('.file-action');
    if (fileAction) {
        e.preventDefault();
        const fileLink = fileAction.closest('.file-card')?.querySelector('a');
        if (!fileLink)
            return;

        const isCopy = fileAction.classList.contains('file-copy');
        if (isCopy) {
            showDone(fileAction);
        }
        window.chrome.webview.postMessage({
            Type: isCopy ? 'FileCopy' : 'FileOpen',
            File: fileLink.href
        });
        return;
    }

    const messageAction = e.target.closest('.message-action');
    if (messageAction) {
        e.preventDefault();
        const actions = messageAction.closest('.message-actions');
        const selector = actions.classList.contains('message-end') ? '.message-end' : '.message-user > .message-actions';
        if (messageAction.dataset.action === 'copy') {
            showDone(messageAction);
        }
        window.chrome.webview.postMessage({
            Type: 'MessageAction',
            Action: messageAction.dataset.action,
            Index: Array.from(document.querySelectorAll(selector)).indexOf(actions)
        });
        return;
    }

    const tableAction = e.target.closest('.save-table, .copy-table');
    if (tableAction) {
        e.preventDefault();
        const content = getTableCsv(tableAction.closest('.table-block')?.querySelector('table'));
        if (tableAction.classList.contains('save-table')) {
            window.chrome.webview.postMessage({
                Type: 'CodeSave',
                Content: content,
                Extension: 'csv'
            });
            return;
        }
        showDone(tableAction);
        window.chrome.webview.postMessage({
            Type: 'Clipboard',
            Clipboard: content
        });
        return;
    }

    const codesave = e.target.closest('.save-code');
    if (codesave) {
        e.preventDefault();
        const codeBlock = codesave.closest('.copy-block');
        window.chrome.webview.postMessage({
            Type: 'CodeSave',
            Content: codeBlock?.querySelector('.copy-content pre')?.textContent ?? '',
            Extension: codeBlock?.dataset.ext ?? ''
        });
        return;
    }

    const codecopy = e.target.closest('.copy-code');
    const thinking = e.target.closest('.thinking-summary');
    if (!codecopy && !thinking)
        return;

    e.preventDefault();
    if (codecopy) {
        const content = codecopy.closest('.copy-block')?.querySelector('.copy-content')?.textContent ?? '';
        showDone(codecopy);
        window.chrome.webview.postMessage({
            Type: 'Clipboard',
            Clipboard: content
        });
        return;
    }
    window.chrome.webview.postMessage({
        Type: 'Thinking'
    });
}, true);

// An answer has no element of its own, so its buttons are placed at the end of its last block when the pointer is over any of its blocks
let hoverBlock = null;
let hoverActions = null;

function updateMessageHover(target) {
    const block = target instanceof Element ? target.closest('body > *') : null;
    if (block === hoverBlock)
        return;

    hoverBlock = block;
    if (block && block.matches('.message-end'))
        return;

    let actions = null;
    for (let node = block; node && !node.matches('.message-user'); node = node.nextElementSibling) {
        if (node.matches('.message-end')) {
            actions = node;
            break;
        }
    }

    if (hoverActions && hoverActions !== actions)
        hoverActions.classList.remove('message-hover');

    hoverActions = actions;
    if (!actions)
        return;

    let last = actions.previousElementSibling;
    while (last && !last.hasChildNodes()) {
        last = last.previousElementSibling;
    }

    if (!last)
        return;

    const isBlock = last.matches('.copy-block, .table-block');
    const bottom = last.getBoundingClientRect().bottom + document.documentElement.scrollTop + (isBlock ? -4 : 6);
    actions.style.top = (bottom - actions.offsetHeight) + 'px';
    actions.style.right = isBlock ? '74px' : '';
    actions.classList.add('message-hover');
}

document.addEventListener('mouseover', function (e) {
    if (document.documentElement.classList.contains('message-actions-enabled'))
        updateMessageHover(e.target);
}, true);

document.documentElement.addEventListener('mouseleave', function () {
    updateMessageHover(null);
});

// A button shows a tick for a moment after it copied something
function showDone(button) {
    if (button.dataset.done)
        return;

    const content = button.innerHTML;
    button.dataset.done = 'true';
    button.innerHTML = document.getElementById('icon-done') ? '<svg class="icon"><use href="#icon-done"/></svg>' : '\u2713';
    setTimeout(() => {
        button.innerHTML = content;
        delete button.dataset.done;
    }, 1200);
}

// The rows of a table as CSV, a cell with a comma, quote or line break is quoted
function getTableCsv(table) {
    if (!table)
        return '';

    return Array.from(table.rows).map(row => Array.from(row.cells).map(cell => {
        const text = cell.textContent.trim();
        return /[",\r\n]/.test(text) ? '"' + text.replace(/"/g, '""') + '"' : text;
    }).join(',')).join('\r\n');
}

// An image that fails to load is hidden, e.g. the preview of an SVG file that is not valid
document.addEventListener('error', function (e) {
    if (e.target instanceof HTMLImageElement)
        e.target.style.display = 'none';
}, true);

document.addEventListener('copy', function(e) {
    let content = '';
    const selection = window.getSelection();
    if (selection && selection.rangeCount > 0) {
        content = selection.toString();
    }
    window.chrome.webview.postMessage({
        Type: 'Clipboard',
        Clipboard: content
    });
}, true);

// The page scrolls itself and follows new content while it is at the end, until the user scrolls away
const autoScrollThreshold = 60;
let isAutoScrollEnabled = false;
let isAutoScroll = true;

function scrollToEnd() {
    const scroller = document.documentElement;
    scroller.scrollTop = scroller.scrollHeight;
}

function updateScroll() {
    if (isAutoScrollEnabled && isAutoScroll) {
        scrollToEnd();
    }
}

function setAutoScroll(enabled) {
    isAutoScrollEnabled = enabled;
    if (!enabled) {
        isAutoScroll = false;
    }
}

document.addEventListener('scroll', function () {
    const scroller = document.documentElement;
    isAutoScroll = isAutoScrollEnabled && scroller.scrollTop >= scroller.scrollHeight - scroller.clientHeight - autoScrollThreshold;
}, true);

window.addEventListener('resize', updateScroll);

// Tells the host the page and its script are loaded
document.addEventListener('DOMContentLoaded', function () {
    renderMath();
    new ResizeObserver(updateScroll).observe(document.body);
    chrome.webview.postMessage({
        Type: 'Ready'
    });
});

// Formulas are typeset as MathML, one that cannot be read is left as written
function renderMath() {
    if (typeof katex === 'undefined')
        return;

    document.querySelectorAll('.math:not(.math-done)').forEach(element => {
        element.classList.add('math-done');
        const source = element.textContent.trim();
        const isDisplay = source.startsWith('\\[') && source.endsWith('\\]');
        if (!isDisplay && !(source.startsWith('\\(') && source.endsWith('\\)')))
            return;

        try {
            element.innerHTML = katex.renderToString(source.slice(2, -2), {
                output: 'mathml',
                displayMode: isDisplay,
                throwOnError: true,
                strict: 'ignore'
            });
            spaceMathFunctions(element);
        }
        catch {
            // Left as written
        }
    });
}

// MathML has no space around a function name such as log, the thin space TeX puts next to a letter or number is added
function spaceMathFunctions(element) {
    const scripts = 'msub, msup, msubsup, munder, mover, munderover';
    element.querySelectorAll('mo').forEach(apply => {
        if (apply.textContent !== '\u2061')
            return;

        const script = apply.nextElementSibling ? null : apply.parentElement.parentElement;
        const isScript = script && script.matches(scripts) && script.firstElementChild === apply.parentElement;
        const first = isScript ? script : apply.previousElementSibling;
        const last = isScript ? script : apply;
        if (!first)
            return;

        if (first.previousElementSibling && first.previousElementSibling.localName !== 'mo')
            first.before(createMathSpace());
        if (last.nextElementSibling && last.nextElementSibling.localName !== 'mo')
            last.after(createMathSpace());
    });
}

function createMathSpace() {
    const space = document.createElementNS('http://www.w3.org/1998/Math/MathML', 'mspace');
    space.setAttribute('width', '0.1667em');
    return space;
}

// Thinking in the response being written is timed from when it is first seen, once it is finished its label shows how long it took
let thinkingTimes = [];

function updateThinkingTimes() {
    let index = 0;
    for (let panel = getStreamMarker().nextElementSibling; panel; panel = panel.nextElementSibling) {
        const summary = panel.matches('.thinking-panel') ? panel.querySelector(':scope > .thinking-summary[data-done]') : null;
        if (!summary)
            continue;

        const isActive = summary.classList.contains('thinking-active');
        const time = thinkingTimes[index] ?? (thinkingTimes[index] = { start: isActive ? performance.now() : 0, end: 0 });
        index++;
        if (isActive || !time.start)
            continue;

        if (!time.end)
            time.end = performance.now();

        const seconds = Math.max(1, Math.round((time.end - time.start) / 1000));
        summary.textContent = summary.dataset.done.replace('{0}', seconds);
    }
}

// The marker is kept by reference, an id could be matched by the rendered content
let streamMarker = null;

function getStreamMarker() {
    if (!streamMarker || !streamMarker.isConnected) {
        streamMarker = document.createElement("div");
        document.body.appendChild(streamMarker);
    }
    return streamMarker;
}

// Content between the stream marker and the checkpoint marker is complete, only what follows the checkpoint is replaced while streaming
let checkpointMarker = null;

function updateStreamContent(html, isReset) {
    const isCheckpoint = !isReset && checkpointMarker && checkpointMarker.isConnected;
    const marker = isCheckpoint ? checkpointMarker : getStreamMarker();
    while (marker.nextSibling) {
        marker.nextSibling.remove();
    }
    marker.insertAdjacentHTML("afterend", html);
    renderMath();
    updateThinkingTimes();
    updateScroll();
}

function checkpointStreamContent(html) {
    updateStreamContent(html, false);
    if (!checkpointMarker) {
        checkpointMarker = document.createElement("div");
    }
    document.body.appendChild(checkpointMarker);
}

function commitStreamContent() {
    thinkingTimes = [];
    const marker = getStreamMarker();
    if (checkpointMarker) {
        checkpointMarker.remove();
    }
    document.body.appendChild(marker);
}

function clearBody() {
    thinkingTimes = [];
    const icons = document.getElementById('page-icons');
    document.body.replaceChildren(...(icons ? [icons] : []));
    streamMarker = null;
    checkpointMarker = null;
    getStreamMarker();
}

function toggleThinking(visible) {
    document.querySelectorAll(".thinking-panel").forEach(panel => {
        if (visible) {
            panel.setAttribute("open", "");
        } else {
            panel.removeAttribute("open");
        }
    });
}

function setMessageActionsEnabled(enabled) {
    document.documentElement.classList.toggle("message-actions-enabled", enabled);
}

function setThinkingPanelVisible(visible) {
    document.documentElement.classList.toggle("thinking-hidden", !visible);
}
