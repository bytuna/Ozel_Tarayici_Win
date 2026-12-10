using System.IO;
using System.Reflection;
using System.Text;

namespace OzelTarayici.Services;

public static class ErrorLogService
{
    private static readonly object Sync = new();
    private static readonly string LogsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OzelTarayici",
        "Logs");

    private const int RetentionDays = 14;
    private const long MaxFileBytes = 5 * 1024 * 1024;

    public static string GetAppVersionString()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver is null) return "v1.0.0";
        return $"v{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static string GetLogDirectory()
    {
        try { Directory.CreateDirectory(LogsDir); } catch { }
        return LogsDir;
    }

    public static string GetTodayLogFilePath()
    {
        return Path.Combine(GetLogDirectory(), $"ozel_tarayici_{DateTime.Now:yyyy-MM-dd}.log");
    }

    public static void CleanupOldLogs()
    {
        try
        {
            if (!Directory.Exists(LogsDir)) return;
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            foreach (var file in Directory.GetFiles(LogsDir, "*.log"))
            {
                try
                {
                    if (File.GetLastWriteTime(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    public static void LogInfo(string source, string message) => WriteEntry("INFO", source, message, null);
    public static void LogWarning(string source, string message) => WriteEntry("WARN", source, message, null);
    public static void LogError(string source, string message, Exception? ex = null) => WriteEntry("ERROR", source, message, ex);

    private static void WriteEntry(string level, string source, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append('[')
              .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
              .Append("] [")
              .Append(level)
              .Append("] [")
              .Append(source)
              .Append("] ")
              .AppendLine(message);

            if (ex is not null)
            {
                sb.AppendLine($"  {ex.GetType().FullName}: {ex.Message}");
                if (!string.IsNullOrWhiteSpace(ex.StackTrace))
                {
                    foreach (var line in ex.StackTrace.Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (!string.IsNullOrEmpty(trimmed))
                        {
                            sb.Append("    ").AppendLine(trimmed);
                        }
                    }
                }
                if (ex.InnerException is not null)
                {
                    sb.AppendLine($"  Inner: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}");
                }
            }

            var entry = sb.ToString();
            lock (Sync)
            {
                var path = GetTodayLogFilePath();
                if (File.Exists(path) && new FileInfo(path).Length > MaxFileBytes)
                {
                    var archive = Path.Combine(LogsDir, $"ozel_tarayici_{DateTime.Now:yyyy-MM-dd_HHmmss}.log");
                    try { File.Move(path, archive, overwrite: true); } catch { }
                }
                File.AppendAllText(path, entry, Encoding.UTF8);
            }
        }
        catch
        {
            // Loglama hatası uygulamayı etkilememeli
        }
    }

    public static int GetTodayErrorCount()
    {
        try
        {
            var path = GetTodayLogFilePath();
            if (!File.Exists(path)) return 0;

            int count = 0;
            lock (Sync)
            {
                foreach (var line in File.ReadLines(path, Encoding.UTF8))
                {
                    if (line.Contains("] [ERROR] ", StringComparison.Ordinal) ||
                        line.Contains("] [WARN] ", StringComparison.Ordinal))
                    {
                        count++;
                    }
                }
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    public static string ReadRecentLogs(int maxLines = 300)
    {
        try
        {
            if (!Directory.Exists(LogsDir))
            {
                return "Henüz kaydedilmiş bir hata veya olay logu bulunmuyor.";
            }

            var files = Directory.GetFiles(LogsDir, "*.log")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Take(3)
                .Reverse()
                .ToList();

            if (files.Count == 0)
            {
                return "Henüz kaydedilmiş bir hata veya olay logu bulunmuyor.";
            }

            var lines = new List<string>();
            lock (Sync)
            {
                foreach (var file in files)
                {
                    try
                    {
                        lines.Add($"=== {Path.GetFileName(file)} ===");
                        lines.AddRange(File.ReadAllLines(file, Encoding.UTF8));
                    }
                    catch { }
                }
            }

            if (lines.Count > maxLines)
            {
                lines = lines.Skip(lines.Count - maxLines).ToList();
            }

            return lines.Count == 0
                ? "Henüz kaydedilmiş bir hata veya olay logu bulunmuyor."
                : string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"Log dosyaları okunamadı: {ex.Message}";
        }
    }

    public static int ClearLogs()
    {
        int deleted = 0;
        try
        {
            if (!Directory.Exists(LogsDir)) return 0;
            lock (Sync)
            {
                foreach (var file in Directory.GetFiles(LogsDir, "*.log"))
                {
                    try
                    {
                        File.Delete(file);
                        deleted++;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return deleted;
    }
}
