"use strict";

(() => {
    const webview = window.chrome.webview;
    const content = document.getElementById("content");
    const darkStylesheet = document.getElementById("dark-stylesheet");

    // The host builds every fragment from an allowlist and encodes all raw HTML, so this policy only marks it as trusted.
    const policy = window.trustedTypes.createPolicy("obverse", { createHTML: (html) => html });

    const post = (message) => webview.postMessage(message);

    const linkIndex = (target) => {
        const link = target instanceof Element ? target.closest("a[data-obv-link]") : null;
        return link ? Number.parseInt(link.dataset.obvLink, 10) : -1;
    };

    let revision = 0;

    // The host holds media URLs in data attributes, so nothing is fetched until the reader asks to play.
    const gateMedia = () => {
        for (const media of content.querySelectorAll("video[data-obv-media], audio[data-obv-media]")) {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "obv-play";
            button.textContent = media.localName === "video" ? "Play video" : "Play audio";
            button.addEventListener("click", () => {
                for (const element of [media, ...media.querySelectorAll("source[data-obv-src]")]) {
                    if (element.dataset.obvSrc) {
                        element.setAttribute("src", element.dataset.obvSrc);
                    }
                }

                if (media.dataset.obvPoster) {
                    media.setAttribute("poster", media.dataset.obvPoster);
                }

                button.remove();
                media.hidden = false;
                media.load();
                media.play().catch(() => {});
            });

            media.before(button);
        }
    };

    // Highlighted output is rebuilt from starry-night's tree with DOM calls, so no markup is parsed.
    const highlightCache = new Map();
    let starryNight;

    const toNodes = (node) => {
        if (node.type === "text") {
            return document.createTextNode(node.value);
        }

        const element = document.createElement("span");
        const classes = (node.properties && node.properties.className) || [];
        element.className = classes.filter((name) => /^pl-[a-z0-9-]+$/.test(name)).join(" ");

        for (const child of node.children || []) {
            element.append(toNodes(child));
        }

        return element;
    };

    const highlightCode = async (forRevision) => {
        const blocks = [...content.querySelectorAll("pre[lang] > code")];

        if (blocks.length === 0) {
            return;
        }

        try {
            starryNight ??= (await import("./highlight.js")).starryNight;
        } catch {
            return;
        }

        for (const code of blocks) {
            if (forRevision !== revision) {
                return;
            }

            const scope = starryNight.flagToScope(code.parentElement.getAttribute("lang") || "");

            if (!scope) {
                continue;
            }

            const text = code.textContent;
            const key = scope + "\n" + text;
            let tree = highlightCache.get(key);

            if (!tree) {
                tree = starryNight.highlight(text, scope);

                if (highlightCache.size >= 500) {
                    highlightCache.clear();
                }

                highlightCache.set(key, tree);
            }

            code.replaceChildren(...tree.children.map(toNodes));

            // Yield between blocks so long documents stay responsive.
            await new Promise((resolve) => setTimeout(resolve, 0));
        }
    };

    // The InPrivate profile ignores the host's preferred color scheme, so prefers-color-scheme follows Windows
    // rather than the app theme. Theme-aware picture sources are switched here instead. The sanitizer emits only
    // these two media values.
    const applyPictureTheme = () => {
        const isDark = document.documentElement.dataset.theme === "dark";

        for (const source of content.querySelectorAll("picture > source[media]")) {
            const scheme = source.dataset.obvScheme || source.getAttribute("media");

            if (scheme === "(prefers-color-scheme: dark)" || scheme === "(prefers-color-scheme: light)") {
                source.dataset.obvScheme = scheme;
                source.media = (scheme === "(prefers-color-scheme: dark)") === isDark ? "all" : "not all";
            }
        }
    };

    webview.addEventListener("message", (event) => {
        const message = event.data;

        if (!message || typeof message !== "object") {
            return;
        }

        if (typeof message.theme === "string") {
            const isDark = message.theme === "dark";
            document.documentElement.dataset.theme = isDark ? "dark" : "light";
            darkStylesheet.media = isDark ? "all" : "not all";
            applyPictureTheme();
        }

        if (typeof message.zoom === "number" && message.zoom >= 0.5 && message.zoom <= 3) {
            content.style.zoom = String(message.zoom);
        }

        if (message.kind === "selectAll") {
            window.getSelection().selectAllChildren(content);
            return;
        }

        if (message.kind === "copy") {
            post({ kind: "copy", text: window.getSelection().toString() });
            return;
        }

        if (message.kind === "render" && typeof message.html === "string") {
            const scroll = window.scrollY;
            content.innerHTML = policy.createHTML(message.html);
            revision = message.revision;
            gateMedia();
            applyPictureTheme();
            window.scrollTo(0, scroll);
            post({ kind: "rendered", revision: message.revision });
            highlightCode(message.revision);
        }
    });

    document.addEventListener("click", (event) => {
        const link = event.target instanceof Element ? event.target.closest("a") : null;

        if (!link) {
            return;
        }

        event.preventDefault();
        const href = link.getAttribute("href") || "";

        if (href.startsWith("#user-content-")) {
            const id = href.substring(1);
            const destination = document.getElementById(id) || document.getElementsByName(id)[0];

            if (destination) {
                destination.scrollIntoView();
            }

            return;
        }

        const index = linkIndex(link);

        if (index >= 0) {
            post({ kind: "open", index });
        }
    });

    document.addEventListener("auxclick", (event) => event.preventDefault());

    const hover = (event) => post({ kind: "hover", index: linkIndex(event.target) });
    document.addEventListener("mouseover", hover);
    document.addEventListener("focusin", hover);
    document.addEventListener("mouseleave", () => post({ kind: "hover", index: -1 }));

    // Default context menus are off, so the host shows its own Copy and Select all menu.
    document.addEventListener("contextmenu", (event) => {
        event.preventDefault();
        post({ kind: "menu", x: event.clientX, y: event.clientY, selection: !window.getSelection().isCollapsed });
    });

    document.addEventListener("dragover", (event) => event.preventDefault());
    document.addEventListener("drop", (event) => event.preventDefault());

    // Browser accelerator keys are off, so application shortcuts are forwarded to the host.
    document.addEventListener("keydown", (event) => {
        const isFunctionKey = /^F\d+$/.test(event.key);

        if (!(event.ctrlKey || isFunctionKey)) {
            return;
        }

        if (event.ctrlKey && !event.shiftKey && (event.key === "c" || event.key === "a")) {
            return;
        }

        event.preventDefault();
        post({ kind: "key", key: event.key, code: event.code, ctrl: event.ctrlKey, shift: event.shiftKey, alt: event.altKey });
    });

    post({ kind: "ready" });
})();
