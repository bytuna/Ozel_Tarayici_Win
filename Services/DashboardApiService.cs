using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OzelTarayici.Models;

namespace OzelTarayici.Services;

public sealed record LocationSearchResult(string DisplayName, double Latitude, double Longitude);
public sealed record DailyForecastItem(string DayLabel, string Icon, string TempRange, string Description);
public sealed record WeatherInfo(
    string Icon,
    string TemperatureText,
    string Description,
    string FeelsLikeText = "",
    string HumidityText = "",
    string WindText = "",
    List<DailyForecastItem>? DailyForecast = null);
public sealed record PrayerTimesInfo(
    string Imsak,
    string Gunesh,
    string Ogle,
    string Ikindi,
    string Aksam,
    string Yatsi);

public static class DashboardApiService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
        return c;
    }

    public static async Task<List<LocationSearchResult>> SearchLocationsAsync(string query)
    {
        var results = new List<LocationSearchResult>();
        if (string.IsNullOrWhiteSpace(query)) return results;

        try
        {
            var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query.Trim())}&count=10&language=tr&format=json";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var arr)) return results;

            foreach (var item in arr.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var admin1 = item.TryGetProperty("admin1", out var a1) ? a1.GetString() ?? "" : "";
                var country = item.TryGetProperty("country", out var c) ? c.GetString() ?? "" : "";
                var lat = item.TryGetProperty("latitude", out var la) ? la.GetDouble() : 0;
                var lon = item.TryGetProperty("longitude", out var lo) ? lo.GetDouble() : 0;

                var label = string.IsNullOrWhiteSpace(admin1) || admin1 == name
                    ? $"{name}, {country}".Trim(' ', ',')
                    : $"{admin1}, {name}".Trim(' ', ',');

                if (!string.IsNullOrWhiteSpace(label))
                {
                    results.Add(new LocationSearchResult(label, lat, lon));
                }
            }
        }
        catch { }

        return results;
    }

    public static async Task<WeatherInfo?> FetchWeatherAsync(double lat, double lon)
    {
        try
        {
            var latStr = lat.ToString(CultureInfo.InvariantCulture);
            var lonStr = lon.ToString(CultureInfo.InvariantCulture);
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=4";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("current", out var cw)) return null;

            var temp = cw.TryGetProperty("temperature_2m", out var t) ? Math.Round(t.GetDouble()) : 0;
            var feelsLike = cw.TryGetProperty("apparent_temperature", out var fl) ? Math.Round(fl.GetDouble()) : temp;
            var humidity = cw.TryGetProperty("relative_humidity_2m", out var hm) ? Math.Round(hm.GetDouble()) : 0;
            var wind = cw.TryGetProperty("wind_speed_10m", out var wd) ? Math.Round(wd.GetDouble()) : 0;
            var code = cw.TryGetProperty("weather_code", out var wc) ? wc.GetInt32() : 0;
            var (icon, desc) = MapWeatherCode(code);

            var forecast = new List<DailyForecastItem>();
            if (doc.RootElement.TryGetProperty("daily", out var daily) &&
                daily.TryGetProperty("time", out var dates) &&
                daily.TryGetProperty("weather_code", out var codes) &&
                daily.TryGetProperty("temperature_2m_max", out var maxs) &&
                daily.TryGetProperty("temperature_2m_min", out var mins))
            {
                var tr = new CultureInfo("tr-TR");
                var count = Math.Min(dates.GetArrayLength(), 4);
                for (int i = 1; i < count; i++)
                {
                    var dateStr = dates[i].GetString() ?? string.Empty;
                    var dayLabel = DateTime.TryParse(dateStr, out var dt) ? dt.ToString("ddd dd MMM", tr) : dateStr;
                    var dCode = i < codes.GetArrayLength() ? codes[i].GetInt32() : 0;
                    var (dIcon, dDesc) = MapWeatherCode(dCode);
                    var tMax = i < maxs.GetArrayLength() ? Math.Round(maxs[i].GetDouble()) : 0;
                    var tMin = i < mins.GetArrayLength() ? Math.Round(mins[i].GetDouble()) : 0;
                    forecast.Add(new DailyForecastItem(dayLabel, dIcon, $"{tMin}° / {tMax}°", dDesc));
                }
            }

            return new WeatherInfo(
                icon,
                $"{temp}°C",
                desc,
                $"{feelsLike}°C",
                $"%{humidity}",
                $"{wind} km/s",
                forecast);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> FetchLatestGitHubVersionAsync()
    {
        try
        {
            const string url = "https://raw.githubusercontent.com/bytuna/Ozel_Tarayici_Win/main/OzelTarayici.csproj";
            var content = await Http.GetStringAsync(url);
            var start = content.IndexOf("<Version>", StringComparison.OrdinalIgnoreCase);
            var end = content.IndexOf("</Version>", StringComparison.OrdinalIgnoreCase);
            if (start >= 0 && end > start)
            {
                return content[(start + 9)..end].Trim();
            }
        }
        catch { }
        return null;
    }

    public static async Task<PrayerTimesInfo?> FetchPrayerTimesAsync(double lat, double lon)
    {
        try
        {
            var latStr = lat.ToString(CultureInfo.InvariantCulture);
            var lonStr = lon.ToString(CultureInfo.InvariantCulture);
            var url = $"https://api.aladhan.com/v1/timings?latitude={latStr}&longitude={lonStr}&method=13";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("timings", out var timings))
            {
                return null;
            }

            static string CleanTime(JsonElement root, string prop)
            {
                if (!root.TryGetProperty(prop, out var el)) return "--:--";
                var raw = el.GetString() ?? "--:--";
                var spaceIdx = raw.IndexOf(' ');
                return spaceIdx > 0 ? raw[..spaceIdx] : raw;
            }

            return new PrayerTimesInfo(
                CleanTime(timings, "Fajr"),
                CleanTime(timings, "Sunrise"),
                CleanTime(timings, "Dhuhr"),
                CleanTime(timings, "Asr"),
                CleanTime(timings, "Maghrib"),
                CleanTime(timings, "Isha"));
        }
        catch
        {
            return null;
        }
    }

    public static async Task<List<string>> FetchSearchSuggestionsAsync(string query)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(query)) return list;

        try
        {
            var url = $"https://suggestqueries.google.com/complete/search?client=chrome&q={Uri.EscapeDataString(query)}";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 1)
            {
                foreach (var item in doc.RootElement[1].EnumerateArray().Take(7))
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
                }
            }
        }
        catch { }

        return list;
    }

    public static async Task<LocationSearchResult?> AutoDetectLocationAsync()
    {
        try
        {
            var json = await Http.GetStringAsync("https://ipapi.co/json/");
            using var doc = JsonDocument.Parse(json);
            var city = doc.RootElement.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "";
            var region = doc.RootElement.TryGetProperty("region", out var r) ? r.GetString() ?? "" : "";
            var lat = doc.RootElement.TryGetProperty("latitude", out var la) ? la.GetDouble() : 0;
            var lon = doc.RootElement.TryGetProperty("longitude", out var lo) ? lo.GetDouble() : 0;

            if (lat == 0 && lon == 0) return null;
            var label = string.IsNullOrWhiteSpace(region) || region == city ? city : $"{region}, {city}";
            return new LocationSearchResult(string.IsNullOrWhiteSpace(label) ? "Mevcut Konum" : label, lat, lon);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<(string TranslatedText, string DetectedLang)?> TranslateTextAsync(
        string text,
        string targetLang = "tr",
        string sourceLang = "auto")
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        try
        {
            var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sourceLang)}&tl={Uri.EscapeDataString(targetLang)}&dt=t&q={Uri.EscapeDataString(text)}";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return null;

            var sb = new System.Text.StringBuilder();
            foreach (var part in doc.RootElement[0].EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Array && part.GetArrayLength() > 0 && part[0].ValueKind == JsonValueKind.String)
                {
                    sb.Append(part[0].GetString());
                }
            }

            var detected = doc.RootElement.GetArrayLength() > 2 && doc.RootElement[2].ValueKind == JsonValueKind.String
                ? doc.RootElement[2].GetString() ?? sourceLang
                : sourceLang;

            return (sb.ToString(), detected);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<System.Windows.Media.ImageSource?> FetchSiteFaviconAsync(string siteUrl)
    {
        try
        {
            if (!Uri.TryCreate(siteUrl, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
                return null;

            var host = uri.Host;
            var candidates = new List<string>
            {
                $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=64"
            };

            var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 2)
            {
                var rootDomain = string.Join('.', parts[^2], parts[^1]);
                candidates.Add($"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(rootDomain)}&sz=64");
                candidates.Add($"https://icons.duckduckgo.com/ip3/{Uri.EscapeDataString(rootDomain)}.ico");
            }
            candidates.Add($"https://icons.duckduckgo.com/ip3/{Uri.EscapeDataString(host)}.ico");

            foreach (var faviconUrl in candidates)
            {
                try
                {
                    var bytes = await Http.GetByteArrayAsync(faviconUrl);
                    if (bytes.Length == 0) continue;

                    using var ms = new System.IO.MemoryStream(bytes);
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
                catch
                {
                    // Try next favicon candidate
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<List<FinanceTickerItem>> FetchFinanceTickersAsync(IEnumerable<string> rawSymbols)
    {
        var symbols = rawSymbols
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var results = new List<FinanceTickerItem>();
        if (symbols.Count == 0) return results;

        var cache = new Dictionary<string, (double Price, double PrevClose, string Currency)?>(StringComparer.OrdinalIgnoreCase);

        async Task<(double Price, double PrevClose, string Currency)?> GetYahooQuoteAsync(string yahooSym)
        {
            if (cache.TryGetValue(yahooSym, out var cached)) return cached;
            try
            {
                var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(yahooSym)}?interval=1d&range=2d";
                var json = await Http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var resultArr = doc.RootElement.GetProperty("chart").GetProperty("result");
                if (resultArr.GetArrayLength() == 0)
                {
                    cache[yahooSym] = null;
                    return null;
                }
                var meta = resultArr[0].GetProperty("meta");
                var price = meta.TryGetProperty("regularMarketPrice", out var pEl) ? pEl.GetDouble() : 0;
                var prev = meta.TryGetProperty("chartPreviousClose", out var prevEl) ? prevEl.GetDouble() : price;
                var cur = meta.TryGetProperty("currency", out var curEl) ? curEl.GetString() ?? "" : "";
                var val = (price, prev, cur);
                cache[yahooSym] = val;
                return val;
            }
            catch
            {
                cache[yahooSym] = null;
                return null;
            }
        }

        // Ön yükleme: paralel olarak Yahoo sembollerini çek
        var yahooTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sym in symbols)
        {
            if (IsGramGoldSymbol(sym))
            {
                yahooTargets.Add("GC=F");
                yahooTargets.Add("TRY=X");
            }
            else
            {
                yahooTargets.Add(MapToYahooSymbol(sym));
            }
        }
        await Task.WhenAll(yahooTargets.Select(GetYahooQuoteAsync));

        var trCulture = new CultureInfo("tr-TR");
        foreach (var sym in symbols)
        {
            var item = new FinanceTickerItem
            {
                Symbol = sym,
                DisplayName = GetFriendlyFinanceLabel(sym)
            };

            if (IsGramGoldSymbol(sym))
            {
                var gold = cache.GetValueOrDefault("GC=F");
                var usdTry = cache.GetValueOrDefault("TRY=X");
                if (gold is { } g && usdTry is { } u && g.Price > 0 && u.Price > 0)
                {
                    const double troyOunceGrams = 31.1034768;
                    var gramTry = (g.Price * u.Price) / troyOunceGrams;
                    var prevGramTry = (g.PrevClose * u.PrevClose) / troyOunceGrams;
                    ApplyTickerValues(item, gramTry, prevGramTry, "TRY", trCulture);
                }
            }
            else
            {
                var yahooSym = MapToYahooSymbol(sym);
                var quote = cache.GetValueOrDefault(yahooSym);
                if (quote is { } q && q.Price > 0)
                {
                    ApplyTickerValues(item, q.Price, q.PrevClose, q.Currency, trCulture);
                }
                else if (TryParseCurrencyPair(sym, out var baseCur, out var quoteCur))
                {
                    var usdToBaseTask = baseCur == "USD"
                        ? Task.FromResult<(double Price, double PrevClose, string Currency)?>((1.0, 1.0, "USD"))
                        : GetYahooQuoteAsync($"{baseCur}=X");
                    var usdToQuoteTask = quoteCur == "USD"
                        ? Task.FromResult<(double Price, double PrevClose, string Currency)?>((1.0, 1.0, "USD"))
                        : GetYahooQuoteAsync($"{quoteCur}=X");

                    await Task.WhenAll(usdToBaseTask, usdToQuoteTask);
                    if (usdToBaseTask.Result is { } ub && usdToQuoteTask.Result is { } uq &&
                        ub.Price > 0 && uq.Price > 0)
                    {
                        var crossPrice = uq.Price / ub.Price;
                        var crossPrev = (ub.PrevClose > 0 && uq.PrevClose > 0)
                            ? uq.PrevClose / ub.PrevClose
                            : crossPrice;
                        ApplyTickerValues(item, crossPrice, crossPrev, quoteCur, trCulture);
                    }
                }
            }

            results.Add(item);
        }

        return results;
    }

    private static bool TryParseCurrencyPair(string sym, out string baseCurrency, out string quoteCurrency)
    {
        baseCurrency = string.Empty;
        quoteCurrency = string.Empty;
        var parts = sym.Split('/', 2);
        if (parts.Length != 2) return false;
        if (parts[0].Length != 3 || parts[1].Length != 3) return false;
        if (!parts[0].All(char.IsLetter) || !parts[1].All(char.IsLetter)) return false;
        baseCurrency = parts[0].ToUpperInvariant();
        quoteCurrency = parts[1].ToUpperInvariant();
        return true;
    }

    private static bool IsGramGoldSymbol(string sym) =>
        sym is "GAU/TRY" or "GAUTRY" or "GRAM" or "ALTIN" or "GRAMALTIN";

    private static string MapToYahooSymbol(string sym)
    {
        if (sym is "USD/TRY" or "USDTRY" or "USD" or "DOLAR") return "TRY=X";
        if (sym is "EUR/TRY" or "EURTRY" or "EUR" or "EURO") return "EURTRY=X";
        if (sym is "GBP/TRY" or "GBPTRY" or "GBP" or "STERLIN") return "GBPTRY=X";
        if (sym is "CHF/TRY" or "CHFTRY" or "CHF") return "CHFTRY=X";
        if (sym is "JPY/TRY" or "JPYTRY") return "JPYTRY=X";
        if (sym is "SAR/TRY" or "SARTRY") return "SARTRY=X";
        if (sym is "EUR/USD" or "EURUSD") return "EURUSD=X";
        if (sym is "GBP/USD" or "GBPUSD") return "GBPUSD=X";
        if (sym is "DXY") return "DX-Y.NYB";
        if (sym is "XAU/USD" or "XAUUSD" or "ONS" or "ONSALTIN") return "GC=F";
        if (sym is "XAG/USD" or "XAGUSD" or "GUMUS") return "SI=F";
        if (sym is "BRENT") return "BZ=F";
        if (sym is "WTI" or "PETROL") return "CL=F";
        if (sym is "XU100" or "BIST100" or "BIST") return "XU100.IS";
        if (sym is "XU030" or "BIST30") return "XU030.IS";
        if (sym is "GSPC" or "SP500") return "^GSPC";
        if (sym is "IXIC" or "NASDAQ") return "^IXIC";
        if (sym is "DJI" or "DOW") return "^DJI";
        if (sym is "BTC/USD" or "BTC") return "BTC-USD";
        if (sym is "ETH/USD" or "ETH") return "ETH-USD";
        if (sym is "SOL/USD" or "SOL") return "SOL-USD";
        if (sym.Contains('/'))
        {
            var parts = sym.Split('/', 2);
            if (parts[1] is "USD" or "TRY" or "EUR" &&
                parts[0] is "BTC" or "ETH" or "SOL" or "XRP" or "AVAX" or "DOGE" or "BNB" or "ADA" or "USDT")
            {
                return $"{parts[0]}-{parts[1]}";
            }
            return $"{parts[0]}{parts[1]}=X";
        }
        return sym;
    }

    private static string GetFriendlyFinanceLabel(string sym) => sym switch
    {
        "GAU/TRY" or "GAUTRY" or "GRAM" or "ALTIN" or "GRAMALTIN" => "Gram Altın",
        "XAU/USD" or "ONS" or "ONSALTIN" => "Ons Altın",
        "XAG/USD" or "GUMUS" => "Gümüş",
        "XU100" or "XU100.IS" or "BIST100" or "BIST" => "BIST 100",
        "XU030" or "XU030.IS" or "BIST30" => "BIST 30",
        "BRENT" or "BZ=F" => "Brent Petrol",
        "WTI" or "CL=F" => "Ham Petrol",
        "^GSPC" or "GSPC" or "SP500" => "S&P 500",
        "^IXIC" or "IXIC" or "NASDAQ" => "Nasdaq",
        "^DJI" or "DJI" or "DOW" => "Dow Jones",
        _ => sym
    };

    public sealed record FinanceSuggestion(string Symbol, string Name, string Category, string Keywords = "");

    private static readonly FinanceSuggestion[] CuratedFinanceCatalog =
    [
        new("USD/TRY", "ABD Doları / TL", "Döviz", "dolar usd try kur"),
        new("EUR/TRY", "Euro / TL", "Döviz", "euro avro eur try kur"),
        new("GBP/TRY", "İngiliz Sterlini / TL", "Döviz", "sterlin pound gbp try"),
        new("CHF/TRY", "İsviçre Frangı / TL", "Döviz", "frank chf try"),
        new("SAR/TRY", "Suudi Riyali / TL", "Döviz", "riyal sar try"),
        new("EUR/USD", "Euro / Dolar Paritesi", "Döviz", "parite eurusd"),
        new("DXY", "Dolar Endeksi", "Döviz", "dolar endeks dxy"),
        new("GAU/TRY", "Gram Altın (TL)", "Altın", "altin gram gau"),
        new("XAU/USD", "Ons Altın ($)", "Altın", "ons altin xau gold"),
        new("XAG/USD", "Ons Gümüş ($)", "Emtia", "gumus silver xag"),
        new("BRENT", "Brent Petrol ($)", "Emtia", "petrol brent oil"),
        new("XU100", "BIST 100 Endeksi", "BIST", "borsa istanbul bist xu100"),
        new("XU030", "BIST 30 Endeksi", "BIST", "borsa bist30 xu030"),
        new("THYAO.IS", "Türk Hava Yolları", "BIST", "thy thyao ucak"),
        new("ASELS.IS", "Aselsan", "BIST", "aselsan savunma"),
        new("GARAN.IS", "Garanti BBVA", "BIST", "garanti banka"),
        new("AKBNK.IS", "Akbank", "BIST", "akbank banka"),
        new("YKBNK.IS", "Yapı Kredi", "BIST", "yapi kredi banka"),
        new("ISCTR.IS", "İş Bankası (C)", "BIST", "is bankasi isctr"),
        new("KCHOL.IS", "Koç Holding", "BIST", "koc holding"),
        new("SAHOL.IS", "Sabancı Holding", "BIST", "sabanci holding"),
        new("TUPRS.IS", "Tüpraş", "BIST", "tupras rafineri"),
        new("EREGL.IS", "Ereğli Demir Çelik", "BIST", "eregli erdemir"),
        new("BIMAS.IS", "BİM Mağazalar", "BIST", "bim market"),
        new("SISE.IS", "Şişecam", "BIST", "sisecam"),
        new("FROTO.IS", "Ford Otosan", "BIST", "ford otosan"),
        new("TOASO.IS", "Tofaş Oto", "BIST", "tofas"),
        new("TCELL.IS", "Turkcell", "BIST", "turkcell"),
        new("TTKOM.IS", "Türk Telekom", "BIST", "turk telekom"),
        new("PGSUS.IS", "Pegasus Hava Yolları", "BIST", "pegasus"),
        new("MGROS.IS", "Migros", "BIST", "migros market"),
        new("ARCLK.IS", "Arçelik", "BIST", "arcelik"),
        new("ASTOR.IS", "Astor Enerji", "BIST", "astor enerji"),
        new("SASA.IS", "Sasa Polyester", "BIST", "sasa"),
        new("BTC/USD", "Bitcoin ($)", "Kripto", "bitcoin btc kripto"),
        new("BTC/TRY", "Bitcoin (TL)", "Kripto", "bitcoin btc tl"),
        new("ETH/USD", "Ethereum ($)", "Kripto", "ethereum eth kripto"),
        new("SOL/USD", "Solana ($)", "Kripto", "solana sol"),
        new("XRP/USD", "Ripple XRP ($)", "Kripto", "ripple xrp"),
        new("AVAX/USD", "Avalanche ($)", "Kripto", "avalanche avax"),
        new("AAPL", "Apple Inc.", "ABD", "apple iphone aapl"),
        new("MSFT", "Microsoft Corp.", "ABD", "microsoft msft"),
        new("NVDA", "NVIDIA Corp.", "ABD", "nvidia ekran karti yapay zeka"),
        new("GOOGL", "Alphabet (Google)", "ABD", "google alphabet"),
        new("AMZN", "Amazon.com Inc.", "ABD", "amazon"),
        new("META", "Meta Platforms", "ABD", "meta facebook instagram"),
        new("TSLA", "Tesla Inc.", "ABD", "tesla elektrikli arac"),
        new("^GSPC", "S&P 500 Endeksi", "Endeks", "sp500 s&p"),
        new("^IXIC", "Nasdaq Composite", "Endeks", "nasdaq")
    ];

    public static List<FinanceSuggestion> GetCuratedFinanceSuggestions(string? query, int limit = 8)
    {
        var q = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            return CuratedFinanceCatalog.Take(limit).ToList();
        }

        return CuratedFinanceCatalog
            .Select(item =>
            {
                int score = 0;
                if (item.Symbol.Equals(q, StringComparison.OrdinalIgnoreCase)) score = 100;
                else if (item.Symbol.StartsWith(q, StringComparison.OrdinalIgnoreCase)) score = 80;
                else if (item.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase)) score = 60;
                else if (item.Symbol.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 40;
                else if (item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         item.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 25;
                return (item, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.item.Symbol)
            .Take(limit)
            .Select(x => x.item)
            .ToList();
    }

    public static async Task<List<FinanceSuggestion>> SearchFinanceSymbolsAsync(string? query, CancellationToken ct = default)
    {
        var q = (query ?? string.Empty).Trim();
        var merged = GetCuratedFinanceSuggestions(q, limit: 6);
        if (q.Length < 2) return merged;

        var seen = new HashSet<string>(merged.Select(m => m.Symbol), StringComparer.OrdinalIgnoreCase);
        try
        {
            var url = $"https://query1.finance.yahoo.com/v1/finance/search?q={Uri.EscapeDataString(q)}&quotesCount=8&newsCount=0";
            var json = await Http.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("quotes", out var quotes)) return merged;

            foreach (var quote in quotes.EnumerateArray())
            {
                var sym = quote.TryGetProperty("symbol", out var sEl) ? sEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(sym) || seen.Contains(sym)) continue;
                var qType = quote.TryGetProperty("quoteType", out var tEl) ? tEl.GetString() ?? "" : "";
                if (qType is not ("EQUITY" or "ETF" or "CRYPTOCURRENCY" or "CURRENCY" or "INDEX" or "FUTURE")) continue;

                var name = quote.TryGetProperty("shortname", out var nEl) ? nEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name) && quote.TryGetProperty("longname", out var lEl))
                {
                    name = lEl.GetString() ?? sym;
                }
                var exch = quote.TryGetProperty("exchDisp", out var eEl) ? eEl.GetString() ?? qType : qType;
                if (exch == "IST" || sym.EndsWith(".IS", StringComparison.OrdinalIgnoreCase)) exch = "BIST";

                seen.Add(sym);
                merged.Add(new FinanceSuggestion(sym, string.IsNullOrWhiteSpace(name) ? sym : name, exch));
                if (merged.Count >= 10) break;
            }
        }
        catch { }

        return merged;
    }

    public static async Task<string?> ResolveAndValidateFinanceSymbolAsync(string rawInput)
    {
        var input = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(input)) return null;

        // Doğrudan katalog eşleşmesi (örn: "dolar", "gram altın", "thyao")
        var exactCurated = CuratedFinanceCatalog.FirstOrDefault(c =>
            c.Symbol.Equals(input, StringComparison.OrdinalIgnoreCase) ||
            c.Name.Equals(input, StringComparison.OrdinalIgnoreCase));
        var candidate = exactCurated?.Symbol ?? input.ToUpperInvariant();

        var candidates = new List<string> { candidate };
        if (!candidate.Contains('.') && !candidate.Contains('/') && !candidate.Contains('-') &&
            !candidate.Contains('=') && !candidate.StartsWith('^') && candidate.Length is >= 3 and <= 6)
        {
            candidates.Add(candidate + ".IS");
        }

        var check = await FetchFinanceTickersAsync(candidates);
        var valid = check.FirstOrDefault(t => t.PriceText != "--");
        return valid?.Symbol;
    }

    private static void ApplyTickerValues(FinanceTickerItem item, double price, double prevClose, string currency, CultureInfo tr)
    {
        var decimals = price >= 1000 ? 0 : (price >= 100 ? 2 : (price >= 1 ? 2 : 4));
        var formatted = price.ToString($"N{decimals}", tr);
        var suffix = currency.ToUpperInvariant() switch
        {
            "TRY" => " ₺",
            "USD" => " $",
            "EUR" => " €",
            "GBP" => " £",
            _ => string.Empty
        };
        if (item.Symbol is "XU100" or "XU100.IS" or "BIST100" or "BIST" or "XU030" or "XU030.IS" or "BIST30" or "^GSPC" or "GSPC" or "SP500" or "^IXIC" or "IXIC" or "NASDAQ" or "^DJI" or "DJI" or "DOW" or "DXY")
            suffix = string.Empty;
        item.PriceText = formatted + suffix;

        if (prevClose > 0)
        {
            var pct = ((price - prevClose) / prevClose) * 100.0;
            if (pct >= 0.005)
            {
                item.ChangeText = $"▲ %{pct:0.00}";
                item.ChangeColorHex = "#10B981";
            }
            else if (pct <= -0.005)
            {
                item.ChangeText = $"▼ %{Math.Abs(pct):0.00}";
                item.ChangeColorHex = "#EF4444";
            }
            else
            {
                item.ChangeText = "• %0.00";
                item.ChangeColorHex = "#A1A1AA";
            }
        }
    }

    public static async Task<(string? FeedTitle, List<RssArticleItem> Articles)> FetchRssFeedAsync(RssFeedSource source, int maxItems = 12)
    {
        var list = new List<RssArticleItem>();
        if (string.IsNullOrWhiteSpace(source.Url)) return (null, list);

        try
        {
            var xml = await Http.GetStringAsync(source.Url.Trim());
            var doc = XDocument.Parse(xml, LoadOptions.None);
            var root = doc.Root;
            if (root is null) return (null, list);

            string? feedTitle = null;
            if (root.Name.LocalName.Equals("rss", StringComparison.OrdinalIgnoreCase) ||
                root.Element("channel") is not null)
            {
                var channel = root.Element("channel") ?? root;
                feedTitle = CleanFeedText(channel.Element("title")?.Value);
                var label = string.IsNullOrWhiteSpace(source.Title) ? (feedTitle ?? source.Url) : source.Title;

                foreach (var itemEl in channel.Elements().Where(e => e.Name.LocalName == "item").Take(maxItems))
                {
                    var title = CleanFeedText(itemEl.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value);
                    var link = itemEl.Elements().FirstOrDefault(e => e.Name.LocalName == "link")?.Value?.Trim() ?? string.Empty;
                    var pubRaw = itemEl.Elements().FirstOrDefault(e => e.Name.LocalName is "pubDate" or "date")?.Value;
                    var pubDate = ParseFeedDate(pubRaw);
                    if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(link))
                    {
                        list.Add(new RssArticleItem
                        {
                            Title = title,
                            Url = link,
                            SourceId = source.Id,
                            SourceTitle = label,
                            PublishedAt = pubDate,
                            PublishedText = pubDate == DateTime.MinValue ? string.Empty : pubDate.ToLocalTime().ToString("dd.MM HH:mm")
                        });
                    }
                }
            }
            else if (root.Name.LocalName.Equals("feed", StringComparison.OrdinalIgnoreCase))
            {
                feedTitle = CleanFeedText(root.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value);
                var label = string.IsNullOrWhiteSpace(source.Title) ? (feedTitle ?? source.Url) : source.Title;

                foreach (var entry in root.Elements().Where(e => e.Name.LocalName == "entry").Take(maxItems))
                {
                    var title = CleanFeedText(entry.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value);
                    var linkEl = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "link" &&
                                    (e.Attribute("rel") is null || e.Attribute("rel")?.Value == "alternate"))
                                 ?? entry.Elements().FirstOrDefault(e => e.Name.LocalName == "link");
                    var link = linkEl?.Attribute("href")?.Value?.Trim() ?? linkEl?.Value?.Trim() ?? string.Empty;
                    var pubRaw = entry.Elements().FirstOrDefault(e => e.Name.LocalName is "published" or "updated")?.Value;
                    var pubDate = ParseFeedDate(pubRaw);
                    if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(link))
                    {
                        list.Add(new RssArticleItem
                        {
                            Title = title,
                            Url = link,
                            SourceId = source.Id,
                            SourceTitle = label,
                            PublishedAt = pubDate,
                            PublishedText = pubDate == DateTime.MinValue ? string.Empty : pubDate.ToLocalTime().ToString("dd.MM HH:mm")
                        });
                    }
                }
            }

            return (feedTitle, list);
        }
        catch
        {
            return (null, list);
        }
    }

    private static string CleanFeedText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var decoded = WebUtility.HtmlDecode(raw);
        var noTags = Regex.Replace(decoded, "<[^>]+>", " ");
        return Regex.Replace(noTags, @"\s+", " ").Trim();
    }

    private static DateTime ParseFeedDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DateTime.MinValue;
        return DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var dt)
            ? dt
            : DateTime.MinValue;
    }

    private static (string Icon, string Description) MapWeatherCode(int code) => code switch
    {
        0 => ("☀️", "Açık"),
        1 or 2 => ("⛅", "Az Bulutlu"),
        3 => ("☁️", "Bulutlu"),
        45 or 48 => ("🌫️", "Sisli"),
        51 or 53 or 55 or 61 or 63 or 65 or 80 or 81 or 82 => ("🌧️", "Yağmurlu"),
        71 or 73 or 75 or 85 or 86 => ("❄️", "Karlı"),
        95 or 96 or 99 => ("⛈️", "Fırtınalı"),
        _ => ("⛅", "Parçalı Bulutlu")
    };
}
