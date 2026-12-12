using System.IO;
using System.Net.Http;
using System.Text;

namespace OzelTarayici.Services;

public static class UBlockFilterEngine
{
    private sealed record FilterSnapshot(
        HashSet<string> BlockedDomains,
        HashSet<string> ExceptionDomains,
        List<string> BlockedPrefixes);

    private static readonly string CacheFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OzelTarayici",
        "ublock_uassets_cache.txt");

    private static readonly string[] UAssetsUrls =
    [
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/privacy.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/badware.txt"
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
        "an.yandex.ru"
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
        "yandex.ru/ads"
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static volatile FilterSnapshot _snapshot = CreateBuiltInSnapshot();
    private static int _refreshStarted;

    public static int ActiveRuleCount
    {
        get
        {
            var snap = _snapshot;
            return snap.BlockedDomains.Count + snap.BlockedPrefixes.Count;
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

    public static bool ShouldBlockUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        var host = uri.Host;
        if (string.IsNullOrWhiteSpace(host)) return false;

        var snap = _snapshot;
        var hostAndPath = host + uri.AbsolutePath;

        if (hostAndPath.StartsWith("www.google.com/recaptcha", StringComparison.OrdinalIgnoreCase))
            return false;

        if (MatchesDomainOrParent(host, snap.ExceptionDomains))
            return false;

        if (MatchesDomainOrParent(host, snap.BlockedDomains))
            return true;

        foreach (var prefix in snap.BlockedPrefixes)
        {
            if (hostAndPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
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
        return new FilterSnapshot(
            new HashSet<string>(BuiltInBlockedDomains, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(BuiltInExceptionDomains, StringComparer.OrdinalIgnoreCase),
            new List<string>(BuiltInBlockedPrefixes));
    }

    private static FilterSnapshot ParseRules(string raw)
    {
        var blocked = new HashSet<string>(BuiltInBlockedDomains, StringComparer.OrdinalIgnoreCase);
        var exceptions = new HashSet<string>(BuiltInExceptionDomains, StringComparer.OrdinalIgnoreCase);
        var prefixes = new List<string>(BuiltInBlockedPrefixes);

        using var reader = new StringReader(raw);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length < 4) continue;
            if (trimmed[0] == '!' || trimmed[0] == '[') continue;
            if (trimmed.Contains("##") || trimmed.Contains("#@#") || trimmed.Contains("#?#")) continue;

            var isException = trimmed.StartsWith("@@", StringComparison.Ordinal);
            var rule = isException ? trimmed[2..] : trimmed;

            var dollarIdx = rule.IndexOf('$');
            if (dollarIdx >= 0)
            {
                var opts = rule[(dollarIdx + 1)..];
                if (opts.Contains("badfilter", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("redirect", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("removeparam", StringComparison.OrdinalIgnoreCase) ||
                    opts.Contains("csp=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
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
                if (!isException && prefixes.Count < 1000)
                {
                    prefixes.Add(rule);
                }
                continue;
            }

            if (!rule.Contains('.')) continue;

            if (isException)
                exceptions.Add(rule);
            else
                blocked.Add(rule);
        }

        return new FilterSnapshot(blocked, exceptions, prefixes);
    }

    private static bool MatchesDomainOrParent(string host, HashSet<string> set)
    {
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
