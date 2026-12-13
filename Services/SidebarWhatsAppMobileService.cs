using Microsoft.Web.WebView2.Core;

namespace OzelTarayici.Services;

public static class SidebarWhatsAppMobileService
{
    public static async Task ConfigureAsync(CoreWebView2 core)
    {
        await core.AddScriptToExecuteOnDocumentCreatedAsync(BuildInjectionScript());
    }

    private static string BuildInjectionScript()
    {
        return """
        (() => {
            try {
                if (!window.location || !window.location.hostname || !window.location.hostname.endsWith('whatsapp.com')) {
                    return;
                }
                if (window.__ozelWaMobileModeInstalled) return;
                window.__ozelWaMobileModeInstalled = true;

                let currentMode = 'list';
                let hadMain = false;
                let rafScheduled = false;

                const STYLE_ID = 'ozel-wa-mobile-style';
                const BACK_BTN_ID = 'ozel-wa-back-btn';

                function ensureStyles() {
                    if (document.getElementById(STYLE_ID)) return;
                    const style = document.createElement('style');
                    style.id = STYLE_ID;
                    style.textContent = `
                        html, body, #app, #app > div, .two {
                            min-width: 0 !important;
                            max-width: 100vw !important;
                            overflow-x: hidden !important;
                        }
                        .landing-wrapper, .landing-window {
                            min-width: 0 !important;
                            max-width: 100vw !important;
                            width: 100% !important;
                            padding: 12px !important;
                            box-sizing: border-box !important;
                        }
                        .landing-main {
                            flex-direction: column !important;
                            padding: 16px !important;
                        }
                        html.ozel-wa-list [data-ozel-wa-role="list"] {
                            display: flex !important;
                            flex: 1 1 0% !important;
                            width: 100% !important;
                            min-width: 0 !important;
                            max-width: 100% !important;
                        }
                        html.ozel-wa-list [data-ozel-wa-role="chat"],
                        html.ozel-wa-list [data-ozel-wa-role="intro"] {
                            display: none !important;
                        }
                        html.ozel-wa-chat [data-ozel-wa-role="list"],
                        html.ozel-wa-chat [data-ozel-wa-role="rail"],
                        html.ozel-wa-chat [data-ozel-wa-role="intro"] {
                            display: none !important;
                        }
                        html.ozel-wa-chat [data-ozel-wa-role="chat"],
                        html.ozel-wa-chat #main {
                            display: flex !important;
                            flex: 1 1 100% !important;
                            width: 100% !important;
                            min-width: 0 !important;
                            max-width: 100vw !important;
                        }
                        #side, #pane-side {
                            min-width: 0 !important;
                            max-width: 100% !important;
                            width: 100% !important;
                        }
                        #${BACK_BTN_ID} {
                            display: inline-flex;
                            align-items: center;
                            justify-content: center;
                            width: 34px;
                            height: 34px;
                            margin-right: 6px;
                            border-radius: 50%;
                            border: none;
                            background: transparent;
                            color: inherit;
                            font-size: 19px;
                            line-height: 1;
                            cursor: pointer;
                            flex-shrink: 0;
                            transition: background-color 0.15s ease;
                        }
                        #${BACK_BTN_ID}:hover {
                            background-color: rgba(128, 128, 128, 0.18);
                        }
                    `;
                    (document.head || document.documentElement).appendChild(style);
                }

                function setMode(mode) {
                    currentMode = mode;
                    const root = document.documentElement;
                    root.classList.toggle('ozel-wa-list', mode === 'list');
                    root.classList.toggle('ozel-wa-chat', mode === 'chat');
                }

                function findLayoutContainer(paneSide, mainEl) {
                    if (paneSide && mainEl) {
                        const ancestors = new Set();
                        let cur = paneSide.parentElement;
                        while (cur) {
                            ancestors.add(cur);
                            cur = cur.parentElement;
                        }
                        cur = mainEl.parentElement;
                        while (cur) {
                            if (ancestors.has(cur)) return cur;
                            cur = cur.parentElement;
                        }
                    }
                    if (paneSide) {
                        let cur = paneSide.parentElement;
                        while (cur && cur !== document.body) {
                            const style = window.getComputedStyle(cur);
                            if ((style.display === 'flex' || style.display === 'grid') && cur.children.length >= 2) {
                                const rect = cur.getBoundingClientRect();
                                if (rect.height > 200) {
                                    return cur;
                                }
                            }
                            cur = cur.parentElement;
                        }
                    }
                    return null;
                }

                function ensureBackButton(mainEl) {
                    if (!mainEl) return;
                    const header = mainEl.querySelector('header');
                    if (!header) return;
                    if (document.getElementById(BACK_BTN_ID)) return;

                    const btn = document.createElement('button');
                    btn.id = BACK_BTN_ID;
                    btn.type = 'button';
                    btn.title = 'Sohbet listesine dön';
                    btn.setAttribute('aria-label', 'Sohbet listesine dön');
                    btn.textContent = '←';
                    btn.addEventListener('click', (e) => {
                        e.stopPropagation();
                        e.preventDefault();
                        setMode('list');
                    });
                    header.insertBefore(btn, header.firstChild);
                }

                function updateLayout() {
                    rafScheduled = false;
                    ensureStyles();

                    const paneSide = document.getElementById('pane-side');
                    const mainEl = document.getElementById('main');

                    if (!paneSide && !mainEl) {
                        return;
                    }

                    const hasMainNow = !!mainEl;
                    if (hasMainNow && !hadMain) {
                        setMode('chat');
                    } else if (!hasMainNow && hadMain) {
                        setMode('list');
                    } else if (!document.documentElement.classList.contains('ozel-wa-list') &&
                               !document.documentElement.classList.contains('ozel-wa-chat')) {
                        setMode(hasMainNow ? 'chat' : 'list');
                    }
                    hadMain = hasMainNow;

                    const container = findLayoutContainer(paneSide, mainEl);
                    if (container) {
                        for (const child of container.children) {
                            if (!(child instanceof HTMLElement)) continue;
                            if (paneSide && (child === paneSide || child.contains(paneSide))) {
                                child.setAttribute('data-ozel-wa-role', 'list');
                            } else if (mainEl && (child === mainEl || child.contains(mainEl))) {
                                child.setAttribute('data-ozel-wa-role', 'chat');
                            } else {
                                const rect = child.getBoundingClientRect();
                                if (rect.width > 0 && rect.width <= 90) {
                                    child.setAttribute('data-ozel-wa-role', 'rail');
                                } else {
                                    child.setAttribute('data-ozel-wa-role', 'intro');
                                }
                            }
                        }
                    }

                    if (mainEl) {
                        ensureBackButton(mainEl);
                    }
                }

                function scheduleUpdate() {
                    if (rafScheduled) return;
                    rafScheduled = true;
                    window.requestAnimationFrame(updateLayout);
                }

                document.addEventListener('click', (e) => {
                    const target = e.target;
                    if (!(target instanceof Element)) return;
                    if (target.closest(`#${BACK_BTN_ID}`)) return;
                    if (target.closest('#pane-side')) {
                        setMode('chat');
                        scheduleUpdate();
                    }
                }, true);

                document.addEventListener('keydown', (e) => {
                    if (e.key === 'Escape' && currentMode === 'chat') {
                        scheduleUpdate();
                    }
                }, true);

                const observer = new MutationObserver(() => scheduleUpdate());
                const startObserver = () => {
                    const target = document.getElementById('app') || document.body || document.documentElement;
                    if (target) {
                        observer.observe(target, { childList: true, subtree: true });
                        scheduleUpdate();
                    }
                };

                if (document.readyState === 'loading') {
                    document.addEventListener('DOMContentLoaded', startObserver, { once: true });
                } else {
                    startObserver();
                }
            } catch {
                // Ignore WhatsApp layout injection errors
            }
        })();
        """;
    }
}
