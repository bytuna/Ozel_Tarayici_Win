using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace OzelTarayici.Services;

public enum TerminalShellKind
{
    PowerShell,
    PowerShell7,
    Cmd,
    GitBash,
    Wsl
}

public sealed record TerminalShellProfile(
    TerminalShellKind Kind,
    string Id,
    string DisplayName,
    string ShortTag,
    string ExecutablePath,
    string Arguments);

public sealed class TerminalTabSession : IDisposable
{
    public Guid Id { get; } = Guid.NewGuid();
    public TerminalShellProfile Profile { get; }
    public string TabTitle { get; set; }
    public string WorkingDirectory { get; set; }
    public FlowDocument Document { get; }
    public List<string> CommandHistory { get; } = [];
    public int HistoryCursor { get; set; } = -1;
    public bool IsRunning { get; internal set; }

    internal Process? Process { get; set; }
    internal CancellationTokenSource? ReadCts { get; set; }
    internal Paragraph? CurrentParagraph { get; set; }
    internal AnsiTextStyle ActiveStyle { get; set; } = AnsiTextStyle.Default;
    internal StringBuilder LineAnsiCarry { get; } = new();
    internal string LastCmdLineBuffer { get; set; } = string.Empty;

    public TerminalTabSession(TerminalShellProfile profile, string workingDirectory)
    {
        Profile = profile;
        TabTitle = profile.DisplayName;
        WorkingDirectory = Directory.Exists(workingDirectory)
            ? workingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Document = new FlowDocument
        {
            PagePadding = new Thickness(10, 8, 10, 8),
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            FontSize = 13,
            Foreground = IntegratedTerminalService.DefaultForegroundBrush,
            Background = Brushes.Transparent
        };
    }

    public void Dispose()
    {
        try { ReadCts?.Cancel(); } catch { }
        try { ReadCts?.Dispose(); } catch { }
        ReadCts = null;

        if (Process is not null)
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
            catch { }
            try { Process.Dispose(); } catch { }
            Process = null;
        }
        IsRunning = false;
    }
}

internal struct AnsiTextStyle
{
    public static readonly AnsiTextStyle Default = new()
    {
        Foreground = null,
        Background = null,
        IsBold = false,
        IsItalic = false,
        IsUnderline = false
    };

    public Color? Foreground;
    public Color? Background;
    public bool IsBold;
    public bool IsItalic;
    public bool IsUnderline;
}

public static class IntegratedTerminalService
{
    private const int MaxDocumentBlocks = 1200;

    public static readonly Brush DefaultForegroundBrush = CreateFrozenBrush(Color.FromRgb(226, 232, 240));
    public static readonly Brush PromptPrefixBrush = CreateFrozenBrush(Color.FromRgb(56, 189, 248));
    public static readonly Brush PromptCommandBrush = CreateFrozenBrush(Color.FromRgb(248, 250, 252));
    public static readonly Brush StdErrBrush = CreateFrozenBrush(Color.FromRgb(248, 113, 113));
    public static readonly Brush SystemInfoBrush = CreateFrozenBrush(Color.FromRgb(148, 163, 184));
    public static readonly Brush SuccessInfoBrush = CreateFrozenBrush(Color.FromRgb(52, 211, 153));

    private static readonly Regex CwdMarkerRegex = new(@"\[\[CWD:([^\]]+)\]\]", RegexOptions.Compiled);
    private static readonly Regex CmdPromptRegex = new(@"^([A-Za-z]:\\[^<>:""/|?*\r\n]*)>\s*$", RegexOptions.Compiled);

    private static readonly Color[] StandardPalette =
    [
        Color.FromRgb(30, 41, 59),    // 0 Black
        Color.FromRgb(239, 68, 68),   // 1 Red
        Color.FromRgb(34, 197, 94),   // 2 Green
        Color.FromRgb(234, 179, 8),   // 3 Yellow
        Color.FromRgb(59, 130, 246),  // 4 Blue
        Color.FromRgb(168, 85, 247),  // 5 Magenta
        Color.FromRgb(6, 182, 212),   // 6 Cyan
        Color.FromRgb(226, 232, 240)  // 7 White
    ];

