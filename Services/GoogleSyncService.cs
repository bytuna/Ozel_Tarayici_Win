using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OzelTarayici.Models;

namespace OzelTarayici.Services;

public sealed class GoogleAuthResult
{
    public string Email { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string AccessToken { get; init; } = string.Empty;
    public string RefreshToken { get; init; } = string.Empty;
}

public sealed class GoogleSyncPayload
{
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<TabGroup> Groups { get; set; } = new();
    public List<BookmarkItem> Bookmarks { get; set; } = new();
    public List<ReminderItem> Reminders { get; set; } = new();
    public List<StickyNoteItem> StickyNotes { get; set; } = new();
    public List<SidebarAppItem> SidebarApps { get; set; } = new();
    public List<string> CompatibleDomains { get; set; } = new();
    public LocationConfig Location { get; set; } = new();
    public bool IsDarkTheme { get; set; } = true;
    public bool IsAdBlockEnabled { get; set; } = true;
    public bool IsCookieBannerBlockerEnabled { get; set; } = true;
    public bool BlockAllCookies { get; set; }
    public bool IsAntiFingerprintEnabled { get; set; } = true;
    public string DashboardBgMode { get; set; } = "default";
    public string DashboardBgColor { get; set; } = "#0F766E";
    public string AccentColorHex { get; set; } = string.Empty;
    public Dictionary<string, double> SiteZoomLevels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SiteNotes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ShowFinanceTicker { get; set; } = true;
    public List<string> FinanceSymbols { get; set; } = new();
    public bool ShowRssFeed { get; set; } = true;
    public List<RssFeedSource> RssFeeds { get; set; } = new();
    public int DashboardColumns { get; set; } = 2;
    public List<DashboardModuleConfig> DashboardModules { get; set; } = new();
    public bool RememberTabs { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; }
    public bool AutoSleepInactiveTabs { get; set; } = false;
    public bool RunOnWindowsStartup { get; set; }
    public bool IsSidebarPinned { get; set; } = true;
}

public static class GoogleSyncService
{
    private const string SyncFileName = "ozel_tarayici_sync.json";
    private const string Scope = "openid email profile https://www.googleapis.com/auth/drive.appdata";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static async Task<GoogleAuthResult> SignInWithGoogleAsync(string clientId, string? clientSecret, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Google OAuth Client ID boş olamaz.");

        var port = GetFreeLoopbackPort();
        var redirectUri = $"http://127.0.0.1:{port}/";
        var codeVerifier = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        var expectedState = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

        var authUrl =
            "https://accounts.google.com/o/oauth2/v2/auth" +
            $"?client_id={Uri.EscapeDataString(clientId.Trim())}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            "&response_type=code" +
            $"&scope={Uri.EscapeDataString(Scope)}" +
            $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
            "&code_challenge_method=S256" +
            $"&state={Uri.EscapeDataString(expectedState)}" +
            "&access_type=offline&prompt=consent";

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri);
        listener.Start();

        Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

        HttpListenerContext context;
        try
        {
            context = await listener.GetContextAsync().WaitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("Google girişi zaman aşımına uğradı veya iptal edildi.");
        }

