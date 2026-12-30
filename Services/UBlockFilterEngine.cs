using System.IO;
using System.Net.Http;
using System.Text;

namespace OzelTarayici.Services;

public static class UBlockFilterEngine
{
    private sealed record FilterSnapshot(
        HashSet<string> BlockedDomains,
        HashSet<string> ThirdPartyBlockedDomains,
        HashSet<string> ExceptionDomains,
        Dictionary<string, List<string>> HostBlockedPrefixes);

    private static readonly string CacheFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OzelTarayici",
        "ublock_uassets_v2_cache.txt");

    private static readonly string[] UAssetsUrls =
    [
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt",
        "https://easylist.to/easylist/easylist.txt",
        "https://easylist.to/easylist/easyprivacy.txt",
        "https://filters.adtidy.org/extension/ublock/filters/13.txt"
    ];

    private static readonly string[] BuiltInBlockedDomains =
    [
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "google-analytics.com",
        "googletagmanager.com",
        "adnxs.com",
        "advertising.com",
        "criteo.com",
        "criteo.net",
        "amazon-adsystem.com",
        "taboola.com",
        "outbrain.com",
        "mgid.com",
        "popads.net",
        "popcash.net",
        "propellerads.com",
        "bidswitch.net",
        "pubmatic.com",
        "rubiconproject.com",
        "openx.net",
        "adform.net",
        "casalemedia.com",
        "smartadserver.com",
        "moatads.com",
        "adsafeprotected.com",
        "scorecardresearch.com",
        "quantserve.com",
        "hotjar.com",
        "clarity.ms",
        "connect.facebook.net",
        "ads-twitter.com",
        "ads.yahoo.com",
        "adservice.google.com",
        "pagead2.googlesyndication.com",
        "analytics.tiktok.com",
        "pixel.facebook.com",
        "mc.yandex.ru",
        "an.yandex.ru",
        "yandexadexchange.net",
        "membrana.media",
        "pigeoon.com",
        "adsby.io",
        "vidban.com",
        "admatic.com.tr",
        "teads.tv",
        "gemius.pl",
        "onesignal.com",
        "reklamstore.com",
        "reklamz.com",
        "adhood.com",
        "virgul.com",
        "optad360.com",
        "aniview.com",
        "vidoomy.com",
        "connatix.com",
        "primis.tech",
        "adskeeper.com",
        "adskeeper.co.uk",
        "adsrvr.org",
        "indexww.com",
        "yieldmo.com",
        "sharethrough.com",
        "3lift.com",
        "lijit.com",
        "mediamath.com",
        "mathtag.com",
        "serving-sys.com",
        "sizmek.com",
        "flashtalking.com",
        "crwdcntrl.net",
        "demdex.net",
        "rlcdn.com",
        "tapad.com",
        "bluekai.com",
        "exelator.com",
        "rfihub.com",
        "adition.com",
        "adspirit.de",
        "adverticum.net",
        "exoclick.com",
        "juicyads.com",
        "trafficjunky.net",
        "ads.sondakika.com"
    ];

    private static readonly string[] BuiltInExceptionDomains =
    [
        "accounts.google.com",
        "gstatic.com",
        "challenges.cloudflare.com",
        "hcaptcha.com",
        "recaptcha.net",
        "github.com",
        "githubusercontent.com"
    ];

    private static readonly string[] BuiltInBlockedPrefixes =
    [
        "yandex.ru/ads",
        "worker.haberler.com/SaveAdvImpression",
        "media.yenimedya.com.tr/envanter",
        "sondakika.com/mstatic/js/prebid_",
        "sondakika.com/static/js/mainAdsScript",
        "sondakika.com/widget/backup/",
        "haberler.com/mstatic/assets/js/prebid_"
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static volatile FilterSnapshot _snapshot = CreateBuiltInSnapshot();
    private static int _refreshStarted;

    public static int ActiveRuleCount
    {
        get
        {
            var snap = _snapshot;
            return snap.BlockedDomains.Count + snap.ThirdPartyBlockedDomains.Count + snap.HostBlockedPrefixes.Count;
        }
    }

    public static void InitializeAndRefreshInBackground()
    {
        LoadFromCacheSafe();

        if (Interlocked.Exchange(ref _refreshStarted, 1) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                if (File.Exists(CacheFile))
                {
                    var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile);
                    if (age < TimeSpan.FromHours(24)) return;
                }

                var combined = new StringBuilder();
                foreach (var url in UAssetsUrls)
                {
                    try
                    {
                        var text = await Http.GetStringAsync(url);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            combined.AppendLine(text);
                        }
                    }
                    catch
                    {
                        // Bir liste indirilemezse diğerleriyle devam et
                    }
                }

                if (combined.Length > 1024)
                {
                    var raw = combined.ToString();
                    var parsed = ParseRules(raw);
                    if (parsed.BlockedDomains.Count > BuiltInBlockedDomains.Length)
                    {
                        _snapshot = parsed;
                        var dir = Path.GetDirectoryName(CacheFile);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        var tmp = CacheFile + ".tmp";
                        await File.WriteAllTextAsync(tmp, raw, Encoding.UTF8);
                        File.Move(tmp, CacheFile, overwrite: true);
                    }
                }
            }
            catch
            {
                // Çevrimdışı durumda dahili kurallarla devam et
            }
        });
    }

    public static bool ShouldBlockUrl(string url) => ShouldBlockUrl(url, null, allowPathHeuristics: true);

    public static bool ShouldBlockUrl(string url, string? pageUrl, bool allowPathHeuristics = true)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;

        var host = uri.Host;
        if (string.IsNullOrWhiteSpace(host)) return false;

        var snap = _snapshot;
        var path = uri.AbsolutePath;
        var hostAndPath = host + path;

        if (hostAndPath.StartsWith("www.google.com/recaptcha", StringComparison.OrdinalIgnoreCase))
            return false;

        if (MatchesDomainOrParent(host, snap.ExceptionDomains))
            return false;

        if (MatchesDomainOrParent(host, snap.BlockedDomains))
            return true;

        if (IsThirdPartyRequest(host, pageUrl) && MatchesDomainOrParent(host, snap.ThirdPartyBlockedDomains))
            return true;

        if (MatchesHostPrefix(host, path, snap.HostBlockedPrefixes))
            return true;

        if (allowPathHeuristics && IsKnownAdSubresourcePath(path))
            return true;

        return false;
    }

    private static bool IsKnownAdSubresourcePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 6) return false;

        // Birinci taraf sitelerdeki reklam görsel klasörü ve header-bidding/reklam scriptleri
        if (path.Contains("/reklam/", StringComparison.OrdinalIgnoreCase))
            return true;

        if (path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
        {
            var lastSlash = path.LastIndexOf('/');
            var fileName = lastSlash >= 0 ? path[(lastSlash + 1)..] : path;
            if (fileName.StartsWith("prebid", StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("mainAdsScript", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("adsbyio.js", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("adsbygoogle.js", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("gpt.js", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsThirdPartyRequest(string requestHost, string? pageUrl)
    {
        if (string.IsNullOrWhiteSpace(pageUrl)) return true;
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri)) return true;
        var pageHost = pageUri.Host;
        if (string.IsNullOrWhiteSpace(pageHost)) return true;

        if (requestHost.Equals(pageHost, StringComparison.OrdinalIgnoreCase))
            return false;

        var reqRoot = GetSimpleSiteRoot(requestHost);
        var pageRoot = GetSimpleSiteRoot(pageHost);
        return !reqRoot.Equals(pageRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetSimpleSiteRoot(string host)
    {
        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return host;
        // .com.tr / .co.uk gibi 2 parçalı TLD'lerde son 3 etiketi koru
        if (parts[^1].Length == 2 && parts[^2].Length <= 3 && parts.Length >= 3)
            return string.Join('.', parts[^3], parts[^2], parts[^1]);
        return string.Join('.', parts[^2], parts[^1]);
    }

    private static void LoadFromCacheSafe()
    {
        try
        {
            if (!File.Exists(CacheFile)) return;
            var raw = File.ReadAllText(CacheFile, Encoding.UTF8);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = ParseRules(raw);
                if (parsed.BlockedDomains.Count >= BuiltInBlockedDomains.Length)
                {
                    _snapshot = parsed;
                }
            }
        }
        catch { }
    }

    private static FilterSnapshot CreateBuiltInSnapshot()
    {
        var hostPrefixes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var prefix in BuiltInBlockedPrefixes)
        {
            AddHostPrefix(hostPrefixes, prefix);
        }

        return new FilterSnapshot(
            new HashSet<string>(BuiltInBlockedDomains, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(BuiltInExceptionDomains, StringComparer.OrdinalIgnoreCase),
            hostPrefixes);
    }

    private static FilterSnapshot ParseRules(string raw)
    {
        var blocked = new HashSet<string>(BuiltInBlockedDomains, StringComparer.OrdinalIgnoreCase);
        var thirdPartyBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exceptions = new HashSet<string>(BuiltInExceptionDomains, StringComparer.OrdinalIgnoreCase);
        var hostPrefixes = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var prefix in BuiltInBlockedPrefixes)
        {
            AddHostPrefix(hostPrefixes, prefix);
        }
        int prefixCount = BuiltInBlockedPrefixes.Length;

        using var reader = new StringReader(raw);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length < 4) continue;
            if (trimmed[0] == '!' || trimmed[0] == '[') continue;
            if (trimmed.Contains("##") || trimmed.Contains("#@#") || trimmed.Contains("#?#") || trimmed.Contains("#$#")) continue;

            var isException = trimmed.StartsWith("@@", StringComparison.Ordinal);
            var rule = isException ? trimmed[2..] : trimmed;

            var isThirdPartyOnly = false;
            var dollarIdx = rule.IndexOf('$');
            if (dollarIdx >= 0)
            {
                var opts = rule[(dollarIdx + 1)..];
                if (opts.Contains("badfilter", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("redirect", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("removeparam", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("csp=", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("domain=", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("popup", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("elemhide", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("generichide", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("document", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                isThirdPartyOnly = opts.Contains("third-party", StringComparison.OrdinalIgnoreCase) ||
                                   opts.Contains("3p", StringComparison.OrdinalIgnoreCase);
                rule = rule[..dollarIdx];
            }

            if (!rule.StartsWith("||", StringComparison.Ordinal)) continue;
            rule = rule[2..];

            var caretIdx = rule.IndexOf('^');
            if (caretIdx > 0)
            {
                var afterCaret = rule[(caretIdx + 1)..];
                if (!string.IsNullOrEmpty(afterCaret) && afterCaret != "*") continue;
                rule = rule[..caretIdx];
            }

            rule = rule.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(rule) || rule.Contains('*') || rule.Contains('?')) continue;

            if (rule.Contains('/'))
            {
                if (!isException && !isThirdPartyOnly && prefixCount < 20000)
                {
                    if (AddHostPrefix(hostPrefixes, rule))
                        prefixCount++;
                }
                continue;
            }

            if (!rule.Contains('.')) continue;

            if (isException)
                exceptions.Add(rule);
            else if (isThirdPartyOnly)
                thirdPartyBlocked.Add(rule);
            else
                blocked.Add(rule);
        }

        return new FilterSnapshot(blocked, thirdPartyBlocked, exceptions, hostPrefixes);
    }

    private static bool AddHostPrefix(Dictionary<string, List<string>> map, string hostAndPath)
    {
        var slashIdx = hostAndPath.IndexOf('/');
        if (slashIdx <= 0 || slashIdx >= hostAndPath.Length - 1) return false;
        var host = hostAndPath[..slashIdx];
        var pathPrefix = hostAndPath[slashIdx..];
        if (!host.Contains('.')) return false;

        if (!map.TryGetValue(host, out var list))
        {
            list = new List<string>(2);
            map[host] = list;
        }
        if (!list.Contains(pathPrefix, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(pathPrefix);
            return true;
        }
        return false;
    }

    private static bool MatchesHostPrefix(string host, string path, Dictionary<string, List<string>> map)
    {
        if (map.Count == 0 || string.IsNullOrEmpty(path)) return false;

        if (MatchesPrefixList(host, path, map)) return true;

        var idx = host.IndexOf('.');
        while (idx > 0 && idx + 1 < host.Length)
        {
            var parent = host[(idx + 1)..];
            if (MatchesPrefixList(parent, path, map)) return true;
            idx = host.IndexOf('.', idx + 1);
        }
        return false;
    }

    private static bool MatchesPrefixList(string hostKey, string path, Dictionary<string, List<string>> map)
    {
        if (!map.TryGetValue(hostKey, out var prefixes)) return false;
        foreach (var prefix in prefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool MatchesDomainOrParent(string host, HashSet<string> set)
    {
        if (set.Count == 0) return false;
        if (set.Contains(host)) return true;
        var idx = host.IndexOf('.');
        while (idx > 0 && idx + 1 < host.Length)
        {
            var parent = host[(idx + 1)..];
            if (set.Contains(parent)) return true;
            idx = host.IndexOf('.', idx + 1);
        }
        return false;
    }
}
