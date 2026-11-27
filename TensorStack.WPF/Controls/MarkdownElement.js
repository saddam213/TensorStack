document.addEventListener('click', function(e) {
    if (!(e.target instanceof Element))
        return;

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