        var query = context.Request.QueryString;
        var error = query["error"];
        var state = query["state"];
        var code = query["code"];

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code) || state != expectedState)
        {
            await WriteHtmlResponseAsync(context.Response, "Giriş Başarısız", "Google oturumu doğrulanamadı. Pencereyi kapatıp tekrar deneyebilirsiniz.");
            throw new InvalidOperationException($"Google girişi başarısız: {error ?? "state/code geçersiz"}");
        }

        await WriteHtmlResponseAsync(context.Response, "Giriş Başarılı", "✅ Özel Tarayıcı Google hesabınızla bağlandı! Bu pencereyi kapatıp tarayıcıya dönebilirsiniz.");

        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId.Trim(),
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier
        };
        if (!string.IsNullOrWhiteSpace(clientSecret))
        {
            form["client_secret"] = clientSecret.Trim();
        }

        using var tokenResp = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        var tokenBody = await tokenResp.Content.ReadAsStringAsync(ct);
        if (!tokenResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Token alınamadı ({(int)tokenResp.StatusCode}): {tokenBody}");
        }

        using var tokenDoc = JsonDocument.Parse(tokenBody);
        var root = tokenDoc.RootElement;
        var accessToken = root.GetProperty("access_token").GetString() ?? string.Empty;
        var refreshToken = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? string.Empty : string.Empty;

        var (email, name) = await FetchUserInfoAsync(accessToken, ct);
        return new GoogleAuthResult
        {
            Email = email,
            Name = name,
            AccessToken = accessToken,
            RefreshToken = refreshToken
        };
    }

    public static async Task<string> RefreshAccessTokenAsync(string clientId, string? clientSecret, string refreshToken, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId.Trim(),
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        };
        if (!string.IsNullOrWhiteSpace(clientSecret))
        {
            form["client_secret"] = clientSecret.Trim();
        }

        using var resp = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Oturum yenilenemedi ({(int)resp.StatusCode}): {body}");
        }

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("access_token").GetString() ?? string.Empty;
    }

    public static async Task<(GoogleSyncPayload? Payload, string? FileId)> DownloadSyncAsync(string accessToken, CancellationToken ct = default)
    {
        var fileId = await FindSyncFileIdAsync(accessToken, ct);
        if (string.IsNullOrEmpty(fileId)) return (null, null);

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/drive/v3/files/{fileId}?alt=media");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Bulut verisi indirilemedi ({(int)resp.StatusCode}): {err}");
        }

        var json = await resp.Content.ReadAsStringAsync(ct);
        var payload = JsonSerializer.Deserialize<GoogleSyncPayload>(json, JsonOptions);
        return (payload, fileId);
    }

    public static async Task<string> UploadSyncAsync(string accessToken, GoogleSyncPayload payload, string? existingFileId, CancellationToken ct = default)
    {
        var payloadJson = JsonSerializer.Serialize(payload, JsonOptions);

        if (!string.IsNullOrEmpty(existingFileId))
        {
            using var req = new HttpRequestMessage(HttpMethod.Patch, $"https://www.googleapis.com/upload/drive/v3/files/{existingFileId}?uploadType=media");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"Bulut verisi güncellenemedi ({(int)resp.StatusCode}): {err}");
            }
            return existingFileId;
        }
        else
        {
            var boundary = "ozel_sync_" + Guid.NewGuid().ToString("N");
            var metaJson = JsonSerializer.Serialize(new
            {
                name = SyncFileName,
                parents = new[] { "appDataFolder" }
            });

            var sb = new StringBuilder();
            sb.Append($"--{boundary}\r\n");
            sb.Append("Content-Type: application/json; charset=UTF-8\r\n\r\n");
            sb.Append(metaJson).Append("\r\n");
            sb.Append($"--{boundary}\r\n");
            sb.Append("Content-Type: application/json; charset=UTF-8\r\n\r\n");
            sb.Append(payloadJson).Append("\r\n");
            sb.Append($"--{boundary}--\r\n");

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Content = new StringContent(sb.ToString(), Encoding.UTF8);
            req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/related; boundary={boundary}");

            using var resp = await Http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Bulut verisi oluşturulamadı ({(int)resp.StatusCode}): {body}");
            }

            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
        }
    }

    private static async Task<string?> FindSyncFileIdAsync(string accessToken, CancellationToken ct)
    {
        var url = $"https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&q={Uri.EscapeDataString($"name='{SyncFileName}'")}&fields=files(id,modifiedTime)&pageSize=1";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Drive listesi alınamadı ({(int)resp.StatusCode}): {err}");
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("files", out var files) && files.GetArrayLength() > 0)
        {
            return files[0].GetProperty("id").GetString();
        }
        return null;
    }

    private static async Task<(string Email, string Name)> FetchUserInfoAsync(string accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return (string.Empty, string.Empty);

        var body = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var email = doc.RootElement.TryGetProperty("email", out var em) ? em.GetString() ?? string.Empty : string.Empty;
        var name = doc.RootElement.TryGetProperty("name", out var nm) ? nm.GetString() ?? string.Empty : string.Empty;
        return (email, name);
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task WriteHtmlResponseAsync(HttpListenerResponse response, string title, string message)
    {
        var html = $$"""
            <!DOCTYPE html>
            <html lang="tr">
            <head><meta charset="utf-8"><title>{{WebUtility.HtmlEncode(title)}}</title></head>
            <body style="font-family:Segoe UI,sans-serif;background:#18181b;color:#f4f4f5;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;">
              <div style="background:#27272a;border:1px solid #00b37e;border-radius:12px;padding:28px 36px;max-width:440px;text-align:center;">
                <h2 style="color:#00ffaa;margin-top:0;">{{WebUtility.HtmlEncode(title)}}</h2>
                <p style="line-height:1.6;">{{WebUtility.HtmlEncode(message)}}</p>
              </div>
            </body>
            </html>
            """;
        var buffer = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = buffer.Length;
        await response.OutputStream.WriteAsync(buffer);
        response.Close();
    }
}
