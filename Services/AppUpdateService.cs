using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace OzelTarayici.Services;

public sealed record ReleaseUpdateInfo(
    Version LatestVersion,
    string TagName,
    string ReleaseNotes,
    string? ExeDownloadUrl,
    long ExeSizeBytes,
    string HtmlUrl);

public sealed record AppUpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    ReleaseUpdateInfo? UpdateInfo,
    string? ErrorMessage = null);

public static class AppUpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/bytuna/Ozel_Tarayici_Win/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/bytuna/Ozel_Tarayici_Win/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OzelTarayici-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<AppUpdateCheckResult> CheckForUpdateAsync(string currentVersionText, CancellationToken ct = default)
    {
        var cleanCurrent = currentVersionText.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(cleanCurrent, out var currentVersion))
        {
            currentVersion = new Version(1, 0, 0);
        }

        try
        {
            using var response = await Http.GetAsync(LatestReleaseApiUrl, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return await FallbackToCsprojCheckAsync(cleanCurrent, currentVersion, ct);
            }

            if (!response.IsSuccessStatusCode)
            {
                return await FallbackToCsprojCheckAsync(cleanCurrent, currentVersion, ct);
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            var cleanLatest = tagName.Trim().TrimStart('v', 'V');
            if (!Version.TryParse(cleanLatest, out var latestVersion))
            {
                return new AppUpdateCheckResult(false, cleanCurrent, null, "GitHub Release sürüm formatı okunamadı.");
            }

            var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var htmlEl)
                ? htmlEl.GetString() ?? ReleasesPageUrl
                : ReleasesPageUrl;

            string? exeUrl = null;
            long exeSize = 0;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    var dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() : null;
                    var sz = asset.TryGetProperty("size", out var szEl) && szEl.TryGetInt64(out var parsedSz) ? parsedSz : 0;

                    if (!string.IsNullOrWhiteSpace(dl))
                    {
                        exeUrl = dl;
                        exeSize = sz;
                        if (string.Equals(name, "OzelTarayici.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                    }
                }
            }

            var info = new ReleaseUpdateInfo(latestVersion, tagName, notes.Trim(), exeUrl, exeSize, htmlUrl);
            var isNewer = latestVersion > currentVersion;
            return new AppUpdateCheckResult(isNewer, cleanCurrent, info);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(false, cleanCurrent, null, ex.Message);
        }
    }

    private static async Task<AppUpdateCheckResult> FallbackToCsprojCheckAsync(
        string cleanCurrent,
        Version currentVersion,
        CancellationToken ct)
    {
        var csprojVer = await DashboardApiService.FetchLatestGitHubVersionAsync();
        if (!string.IsNullOrWhiteSpace(csprojVer) &&
            Version.TryParse(csprojVer.Trim().TrimStart('v', 'V'), out var latestVersion))
        {
            var info = new ReleaseUpdateInfo(
                latestVersion,
                $"v{latestVersion}",
                "Yeni sürüm GitHub üzerinde mevcut. İndirme paketi henüz Release olarak eklenmemiş olabilir.",
                null,
                0,
                ReleasesPageUrl);
            return new AppUpdateCheckResult(latestVersion > currentVersion, cleanCurrent, info);
        }

        return new AppUpdateCheckResult(false, cleanCurrent, null, "Güncelleme bilgisi alınamadı.");
    }

    public static async Task<string> DownloadUpdateAsync(
        string downloadUrl,
        IProgress<(long Downloaded, long Total)>? progress,
        CancellationToken ct = default)
    {
        var tempExe = Path.Combine(Path.GetTempPath(), $"OzelTarayici_update_{Guid.NewGuid():N}.exe");

        using var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        await using var sourceStream = await response.Content.ReadAsStreamAsync(ct);
        await using (var destStream = new FileStream(tempExe, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        {
            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            {
                await destStream.WriteAsync(buffer.AsMemory(0, read), ct);
                totalRead += read;
                progress?.Report((totalRead, totalBytes));
            }
        }

        var fileInfo = new FileInfo(tempExe);
        if (!fileInfo.Exists || fileInfo.Length < 1024 * 1024)
        {
            try { File.Delete(tempExe); } catch { }
            throw new InvalidOperationException("İndirilen güncelleme dosyası geçersiz veya eksik.");
        }

        return tempExe;
    }

    public static void LaunchSelfUpdateAndRestart(string downloadedExePath)
    {
        var targetExePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExePath) || !File.Exists(targetExePath))
        {
            throw new InvalidOperationException("Çalışan uygulama yolu bulunamadı.");
        }

        var scriptPath = Path.Combine(Path.GetTempPath(), $"ozel_tarayici_update_{Guid.NewGuid():N}.cmd");
        var script = new StringBuilder();
        script.AppendLine("@echo off");
        script.AppendLine("chcp 65001 >nul");
        script.AppendLine("set /a tries=0");
        script.AppendLine("timeout /t 2 /nobreak >nul");
        script.AppendLine(":retry");
        script.AppendLine($"copy /Y \"{downloadedExePath}\" \"{targetExePath}\" >nul 2>&1");
        script.AppendLine("if errorlevel 1 (");
        script.AppendLine("    set /a tries+=1");
        script.AppendLine("    if %tries% GEQ 20 goto fail");
        script.AppendLine("    timeout /t 1 /nobreak >nul");
        script.AppendLine("    goto retry");
        script.AppendLine(")");
        script.AppendLine($"del /Q \"{downloadedExePath}\" >nul 2>&1");
        script.AppendLine($"start \"\" \"{targetExePath}\"");
        script.AppendLine(":fail");
        script.AppendLine("del /Q \"%~f0\" >nul 2>&1");

        File.WriteAllText(scriptPath, script.ToString(), new UTF8Encoding(false));

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{scriptPath}\"",
            UseShellExecute = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }
}
