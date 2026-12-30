using System.IO;
using Microsoft.Web.WebView2.Core;

namespace OzelTarayici.Services;

public sealed class WebViewPrivacyController
{
    private readonly CoreWebView2 _core;
    private readonly Func<bool> _isAdBlockEnabled;
    private readonly Func<bool> _isCookieBannerBlockerEnabled;
    private readonly Func<bool> _isBlockAllCookies;
    private readonly Func<bool> _isTrackingPreventionEnabled;
    private readonly Func<string, bool> _isCompatibleUrl;
    private readonly bool _isIncognito;

    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private string? _shortcutScriptId;
    private string? _passwordScriptId;
    private string? _cosmeticAdBlockScriptId;
    private string? _cookieBannerScriptId;
    private volatile string _currentNavigationUrl = string.Empty;

    internal string CurrentNavigationUrl => _currentNavigationUrl;

    internal WebViewPrivacyController(
        CoreWebView2 core,
        Func<bool> isAdBlockEnabled,
        Func<bool> isCookieBannerBlockerEnabled,
        Func<bool> isBlockAllCookies,
        Func<bool> isTrackingPreventionEnabled,
        Func<string, bool> isCompatibleUrl,
        bool isIncognito)
    {
        _core = core;
        _isAdBlockEnabled = isAdBlockEnabled;
        _isCookieBannerBlockerEnabled = isCookieBannerBlockerEnabled;
        _isBlockAllCookies = isBlockAllCookies;
        _isTrackingPreventionEnabled = isTrackingPreventionEnabled;
        _isCompatibleUrl = isCompatibleUrl;
        _isIncognito = isIncognito;
    }

    internal void HandleNavigationStarting(string? uri)
    {
        _currentNavigationUrl = uri ?? string.Empty;
        ApplyFastSyncSettings(_currentNavigationUrl);
        _ = SyncScriptsAndSettingsAsync(_currentNavigationUrl);
    }

    internal bool IsCurrentPageCompatible()
    {
        var url = !string.IsNullOrWhiteSpace(_currentNavigationUrl)
            ? _currentNavigationUrl
            : (_core.Source ?? string.Empty);
        return _isCompatibleUrl(url);
    }

    public Task PrepareForNavigationAsync(string? targetUrl)
    {
        _currentNavigationUrl = targetUrl ?? string.Empty;
        return SyncScriptsAndSettingsAsync(_currentNavigationUrl);
    }

    public Task RefreshPolicyAsync(string? overrideUrl = null)
    {
        var url = overrideUrl ?? (!string.IsNullOrWhiteSpace(_core.Source) ? _core.Source : _currentNavigationUrl);
        return SyncScriptsAndSettingsAsync(url);
    }

    private void ApplyFastSyncSettings(string? targetUrl)
    {
        try
        {
            var compatible = !string.IsNullOrWhiteSpace(targetUrl) && _isCompatibleUrl(targetUrl);
            var isPdf = WebViewPrivacyService.IsPdfUrl(targetUrl);

            _core.Settings.AreHostObjectsAllowed = false;
            _core.Settings.IsWebMessageEnabled = !compatible;
            _core.Settings.AreBrowserAcceleratorKeysEnabled = compatible || isPdf;

            if (compatible)
            {
                RemoveScriptIfPresent(ref _shortcutScriptId);
                RemoveScriptIfPresent(ref _passwordScriptId);
                RemoveScriptIfPresent(ref _cosmeticAdBlockScriptId);
                RemoveScriptIfPresent(ref _cookieBannerScriptId);
            }
        }
        catch
        {
            // WebView kapanıyorsa sessizce geç
        }
    }