    private static readonly Color[] BrightPalette =
    [
        Color.FromRgb(100, 116, 139), // 8 Bright Black
        Color.FromRgb(248, 113, 113), // 9 Bright Red
        Color.FromRgb(74, 222, 128),  // 10 Bright Green
        Color.FromRgb(250, 204, 21),  // 11 Bright Yellow
        Color.FromRgb(96, 165, 250),  // 12 Bright Blue
        Color.FromRgb(192, 132, 252), // 13 Bright Magenta
        Color.FromRgb(34, 211, 238),  // 14 Bright Cyan
        Color.FromRgb(255, 255, 255)  // 15 Bright White
    ];

    private static Brush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    public static List<TerminalShellProfile> DiscoverAvailableShells()
    {
        var profiles = new List<TerminalShellProfile>
        {
            new(
                TerminalShellKind.PowerShell,
                "powershell",
                "PowerShell",
                "PS",
                ResolveExecutable("powershell.exe") ?? "powershell.exe",
                "-NoLogo -NoExit -Command -")
        };

        var pwshPath = ResolveExecutable("pwsh.exe")
                       ?? FirstExistingPath(
                           Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"),
                           Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "PowerShell", "7", "pwsh.exe"));
        if (!string.IsNullOrEmpty(pwshPath))
        {
            profiles.Add(new(
                TerminalShellKind.PowerShell7,
                "pwsh",
                "PowerShell 7",
                "PS7",
                pwshPath,
                "-NoLogo -NoExit -Command -"));
        }

        profiles.Add(new(
            TerminalShellKind.Cmd,
            "cmd",
            "Komut İstemi (CMD)",
            "CMD",
            ResolveExecutable("cmd.exe") ?? "cmd.exe",
            "/K \"chcp 65001>nul\""));

