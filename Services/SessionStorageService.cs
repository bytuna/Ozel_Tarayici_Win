using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OzelTarayici.Models;

namespace OzelTarayici.Services;

public static class SessionStorageService
{
    private static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OzelTarayici");

    private static readonly string SessionFile = Path.Combine(DataDir, "browser_session.json");
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("OzelTarayici.DPAPI.v1.Entropy");
    private static readonly string CurrentIncognitoDir = Path.Combine(DataDir, $"Incognito_{Environment.ProcessId}_{Guid.NewGuid():N}"[..24]);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static AppSessionData Load()
    {
        try
        {
            if (File.Exists(SessionFile))
            {
                var raw = File.ReadAllText(SessionFile);
                var data = JsonSerializer.Deserialize<AppSessionData>(raw, JsonOptions);
                if (data is not null)
                {
                    if (data.Groups.Count == 0)
                    {
                        data.Groups.Add(new TabGroup { Id = "general", Name = "Genel", ColorHex = "#00B37E" });
                    }
                    data.CompatibleDomains ??= new List<string>();
                    data.SiteZoomLevels = data.SiteZoomLevels is not null
                        ? new Dictionary<string, double>(data.SiteZoomLevels, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    data.SiteNotes = data.SiteNotes is not null
                        ? new Dictionary<string, string>(data.SiteNotes, StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    data.FinanceSymbols ??= new List<string> { "USD/TRY", "EUR/TRY", "GAU/TRY", "BTC/USD", "XU100" };
                    data.RssFeeds ??= new List<RssFeedSource>();
                    data.ScratchpadText ??= string.Empty;
                    data.Scratchpads ??= new List<ScratchpadNoteEntry>();
                    data.ActiveScratchpadId ??= string.Empty;
                    if (data.DashboardColumns < 1 || data.DashboardColumns > 3) data.DashboardColumns = 2;
                    data.DashboardModules = EnsureAllDashboardModules(data.DashboardModules, data.ShowFinanceTicker, data.ShowRssFeed);
                    foreach (var pwd in data.SavedPasswords)
                    {
                        if (!string.IsNullOrEmpty(pwd.EncryptedPassword))
                        {
                            pwd.Password = UnprotectString(pwd.EncryptedPassword);
                        }
                    }
                    return data;
                }
            }
        }
        catch (Exception ex)
        {
            // Bozuk oturum dosyasında varsayılan oturumla devam et
            ErrorLogService.LogError("SessionStorage.Load", "Oturum dosyası yüklenemedi, varsayılan oturumla devam ediliyor", ex);
        }

        return new AppSessionData();
    }

    public static void Save(AppSessionData data)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            foreach (var pwd in data.SavedPasswords)
            {
                if (!string.IsNullOrEmpty(pwd.Password))
                {
                    pwd.EncryptedPassword = ProtectString(pwd.Password);
                }
            }
            var json = JsonSerializer.Serialize(data, JsonOptions);
            var tmpFile = SessionFile + ".tmp";
            File.WriteAllText(tmpFile, json);
            File.Move(tmpFile, SessionFile, overwrite: true);
        }
        catch (Exception ex)
        {
            // Disk yazma hatalarında uygulamayı kilitleme
            ErrorLogService.LogError("SessionStorage.Save", "Oturum dosyası diske yazılamadı", ex);
        }
    }

    public static string ProtectString(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return string.Empty;
        var bytes = Encoding.UTF8.GetBytes(plain);
        var protectedBytes = ProtectedData.Protect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public static string UnprotectString(string cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return string.Empty;
        try
        {
            var bytes = Convert.FromBase64String(cipher);
            try
            {
                var unprotected = ProtectedData.Unprotect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(unprotected);
            }
            catch (CryptographicException)
            {
                // Eski sürüm (entropy=null) verisini geriye dönük uyumlulukla çöz
                var legacyUnprotected = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(legacyUnprotected);
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string GetUserDataFolder(bool isIncognito)
    {
        var folderName = isIncognito
            ? CurrentIncognitoDir
            : Path.Combine(DataDir, "WebView2Profile");

        Directory.CreateDirectory(folderName);
        return folderName;
    }

    public static void CleanupIncognitoFolder()
    {
        try
        {
            if (!Directory.Exists(DataDir)) return;

            var incDir = Path.Combine(DataDir, "Incognito");
            if (Directory.Exists(incDir)) Directory.Delete(incDir, true);

            var incSessionDir = Path.Combine(DataDir, "IncognitoSession");
            if (Directory.Exists(incSessionDir)) Directory.Delete(incSessionDir, true);

            foreach (var dir in Directory.GetDirectories(DataDir, "Incognito_*"))
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        catch
        {
            // Dosya kilitliyse bir sonraki açılışta temizlenir
        }
    }

    public static string GetDownloadsFolder()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloads = Path.Combine(userProfile, "Downloads");
        return Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    public static List<DashboardModuleConfig> EnsureAllDashboardModules(
        List<DashboardModuleConfig>? existing,
        bool showFinanceTicker,
        bool showRssFeed)
    {
        var defaults = AppSessionData.CreateDefaultDashboardModules();
        if (existing is null || existing.Count == 0)
        {
            foreach (var d in defaults)
            {
                if (d.Id == "finance") d.IsVisible = showFinanceTicker;
                if (d.Id == "rss") d.IsVisible = showRssFeed;
            }
            return defaults;
        }

        var list = new List<DashboardModuleConfig>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in existing)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || !seen.Add(item.Id)) continue;
            if (defaults.Any(d => string.Equals(d.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(item);
            }
        }
        foreach (var def in defaults)
        {
            if (seen.Add(def.Id))
            {
                if (def.Id == "finance") def.IsVisible = showFinanceTicker;
                if (def.Id == "rss") def.IsVisible = showRssFeed;
                list.Add(def);
            }
        }
        return list;
    }
}