    public async Task SyncScriptsAndSettingsAsync(string? targetUrl)
    {
        await _syncLock.WaitAsync();
        try
        {
            var url = targetUrl ?? string.Empty;
            var compatible = !string.IsNullOrWhiteSpace(url) && _isCompatibleUrl(url);
            var isPdf = WebViewPrivacyService.IsPdfUrl(url);

            _core.Settings.IsStatusBarEnabled = false;
            _core.Settings.AreDefaultContextMenusEnabled = true;
            _core.Settings.AreHostObjectsAllowed = false;
            _core.Settings.IsWebMessageEnabled = !compatible;
            _core.Settings.AreBrowserAcceleratorKeysEnabled = compatible || isPdf;

            if (compatible)
            {
                RemoveScriptIfPresent(ref _shortcutScriptId);
                RemoveScriptIfPresent(ref _passwordScriptId);
                RemoveScriptIfPresent(ref _cosmeticAdBlockScriptId);
                RemoveScriptIfPresent(ref _cookieBannerScriptId);
                return;
            }

            if (!await SyncConditionalScriptAsync(true, WebViewPrivacyService.KeyboardShortcutScript, v => _shortcutScriptId = v, () => _shortcutScriptId, () => RemoveScriptIfPresent(ref _shortcutScriptId)))
                return;
            if (!await SyncConditionalScriptAsync(!_isIncognito, WebViewPrivacyService.PasswordCaptureScript, v => _passwordScriptId = v, () => _passwordScriptId, () => RemoveScriptIfPresent(ref _passwordScriptId)))
                return;
            if (!await SyncConditionalScriptAsync(_isAdBlockEnabled(), WebViewPrivacyService.CosmeticAdBlockScript, v => _cosmeticAdBlockScriptId = v, () => _cosmeticAdBlockScriptId, () => RemoveScriptIfPresent(ref _cosmeticAdBlockScriptId)))
                return;
            await SyncConditionalScriptAsync(_isCookieBannerBlockerEnabled(), WebViewPrivacyService.CookieBannerBlockerScript, v => _cookieBannerScriptId = v, () => _cookieBannerScriptId, () => RemoveScriptIfPresent(ref _cookieBannerScriptId));
        }
        catch
        {
            // WebView kapanmış veya geçersiz durumda olabilir
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<bool> SyncConditionalScriptAsync(
        bool shouldEnable,
        string script,
        Action<string> setId,
        Func<string?> getId,
        Action removeIfPresent)
    {
        if (!shouldEnable)
        {
            removeIfPresent();
            return true;
        }
        if (getId() is not null) return true;

        var id = await _core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        if (_isCompatibleUrl(_currentNavigationUrl))
        {
            RemoveScriptIdSafe(id);
            return false;
        }
        setId(id);
        return true;
    }

    private void RemoveScriptIfPresent(ref string? scriptId)
    {
        var id = Interlocked.Exchange(ref scriptId, null);
        if (id is null) return;
        RemoveScriptIdSafe(id);
    }

    private void RemoveScriptIdSafe(string id)
    {
        try
        {
            _core.RemoveScriptToExecuteOnDocumentCreated(id);
        }
        catch
        {
            // Zaten kaldırılmış olabilir
        }
    }
}

public static class WebViewPrivacyService
{
    public const string ChromeIdentityScript = """
        (() => {
          try {
            if (!window.chrome) {
              window.chrome = { runtime: {}, app: { isInstalled: false } };
            }
            const m = navigator.userAgent.match(/Chrome\/(\d+)/);
            const major = m ? m[1] : '130';
            if (navigator.userAgentData) {
              const orig = navigator.userAgentData;
              const chromeBrands = [
                { brand: 'Chromium', version: major },
                { brand: 'Google Chrome', version: major },
                { brand: 'Not?A_Brand', version: '99' }
              ];
              Object.defineProperty(navigator, 'userAgentData', {
                configurable: true,
                get: () => ({
                  brands: chromeBrands,
                  mobile: false,
                  platform: orig.platform || 'Windows',
                  getHighEntropyValues: async (hints) => {
                    const vals = orig.getHighEntropyValues ? await orig.getHighEntropyValues(hints) : {};
                    return {
                      ...vals,
                      brands: chromeBrands,
                      fullVersionList: chromeBrands.map(b => ({ brand: b.brand, version: b.version + '.0.0.0' }))
                    };
                  },
                  toJSON: () => ({ brands: chromeBrands, mobile: false, platform: orig.platform || 'Windows' })
                })
              });
            }
          } catch {}
        })();
        """;

    public const string KeyboardShortcutScript = """
        (() => {
          try {
            if (window.__ozelShortcutHooked) return;
            window.__ozelShortcutHooked = true;
            window.addEventListener('keydown', (e) => {
              if (e.ctrlKey && !e.shiftKey && !e.altKey) {
                const k = (e.key || '').toLowerCase();
                if (k === 'h' || k === 'j' || k === 'k' || k === 't' || k === 'w' || k === 'l' || k === 'p' || k === 'f' || k === 'r' || k === 'd') {
                  e.preventDefault();
                  e.stopPropagation();
                  window.chrome?.webview?.postMessage('__shortcut_' + k);
                } else if (k >= '1' && k <= '9') {
                  e.preventDefault();
                  e.stopPropagation();
                  window.chrome?.webview?.postMessage('__shortcut_tab_' + k);
                } else if (e.key === 'Tab') {
                  e.preventDefault();
                  e.stopPropagation();
                  window.chrome?.webview?.postMessage('__shortcut_tab_next');
                }
              } else if (e.ctrlKey && e.shiftKey && !e.altKey && e.key === 'Tab') {
                e.preventDefault();
                e.stopPropagation();
                window.chrome?.webview?.postMessage('__shortcut_tab_prev');
              } else if (e.altKey && !e.ctrlKey && !e.shiftKey && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) {
                e.preventDefault();
                e.stopPropagation();
                window.chrome?.webview?.postMessage(e.key === 'ArrowLeft' ? '__nav_back' : '__nav_forward');
              } else if (e.ctrlKey && e.shiftKey && !e.altKey && (e.key || '').toLowerCase() === 'r') {
                e.preventDefault();
                e.stopPropagation();
                window.chrome?.webview?.postMessage('__shortcut_hard_r');
              } else if (e.key === 'F5' && e.ctrlKey && !e.altKey) {
                e.preventDefault();
                e.stopPropagation();
                window.chrome?.webview?.postMessage('__shortcut_hard_r');
              } else if (e.key === 'F5' && !e.ctrlKey && !e.altKey) {
                e.preventDefault();
                e.stopPropagation();
                window.chrome?.webview?.postMessage('__shortcut_r');
              } else if (e.key === 'Escape') {
                window.chrome?.webview?.postMessage('__shortcut_esc');
              }
            }, true);

            const isNavMouseButton = (e) => e.button === 3 || e.button === 4;
            window.addEventListener('mousedown', (e) => {
              if (!isNavMouseButton(e)) return;
              e.preventDefault();
              e.stopPropagation();
            }, true);
            window.addEventListener('mouseup', (e) => {
              if (!isNavMouseButton(e)) return;
              e.preventDefault();
              e.stopPropagation();
              window.chrome?.webview?.postMessage(e.button === 3 ? '__mouse_back' : '__mouse_forward');
            }, true);

            window.addEventListener('click', (e) => {
              if (e.altKey && !e.ctrlKey && !e.shiftKey && e.button === 0) {
                const a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                if (a && a.href && /^https?:\/\//i.test(a.href)) {
                  e.preventDefault();
                  e.stopPropagation();
                  window.chrome?.webview?.postMessage(JSON.stringify({
                    type: '__link_preview',
                    url: a.href,
                    title: (a.innerText || '').trim().slice(0, 80)
                  }));
                }
              }
            }, true);

            const seenErrors = new Set();
            const reportPageErr = (kind, msg, src) => {
              try {
                const text = String(msg || '').trim().slice(0, 450);
                if (!text || seenErrors.size >= 15) return;
                const key = kind + '|' + text;
                if (seenErrors.has(key)) return;
                seenErrors.add(key);
                window.chrome?.webview?.postMessage(JSON.stringify({
                  type: '__page_error',
                  kind,
                  message: text,
                  source: String(src || '').slice(0, 220)
                }));
              } catch {}
            };
            window.addEventListener('error', (e) => {
              if (e && e.message) {
                const loc = (e.filename || '') + (e.lineno ? ':' + e.lineno : '');
                reportPageErr('JS', e.message, loc);
              }
            });
            window.addEventListener('unhandledrejection', (e) => {
              const r = e ? e.reason : null;
              const msg = r && r.message
                ? (r.name ? r.name + ': ' + r.message : r.message)
                : String(r || 'Unhandled promise rejection');
              reportPageErr('Promise', msg, '');
            });
          } catch {}
        })();
        """;

    public const string PasswordCaptureScript = """
        (() => {
          try {
            if (window.__ozelPwdCaptureHooked) return;
            window.__ozelPwdCaptureHooked = true;
            const captureFormCreds = (root) => {
              try {
                const passEl = (root || document).querySelector('input[type="password"]');
                if (!passEl || !passEl.value) return;
                const scope = passEl.form || document;
                const userEl = scope.querySelector('input[type="email"], input[type="text"], input[name*="user"], input[name*="mail"], input[autocomplete="username"]');
                const payload = {
                  type: '__pwd_capture',
                  user: userEl ? (userEl.value || '') : '',
                  pass: passEl.value
                };
                window.chrome?.webview?.postMessage(JSON.stringify(payload));
              } catch {}
            };

            document.addEventListener('submit', (e) => captureFormCreds(e.target), true);
            document.addEventListener('keydown', (e) => {
              if (e.key === 'Enter' && e.target && e.target.type === 'password') {
                captureFormCreds(e.target.form || document);
              }
            }, true);
          } catch {}
        })();
        """;

    public const string CosmeticAdBlockScript = """
        (() => {
          try {
            const STYLE_ID = '__ozel_cosmetic_adblock';
            const CSS = `
              ins.adsbygoogle, .adsbygoogle, ins.adm-ads-area, .adm-ads-area,
              [data-ad-slot], [data-ad-client], [data-ad-wrapper],
              iframe[src*="doubleclick.net"], iframe[src*="googlesyndication.com"],
              iframe[src*="adnxs.com"], iframe[src*="criteo."],
              iframe[src*="taboola."], iframe[src*="outbrain."], iframe[src*="mgid."],
              iframe[src*="membrana."], iframe[src*="pigeoon."], iframe[src*="adsby.io"],
              iframe[src*="yandex."], iframe[id^="google_ads_iframe"], iframe[name^="google_ads_iframe"],
              div[id^="div-gpt-ad"], div[id^="google_ads_"],
              #taboola-below-article-thumbnails, [id^="taboola-"], .trc_rbox_outer,
              .OUTBRAIN, [id^="mgid-"], [id^="Composite"],
              #head_box:has(div[id^="div-gpt-ad"]),
              #ana_masthead_970x250, #ana_masthead_320x100, #masthead2AdWrapper,
              div[id^="native_masthead_"], div[id^="300x250_Kutu"],
              .ad-left-160, .ad-right-160,
              #sticky-ad-container, #sticky-ad-container-mobile, #sticky-ad-container-desktop,
              #video-ad-container-desktop, #tb-inpage-general, #tb-inpage-general-desktop,
              #reklamGoster, #mynativeplatform_reklam, #pageskin_div, #ps_ust,
              .bx-reklam, .reklam-alan, .reklamAlani, .reklam_alani, .banner-reklam,
              div[style]:has(> div[id^="div-gpt-ad-"]),
              div:has(> ins.adsbygoogle:only-child),
              div:has(> ins.adm-ads-area:only-child),
              .news-item:has(img[src*="/reklam/"]) {
                display: none !important;
                height: 0 !important;
                min-height: 0 !important;
                max-height: 0 !important;
                margin: 0 !important;
                padding: 0 !important;
                overflow: hidden !important;
                visibility: hidden !important;
              }
            `;

            const ensureStyle = () => {
              const target = document.head || document.documentElement;
              if (!target || document.getElementById(STYLE_ID)) return;
              const style = document.createElement('style');
              style.id = STYLE_ID;
              style.textContent = CSS;
              target.appendChild(style);
            };

            ensureStyle();

            if (!window.__ozelCosmeticAdBlock) {
              window.__ozelCosmeticAdBlock = true;
              document.addEventListener('DOMContentLoaded', ensureStyle, { once: true });
            }
          } catch {}
        })();
        """;

    public const string CookieBannerBlockerScript = """
        (() => {
          try {
            const STYLE_ID = '__ozel_cookie_banner_blocker';
            const CSS = `
              #onetrust-banner-sdk, #onetrust-consent-sdk, .onetrust-pc-dark-filter,
              #CybotCookiebotDialog, #CybotCookiebotDialogBodyUnderlay,
              #didomi-host, #didomi-popup, .didomi-popup-container,
              #qc-cmp2-container, .qc-cmp2-container,
              #truste-consent-track, .truste_overlay, .truste_box_overlay,
              #usercentrics-root, [data-testid="uc-app-container"],
              #cmplz-cookiebanner-container, #cky-consent-container, .cky-consent-container,
              .osano-cm-window, #BorlabsCookieBox, .klaro .cookie-modal, .klaro .cookie-notice,
              #iubenda-cs-banner, .cc-window.cc-banner, .cookie-notice-container,
              div[id*="cookie-banner" i], div[id*="cookieBanner" i],
              div[id*="cookie-consent" i], div[id*="cookieConsent" i],
              div[class*="cookie-banner" i], div[class*="cookie-consent" i],
              div[class*="cerez-banner" i], div[id*="cerez-banner" i],
              div[class*="cerez-politikasi" i] {
                display: none !important;
                visibility: hidden !important;
                opacity: 0 !important;
                pointer-events: none !important;
                height: 0 !important;
              }
            `;

            const ensureCookieCss = () => {
              const target = document.head || document.documentElement;
              if (!target || document.getElementById(STYLE_ID)) return;
              const style = document.createElement('style');
              style.id = STYLE_ID;
              style.textContent = CSS;
              target.appendChild(style);
            };

            const REJECT_SELECTORS = [
              '#onetrust-reject-all-handler',
              '#CybotCookiebotDialogBodyButtonDecline',
              '#didomi-notice-disagree-button',
              '.qc-cmp2-summary-buttons button[mode="secondary"]',
              '[data-testid="uc-deny-all-button"]',
              '.cky-btn-reject',
              '.cmplz-deny'
            ];

            const dismissCookieBanners = () => {
              ensureCookieCss();
              for (const sel of REJECT_SELECTORS) {
                const btn = document.querySelector(sel);
                if (btn && typeof btn.click === 'function' && !btn.dataset.ozelClicked) {
                  btn.dataset.ozelClicked = '1';
                  try { btn.click(); } catch {}
                }
              }

              if (!document.body) return;
              const fixedEls = document.querySelectorAll('div, section, aside, footer');
              for (let i = 0; i < fixedEls.length && i < 250; i++) {
                const el = fixedEls[i];
                if (el.dataset.ozelCookieChecked) continue;
                const style = getComputedStyle(el);
                if (style.position !== 'fixed' && style.position !== 'sticky') continue;
                const rect = el.getBoundingClientRect();
                if (rect.height <= 0 || rect.height > window.innerHeight * 0.65) continue;
                const txt = (el.innerText || '').toLowerCase();
                if (txt.length > 900) continue;
                if ((txt.includes('çerez') || txt.includes('cookie')) &&
                    (txt.includes('kabul') || txt.includes('onay') || txt.includes('accept') || txt.includes('consent') || txt.includes('ayar'))) {
                  el.dataset.ozelCookieChecked = '1';
                  const buttons = el.querySelectorAll('button, a[role="button"]');
                  for (const b of buttons) {
                    const bt = (b.innerText || '').toLowerCase();
                    if (bt.includes('reddet') || bt.includes('kabul etme') || bt.includes('zorunlu') ||
                        bt.includes('reject') || bt.includes('decline') || bt.includes('necessary')) {
                      try { b.click(); } catch {}
                      break;
                    }
                  }
                  el.style.setProperty('display', 'none', 'important');
                }
              }

              if (document.documentElement.style.overflow === 'hidden') {
                document.documentElement.style.overflow = '';
              }
              if (document.body.style.overflow === 'hidden' &&
                  document.querySelector('#onetrust-banner-sdk, #CybotCookiebotDialog, #didomi-host, #qc-cmp2-container')) {
                document.body.style.overflow = '';
              }
            };

            ensureCookieCss();
            if (!window.__ozelCookieBannerHooked) {
              window.__ozelCookieBannerHooked = true;
              document.addEventListener('DOMContentLoaded', dismissCookieBanners, { once: true });
              setTimeout(dismissCookieBanners, 800);
              setTimeout(dismissCookieBanners, 2500);
            } else {
              dismissCookieBanners();
            }
          } catch {}
        })();
        """;

    public const string ReaderModeScript = """
        (() => {
          if (window.__readerModeActive) {
            location.reload();
            return 'exited';
          }
          window.__readerModeActive = true;
          const article = document.querySelector('article') || document.querySelector('main') || document.body;
          const title = document.title || '';

          const container = document.createElement('div');
          container.setAttribute('style', "max-width: 760px; margin: 40px auto; padding: 24px; font-family: 'Segoe UI', Roboto, sans-serif; line-height: 1.8; font-size: 19px; color: #e4e4e7; background: #18181b;");

          const exitBtn = document.createElement('button');
          exitBtn.type = 'button';
          exitBtn.textContent = '✕ Okuma Modundan Çık';
          exitBtn.setAttribute('style', 'padding: 8px 16px; margin-bottom: 24px; cursor: pointer; border-radius: 6px; border: 1px solid #3f3f46; background: #27272a; color: #fff; font-weight: bold;');
          exitBtn.addEventListener('click', () => location.reload());
          container.appendChild(exitBtn);

          const h1 = document.createElement('h1');
          h1.setAttribute('style', 'color: #00b37e; margin-bottom: 20px;');
          h1.textContent = title;
          container.appendChild(h1);

          const nodes = article ? article.querySelectorAll('h1, h2, h3, p, img') : [];
          for (const el of nodes) {
            const tag = el.tagName.toLowerCase();
            if (tag === 'img') {
              const rawSrc = el.getAttribute('src') || '';
              try {
                const resolved = new URL(rawSrc, location.href);
                if (resolved.protocol === 'http:' || resolved.protocol === 'https:') {
                  const safeImg = document.createElement('img');
                  safeImg.src = resolved.href;
                  safeImg.alt = el.getAttribute('alt') || '';
                  safeImg.setAttribute('style', 'max-width: 100%; height: auto; border-radius: 8px; margin: 12px 0;');
                  container.appendChild(safeImg);
                }
              } catch {}
            } else {
              const text = (el.textContent || '').trim();
              if (!text) continue;
              const safeEl = document.createElement(tag);
              safeEl.textContent = text;
              container.appendChild(safeEl);
            }
          }

          document.body.replaceChildren(container);
          document.body.style.backgroundColor = '#18181b';
          return 'entered';
        })();
        """;

    public const string ToggleMediaPlaybackScript = """
        (() => {
          try {
            const media = Array.from(document.querySelectorAll('video, audio'));
            if (media.length === 0) return 'no-media';
            const playing = media.find(m => !m.paused && !m.ended);
            if (playing) {
              playing.pause();
              return 'paused';
            }
            const target = media.find(m => m.readyState > 0) || media[0];
            target.play().catch(() => {});
            return 'played';
          } catch {
            return 'error';
          }
        })();
        """;

    public const string PictureInPictureScript = """
        (() => {
          try {
            if (document.pictureInPictureElement) {
              document.exitPictureInPicture().catch(() => {});
              return 'exited';
            }
            const videos = Array.from(document.querySelectorAll('video'));
            if (videos.length === 0) return 'no-video';
            const activeVideo = videos.find(v => !v.paused && v.currentTime > 0) || videos[0];
            if (activeVideo.disablePictureInPicture) {
              activeVideo.disablePictureInPicture = false;
            }
            activeVideo.requestPictureInPicture().catch(() => {});
            return 'entered';
          } catch (err) {
            return 'error:' + err.message;
          }
        })();
        """;

    public static async Task<WebViewPrivacyController> ConfigureCoreWebViewAsync(
        CoreWebView2 core,
        Func<bool> isAdBlockEnabled,
        Func<bool> isBlockAllCookies,
        Func<bool> isTrackingPreventionEnabled,
        Func<string, bool> isCompatibleUrl,
        bool isIncognito = false,
        string? initialUrl = null,
        Func<bool>? isCookieBannerBlockerEnabled = null,
        Action<string>? onRequestBlocked = null)
    {
        var cookieBannerCheck = isCookieBannerBlockerEnabled ?? (() => true);
        var controller = new WebViewPrivacyController(
            core,
            isAdBlockEnabled,
            cookieBannerCheck,
            isBlockAllCookies,
            isTrackingPreventionEnabled,
            isCompatibleUrl,
            isIncognito);

        await controller.PrepareForNavigationAsync(initialUrl);

        core.NavigationStarting += (_, args) =>
        {
            controller.HandleNavigationStarting(args.Uri);
        };

        // Tüm HTTP/HTTPS alt kaynak istekleri UBlockFilterEngine kurallarıyla denetlenir;
        // üst düzey belge gezintisi ve uyumluluk modundaki siteler engellenmez.
        try
        {
            core.AddWebResourceRequestedFilter("http://*", CoreWebView2WebResourceContext.All);
            core.AddWebResourceRequestedFilter("https://*", CoreWebView2WebResourceContext.All);
        }
        catch { }

        core.WebResourceRequested += (_, args) =>
        {
            if (!isAdBlockEnabled()) return;
            if (controller.IsCurrentPageCompatible()) return;

            var url = args.Request.Uri ?? string.Empty;
            if (isCompatibleUrl(url)) return;

            if (args.ResourceContext == CoreWebView2WebResourceContext.Document &&
                string.Equals(url, controller.CurrentNavigationUrl, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (ShouldBlockUrl(url, controller.CurrentNavigationUrl, args.ResourceContext != CoreWebView2WebResourceContext.Document))
            {
                var contentType = args.ResourceContext switch
                {
                    CoreWebView2WebResourceContext.Script => "application/javascript; charset=utf-8",
                    CoreWebView2WebResourceContext.Stylesheet => "text/css; charset=utf-8",
                    CoreWebView2WebResourceContext.Document => "text/html; charset=utf-8",
                    _ => "text/plain"
                };
                args.Response = core.Environment.CreateWebResourceResponse(
                    Stream.Null, 200, "OK", $"Content-Type: {contentType}");
                onRequestBlocked?.Invoke(url);
            }
        };

        core.NavigationCompleted += async (_, _) =>
        {
            var currentUrl = core.Source ?? string.Empty;
            var isCompatible = isCompatibleUrl(currentUrl);

            if (isAdBlockEnabled() && !isCompatible)
            {
                try { await core.ExecuteScriptAsync(CosmeticAdBlockScript); } catch { }
            }
            if (cookieBannerCheck() && !isCompatible)
            {
                try { await core.ExecuteScriptAsync(CookieBannerBlockerScript); } catch { }
            }

            if (!isBlockAllCookies() || isCompatible) return;
            if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out var currentUri)) return;
            var host = currentUri.Host;
            if (IsHostOrSubdomain(host, "google.com") ||
                IsHostOrSubdomain(host, "cloudflare.com") ||
                IsHostOrSubdomain(host, "ti.com"))
            {
                return;
            }

            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(currentUri.AbsoluteUri);
                foreach (var cookie in cookies)
                {
                    core.CookieManager.DeleteCookie(cookie);
                }
            }
            catch
            {
                // Sessizce geç
            }
        };

        core.ServerCertificateErrorDetected += (_, args) =>
        {
            if (Uri.TryCreate(args.RequestUri, UriKind.Absolute, out var certUri) && certUri.IsLoopback)
            {
                args.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            }
            else
            {
                args.Action = CoreWebView2ServerCertificateErrorAction.Default;
            }
        };

        return controller;
    }

    public static bool IsPdfUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    public static string NormalizeSiteKey(string? urlOrHost)
    {
        if (string.IsNullOrWhiteSpace(urlOrHost)) return string.Empty;
        var raw = urlOrHost.Trim();
        string host;
        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            host = uri.Host;
        }
        else if (!raw.Contains("://", StringComparison.Ordinal) &&
                 Uri.TryCreate("https://" + raw, UriKind.Absolute, out var fallbackUri))
        {
            host = fallbackUri.Host;
        }
        else
        {
            return string.Empty;
        }

        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal) && host.IndexOf('.', 4) > 0)
        {
            host = host[4..];
        }
        return host;
    }

    public static bool IsUrlInDomains(string? url, IEnumerable<string> domains)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;

        var host = uri.Host;
        foreach (var domain in domains)
        {
            if (IsHostOrSubdomain(host, domain))
                return true;
        }
        return false;
    }

    public static bool IsHostOrSubdomain(string host, string domain)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(domain)) return false;
        return host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldBlockUrl(string url, string? pageUrl = null, bool allowPathHeuristics = true) =>
        UBlockFilterEngine.ShouldBlockUrl(url, pageUrl, allowPathHeuristics);
}