        var gitBashPath = FirstExistingPath(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Git", "bin", "bash.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "bin", "bash.exe"));
        if (!string.IsNullOrEmpty(gitBashPath))
        {
            profiles.Add(new(
                TerminalShellKind.GitBash,
                "gitbash",
                "Git Bash",
                "BASH",
                gitBashPath,
                "--noprofile --norc"));
        }

        var wslPath = FirstExistingPath(
            Path.Combine(Environment.SystemDirectory, "wsl.exe"),
            ResolveExecutable("wsl.exe") ?? string.Empty);
        if (!string.IsNullOrEmpty(wslPath))
        {
            profiles.Add(new(
                TerminalShellKind.Wsl,
                "wsl",
                "WSL (Linux)",
                "WSL",
                wslPath,
                string.Empty));
        }

        return profiles;
    }

    public static void StartSession(
        TerminalTabSession session,
        Action<TerminalTabSession> onWorkingDirChanged,
        Action<TerminalTabSession> onOutputAppended,
        Action<TerminalTabSession, int?> onProcessExited)
    {
        StopSessionProcess(session);

        session.ActiveStyle = AnsiTextStyle.Default;
        session.LineAnsiCarry.Clear();
        session.LastCmdLineBuffer = string.Empty;

        var startDir = Directory.Exists(session.WorkingDirectory)
            ? session.WorkingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        session.WorkingDirectory = startDir;

        var psi = new ProcessStartInfo
        {
            FileName = session.Profile.ExecutablePath,
            Arguments = session.Profile.Arguments,
            WorkingDirectory = startDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            if (!process.Start())
            {
                AppendStyledLine(session, $"[{session.Profile.DisplayName}] başlatılamadı.", StdErrBrush);
                onOutputAppended(session);
                return;
            }

            session.Process = process;
            session.IsRunning = true;
            session.ReadCts = new CancellationTokenSource();

            AppendStyledLine(session, $"🚀 {session.Profile.DisplayName} oturumu başlatıldı ({startDir})", SystemInfoBrush);
            onOutputAppended(session);

            if (session.Profile.Kind is TerminalShellKind.PowerShell or TerminalShellKind.PowerShell7)
            {
                try
                {
                    process.StandardInput.WriteLine(
                        "[Console]::InputEncoding = [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false); " +
                        "$OutputEncoding = [System.Text.UTF8Encoding]::new($false)");
                    process.StandardInput.Flush();
                }
                catch { }
            }

            var cts = session.ReadCts;
            _ = PumpStreamAsync(session, process.StandardOutput, isError: false, cts.Token, onWorkingDirChanged, onOutputAppended);
            _ = PumpStreamAsync(session, process.StandardError, isError: true, cts.Token, onWorkingDirChanged, onOutputAppended);

            process.Exited += (_, _) =>
            {
                int? code = null;
                try { code = process.ExitCode; } catch { }
                session.IsRunning = false;
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    AppendStyledLine(session, $"\n[Oturum sonlandı (Kod: {code?.ToString() ?? "?"}) — Yeniden başlatmak için 🔄'a basın]", SystemInfoBrush);
                    onOutputAppended(session);
                    onProcessExited(session, code);
                });
            };
        }
        catch (Exception ex)
        {
            session.IsRunning = false;
            AppendStyledLine(session, $"Terminal başlatma hatası: {ex.Message}", StdErrBrush);
            onOutputAppended(session);
        }
    }

    public static void SendCommand(TerminalTabSession session, string rawCommand, Action<TerminalTabSession> onOutputAppended)
    {
        if (session.Process is null || !session.IsRunning)
        {
            AppendStyledLine(session, "Oturum aktif değil. Yeniden başlatmak için 🔄 butonuna basın.", StdErrBrush);
            onOutputAppended(session);
            return;
        }

        var trimmed = rawCommand.Trim();
        if (trimmed.Equals("cls", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            ClearDocument(session);
            RecordCommandHistory(session, trimmed);
            onOutputAppended(session);
            return;
        }

        if (!string.IsNullOrEmpty(rawCommand))
        {
            RecordCommandHistory(session, rawCommand);
        }

        // Kullanıcı komutunu okunaklı prompt başlığıyla çıktıya yaz
        EnsureFreshParagraph(session);
        var p = session.CurrentParagraph!;
        if (session.Profile.Kind != TerminalShellKind.Cmd)
        {
            p.Inlines.Add(new Run($"{session.Profile.ShortTag} {session.WorkingDirectory}> ")
            {
                Foreground = PromptPrefixBrush,
                FontWeight = FontWeights.SemiBold
            });
        }
        else if (!p.Inlines.Any())
        {
            p.Inlines.Add(new Run($"{session.WorkingDirectory}> ")
            {
                Foreground = PromptPrefixBrush,
                FontWeight = FontWeights.SemiBold
            });
        }

        p.Inlines.Add(new Run(rawCommand)
        {
            Foreground = PromptCommandBrush,
            FontWeight = FontWeights.SemiBold
        });
        StartNewParagraph(session);
        onOutputAppended(session);

        var commandToWrite = BuildCommandWithCwdTracking(session.Profile.Kind, rawCommand);
        try
        {
            session.Process.StandardInput.WriteLine(commandToWrite);
            session.Process.StandardInput.Flush();
        }
        catch (Exception ex)
        {
            AppendStyledLine(session, $"Komut gönderilemedi: {ex.Message}", StdErrBrush);
            onOutputAppended(session);
        }
    }

    public static void ChangeWorkingDirectory(TerminalTabSession session, string directoryPath, Action<TerminalTabSession> onOutputAppended)
    {
        if (!Directory.Exists(directoryPath)) return;
        session.WorkingDirectory = directoryPath;

        var escaped = directoryPath.Replace("'", "''");
        var cmd = session.Profile.Kind switch
        {
            TerminalShellKind.PowerShell or TerminalShellKind.PowerShell7 => $"Set-Location -LiteralPath '{escaped}'",
            TerminalShellKind.Cmd => $"cd /d \"{directoryPath}\"",
            TerminalShellKind.GitBash => $"cd '{ConvertToGitBashPath(directoryPath).Replace("'", "'\\''")}'",
            TerminalShellKind.Wsl => $"cd \"$(wslpath -u '{directoryPath.Replace("'", "'\\''")}')\" 2>/dev/null || true",
            _ => string.Empty
        };

        if (!string.IsNullOrEmpty(cmd) && session.IsRunning)
        {
            SendCommand(session, cmd, onOutputAppended);
        }
    }

    public static int StopRunningChildProcesses(TerminalTabSession session, Action<TerminalTabSession> onOutputAppended)
    {
        if (session.Process is null || !session.IsRunning) return 0;

        int parentPid;
        try
        {
            if (session.Process.HasExited) return 0;
            parentPid = session.Process.Id;
        }
        catch
        {
            return 0;
        }

        var killedCount = KillDescendantProcesses(parentPid);
        AppendStyledLine(
            session,
            killedCount > 0 ? $"^C ({killedCount} alt işlem durduruldu)" : "^C",
            StdErrBrush);
        onOutputAppended(session);
        return killedCount;
    }

    public static void OpenExternalTerminal(TerminalShellProfile profile, string workingDir)
    {
        var dir = Directory.Exists(workingDir)
            ? workingDir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var wtPath = ResolveExecutable("wt.exe");
        if (!string.IsNullOrEmpty(wtPath))
        {
            var wtArgs = profile.Kind switch
            {
                TerminalShellKind.Cmd => $"-d \"{dir}\" cmd",
                TerminalShellKind.PowerShell7 => $"-d \"{dir}\" pwsh -NoExit",
                TerminalShellKind.GitBash => $"-d \"{dir}\" \"{profile.ExecutablePath}\" --login -i",
                TerminalShellKind.Wsl => "wsl",
                _ => $"-d \"{dir}\" powershell -NoExit"
            };
            Process.Start(new ProcessStartInfo(wtPath, wtArgs) { UseShellExecute = true });
            return;
        }

        var (exe, args) = profile.Kind switch
        {
            TerminalShellKind.Cmd => ("cmd.exe", $"/K cd /d \"{dir}\""),
            TerminalShellKind.PowerShell7 => (profile.ExecutablePath, "-NoExit"),
            TerminalShellKind.GitBash => (profile.ExecutablePath, "--login -i"),
            TerminalShellKind.Wsl => (profile.ExecutablePath, string.Empty),
            _ => ("powershell.exe", "-NoExit")
        };

        Process.Start(new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = dir,
            UseShellExecute = true
        });
    }

    public static void ClearDocument(TerminalTabSession session)
    {
        session.Document.Blocks.Clear();
        session.CurrentParagraph = null;
        session.ActiveStyle = AnsiTextStyle.Default;
        session.LineAnsiCarry.Clear();
    }

    public static void StopSessionProcess(TerminalTabSession session)
    {
        try { session.ReadCts?.Cancel(); } catch { }
        try { session.ReadCts?.Dispose(); } catch { }
        session.ReadCts = null;

        if (session.Process is not null)
        {
            try
            {
                if (!session.Process.HasExited)
                    session.Process.Kill(entireProcessTree: true);
            }
            catch { }
            try { session.Process.Dispose(); } catch { }
            session.Process = null;
        }
        session.IsRunning = false;
    }

    private static string BuildCommandWithCwdTracking(TerminalShellKind kind, string rawCommand)
    {
        var trimmed = rawCommand.Trim();
        if (string.IsNullOrEmpty(trimmed)) return rawCommand;

        if (kind is TerminalShellKind.PowerShell or TerminalShellKind.PowerShell7)
        {
            trimmed = FixAccidentalLeadingSlashOnWindowsCd(trimmed, isPowerShellOrCmd: true);
            if (trimmed.StartsWith("cd ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("cd..", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("cd\\", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("sl ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Set-Location", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("pushd ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("popd", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(trimmed, @"^[A-Za-z]:\\?$"))
            {
                return $"{trimmed}; Write-Output \"[[CWD:$($PWD.Path)]]\"";
            }
            return trimmed;
        }

        if (kind == TerminalShellKind.Cmd)
        {
            return FixAccidentalLeadingSlashOnWindowsCd(trimmed, isPowerShellOrCmd: true);
        }

        if (kind == TerminalShellKind.GitBash)
        {
            if (trimmed.StartsWith("cd ", StringComparison.Ordinal) ||
                trimmed.Equals("cd", StringComparison.Ordinal))
            {
                var rewritten = RewriteUnixCdForWindowsPath(trimmed, toWsl: false);
                return $"{rewritten} && printf '[[CWD:%s]]\\n' \"$PWD\"";
            }
        }
        else if (kind == TerminalShellKind.Wsl)
        {
            if (trimmed.StartsWith("cd ", StringComparison.Ordinal) ||
                trimmed.Equals("cd", StringComparison.Ordinal))
            {
                var rewritten = RewriteUnixCdForWindowsPath(trimmed, toWsl: true);
                return $"{rewritten} && printf '[[CWD:%s]]\\n' \"$(wslpath -w \"$PWD\" 2>/dev/null || printf '%s' \"$PWD\")\"";
            }
        }

        return rawCommand;
    }

    private static string FixAccidentalLeadingSlashOnWindowsCd(string trimmed, bool isPowerShellOrCmd)
    {
        if (!isPowerShellOrCmd) return trimmed;
        var match = Regex.Match(trimmed, @"^(cd|sl|Set-Location)\s+[\\/]+([A-Za-z]:.*)$", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return $"{match.Groups[1].Value} \"{match.Groups[2].Value.Trim('"', '\'')}\"";
        }
        return trimmed;
    }

    private static string RewriteUnixCdForWindowsPath(string trimmed, bool toWsl)
    {
        if (trimmed.Equals("cd", StringComparison.Ordinal)) return trimmed;
        if (trimmed.Contains("&&", StringComparison.Ordinal) ||
            trimmed.Contains("||", StringComparison.Ordinal) ||
            trimmed.Contains(';') ||
            trimmed.Contains('|'))
        {
            return trimmed;
        }

        var arg = trimmed[3..].Trim();
        var unquoted = arg.Trim('"', '\'');
        var cleanWinMatch = Regex.Match(unquoted, @"^[\\/]*([A-Za-z]:(?:[\\/].*)?)$");
        if (!cleanWinMatch.Success) return trimmed;

        var winPath = cleanWinMatch.Groups[1].Value;
        if (toWsl)
        {
            var normalized = winPath.Replace('/', '\\');
            return $"cd \"$(wslpath -u '{normalized.Replace("'", "'\\''")}')\"";
        }

        var bashPath = ConvertToGitBashPath(winPath);
        return $"cd '{bashPath.Replace("'", "'\\''")}'";
    }

    private static string ConvertToGitBashPath(string rawPath)
    {
        var p = rawPath.Trim().Trim('"', '\'');
        if (p.Length >= 3 && (p[0] == '\\' || p[0] == '/') && char.IsLetter(p[1]) && p[2] == ':')
        {
            p = p[1..];
        }
        p = p.Replace('\\', '/');
        if (p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':')
        {
            var drive = char.ToLowerInvariant(p[0]);
            var rest = p[2..].TrimStart('/');
            return string.IsNullOrEmpty(rest) ? $"/{drive}/" : $"/{drive}/{rest.TrimEnd('/')}";
        }
        return p;
    }

    private static void RecordCommandHistory(TerminalTabSession session, string cmd)
    {
        if (session.CommandHistory.Count == 0 ||
            !string.Equals(session.CommandHistory[^1], cmd, StringComparison.Ordinal))
        {
            session.CommandHistory.Add(cmd);
            if (session.CommandHistory.Count > 200)
                session.CommandHistory.RemoveAt(0);
        }
        session.HistoryCursor = session.CommandHistory.Count;
    }

    private static async Task PumpStreamAsync(
        TerminalTabSession session,
        StreamReader reader,
        bool isError,
        CancellationToken ct,
        Action<TerminalTabSession> onWorkingDirChanged,
        Action<TerminalTabSession> onOutputAppended)
    {
        var buffer = new char[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int count = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (count <= 0) break;

                var chunk = new string(buffer, 0, count);
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher is null || ct.IsCancellationRequested) break;

                await dispatcher.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    ProcessIncomingChunk(session, chunk, isError, onWorkingDirChanged);
                    onOutputAppended(session);
                });
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private static void ProcessIncomingChunk(
        TerminalTabSession session,
        string chunk,
        bool isError,
        Action<TerminalTabSession> onWorkingDirChanged)
    {
        // CWD izleme belirteçlerini ayıkla ve kullanıcıya göstermeden uygula
        if (chunk.Contains("[[CWD:", StringComparison.Ordinal))
        {
            chunk = CwdMarkerRegex.Replace(chunk, match =>
            {
                var dir = match.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(dir))
                {
                    session.WorkingDirectory = NormalizeShellDirectory(session.Profile.Kind, dir);
                    onWorkingDirChanged(session);
                }
                return string.Empty;
            });
            chunk = chunk.TrimStart('\r', '\n');
            if (string.IsNullOrEmpty(chunk)) return;
        }

        // Bir önceki parçadan kalan yarım ANSI dizisi varsa başa ekle
        var data = session.LineAnsiCarry.Length > 0
            ? session.LineAnsiCarry.ToString() + chunk
            : chunk;
        session.LineAnsiCarry.Clear();

        var textSegment = new StringBuilder();
        var i = 0;

        while (i < data.Length)
        {
            char ch = data[i];

            if (ch == '\x1b')
            {
                FlushTextSegment(session, textSegment, isError, onWorkingDirChanged);

                if (i + 1 >= data.Length)
                {
                    session.LineAnsiCarry.Append(data, i, data.Length - i);
                    break;
                }

                char next = data[i + 1];
                if (next == '[')
                {
                    // CSI dizisi: ESC [ <params> <finalByte: 0x40..0x7E>
                    int j = i + 2;
                    while (j < data.Length && !(data[j] >= '@' && data[j] <= '~'))
                        j++;

                    if (j >= data.Length)
                    {
                        session.LineAnsiCarry.Append(data, i, data.Length - i);
                        break;
                    }

                    char finalByte = data[j];
                    string paramsStr = data.Substring(i + 2, j - (i + 2));

                    if (finalByte == 'm')
                    {
                        var style = session.ActiveStyle;
                        ApplySgrSequence(ref style, paramsStr);
                        session.ActiveStyle = style;
                    }
                    else if (finalByte == 'J' && (paramsStr == "2" || paramsStr == "3"))
                    {
                        ClearDocument(session);
                    }
                    else if (finalByte == 'K' && session.CurrentParagraph is not null && session.CurrentParagraph.Inlines.Count == 0)
                    {
                        // Satır temizleme (boş satırda no-op)
                    }

                    i = j + 1;
                    continue;
                }
                else if (next == ']')
                {
                    // OSC dizisi: ESC ] ... BEL veya ESC \
                    int j = i + 2;
                    int endPos = -1;
                    int skipLen = 0;
                    while (j < data.Length)
                    {
                        if (data[j] == '\x07')
                        {
                            endPos = j;
                            skipLen = 1;
                            break;
                        }
                        if (data[j] == '\x1b' && j + 1 < data.Length && data[j + 1] == '\\')
                        {
                            endPos = j;
                            skipLen = 2;
                            break;
                        }
                        j++;
                    }

                    if (endPos < 0)
                    {
                        session.LineAnsiCarry.Append(data, i, data.Length - i);
                        break;
                    }

                    i = endPos + skipLen;
                    continue;
                }
                else
                {
                    // 2 karakterli diğer escape dizileri
                    i += 2;
                    continue;
                }
            }
            else if (ch == '\r')
            {
                FlushTextSegment(session, textSegment, isError, onWorkingDirChanged);
                if (i + 1 < data.Length && data[i + 1] == '\n')
                {
                    CommitNewLine(session, isError, onWorkingDirChanged);
                    i += 2;
                }
                else
                {
                    // Yalnızca \r: ilerleme çubuğu vb. için geçerli satırı sıfırla
                    if (session.CurrentParagraph is not null)
                    {
                        session.CurrentParagraph.Inlines.Clear();
                        session.LastCmdLineBuffer = string.Empty;
                    }
                    i++;
                }
                continue;
            }
            else if (ch == '\n')
            {
                FlushTextSegment(session, textSegment, isError, onWorkingDirChanged);
                CommitNewLine(session, isError, onWorkingDirChanged);
                i++;
                continue;
            }
            else if (ch == '\b')
            {
                if (textSegment.Length > 0)
                {
                    textSegment.Length--;
                }
                else if (session.CurrentParagraph?.Inlines.LastInline is Run lastRun && lastRun.Text.Length > 0)
                {
                    lastRun.Text = lastRun.Text[..^1];
                    if (lastRun.Text.Length == 0)
                        session.CurrentParagraph.Inlines.Remove(lastRun);
                }
                i++;
                continue;
            }
            else if (ch < ' ' && ch != '\t')
            {
                i++;
                continue;
            }

            textSegment.Append(ch);
            i++;
        }

        FlushTextSegment(session, textSegment, isError, onWorkingDirChanged);
    }

    private static void FlushTextSegment(
        TerminalTabSession session,
        StringBuilder sb,
        bool isError,
        Action<TerminalTabSession> onWorkingDirChanged)
    {
        if (sb.Length == 0) return;

        var text = sb.ToString();
        sb.Clear();

        EnsureFreshParagraph(session);

        var run = new Run(text);
        if (isError && session.ActiveStyle.Foreground is null)
        {
            run.Foreground = StdErrBrush;
        }
        else if (session.ActiveStyle.Foreground.HasValue)
        {
            run.Foreground = CreateFrozenBrush(session.ActiveStyle.Foreground.Value);
        }
        else
        {
            run.Foreground = DefaultForegroundBrush;
        }

        if (session.ActiveStyle.Background.HasValue)
            run.Background = CreateFrozenBrush(session.ActiveStyle.Background.Value);
        if (session.ActiveStyle.IsBold)
            run.FontWeight = FontWeights.Bold;
        if (session.ActiveStyle.IsItalic)
            run.FontStyle = FontStyles.Italic;
        if (session.ActiveStyle.IsUnderline)
            run.TextDecorations = TextDecorations.Underline;

        session.CurrentParagraph!.Inlines.Add(run);
        session.LastCmdLineBuffer += text;

        if (session.Profile.Kind == TerminalShellKind.Cmd)
        {
            var match = CmdPromptRegex.Match(session.LastCmdLineBuffer);
            if (match.Success)
            {
                var path = match.Groups[1].Value.Trim();
                if (Directory.Exists(path) && !string.Equals(session.WorkingDirectory, path, StringComparison.OrdinalIgnoreCase))
                {
                    session.WorkingDirectory = path;
                    onWorkingDirChanged(session);
                }
            }
        }
    }

    private static void CommitNewLine(
        TerminalTabSession session,
        bool isError,
        Action<TerminalTabSession> onWorkingDirChanged)
    {
        _ = isError;
        _ = onWorkingDirChanged;
        StartNewParagraph(session);
    }

    private static void EnsureFreshParagraph(TerminalTabSession session)
    {
        if (session.CurrentParagraph is not null) return;
        StartNewParagraph(session);
    }

    private static void StartNewParagraph(TerminalTabSession session)
    {
        var p = new Paragraph { Margin = new Thickness(0, 1, 0, 1), LineHeight = 18 };
        session.Document.Blocks.Add(p);
        session.CurrentParagraph = p;
        session.LastCmdLineBuffer = string.Empty;

        while (session.Document.Blocks.Count > MaxDocumentBlocks)
        {
            session.Document.Blocks.Remove(session.Document.Blocks.FirstBlock);
        }
    }

    private static void AppendStyledLine(TerminalTabSession session, string text, Brush brush)
    {
        var normalized = text.TrimStart('\n');
        var p = new Paragraph(new Run(normalized) { Foreground = brush })
        {
            Margin = new Thickness(0, 2, 0, 2),
            LineHeight = 18
        };
        session.Document.Blocks.Add(p);
        session.CurrentParagraph = null;
        session.LastCmdLineBuffer = string.Empty;

        while (session.Document.Blocks.Count > MaxDocumentBlocks)
        {
            session.Document.Blocks.Remove(session.Document.Blocks.FirstBlock);
        }
    }

    private static void ApplySgrSequence(ref AnsiTextStyle style, string paramsStr)
    {
        if (string.IsNullOrEmpty(paramsStr))
        {
            style = AnsiTextStyle.Default;
            return;
        }

        var parts = paramsStr.Split(';');
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int code)) code = 0;

            switch (code)
            {
                case 0:
                    style = AnsiTextStyle.Default;
                    break;
                case 1:
                    style.IsBold = true;
                    break;
                case 3:
                    style.IsItalic = true;
                    break;
                case 4:
                    style.IsUnderline = true;
                    break;
                case 22:
                    style.IsBold = false;
                    break;
                case 23:
                    style.IsItalic = false;
                    break;
                case 24:
                    style.IsUnderline = false;
                    break;
                case >= 30 and <= 37:
                    style.Foreground = StandardPalette[code - 30];
                    break;
                case 39:
                    style.Foreground = null;
                    break;
                case >= 40 and <= 47:
                    style.Background = StandardPalette[code - 40];
                    break;
                case 49:
                    style.Background = null;
                    break;
                case >= 90 and <= 97:
                    style.Foreground = BrightPalette[code - 90];
                    break;
                case >= 100 and <= 107:
                    style.Background = BrightPalette[code - 100];
                    break;
                case 38 or 48:
                    bool isBg = code == 48;
                    if (i + 1 < parts.Length && int.TryParse(parts[i + 1], out int mode))
                    {
                        if (mode == 5 && i + 2 < parts.Length && int.TryParse(parts[i + 2], out int idx256))
                        {
                            var c = ColorFromXterm256(idx256);
                            if (isBg) style.Background = c;
                            else style.Foreground = c;
                            i += 2;
                        }
                        else if (mode == 2 && i + 4 < parts.Length
                                 && int.TryParse(parts[i + 2], out int r)
                                 && int.TryParse(parts[i + 3], out int g)
                                 && int.TryParse(parts[i + 4], out int b))
                        {
                            var c = Color.FromRgb(
                                (byte)Math.Clamp(r, 0, 255),
                                (byte)Math.Clamp(g, 0, 255),
                                (byte)Math.Clamp(b, 0, 255));
                            if (isBg) style.Background = c;
                            else style.Foreground = c;
                            i += 4;
                        }
                    }
                    break;
            }
        }
    }

    private static Color ColorFromXterm256(int idx)
    {
        if (idx < 8) return StandardPalette[Math.Max(0, idx)];
        if (idx < 16) return BrightPalette[idx - 8];
        if (idx >= 232 && idx <= 255)
        {
            byte v = (byte)(8 + (idx - 232) * 10);
            return Color.FromRgb(v, v, v);
        }

        int n = Math.Clamp(idx - 16, 0, 215);
        int bIdx = n % 6;
        int gIdx = (n / 6) % 6;
        int rIdx = n / 36;
        static byte Scale(int c) => (byte)(c == 0 ? 0 : 55 + c * 40);
        return Color.FromRgb(Scale(rIdx), Scale(gIdx), Scale(bIdx));
    }

    private static string NormalizeShellDirectory(TerminalShellKind kind, string rawDir)
    {
        if (kind == TerminalShellKind.GitBash && rawDir.Length >= 3 && rawDir[0] == '/' && rawDir[2] == '/')
        {
            // /c/Users/... -> C:\Users\...
            return $"{char.ToUpperInvariant(rawDir[1])}:{rawDir[2..].Replace('/', '\\')}";
        }
        return rawDir;
    }

    private static string? ResolveExecutable(string exeName)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVar)) return null;

        foreach (var segment in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var full = Path.Combine(segment.Trim(), exeName);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    private static string? FirstExistingPath(params string[] paths)
    {
        foreach (var p in paths)
        {
            if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
        }
        return null;
    }

    #region Win32 Alt Süreç Ağacı Sonlandırma (Ctrl+C Desteği)

    private const uint Th32csSnapProcess = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static int KillDescendantProcesses(int rootPid)
    {
        var childrenByParent = new Dictionary<int, List<int>>();
        var snap = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return 0;

        try
        {
            var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            if (Process32First(snap, ref entry))
            {
                do
                {
                    int pid = (int)entry.th32ProcessID;
                    int ppid = (int)entry.th32ParentProcessID;
                    if (!childrenByParent.TryGetValue(ppid, out var list))
                    {
                        list = [];
                        childrenByParent[ppid] = list;
                    }
                    list.Add(pid);
                } while (Process32Next(snap, ref entry));
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        var descendants = new List<int>();
        var queue = new Queue<int>();
        queue.Enqueue(rootPid);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var kids)) continue;
            foreach (var kid in kids)
            {
                descendants.Add(kid);
                queue.Enqueue(kid);
            }
        }

        // Yapraktan köke doğru sonlandır (kabuğun kendisini canlı bırak)
        int killed = 0;
        for (int i = descendants.Count - 1; i >= 0; i--)
        {
            try
            {
                using var child = Process.GetProcessById(descendants[i]);
                if (!child.HasExited)
                {
                    child.Kill();
                    killed++;
                }
            }
            catch { }
        }
        return killed;
    }

    #endregion
}
