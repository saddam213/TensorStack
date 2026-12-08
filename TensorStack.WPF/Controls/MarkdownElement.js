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
            const label = fileAction.textContent;
            fileAction.textContent = '\u2713';
            setTimeout(() => {
                fileAction.textContent = label;
            }, 1200);
        }
        window.chrome.webview.postMessage({
            Type: isCopy ? 'FileCopy' : 'FileOpen',
            File: fileLink.href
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
        codecopy.textContent = '✓';
        setTimeout(() => {
            codecopy.textContent = '📋';
        }, 1200);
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

// An image that fails to load is hidden, e.g. the preview of an SVG file that is not valid
document.addEventListener('error', function (e) {
    if (e.target instanceof HTMLImageElement)
        e.target.style.display = 'none';
}, true);

document.addEventListener('wheel', function (e) {
    window.chrome.webview.postMessage({
        Type: "Wheel",
        Y: e.deltaY,
    });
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

const sendSize = () => {
    if (!document.body)
        return;

    chrome.webview.postMessage({
        Type: 'Resize',
        X: document.body.scrollWidth,
        Y: document.body.scrollHeight
    });
};

const observer = new ResizeObserver(sendSize);
observer.observe(document.documentElement);

// Tells the host the page and its script are loaded
document.addEventListener('DOMContentLoaded', function () {
    sendSize();
    chrome.webview.postMessage({
        Type: 'Ready'
    });
});

// The marker is kept by reference, an id could be matched by the rendered content
let streamMarker = null;

function getStreamMarker() {
    if (!streamMarker || !streamMarker.isConnected) {
        streamMarker = document.createElement("div");
        document.body.appendChild(streamMarker);
    }
    return streamMarker;
}

function updateStreamContent(html) {
    const marker = getStreamMarker();
    while (marker.nextSibling) {
        marker.nextSibling.remove();
    }
    marker.insertAdjacentHTML("afterend", html);
}

function commitStreamContent() {
    const marker = getStreamMarker();
    document.body.appendChild(marker);
}

function clearStreamContent() {
    const marker = getStreamMarker();
    while (marker.nextSibling) {
        marker.nextSibling.remove();
    }
}

function clearBody() {
    document.body.replaceChildren();
    streamMarker = null;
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

function setThinkingPanelVisible(visible) {
    document.documentElement.classList.toggle("thinking-hidden", !visible);
}
