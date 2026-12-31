using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using OzelTarayici.Models;
using OzelTarayici.Services;
using WinForms = System.Windows.Forms;

namespace OzelTarayici;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly ObservableCollection<BrowserTabItem> _tabs = new();
    private readonly ObservableCollection<BrowserTabItem> _incognitoTabs = new();
    private readonly ObservableCollection<BookmarkItem> _bookmarks = new();
    private readonly ObservableCollection<ReminderItem> _reminders = new();
    private readonly ObservableCollection<ReminderItem> _visibleReminders = new();
    private readonly ObservableCollection<ReminderItem> _filteredReminderHistory = new();
    private readonly ObservableCollection<StickyNoteItem> _notes = new();
    private readonly ObservableCollection<SavedPasswordItem> _filteredPasswords = new();
    private readonly ObservableCollection<HistoryEntry> _filteredHistory = new();
    private readonly ObservableCollection<DownloadRecord> _downloads = new();
    private readonly ObservableCollection<SidebarAppItem> _sidebarApps = new();
    private readonly ObservableCollection<string> _compatibleDomains = new();
    private readonly ObservableCollection<FinanceTickerItem> _financeTickers = new();
    private readonly ObservableCollection<RssFeedSource> _rssSources = new();
    private readonly ObservableCollection<RssArticleItem> _rssArticles = new();
    private readonly ObservableCollection<RssArticleItem> _filteredRssArticles = new();
    private readonly ObservableCollection<ClipboardHistoryEntry> _clipboardHistory = new();
    private readonly object _compatibleDomainsSync = new();
    private readonly Stack<SavedTabState> _closedTabs = new();
    private readonly ObservableCollection<TabGroup> _groups = new();

    private sealed record CommandPaletteEntry(string Label, Action Execute)
    {
        public override string ToString() => Label;
    }

    private List<CommandPaletteEntry> _commandEntries = new();

    private AppSessionData _sessionData = new();
    private BrowserTabItem? _activeTab;
    private BrowserTabItem? _splitTab;
    private CoreWebView2Environment? _defaultEnv;
    private CoreWebView2Environment? _incognitoEnv;
    private PrayerTimesInfo? _todayPrayerTimes;
    private WeatherInfo? _latestWeatherInfo;
    private bool _versionCheckedFromGitHub;
    private ReleaseUpdateInfo? _pendingReleaseUpdate;
    private CancellationTokenSource? _updateDownloadCts;
    private bool _isDownloadingUpdate;
    private List<LocationSearchResult> _locationSearchResults = new();
    private CancellationTokenSource? _suggestCts;
    private CancellationTokenSource? _financeSuggestCts;
    private CancellationTokenSource? _findDebounceCts;
    private BrowserTabItem? _activeFindTab;
    private string _lastFindQuery = string.Empty;
    private bool _lastFindCaseSensitive;
    private bool _isFindSessionActive;
    private Point _noteDragStartPoint;
    private Point _tabDragStartPoint;
    private Point _groupDragStartPoint;
    private Point _financeDragStartPoint;
    private FinanceTickerItem? _financeDragPendingItem;
    private Point _moduleDragStartPoint;
    private string? _moduleDragPendingId;
    private string _ctxTargetModuleId = string.Empty;
    private sealed record DashboardModuleDrag(string ModuleId);
    private TabGroup? _groupDragCandidate;
    private bool _groupDragStarted;

    private static readonly (string Icon, string Name, string ColorHex)[] PresetGroupCatalog =
    [
        ("💼", "İş", "#0284C7"),
        ("🔧", "Elektronik", "#00B37E"),
        ("💻", "Yazılım", "#4F46E5"),
        ("🔬", "Araştırma", "#0891B2"),
        ("📁", "Projeler", "#7C3AED"),
        ("🛒", "Alışveriş", "#EA580C"),
        ("💰", "Finans", "#CA8A04"),
        ("📚", "Eğitim", "#65A30D"),
        ("🎬", "Medya", "#E11D48"),
        ("💬", "Sosyal", "#DB2777"),
        ("🏠", "Kişisel", "#D97706"),
        ("⚡", "Acil", "#475569")
    ];
    private SavedPasswordItem? _pendingCapturedPassword;
    private SavedPasswordItem? _editingPasswordItem;
    private StickyNoteItem? _editingNoteItem;
    private StickyNoteItem? _reminderNoteItem;
    private StickyNoteItem? _dragPendingNote;
    private double _noteResizeStartWidth;
    private double _noteResizeStartScreenX;
    private string _noteColorFilterHex = string.Empty;
    private int _lastDynamicBgHour = -1;
    private static readonly SolidColorBrush NoteHighlightBrush = CreateFrozenBrush("#77F59E0B");
    private static readonly SolidColorBrush NoteInlineCodeBgBrush = CreateFrozenBrush("#1E293B");
    private static readonly SolidColorBrush NoteInlineCodeFgBrush = CreateFrozenBrush("#38BDF8");
    private static readonly SolidColorBrush NoteCodeBlockBgBrush = CreateFrozenBrush("#0F172A");
    private static readonly SolidColorBrush NoteCodeBlockHeaderBrush = CreateFrozenBrush("#1E293B");
    private static readonly SolidColorBrush NoteCodeBlockBorderBrush = CreateFrozenBrush("#334155");
    private static readonly SolidColorBrush NoteCodeBlockAccentBrush = CreateFrozenBrush("#38BDF8");
    private static readonly SolidColorBrush NoteCodeBlockTextBrush = CreateFrozenBrush("#E2E8F0");
    private static readonly SolidColorBrush NoteCheckedBrush = CreateFrozenBrush("#771F2937");
    private static readonly FontFamily NoteCodeFont = new("Consolas, Cascadia Mono, Courier New");
    private static readonly HttpClient WallpaperHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
    private ReminderItem? _editingReminderItem;
    private string _selectedReminderColorHex = "#00B37E";
    private TabGroup? _editingGroup;
    private Action<string>? _masterPwdCallback;
    private string _lastTranslateSource = string.Empty;
    private string _currentTranslateTargetLang = "tr";
    private byte[]? _lastQrPngBytes;
    private Task? _sidebarInitTask;
    private Task? _geminiInitTask;
    private Task? _linkPreviewInitTask;
    private WebViewPrivacyController? _sidebarPrivacyController;
    private WebViewPrivacyController? _geminiPrivacyController;
    private string _currentSidebarAppUrl = string.Empty;
    private string _selectedGroupColorHex = "#00B37E";
    private string _editingSiteNoteKey = string.Empty;
    private string _currentLinkPreviewUrl = string.Empty;
    private string _rssFilterSourceId = string.Empty;
    private bool _isGlobalMuteActive;
    private bool _suppressZoomSave;
    private bool _clipboardListenerRegistered;

    private string? _lastDownloadPath;
    private const string HomeSentinelUrl = "about:blank#ozel-home";
    private static bool IsHomeSentinelUrl(string? url) =>
        string.Equals(url?.Trim(), HomeSentinelUrl, StringComparison.OrdinalIgnoreCase);

    private DateTime _lastNavActionAt = DateTime.MinValue;
    private DateTime _lastMouseNavAt = DateTime.MinValue;
    private string _lastNotifiedPrayer = string.Empty;
    private DateTime _lastWeatherRefreshDate = DateTime.Today;
    private DateTime _lastWeatherRefreshAt = DateTime.Now;
    private readonly List<ReminderAlertWindow> _openAlerts = new();
    private CancellationTokenSource? _cloudSyncDebounceCts;
    private bool _isApplyingCloudSync;
    private bool _isCloudSyncInFlight;
    private string? _driveSyncFileId;
    private bool _isInitializingSession = true;
    private bool _suppressUrlTextChanged;
    private bool _forceExit;

    // Entegre Terminal durumu
    private readonly List<TerminalTabSession> _terminalSessions = [];
    private List<TerminalShellProfile> _terminalShellProfiles = [];
    private TerminalTabSession? _activeTerminalSession;
    private bool _isTerminalMaximized;
    private double _lastTerminalHeight = 280;
    private bool _suppressShellComboAutoOpen;
    private string _terminalTabPrefix = string.Empty;
    private List<string> _terminalTabMatches = [];
    private int _terminalTabIndex = -1;

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private WinForms.NotifyIcon? _trayIcon;

    public MainWindow()
    {
        InitializeComponent();
        GroupsItemsControl.ItemsSource = _groups;
        IncognitoTabsItemsControl.ItemsSource = _incognitoTabs;
        BookmarksItemsControl.ItemsSource = _bookmarks;
        RemindersItemsControl.ItemsSource = _visibleReminders;
        ReminderHistoryItemsControl.ItemsSource = _filteredReminderHistory;
        StickyNotesItemsControl.ItemsSource = _notes;
        PasswordsItemsControl.ItemsSource = _filteredPasswords;
        HistoryItemsControl.ItemsSource = _filteredHistory;
        DownloadsItemsControl.ItemsSource = _downloads;
        SidebarAppsItemsControl.ItemsSource = _sidebarApps;
        CompatibleDomainsItemsControl.ItemsSource = _compatibleDomains;
        FinanceTickersItemsControl.ItemsSource = _financeTickers;
        RssSourcesItemsControl.ItemsSource = _rssSources;
        RssArticlesItemsControl.ItemsSource = _filteredRssArticles;
        ClipboardHistoryItemsControl.ItemsSource = _clipboardHistory;
        ScratchpadSelectorCombo.ItemsSource = _scratchpads;

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Application.Current.SessionEnding += (_, _) => SaveCurrentSessionState();
        SizeChanged += (_, _) => UpdateDynamicTabWidths();
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        SourceInitialized += MainWindow_SourceInitialized;
        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += ComponentDispatcher_ThreadFilterMessage;

        _clockTimer.Tick += ClockTimer_Tick;
        _clockTimer.Start();

        RemDatePicker.SelectedDate = DateTime.Today;
        NewNoteRemDatePicker.SelectedDate = DateTime.Today;
        DataObject.AddPastingHandler(NoteInputBox, NoteRichTextBox_Pasting);
        DataObject.AddPastingHandler(EditNoteTextBox, NoteRichTextBox_Pasting);
        DataObject.AddPastingHandler(ScratchpadBox, ScratchpadBox_Pasting);
        ClearNoteRichTextBox(NoteInputBox, NoteInputPlaceholder, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);
        ClearNoteRichTextBox(EditNoteTextBox, EditNotePlaceholder, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);
        ClearNoteRichTextBox(ScratchpadBox, ScratchpadPlaceholder, BtnScratchpadBold, null, null, BtnScratchpadHighlight);
        var notesView = CollectionViewSource.GetDefaultView(_notes);
        notesView.Filter = FilterStickyNote;
        InitializeTrayIcon();
        InitializeTerminalFeature();
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico"))?.Stream;
            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Tarayıcıyı Göster", null, (_, _) => RestoreFromTray());
            menu.Items.Add("Çıkış", null, (_, _) =>
            {
                _forceExit = true;
                Dispatcher.BeginInvoke(Close);
            });

            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = iconStream is not null ? new System.Drawing.Icon(iconStream) : System.Drawing.SystemIcons.Application,
                Visible = true,
                Text = "Özel Tarayıcı",
                ContextMenuStrip = menu
            };
            _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        }
        catch
        {
            // İkon yüklenemezse sessiz geç
        }
    }

    private void RestoreFromTray()
    {
        Dispatcher.BeginInvoke(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        });
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        SessionStorageService.CleanupIncognitoFolder();
        UBlockFilterEngine.InitializeAndRefreshInBackground();
        _sessionData = SessionStorageService.Load();
        foreach (var g in _sessionData.Groups) _groups.Add(g);

        SyncCollectionsFromSession();

        ChkAdBlock.IsChecked = _sessionData.IsAdBlockEnabled;
        ChkCookieBannerBlocker.IsChecked = _sessionData.IsCookieBannerBlockerEnabled;
        ChkFingerprint.IsChecked = _sessionData.IsAntiFingerprintEnabled;
        ChkBlockCookies.IsChecked = _sessionData.BlockAllCookies;
        ChkRememberTabs.IsChecked = _sessionData.RememberTabs;
        ChkAutoSleepTabs.IsChecked = _sessionData.AutoSleepInactiveTabs;
        ChkMinimizeToTray.IsChecked = _sessionData.MinimizeToTrayOnClose;
        ChkShowFinanceTicker.IsChecked = _sessionData.ShowFinanceTicker;
        ChkShowRssFeed.IsChecked = _sessionData.ShowRssFeed;
        ChkRunOnStartup.IsChecked = _sessionData.RunOnWindowsStartup;
        ApplyTheme(_sessionData.IsDarkTheme);
        ApplyDashboardBackground();
        UpdateDashboardWidgetsVisibility();
        UpdateSidebarPinnedState();
        UpdateClockAndReminders();
        UpdateHomeFooterVersions();
        _ = RefreshFinanceTickersAsync();
        _ = RefreshRssFeedsAsync();

        _defaultEnv = await CoreWebView2Environment.CreateAsync(
            null,
            SessionStorageService.GetUserDataFolder(isIncognito: false));

        if (_sessionData.RememberTabs && _sessionData.Tabs.Count > 0)
        {
            foreach (var saved in _sessionData.Tabs)
            {
                var created = await CreateTabAsync(saved.Url, saved.GroupId, isIncognito: false, switchTo: false);
                created.IsPinned = saved.IsPinned;
                if (!string.IsNullOrWhiteSpace(saved.Title))
                {
                    created.Title = saved.Title;
                }
            }
            SortTabsByGroup();
            RefreshTabBarVisibility();
            var idx = Math.Clamp(_sessionData.ActiveTabIndex, 0, _tabs.Count - 1);
            SwitchToTab(_tabs[idx]);
        }
        else
        {
            await CreateTabAsync("homepage", "general", isIncognito: false, switchTo: true);
        }

        _isInitializingSession = false;
        _ = LoadSidebarFaviconsAsync();
        if (!string.IsNullOrEmpty(_sessionData.EncryptedGoogleRefreshToken))
        {
            _ = SyncWithGoogleAsync(autoOnStartup: true);
        }
        await RefreshWeatherAndPrayerAsync();
        _ = CheckForUpdatesOnStartupAsync();
    }

    private void SyncCollectionsFromSession()
    {
        var prevInit = _isInitializingSession;
        _isInitializingSession = true;
        try
        {
            _groups.Clear();
            if (_sessionData.Groups.Count == 0)
            {
                _sessionData.Groups.Add(new TabGroup { Id = "general", Name = "Genel", ColorHex = "#00B37E" });
            }
            foreach (var g in _sessionData.Groups)
            {
                g.Tabs.Clear();
                _groups.Add(g);
            }

            // Açık olan normal sekmeleri güncellenen grup koleksiyonlarına yeniden bağla
            var fallbackGroup = _groups.FirstOrDefault(g => g.Id == "general") ?? _groups.First();
            foreach (var tab in _tabs.Where(t => !t.IsIncognito))
            {
                var targetGroup = _groups.FirstOrDefault(g => g.Id == tab.GroupId) ?? fallbackGroup;
                tab.GroupId = targetGroup.Id;
                tab.GroupColorHex = targetGroup.ColorHex;
                if (!targetGroup.Tabs.Contains(tab)) targetGroup.Tabs.Add(tab);
            }
            SortTabsByGroup();
            RefreshTabBarVisibility();

            _bookmarks.Clear();
            foreach (var b in _sessionData.Bookmarks) _bookmarks.Add(b);

            _reminders.Clear();
            foreach (var r in _sessionData.Reminders) _reminders.Add(r);
            RefreshRemindersList();

            _notes.Clear();
            foreach (var n in _sessionData.StickyNotes.OrderByDescending(x => x.IsPinned))
            {
                _notes.Add(n);
            }
            RefreshStickyNotesView();

            RefreshFilteredPasswords();
            RefreshFilteredHistory();
            _downloads.Clear();
            foreach (var dl in _sessionData.Downloads.Take(200)) _downloads.Add(dl);
            _sidebarApps.Clear();
            foreach (var app in _sessionData.SidebarApps) _sidebarApps.Add(app);
            _rssSources.Clear();
            foreach (var src in _sessionData.RssFeeds) _rssSources.Add(src);
            if (ScratchpadBox is not null)
            {
                LoadScratchpadFromSession();
            }
            if (AccentHexBox is not null)
            {
                AccentHexBox.Text = _sessionData.AccentColorHex ?? string.Empty;
            }
            UpdateSiteZoomResetButton();
            RefreshCompatibleDomainsUi();
            WeatherLocationText.Text = $"📍 {_sessionData.Location.DisplayName}";

            ChkAdBlock.IsChecked = _sessionData.IsAdBlockEnabled;
            ChkCookieBannerBlocker.IsChecked = _sessionData.IsCookieBannerBlockerEnabled;
            ChkFingerprint.IsChecked = _sessionData.IsAntiFingerprintEnabled;
            ChkBlockCookies.IsChecked = _sessionData.BlockAllCookies;
            ChkRememberTabs.IsChecked = _sessionData.RememberTabs;
            ChkAutoSleepTabs.IsChecked = _sessionData.AutoSleepInactiveTabs;
            ChkMinimizeToTray.IsChecked = _sessionData.MinimizeToTrayOnClose;
            if (ChkShowFinanceTicker is not null) ChkShowFinanceTicker.IsChecked = _sessionData.ShowFinanceTicker;
            if (ChkShowRssFeed is not null) ChkShowRssFeed.IsChecked = _sessionData.ShowRssFeed;
            ChkRunOnStartup.IsChecked = _sessionData.RunOnWindowsStartup;
            UpdateDashboardWidgetsVisibility();
            UpdateSidebarPinnedState();
            UpdateGoogleSyncUi();
            ApplyDashboardBackground();
            ReflowDashboardModules();
        }
        finally
        {
            _isInitializingSession = prevInit;
        }
    }

    private void RefreshFilteredHistory()
    {
        var query = HistorySearchBox?.Text?.Trim() ?? string.Empty;
        _filteredHistory.Clear();
        foreach (var h in _sessionData.History)
        {
            if (string.IsNullOrEmpty(query) ||
                h.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                h.Url.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredHistory.Add(h);
            }
        }
    }

    private void RefreshFilteredPasswords()
    {
        var query = PwdSearchBox?.Text?.Trim() ?? string.Empty;
        _filteredPasswords.Clear();
        foreach (var pwd in _sessionData.SavedPasswords)
        {
            if (string.IsNullOrEmpty(query) ||
                pwd.Site.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                pwd.Username.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredPasswords.Add(pwd);
            }
        }
        if (PwdCountBadgeText is not null)
        {
            PwdCountBadgeText.Text = _sessionData.SavedPasswords.Count.ToString();
        }
    }

    private void BtnTogglePasswordVault_Click(object sender, RoutedEventArgs e)
    {
        var open = PasswordVaultBody.Visibility != Visibility.Visible;
        PasswordVaultBody.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PwdVaultChevron.Text = open ? "▼" : "▶";
    }

    private void ClockTimer_Tick(object? sender, EventArgs e) => UpdateClockAndReminders();

    private void UpdateClockAndReminders()
    {
        var now = DateTime.Now;
        ClockTimeText.Text = now.ToString("HH:mm:ss");
        ClockDateText.Text = now.ToString("dd MMMM yyyy, dddd", new CultureInfo("tr-TR"));

        UpdatePrayerCountdown(now);
        CheckDueReminders(now);
        if (now.Second == 0) CheckAutoSleepTabs(now);
        if (_sessionData.DashboardBgMode == "dynamic_time" && now.Hour != _lastDynamicBgHour)
        {
            ApplyDashboardBackground();
        }

        if (now.Date != _lastWeatherRefreshDate || (now - _lastWeatherRefreshAt).TotalMinutes >= 60)
        {
            _lastWeatherRefreshDate = now.Date;
            _lastWeatherRefreshAt = now;
            if (RemDatePicker.SelectedDate is null || RemDatePicker.SelectedDate.Value.Date < now.Date)
            {
                RemDatePicker.SelectedDate = now.Date;
            }
            _ = RefreshWeatherAndPrayerAsync();
        }
    }

    private void CheckAutoSleepTabs(DateTime now)
    {
        if (ChkAutoSleepTabs.IsChecked != true) return;
        foreach (var tab in _tabs.ToList())
        {
            if (tab == _activeTab || tab == _splitTab || tab.IsPinned || tab.IsHome || tab.IsSleeping || tab.IsPlayingAudio)
                continue;
            if ((now - tab.LastActiveAt).TotalMinutes >= 15)
            {
                SleepTab(tab);
            }
        }
    }

    private void UpdatePrayerCountdown(DateTime now)
    {
        if (_todayPrayerTimes is null) return;

        var rawSlots = new (string Name, string DativeName, string ActiveLabel, string Time, Border Chip, TextBlock ActiveTag)[]
        {
            ("İmsak",  "İmsak'a",  "İmsak / Sabah Vakti",     _todayPrayerTimes.Imsak,  ChipImsak,  ChipImsakActiveTag),
            ("Güneş",  "Güneş'e",  "Güneş Sonrası (Kuşluk)",  _todayPrayerTimes.Gunesh, ChipGunes,  ChipGunesActiveTag),
            ("Öğle",   "Öğle'ye",  "Öğle Vakti",              _todayPrayerTimes.Ogle,   ChipOgle,   ChipOgleActiveTag),
            ("İkindi", "İkindi'ye","İkindi Vakti",            _todayPrayerTimes.Ikindi, ChipIkindi, ChipIkindiActiveTag),
            ("Akşam",  "Akşam'a",  "Akşam Vakti",             _todayPrayerTimes.Aksam,  ChipAksam,  ChipAksamActiveTag),
            ("Yatsı",  "Yatsı'ya", "Yatsı Vakti",             _todayPrayerTimes.Yatsi,  ChipYatsi,  ChipYatsiActiveTag)
        };

        var defaultChipBg = (Brush)Resources["SurfaceBgBrush"];
        var defaultChipBorder = (Brush)Resources["BorderBrushSubtle"];
        var defaultText = (Brush)Resources["TextPrimaryBrush"];
        var activeBg = (Brush)Resources["AccentBrush"];
        var activeColor = activeBg is SolidColorBrush scb ? scb.Color : Colors.MediumSeaGreen;

        foreach (var (_, _, _, _, chip, tag) in rawSlots)
        {
            chip.Background = defaultChipBg;
            chip.BorderBrush = defaultChipBorder;
            chip.BorderThickness = new Thickness(1);
            chip.Opacity = 1.0;
            chip.Effect = null;
            TextBlock.SetForeground(chip, defaultText);
            tag.Visibility = Visibility.Collapsed;
        }

        var parsedSlots = new List<(string Name, string DativeName, string ActiveLabel, string TimeStr, DateTime Target, Border Chip, TextBlock ActiveTag)>();
        foreach (var slot in rawSlots)
        {
            if (!TimeSpan.TryParse(slot.Time, out var ts)) continue;
            var target = now.Date.Add(ts);
            parsedSlots.Add((slot.Name, slot.DativeName, slot.ActiveLabel, slot.Time, target, slot.Chip, slot.ActiveTag));

            var diff = target - now;
            if (diff.TotalSeconds >= -5 && diff.TotalSeconds <= 5)
            {
                var key = $"{now:yyyyMMdd}-{slot.Name}";
                if (_lastNotifiedPrayer != key)
                {
                    _lastNotifiedPrayer = key;
                    PrayerToastTitle.Text = $"{slot.Name} Vakti Girdi";
                    PrayerToastDesc.Text = $"{_sessionData.Location.DisplayName} için vakit ({slot.Time})";
                    PrayerToast.Visibility = Visibility.Visible;

                    var prayerAlert = new ReminderAlertWindow(
                        $"🕌 {slot.Name} Vakti Girdi — {_sessionData.Location.DisplayName} ({slot.Time})",
                        now,
                        null,
                        null);
                    _openAlerts.Add(prayerAlert);
                    prayerAlert.Closed += (_, _) => _openAlerts.Remove(prayerAlert);
                    prayerAlert.Show();
                }
            }
        }

        if (parsedSlots.Count == 0)
        {
            CurrentPrayerNameText.Text = "--";
            CurrentPrayerRangeText.Text = string.Empty;
            NextPrayerCountdownText.Text = "--:-- kaldı";
            return;
        }

        var nextIndex = parsedSlots.FindIndex(s => s.Target > now);
        int currentIndex;
        DateTime nextTarget;
        int nextSlotIndex;
        string rangeText;

        if (nextIndex == 0)
        {
            // Gece yarısı ile İmsak arası: hala Yatsı vakti içerisindeyiz
            currentIndex = parsedSlots.Count - 1;
            nextSlotIndex = 0;
            nextTarget = parsedSlots[0].Target;
            rangeText = $"{parsedSlots[currentIndex].TimeStr} – {parsedSlots[0].TimeStr}";
        }
        else if (nextIndex > 0)
        {
            currentIndex = nextIndex - 1;
            nextSlotIndex = nextIndex;
            nextTarget = parsedSlots[nextIndex].Target;
            rangeText = $"{parsedSlots[currentIndex].TimeStr} – {parsedSlots[nextSlotIndex].TimeStr}";

            for (int i = 0; i < currentIndex; i++)
                parsedSlots[i].Chip.Opacity = 0.72;
        }
        else
        {
            // Yatsı sonrası: günün son vakti olan Yatsı içerisindeyiz, sonraki vakit yarın İmsak
            currentIndex = parsedSlots.Count - 1;
            nextSlotIndex = 0;
            nextTarget = parsedSlots[0].Target.AddDays(1);
            rangeText = $"{parsedSlots[currentIndex].TimeStr} – {parsedSlots[0].TimeStr}";

            for (int i = 0; i < currentIndex; i++)
                parsedSlots[i].Chip.Opacity = 0.72;
        }

        var currentSlot = parsedSlots[currentIndex];
        var nextSlot = parsedSlots[nextSlotIndex];

        currentSlot.Chip.Background = activeBg;
        currentSlot.Chip.BorderBrush = activeBg;
        currentSlot.Chip.BorderThickness = new Thickness(2);
        currentSlot.Chip.Opacity = 1.0;
        currentSlot.Chip.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = activeColor,
            BlurRadius = 14,
            ShadowDepth = 0,
            Opacity = 0.55
        };
        TextBlock.SetForeground(currentSlot.Chip, Brushes.White);
        currentSlot.ActiveTag.Visibility = Visibility.Visible;

        CurrentPrayerNameText.Text = currentSlot.ActiveLabel;
        CurrentPrayerRangeText.Text = rangeText;

        var remaining = nextTarget - now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        NextPrayerCountdownText.Text = $"{nextSlot.DativeName} {(int)remaining.TotalHours:D2}:{remaining.Minutes:D2}:{remaining.Seconds:D2}";
    }

    private void CheckDueReminders(DateTime now)
    {
        var changed = false;
        foreach (var rem in _reminders.ToList())
        {
            if (!rem.IsTriggered && !rem.IsCompleted && rem.DueTime <= now)
            {
                rem.IsTriggered = true;
                changed = true;

                var alert = new ReminderAlertWindow(
                    rem.Text,
                    rem.DueTime,
                    snoozeMinutes =>
                    {
                        rem.DueTime = DateTime.Now.AddMinutes(snoozeMinutes);
                        rem.IsTriggered = false;
                        RefreshRemindersList();
                        SaveCurrentSessionState();
                    },
                    onCompleted: () =>
                    {
                        rem.IsCompleted = true;
                        RefreshRemindersList();
                        SaveCurrentSessionState();
                    },
                    onDismissed: () =>
                    {
                        if (!rem.IsCompleted)
                        {
                            rem.DueTime = DateTime.Now.AddMinutes(5);
                            rem.IsTriggered = false;
                            RefreshRemindersList();
                            SaveCurrentSessionState();
                        }
                    });
                _openAlerts.Add(alert);
                alert.Closed += (_, _) => _openAlerts.Remove(alert);
                alert.Show();
            }
        }
        if (changed)
        {
            RefreshRemindersList();
            SaveCurrentSessionState();
        }

        var noteChanged = false;
        foreach (var note in _notes.ToList())
        {
            if (note.ReminderDueTime is { } noteDue && !note.IsReminderTriggered && !note.IsReminderCompleted && noteDue <= now)
            {
                note.IsReminderTriggered = true;
                noteChanged = true;

                var noteAlert = new ReminderAlertWindow(
                    $"📌 Yapışkan Not: {note.Text}",
                    noteDue,
                    snoozeMinutes =>
                    {
                        note.ReminderDueTime = DateTime.Now.AddMinutes(snoozeMinutes);
                        note.IsReminderTriggered = false;
                        SaveCurrentSessionState();
                    },
                    onCompleted: () =>
                    {
                        note.IsReminderCompleted = true;
                        SaveCurrentSessionState();
                    },
                    onDismissed: () =>
                    {
                        if (!note.IsReminderCompleted && note.ReminderDueTime.HasValue)
                        {
                            note.ReminderDueTime = DateTime.Now.AddMinutes(5);
                            note.IsReminderTriggered = false;
                            SaveCurrentSessionState();
                        }
                    });
                _openAlerts.Add(noteAlert);
                noteAlert.Closed += (_, _) => _openAlerts.Remove(noteAlert);
                noteAlert.Show();
            }
        }
        if (noteChanged)
        {
            SaveCurrentSessionState();
        }
    }

    private void RefreshRemindersList()
    {
        var items = _reminders
            .OrderByDescending(r => r.DueTime)
            .ToList();

        _reminders.Clear();
        foreach (var item in items) _reminders.Add(item);

        _visibleReminders.Clear();
        foreach (var item in items.Take(3)) _visibleReminders.Add(item);

        if (BtnReminderHistory is not null)
        {
            BtnReminderHistory.Content = _reminders.Count > 0
                ? $"📜 Geçmiş Hatırlatıcılar ({_reminders.Count})"
                : "📜 Geçmiş Hatırlatıcılar";
        }

        RefreshFilteredReminderHistory();
    }

    private void RefreshFilteredReminderHistory()
    {
        var query = ReminderHistorySearchBox?.Text?.Trim() ?? string.Empty;
        _filteredReminderHistory.Clear();
        foreach (var item in _reminders)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.DueTime.ToString("dd.MM.yyyy HH:mm").Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredReminderHistory.Add(item);
            }
        }
        if (ReminderHistoryCountText is not null)
        {
            ReminderHistoryCountText.Text = $"Toplam {_filteredReminderHistory.Count} kayıt";
        }
    }

    private async Task RefreshWeatherAndPrayerAsync()
    {
        WeatherLocationText.Text = $"📍 {_sessionData.Location.DisplayName}";

        var weatherTask = DashboardApiService.FetchWeatherAsync(_sessionData.Location.Latitude, _sessionData.Location.Longitude);
        var prayerTask = DashboardApiService.FetchPrayerTimesAsync(_sessionData.Location.Latitude, _sessionData.Location.Longitude);

        await Task.WhenAll(weatherTask, prayerTask);

        var weather = weatherTask.Result;
        if (weather is not null)
        {
            _latestWeatherInfo = weather;
            WeatherIconText.Text = weather.Icon;
            WeatherTempText.Text = weather.TemperatureText;
            WeatherDescText.Text = weather.Description;
            ApplyWeatherCardStyle(weather.Description, weather.Icon);
        }
        else
        {
            WeatherDescText.Text = "Alınamadı";
        }

        _todayPrayerTimes = prayerTask.Result;
        if (_todayPrayerTimes is not null)
        {
            PrayerImsakText.Text = _todayPrayerTimes.Imsak;
            PrayerGunesText.Text = _todayPrayerTimes.Gunesh;
            PrayerOgleText.Text = _todayPrayerTimes.Ogle;
            PrayerIkindiText.Text = _todayPrayerTimes.Ikindi;
            PrayerAksamText.Text = _todayPrayerTimes.Aksam;
            PrayerYatsiText.Text = _todayPrayerTimes.Yatsi;
            UpdatePrayerCountdown(DateTime.Now);
        }
        else
        {
            CurrentPrayerNameText.Text = "Alınamadı";
            CurrentPrayerRangeText.Text = string.Empty;
        }
    }

    private void ApplyWeatherCardStyle(string description, string icon)
    {
        if (WeatherCardBorder is null) return;
        var d = (description ?? string.Empty).ToLowerInvariant();
        var ic = icon ?? string.Empty;

        string c1, c2, borderHex, fgHex, descFgHex;
        if (ic.Contains("⛈") || d.Contains("fırtına") || d.Contains("gök"))
        {
            c1 = "#5B21B6"; c2 = "#1E1B4B"; borderHex = "#8B5CF6"; fgHex = "#FFFFFF"; descFgHex = "#DDD6FE";
        }
        else if (ic.Contains("❄") || d.Contains("kar"))
        {
            c1 = "#E0F2FE"; c2 = "#7DD3FC"; borderHex = "#38BDF8"; fgHex = "#0F172A"; descFgHex = "#1E293B";
        }
        else if (ic.Contains("🌧") || ic.Contains("🌦") || d.Contains("yağmur") || d.Contains("sağanak") || d.Contains("çisenti"))
        {
            c1 = "#0284C7"; c2 = "#1E3A8A"; borderHex = "#38BDF8"; fgHex = "#FFFFFF"; descFgHex = "#BAE6FD";
        }
        else if (ic.Contains("☀") || d.Contains("açık") || d.Contains("güneş"))
        {
            c1 = "#F59E0B"; c2 = "#EA580C"; borderHex = "#FBBF24"; fgHex = "#FFFFFF"; descFgHex = "#FEF3C7";
        }
        else
        {
            c1 = "#475569"; c2 = "#1E293B"; borderHex = "#64748B"; fgHex = "#FFFFFF"; descFgHex = "#CBD5E1";
        }

        WeatherCardBorder.Background = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(c1),
            (Color)ColorConverter.ConvertFromString(c2),
            new Point(0, 0),
            new Point(1, 1));
        WeatherCardBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex));
        WeatherTempText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fgHex));
        WeatherDescText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(descFgHex));
    }

    private async void WeatherCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (_latestWeatherInfo is null)
        {
            await RefreshWeatherAndPrayerAsync();
        }
        if (_latestWeatherInfo is null) return;

        WeatherDetailTitleText.Text = $"🌤️ {_sessionData.Location.DisplayName}";
        WeatherDetailIconText.Text = _latestWeatherInfo.Icon;
        WeatherDetailTempText.Text = _latestWeatherInfo.TemperatureText;
        WeatherDetailDescText.Text = _latestWeatherInfo.Description;
        WeatherFeelsLikeText.Text = string.IsNullOrEmpty(_latestWeatherInfo.FeelsLikeText) ? _latestWeatherInfo.TemperatureText : _latestWeatherInfo.FeelsLikeText;
        WeatherHumidityText.Text = string.IsNullOrEmpty(_latestWeatherInfo.HumidityText) ? "--%" : _latestWeatherInfo.HumidityText;
        WeatherWindText.Text = string.IsNullOrEmpty(_latestWeatherInfo.WindText) ? "-- km/s" : _latestWeatherInfo.WindText;
        WeatherForecastItemsControl.ItemsSource = _latestWeatherInfo.DailyForecast ?? [];

        SetModalsWebVisibility(false);
        WeatherDetailModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseWeatherDetail_Click(object sender, RoutedEventArgs e)
    {
        WeatherDetailModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private async Task<BrowserTabItem> CreateTabAsync(
        string initialUrl = "homepage",
        string groupId = "general",
        bool isIncognito = false,
        bool switchTo = true)
    {
        var group = _groups.FirstOrDefault(g => g.Id == groupId) ?? _groups.First();
        var tab = new BrowserTabItem
        {
            Url = initialUrl,
            IsHome = string.Equals(initialUrl, "homepage", StringComparison.OrdinalIgnoreCase),
            Title = isIncognito ? "Gizli Sekme" : "Ana Sayfa",
            IsIncognito = isIncognito,
            GroupId = group.Id,
            GroupColorHex = group.ColorHex
        };

        var webView = new WebView2 { Visibility = Visibility.Collapsed };
        tab.WebView = webView;
        Grid.SetRow(webView, 1);
        Grid.SetColumn(webView, 0);
        WebAreaGrid.Children.Add(webView);
        _tabs.Add(tab);
        if (isIncognito)
        {
            _incognitoTabs.Add(tab);
        }
        else
        {
            if (group.IsCollapsed) group.IsCollapsed = false;
            group.Tabs.Add(tab);
            SortTabsByGroup();
        }
        RefreshTabBarVisibility();

        if (switchTo)
        {
            SwitchToTab(tab);
            ScrollTabIntoView(tab);
            if (tab.IsHome && !_isInitializingSession)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    UrlTextBox.Focus();
                    UrlTextBox.SelectAll();
                }));
            }
        }

        await InitializeWebViewForTabAsync(tab);

        if (tab.IsHome)
        {
            webView.CoreWebView2?.Navigate(HomeSentinelUrl);
        }
        else if (Uri.TryCreate(NormalizeUrl(initialUrl), UriKind.Absolute, out var uri))
        {
            webView.CoreWebView2?.Navigate(uri.ToString());
        }

        if (!_isInitializingSession) SaveCurrentSessionState();
        return tab;
    }

    private async Task<BrowserTabItem> CreateTabForNewWindowAsync(
        string? initialUrl,
        string groupId,
        bool isIncognito,
        CoreWebView2Environment sharedEnv)
    {
        var group = _groups.FirstOrDefault(g => g.Id == groupId) ?? _groups.First();
        var displayUrl = string.IsNullOrWhiteSpace(initialUrl) ? "about:blank" : initialUrl;
        var tab = new BrowserTabItem
        {
            Url = displayUrl,
            IsHome = false,
            Title = "Yükleniyor...",
            IsIncognito = isIncognito,
            GroupId = group.Id,
            GroupColorHex = group.ColorHex
        };

        var webView = new WebView2 { Visibility = Visibility.Collapsed };
        tab.WebView = webView;
        Grid.SetRow(webView, 1);
        Grid.SetColumn(webView, 0);
        WebAreaGrid.Children.Add(webView);
        _tabs.Add(tab);
        if (isIncognito)
        {
            _incognitoTabs.Add(tab);
        }
        else
        {
            if (group.IsCollapsed) group.IsCollapsed = false;
            group.Tabs.Add(tab);
            SortTabsByGroup();
        }
        RefreshTabBarVisibility();
        SwitchToTab(tab);
        ScrollTabIntoView(tab);

        await InitializeWebViewForTabAsync(tab, sharedEnv);
        if (!_isInitializingSession) SaveCurrentSessionState();
        return tab;
    }

    private async Task InitializeWebViewForTabAsync(BrowserTabItem tab, CoreWebView2Environment? explicitEnv = null)
    {
        var webView = tab.WebView;
        if (webView is null) return;

        CoreWebView2Environment env;
        if (explicitEnv is not null)
        {
            env = explicitEnv;
        }
        else if (tab.IsIncognito)
        {
            _incognitoEnv ??= await CoreWebView2Environment.CreateAsync(null, SessionStorageService.GetUserDataFolder(true));
            env = _incognitoEnv;
        }
        else
        {
            _defaultEnv ??= await CoreWebView2Environment.CreateAsync(null, SessionStorageService.GetUserDataFolder(false));
            env = _defaultEnv;
        }

        if (!_tabs.Contains(tab) || tab.IsSleeping || tab.WebView != webView)
        {
            webView.Dispose();
            return;
        }

        if (tab.IsIncognito)
        {
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await webView.EnsureCoreWebView2Async(env, options);
        }
        else
        {
            await webView.EnsureCoreWebView2Async(env);
        }

        if (!_tabs.Contains(tab) || tab.IsSleeping || tab.WebView != webView)
        {
            webView.Dispose();
            return;
        }

        var core = webView.CoreWebView2;
        if (core is null) return;

        core.WebMessageReceived += (_, msgArgs) =>
        {
            string msg;
            try
            {
                msg = msgArgs.TryGetWebMessageAsString();
            }
            catch
            {
                return;
            }
            if (string.IsNullOrEmpty(msg)) return;

            if (msg == "__shortcut_h")
            {
                Dispatcher.BeginInvoke(() => OpenHistoryDownloadsDrawer(showDownloads: false));
            }
            else if (msg == "__shortcut_j")
            {
                Dispatcher.BeginInvoke(() => OpenHistoryDownloadsDrawer(showDownloads: true));
            }
            else if (msg == "__shortcut_k")
            {
                Dispatcher.BeginInvoke(OpenCommandPalette);
            }
            else if (msg == "__shortcut_t")
            {
                Dispatcher.BeginInvoke(() => _ = CreateTabAsync("homepage", _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, true));
            }
            else if (msg == "__shortcut_w")
            {
                Dispatcher.BeginInvoke(() => { if (_activeTab is not null) CloseTab(_activeTab); });
            }
            else if (msg == "__shortcut_l")
            {
                Dispatcher.BeginInvoke(() => { UrlTextBox.Focus(); UrlTextBox.SelectAll(); });
            }
            else if (msg == "__shortcut_p")
            {
                Dispatcher.BeginInvoke(PrintActiveTab);
            }
            else if (msg == "__shortcut_f")
            {
                Dispatcher.BeginInvoke(() => _ = OpenFindUiAsync(toggleIfOpen: false));
            }
            else if (msg == "__shortcut_r")
            {
                Dispatcher.BeginInvoke(() => BtnReload_Click(this, new RoutedEventArgs()));
            }
            else if (msg == "__shortcut_hard_r")
            {
                Dispatcher.BeginInvoke(() => _ = HardReloadActiveTabAsync());
            }
            else if (msg == "__shortcut_esc")
            {
                Dispatcher.BeginInvoke(CloseAllOverlaysAndPopups);
            }
            else if (msg == "__shortcut_d")
            {
                Dispatcher.BeginInvoke(BookmarkCurrentTab);
            }
            else if (msg == "__shortcut_tab_next")
            {
                Dispatcher.BeginInvoke(() => SwitchRelativeTab(1));
            }
            else if (msg == "__shortcut_tab_prev")
            {
                Dispatcher.BeginInvoke(() => SwitchRelativeTab(-1));
            }
            else if (msg.StartsWith("__shortcut_tab_", StringComparison.Ordinal) &&
                     int.TryParse(msg.AsSpan("__shortcut_tab_".Length), out var tabNum))
            {
                Dispatcher.BeginInvoke(() => SwitchToTabNumber(tabNum));
            }
            else if (msg == "__nav_back")
            {
                Dispatcher.BeginInvoke(() => BtnBack_Click(this, new RoutedEventArgs()));
            }
            else if (msg == "__nav_forward")
            {
                Dispatcher.BeginInvoke(() => BtnForward_Click(this, new RoutedEventArgs()));
            }
            else if (msg == "__mouse_back" || msg == "__mouse_forward")
            {
                TriggerMouseNavigation(goBack: msg == "__mouse_back");
            }
            else if (msg.StartsWith("{", StringComparison.Ordinal))
            {
                var sourceUrl = msgArgs.Source ?? string.Empty;
                if (Uri.TryCreate(sourceUrl, UriKind.Absolute, out var msgUri) &&
                    (msgUri.Scheme == Uri.UriSchemeHttp || msgUri.Scheme == Uri.UriSchemeHttps))
                {
                    Dispatcher.BeginInvoke(() => HandleWebJsonMessage(msg, msgUri.Host, tab.IsIncognito));
                }
            }
        };

        tab.PrivacyController = await WebViewPrivacyService.ConfigureCoreWebViewAsync(
            core,
            () => ChkAdBlock.IsChecked == true,
            () => ChkBlockCookies.IsChecked == true,
            () => ChkFingerprint.IsChecked == true,
            IsUrlCompatible,
            isIncognito: tab.IsIncognito,
            initialUrl: tab.IsHome ? null : NormalizeUrl(tab.Url),
            isCookieBannerBlockerEnabled: () => ChkCookieBannerBlocker.IsChecked == true,
            onRequestBlocked: blockedUrl => Dispatcher.BeginInvoke(() =>
            {
                tab.RecordBlockedHost(blockedUrl);
                if (tab == _activeTab) UpdateSiteShieldAndExternalButtons();
            }));

        if (tab == _activeTab) ApplyProfileTrackingPrevention(core, tab.Url);

        core.DocumentTitleChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!tab.IsHome && !string.IsNullOrWhiteSpace(core.DocumentTitle))
                {
                    tab.Title = core.DocumentTitle;
                    if (!_isInitializingSession) SaveCurrentSessionState();
                }
            });
        };

        var lastNavigatingUri = tab.IsHome ? string.Empty : NormalizeUrl(tab.Url);
        tab.IsPdfDocument = !tab.IsHome && WebViewPrivacyService.IsPdfUrl(lastNavigatingUri);

        try
        {
            core.Find.MatchCountChanged += (_, _) =>
                Dispatcher.BeginInvoke(() => UpdateFindMatchCountDisplay(tab));
            core.Find.ActiveMatchIndexChanged += (_, _) =>
                Dispatcher.BeginInvoke(() => UpdateFindMatchCountDisplay(tab));
        }
        catch { }

        core.NavigationStarting += (_, navArgs) =>
        {
            lastNavigatingUri = navArgs.Uri ?? string.Empty;
            if (IsHomeSentinelUrl(lastNavigatingUri))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    tab.IsPdfDocument = false;
                    tab.IsLoading = false;
                    if (tab == _activeTab) LoadingBadge.Visibility = Visibility.Collapsed;
                });
                return;
            }

            var isPdf = WebViewPrivacyService.IsPdfUrl(lastNavigatingUri);
            var isNewPage = !navArgs.IsRedirected;
            Dispatcher.BeginInvoke(() =>
            {
                if (isNewPage)
                {
                    tab.ResetBlockedStats();
                    if (tab == _activeTab) UpdateSiteShieldAndExternalButtons();
                }
                tab.IsPdfDocument = isPdf;
                if (tab == _activeFindTab)
                {
                    _isFindSessionActive = false;
                }
                tab.IsLoading = true;
                if (tab == _activeTab)
                {
                    LoadingBadge.Visibility = Visibility.Visible;
                    ApplyProfileTrackingPrevention(core, lastNavigatingUri);
                }
            });
        };

        core.WebResourceResponseReceived += (_, respArgs) =>
        {
            try
            {
                if (respArgs.Response.StatusCode < 200 || respArgs.Response.StatusCode >= 300) return;
                if (!respArgs.Response.Headers.Contains("Content-Type")) return;
                var contentType = respArgs.Response.Headers.GetHeader("Content-Type");
                if (string.IsNullOrEmpty(contentType) ||
                    !contentType.Contains("application/pdf", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var reqUri = respArgs.Request.Uri ?? string.Empty;
                if (string.Equals(reqUri, lastNavigatingUri, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(reqUri, core.Source, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(reqUri, tab.Url, StringComparison.OrdinalIgnoreCase))
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        tab.IsPdfDocument = true;
                        try { core.Settings.AreBrowserAcceleratorKeysEnabled = true; } catch { }
                    });
                }
            }
            catch { }
        };

        core.NavigationCompleted += async (_, navArgs) =>
        {
            if (!navArgs.IsSuccess &&
                navArgs.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled &&
                navArgs.WebErrorStatus != CoreWebView2WebErrorStatus.ConnectionAborted)
            {
                ErrorLogService.LogWarning("Navigation", $"Yükleme hatası: {navArgs.WebErrorStatus} | URL: {core.Source}");
            }

            if (!tab.IsPdfDocument && WebViewPrivacyService.IsPdfUrl(core.Source))
            {
                tab.IsPdfDocument = true;
            }
            else if (!tab.IsPdfDocument && !IsUrlCompatible(core.Source))
            {
                try
                {
                    var ctRaw = await core.ExecuteScriptAsync("document.contentType");
                    if (!string.IsNullOrEmpty(ctRaw) && ctRaw.Contains("application/pdf", StringComparison.OrdinalIgnoreCase))
                    {
                        tab.IsPdfDocument = true;
                        try { core.Settings.AreBrowserAcceleratorKeysEnabled = true; } catch { }
                    }
                }
                catch { }
            }

            await Dispatcher.InvokeAsync(() =>
            {
                tab.IsLoading = false;
                tab.CanGoBack = core.CanGoBack;
                tab.CanGoForward = core.CanGoForward;
                if (IsHomeSentinelUrl(core.Source))
                {
                    tab.IsHome = true;
                    tab.IsPdfDocument = false;
                    tab.Url = "homepage";
                    tab.FaviconSource = null;
                    tab.IsPlayingAudio = false;
                    tab.Title = tab.IsIncognito ? "Gizli Sekme" : "Ana Sayfa";
                }
                else if (!string.IsNullOrWhiteSpace(core.Source) &&
                         !core.Source.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    tab.IsHome = false;
                    tab.Url = core.Source;
                    if (!string.IsNullOrWhiteSpace(core.DocumentTitle))
                    {
                        tab.Title = core.DocumentTitle;
                    }
                    if (!tab.IsIncognito && !string.IsNullOrWhiteSpace(tab.Url) && tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        RecordHistory(tab.Title, tab.Url);
                    }
                    ApplySavedSiteZoom(tab);
                }
                if (tab == _activeTab)
                {
                    LoadingBadge.Visibility = Visibility.Collapsed;
                    RefreshWebViewHosts();
                    UpdateAddressAndNavState();
                }
                if (!_isInitializingSession) SaveCurrentSessionState();
            });

            if (!tab.IsIncognito && !IsUrlCompatible(core.Source))
            {
                await TryAutofillMatchingPasswordAsync(core);
            }
        };

        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (stream is null || stream.Length == 0) return;

                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;

                await Dispatcher.InvokeAsync(() =>
                {
                    if (tab.IsHome)
                    {
                        tab.FaviconSource = null;
                        return;
                    }
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    tab.FaviconSource = bmp;
                });
            }
            catch { }
        };

        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() => tab.IsPlayingAudio = core.IsDocumentPlayingAudio);
        };

        core.SourceChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                var src = core.Source ?? string.Empty;
                if (IsHomeSentinelUrl(src))
                {
                    tab.IsHome = true;
                    tab.IsPdfDocument = false;
                    tab.Url = "homepage";
                    tab.FaviconSource = null;
                    tab.IsPlayingAudio = false;
                    tab.Title = tab.IsIncognito ? "Gizli Sekme" : "Ana Sayfa";
                }
                else if (!string.IsNullOrWhiteSpace(src) &&
                         !src.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
                {
                    tab.IsHome = false;
                    tab.Url = src;
                    if (!string.IsNullOrWhiteSpace(core.DocumentTitle))
                    {
                        tab.Title = core.DocumentTitle;
                    }
                }
                tab.CanGoBack = core.CanGoBack;
                tab.CanGoForward = core.CanGoForward;
                if (tab == _activeTab)
                {
                    RefreshWebViewHosts();
                    UpdateAddressAndNavState();
                }
            });
        };

        core.HistoryChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                tab.CanGoBack = core.CanGoBack;
                tab.CanGoForward = core.CanGoForward;
                if (tab == _activeTab)
                {
                    UpdateAddressAndNavState();
                }
            });
        };

        core.NewWindowRequested += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var targetUrl = args.Uri ?? string.Empty;
                var newTab = await CreateTabForNewWindowAsync(targetUrl, tab.GroupId, tab.IsIncognito, core.Environment);
                if (newTab?.WebView?.CoreWebView2 is not null)
                {
                    args.NewWindow = newTab.WebView.CoreWebView2;
                    args.Handled = true;
                }
            }
            catch
            {
                // Hata durumunda WebView2 varsayılan pencere davranışına düşsün
            }
            finally
            {
                deferral.Complete();
            }
        };

        core.WindowCloseRequested += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_tabs.Contains(tab) && !tab.IsPinned)
                {
                    CloseTab(tab);
                }
            });
        };

        core.PermissionRequested += (_, permArgs) =>
        {
            if (permArgs.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads)
            {
                permArgs.State = CoreWebView2PermissionState.Allow;
            }
        };

        core.ProcessFailed += (_, pfArgs) =>
        {
            ErrorLogService.LogError(
                "WebView2.ProcessFailed",
                $"Kind={pfArgs.ProcessFailedKind}, Reason={pfArgs.Reason}, ExitCode={pfArgs.ExitCode}, Url={core.Source}");
        };

        core.IsMutedChanged += (_, _) => Dispatcher.BeginInvoke(() => tab.IsMuted = core.IsMuted);

        if (_isGlobalMuteActive)
        {
            core.IsMuted = true;
            tab.IsMuted = true;
        }

        webView.ZoomFactorChanged += (_, _) =>
        {
            if (_suppressZoomSave || tab.IsHome || tab.IsIncognito) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (tab.WebView is not null && !tab.IsHome)
                {
                    PersistSiteZoomForTab(tab, tab.WebView.ZoomFactor);
                }
            });
        };

        core.ContextMenuRequested += (_, args) => AttachRichContextMenu(core, args);

        core.DownloadStarting += (_, args) =>
        {
            var op = args.DownloadOperation;
            var resultFilePath = args.ResultFilePath;
            if (string.IsNullOrWhiteSpace(resultFilePath))
            {
                resultFilePath = Path.Combine(
                    SessionStorageService.GetDownloadsFolder(),
                    $"indirme_{DateTime.Now:yyyyMMdd_HHmmss}");
                args.ResultFilePath = resultFilePath;
            }
            else
            {
                try
                {
                    var dir = Path.GetDirectoryName(resultFilePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                }
                catch { }
            }

            var fileName = Path.GetFileName(resultFilePath);
            _lastDownloadPath = resultFilePath;

            DownloadFileNameText.Text = fileName;
            DownloadProgressBar.Value = 0;
            DownloadPercentText.Text = "%0";
            BtnOpenDownloadFolder.Visibility = Visibility.Collapsed;
            DownloadPill.Visibility = Visibility.Visible;

            var finalized = false;
            EventHandler<object>? onBytesChanged = null;
            EventHandler<object>? onStateChanged = null;

            void HandleDownloadState()
            {
                if (finalized) return;

                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    finalized = true;
                    op.BytesReceivedChanged -= onBytesChanged;
                    op.StateChanged -= onStateChanged;

                    _lastDownloadPath = resultFilePath;
                    DownloadFileNameText.Text = fileName;
                    DownloadProgressBar.Value = 100;
                    DownloadPercentText.Text = "Tamam";
                    BtnOpenDownloadFolder.Visibility = Visibility.Visible;
                    DownloadPill.Visibility = Visibility.Visible;

                    if (!tab.IsIncognito)
                    {
                        var rec = new DownloadRecord
                        {
                            FileName = fileName,
                            SavePath = resultFilePath,
                            TotalBytes = (long)(op.TotalBytesToReceive ?? (ulong)Math.Max(0, op.BytesReceived)),
                            DownloadedAt = DateTime.Now,
                            State = "Tamamlandı"
                        };
                        _sessionData.Downloads.Insert(0, rec);
                        if (_sessionData.Downloads.Count > 200) _sessionData.Downloads.RemoveAt(_sessionData.Downloads.Count - 1);
                        _downloads.Insert(0, rec);
                        if (_downloads.Count > 200) _downloads.RemoveAt(_downloads.Count - 1);
                        SaveCurrentSessionState();
                    }
                }
                else if (op.State == CoreWebView2DownloadState.Interrupted)
                {
                    finalized = true;
                    op.BytesReceivedChanged -= onBytesChanged;
                    op.StateChanged -= onStateChanged;

                    if (op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled)
                    {
                        DownloadPercentText.Text = "İptal";
                        DownloadPill.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        ErrorLogService.LogError("Download", $"İndirme kesildi: Dosya={fileName}, Sebep={op.InterruptReason}, Uri={op.Uri}");
                        DownloadPercentText.Text = "Hata";
                        DownloadPill.ToolTip = $"İndirme kesildi: {op.InterruptReason}";
                        DownloadPill.Visibility = Visibility.Visible;
                    }
                }
            }

            onBytesChanged = (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (finalized) return;
                    var total = (long)(op.TotalBytesToReceive ?? 0);
                    var received = op.BytesReceived;
                    var percent = total > 0 ? (int)Math.Clamp(Math.Round((double)received * 100 / total), 0, 100) : 0;
                    DownloadProgressBar.Value = percent;
                    DownloadPercentText.Text = total > 0 ? $"%{percent}" : "...";
                });
            };

            onStateChanged = (_, _) => Dispatcher.BeginInvoke(HandleDownloadState);

            op.BytesReceivedChanged += onBytesChanged;
            op.StateChanged += onStateChanged;

            if (op.State != CoreWebView2DownloadState.InProgress)
            {
                HandleDownloadState();
            }
        };
    }

    private async Task TryAutofillMatchingPasswordAsync(CoreWebView2 core)
    {
        var currentUrl = core.Source ?? string.Empty;
        if (string.IsNullOrWhiteSpace(currentUrl) || _sessionData.SavedPasswords.Count == 0) return;
        if (!Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var match = _sessionData.SavedPasswords.FirstOrDefault(p =>
        {
            if (string.IsNullOrWhiteSpace(p.Site)) return false;
            var savedHost = Uri.TryCreate(p.Site.Trim(), UriKind.Absolute, out var savedUri) && !string.IsNullOrWhiteSpace(savedUri.Host)
                ? savedUri.Host
                : p.Site.Trim();
            return WebViewPrivacyService.IsHostOrSubdomain(uri.Host, savedHost);
        });

        if (match is null) return;
        await InjectCredentialsAsync(core, match);
    }

    private static async Task InjectCredentialsAsync(CoreWebView2 core, SavedPasswordItem item)
    {
        var userJson = JsonSerializer.Serialize(item.Username);
        var passJson = JsonSerializer.Serialize(item.Password);
        var script = $$"""
            (() => {
              const passInput = document.querySelector('input[type="password"]');
              if (!passInput) return;
              const form = passInput.form || document;
              const userInput = form.querySelector('input[type="email"], input[type="text"], input[name*="user"], input[name*="mail"]');
              if (userInput && !userInput.value) {
                userInput.value = {{userJson}};
                userInput.dispatchEvent(new Event('input', { bubbles: true }));
              }
              if (!passInput.value) {
                passInput.value = {{passJson}};
                passInput.dispatchEvent(new Event('input', { bubbles: true }));
              }
            })();
            """;
        try { await core.ExecuteScriptAsync(script); } catch { }
    }

    private async void SwitchToTab(BrowserTabItem tab)
    {
        try
        {
            if (_splitTab == tab && _activeTab is not null && _activeTab != tab && !_activeTab.IsHome)
            {
                _splitTab = _activeTab;
            }
            if (_activeTab != tab)
            {
                StopActiveFindSession(hideFindBar: true);
            }
            if (_activeTab is not null)
            {
                _activeTab.IsSelected = false;
                _activeTab.LastActiveAt = DateTime.Now;
            }
            _activeTab = tab;
            _activeTab.IsSelected = true;
            _activeTab.LastActiveAt = DateTime.Now;

            if (_activeTab.IsSleeping)
            {
                await WakeTabAsync(_activeTab);
            }

            if (_activeTab != tab || !_tabs.Contains(tab)) return;
            RefreshWebViewHosts();
            RefreshTabBarVisibility();
            UpdateAddressAndNavState();
            ApplyProfileTrackingPrevention(_activeTab.WebView?.CoreWebView2, _activeTab.Url);
        }
        catch { }
    }

    private void SleepTab(BrowserTabItem tab)
    {
        if (tab.IsHome || tab.IsSleeping || tab.IsPinned) return;
        if (_splitTab == tab) _splitTab = null;
        tab.IsSleeping = true;
        tab.IsPlayingAudio = false;
        if (tab.WebView is not null)
        {
            if (tab.WebView.Parent is Grid parent) parent.Children.Remove(tab.WebView);
            tab.WebView.Dispose();
            tab.WebView = null;
        }
        tab.PrivacyController = null;
    }

    private async Task WakeTabAsync(BrowserTabItem tab)
    {
        if (!tab.IsSleeping) return;
        tab.IsSleeping = false;
        var webView = new WebView2 { Visibility = Visibility.Collapsed };
        tab.WebView = webView;
        Grid.SetRow(webView, 1);
        Grid.SetColumn(webView, 0);
        WebAreaGrid.Children.Add(webView);
        await InitializeWebViewForTabAsync(tab);
        if (!_tabs.Contains(tab) || tab.IsSleeping || tab.WebView != webView) return;
        if (!tab.IsHome && Uri.TryCreate(NormalizeUrl(tab.Url), UriKind.Absolute, out var uri))
        {
            webView.CoreWebView2?.Navigate(uri.ToString());
        }
    }

    private void RecordHistory(string title, string url)
    {
        var last = _sessionData.History.FirstOrDefault();
        if (last is not null && string.Equals(last.Url, url, StringComparison.OrdinalIgnoreCase) &&
            (DateTime.Now - last.VisitedAt).TotalSeconds < 10)
        {
            last.Title = title;
            return;
        }

        var entry = new HistoryEntry { Title = string.IsNullOrWhiteSpace(title) ? url : title, Url = url, VisitedAt = DateTime.Now };
        _sessionData.History.Insert(0, entry);
        if (_sessionData.History.Count > 500) _sessionData.History.RemoveAt(_sessionData.History.Count - 1);
        RefreshFilteredHistory();
    }

    private void RefreshWebViewHosts()
    {
        foreach (var t in _tabs)
        {
            if (t.WebView is not null) t.WebView.Visibility = Visibility.Collapsed;
        }

        if (_activeTab is null) return;

        ApplyActiveTabVisualMode(_activeTab.IsIncognito);

        if (_activeTab.IsHome)
        {
            if (_activeTab.IsIncognito)
            {
                HomePageOverlay.Visibility = Visibility.Collapsed;
                IncognitoHomeOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                IncognitoHomeOverlay.Visibility = Visibility.Collapsed;
                HomePageOverlay.Visibility = Visibility.Visible;
            }
        }
        else
        {
            HomePageOverlay.Visibility = Visibility.Collapsed;
            IncognitoHomeOverlay.Visibility = Visibility.Collapsed;
            if (_activeTab.WebView is not null)
            {
                Grid.SetRow(_activeTab.WebView, 1);
                Grid.SetColumn(_activeTab.WebView, 0);
                _activeTab.WebView.Visibility = Visibility.Visible;
            }
        }

        if (_splitTab is not null && _splitTab != _activeTab && _splitTab.WebView is not null)
        {
            if (_splitTab.IsHome)
            {
                _splitTab.IsHome = false;
                _splitTab.Url = "https://www.google.com";
                _splitTab.Title = "Google";
                _splitTab.WebView.CoreWebView2?.Navigate("https://www.google.com");
            }
            Grid.SetRow(_splitTab.WebView, 1);
            Grid.SetColumn(_splitTab.WebView, 2);
            _splitTab.WebView.Visibility = Visibility.Visible;
            if (SplitColumn.Width.Value == 0)
            {
                SplitColumn.Width = new GridLength(1, GridUnitType.Star);
            }
            SplitDivider.Visibility = Visibility.Visible;
            SplitHeaderLeft.Visibility = Visibility.Visible;
            SplitHeaderRight.Visibility = Visibility.Visible;
            SplitLeftTitleText.Text = $"Sol: {_activeTab.Title}";
            SplitRightTitleText.Text = $"Sağ: {_splitTab.Title}";
            BtnSplitScreen.ToolTip = "Bölünmüş Ekran Açık (Kapatmak için tıklayın)";
        }
        else
        {
            SplitColumn.Width = new GridLength(0);
            SplitDivider.Visibility = Visibility.Collapsed;
            SplitHeaderLeft.Visibility = Visibility.Collapsed;
            SplitHeaderRight.Visibility = Visibility.Collapsed;
            BtnSplitScreen.ToolTip = "Bölünmüş Ekran (Yan Yana 2 Sekme)";
        }
        WebAreaGrid.UpdateLayout();
    }

    private void SetAddressBoxText(string text)
    {
        _suppressUrlTextChanged = true;
        UrlTextBox.Text = text;
        _suppressUrlTextChanged = false;
    }

    private void UpdateAddressAndNavState()
    {
        if (_activeTab is null) return;
        SetAddressBoxText(_activeTab.IsHome ? string.Empty : _activeTab.Url);
        BtnBack.IsEnabled = _activeTab.CanGoBack;
        BtnForward.IsEnabled = _activeTab.CanGoForward;
        LoadingBadge.Visibility = _activeTab.IsLoading ? Visibility.Visible : Visibility.Collapsed;

        if (UrlSecurityBadge is not null)
        {
            if (_activeTab.IsHome || string.IsNullOrWhiteSpace(_activeTab.Url))
            {
                UrlSecurityBadge.Visibility = Visibility.Collapsed;
            }
            else if (_activeTab.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                UrlSecurityIcon.Text = "🔒";
                UrlSecurityBadge.ToolTip = "Güvenli HTTPS Bağlantısı";
                UrlSecurityBadge.Visibility = Visibility.Visible;
            }
            else
            {
                UrlSecurityIcon.Text = "ⓘ";
                UrlSecurityBadge.ToolTip = "Güvenli Olmayan HTTP Bağlantısı";
                UrlSecurityBadge.Visibility = Visibility.Visible;
            }
        }
        UpdateSiteShieldAndExternalButtons();
        UpdateZoomBadge();
    }

    private void UpdateZoomBadge()
    {
        if (BtnZoomBadge is null) return;
        if (_activeTab is null || _activeTab.IsHome || _activeTab.WebView is null)
        {
            BtnZoomBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var zoom = _activeTab.WebView.ZoomFactor;
        var percent = (int)Math.Round(zoom * 100);
        if (percent == 100 || percent <= 0)
        {
            BtnZoomBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            BtnZoomBadge.Content = $"🔍 %{percent}";
            BtnZoomBadge.Visibility = Visibility.Visible;
        }
    }

    private void BtnResetZoom_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView is not null)
        {
            SetActiveTabZoom(1.0);
        }
        else
        {
            UpdateZoomBadge();
        }
    }

    private void SetActiveTabZoom(double targetZoom, bool persist = true)
    {
        if (_activeTab?.WebView is null) return;
        var clamped = Math.Round(Math.Clamp(targetZoom, 0.3, 3.0), 2);
        _suppressZoomSave = true;
        try
        {
            _activeTab.WebView.ZoomFactor = clamped;
        }
        finally
        {
            _suppressZoomSave = false;
        }
        if (persist && !_activeTab.IsIncognito && !_activeTab.IsHome)
        {
            PersistSiteZoomForTab(_activeTab, clamped);
        }
        UpdateZoomBadge();
    }

    private void PersistSiteZoomForTab(BrowserTabItem tab, double zoom)
    {
        var siteKey = WebViewPrivacyService.NormalizeSiteKey(tab.Url);
        if (string.IsNullOrEmpty(siteKey)) return;

        var rounded = Math.Round(Math.Clamp(zoom, 0.3, 3.0), 2);
        if (Math.Abs(rounded - 1.0) < 0.01)
        {
            if (_sessionData.SiteZoomLevels.Remove(siteKey))
            {
                UpdateSiteZoomResetButton();
                if (!_isInitializingSession) SaveCurrentSessionState();
            }
        }
        else
        {
            if (!_sessionData.SiteZoomLevels.TryGetValue(siteKey, out var existing) || Math.Abs(existing - rounded) >= 0.01)
            {
                _sessionData.SiteZoomLevels[siteKey] = rounded;
                UpdateSiteZoomResetButton();
                if (!_isInitializingSession) SaveCurrentSessionState();
            }
        }
        if (tab == _activeTab) UpdateZoomBadge();
    }

    private void ApplySavedSiteZoom(BrowserTabItem tab)
    {
        if (tab.WebView is null || tab.IsHome || tab.IsIncognito) return;
        var siteKey = WebViewPrivacyService.NormalizeSiteKey(tab.Url);
        var desiredZoom = !string.IsNullOrEmpty(siteKey) && _sessionData.SiteZoomLevels.TryGetValue(siteKey, out var saved)
            ? Math.Clamp(saved, 0.3, 3.0)
            : 1.0;

        if (Math.Abs(tab.WebView.ZoomFactor - desiredZoom) < 0.01) return;
        _suppressZoomSave = true;
        try
        {
            tab.WebView.ZoomFactor = desiredZoom;
        }
        finally
        {
            _suppressZoomSave = false;
        }
        if (tab == _activeTab) UpdateZoomBadge();
    }

    private void UpdateSiteZoomResetButton()
    {
        if (BtnResetAllSiteZooms is null) return;
        BtnResetAllSiteZooms.Content = $"🔍 Site Zoom Hafızasını Sıfırla ({_sessionData.SiteZoomLevels.Count})";
    }

    private void BtnResetAllSiteZooms_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.SiteZoomLevels.Clear();
        foreach (var t in _tabs)
        {
            if (t.WebView is not null && !t.IsHome)
            {
                _suppressZoomSave = true;
                try { t.WebView.ZoomFactor = 1.0; } finally { _suppressZoomSave = false; }
            }
        }
        UpdateZoomBadge();
        UpdateSiteZoomResetButton();
        SaveCurrentSessionState();
    }

    private async void CloseTab(BrowserTabItem tab)
    {
        if (tab.IsPinned) return;
        if (!tab.IsIncognito)
        {
            _closedTabs.Push(new SavedTabState
            {
                Url = tab.Url,
                Title = tab.Title,
                IsHome = tab.IsHome,
                GroupId = tab.GroupId
            });
            BtnRestoreTab.Visibility = Visibility.Visible;
        }

        if (_splitTab == tab)
        {
            _splitTab = null;
        }
        if (_activeFindTab == tab)
        {
            StopActiveFindSession(hideFindBar: true);
        }

        var idx = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        _incognitoTabs.Remove(tab);
        foreach (var g in _groups) g.Tabs.Remove(tab);

        if (tab.WebView is not null)
        {
            if (tab.WebView.Parent is Grid parent) parent.Children.Remove(tab.WebView);
            tab.WebView.Dispose();
            tab.WebView = null;
        }
        tab.PrivacyController = null;

        if (_tabs.Count == 0)
        {
            await CreateTabAsync("homepage", "general", isIncognito: false, switchTo: true);
            return;
        }

        if (_activeTab == tab)
        {
            SwitchToTab(_tabs[Math.Clamp(idx - 1, 0, _tabs.Count - 1)]);
        }
        else
        {
            RefreshWebViewHosts();
            RefreshTabBarVisibility();
        }
        if (!_isInitializingSession) SaveCurrentSessionState();
    }

    private void NavigateActiveTab(string input)
    {
        SuggestionsPopup.IsOpen = false;
        FinanceSuggestionsPopup.IsOpen = false;
        if (_activeTab is null) return;
        var trimmed = input.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        if (string.Equals(trimmed, "homepage", StringComparison.OrdinalIgnoreCase))
        {
            StopActiveFindSession(hideFindBar: true);
            _activeTab.IsHome = true;
            _activeTab.IsPdfDocument = false;
            _activeTab.Url = "homepage";
            _activeTab.FaviconSource = null;
            _activeTab.IsPlayingAudio = false;
            _activeTab.Title = _activeTab.IsIncognito ? "Gizli Sekme" : "Ana Sayfa";
            if (_activeTab.WebView?.CoreWebView2 is { } homeCore && !IsHomeSentinelUrl(homeCore.Source))
            {
                homeCore.Navigate(HomeSentinelUrl);
            }
            RefreshWebViewHosts();
            UpdateAddressAndNavState();
            return;
        }

        var targetUrl = NormalizeUrl(trimmed);
        _activeTab.IsHome = false;
        _activeTab.Url = targetUrl;
        if (Uri.TryCreate(targetUrl, UriKind.Absolute, out var parsedUri) && !string.IsNullOrWhiteSpace(parsedUri.Host))
        {
            _activeTab.Title = parsedUri.Host.Replace("www.", string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        RefreshWebViewHosts();
        UpdateSiteShieldAndExternalButtons();
        _ = NavigateTabWithPolicyAsync(_activeTab, targetUrl);
    }

    private async Task NavigateTabWithPolicyAsync(BrowserTabItem tab, string targetUrl)
    {
        if (tab.PrivacyController is not null)
        {
            await tab.PrivacyController.PrepareForNavigationAsync(targetUrl);
        }
        if (!_tabs.Contains(tab) || tab.IsSleeping) return;
        tab.WebView?.CoreWebView2?.Navigate(targetUrl);
    }

    private static string NormalizeUrl(string input)
    {
        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
            input.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return input;
        }

        if (input.Contains('.') && !input.Contains(' '))
        {
            return "https://" + input;
        }

        return "https://www.google.com/search?q=" + Uri.EscapeDataString(input);
    }

    private void ApplyActiveTabVisualMode(bool isIncognito)
    {
        IncognitoBadge.Visibility = isIncognito ? Visibility.Visible : Visibility.Collapsed;
        if (isIncognito)
        {
            Resources["AppBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#16131C"));
            Resources["BarBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#211C2B"));
            Resources["SurfaceBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2D263B"));
            Resources["HoverBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3D3352"));
            Resources["BorderBrushSubtle"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#43385C"));
            Resources["TextPrimaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F3E8FF"));
            Resources["TextSecondaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C4B5FD"));
            Resources["AccentBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A855F7"));
        }
        else
        {
            ApplyTheme(_sessionData.IsDarkTheme);
        }
    }

    private void ApplyTheme(bool isDark)
    {
        _sessionData.IsDarkTheme = isDark;
        try
        {
            Wpf.Ui.Appearance.ApplicationThemeManager.Apply(
                isDark ? Wpf.Ui.Appearance.ApplicationTheme.Dark : Wpf.Ui.Appearance.ApplicationTheme.Light,
                Wpf.Ui.Controls.WindowBackdropType.Mica,
                updateAccent: true);
        }
        catch { }
        if (isDark)
        {
            Resources["AppBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CC121214"));
            Resources["BarBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E018181B"));
            Resources["SurfaceBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E6242429"));
            Resources["HoverBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34343D"));
            Resources["BorderBrushSubtle"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E2E36"));
            Resources["TextPrimaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F4F4F5"));
            Resources["TextSecondaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A1A1AA"));
            Resources["AccentBrush"] = ResolveAccentBrush(isDark);
            Resources["ClockDisplayBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#050608"));
            Resources["ClockLedBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00FFAA"));
            Resources["ClockLedColor"] = (Color)ColorConverter.ConvertFromString("#00FFAA");
        }
        else
        {
            Resources["AppBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCF4F4F7"));
            Resources["BarBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E6FFFFFF"));
            Resources["SurfaceBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E6E2E8F0"));
            Resources["HoverBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
            Resources["BorderBrushSubtle"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
            Resources["TextPrimaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            Resources["TextSecondaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B"));
            Resources["AccentBrush"] = ResolveAccentBrush(isDark);
            Resources["ClockDisplayBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A"));
            Resources["ClockLedBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#38BDF8"));
            Resources["ClockLedColor"] = (Color)ColorConverter.ConvertFromString("#38BDF8");
        }
        UpdatePrayerCountdown(DateTime.Now);
        ApplyDashboardBackground();
    }

    private SolidColorBrush ResolveAccentBrush(bool isDark)
    {
        var fallback = isDark ? "#00B37E" : "#0284C7";
        var raw = string.IsNullOrWhiteSpace(_sessionData.AccentColorHex) ? fallback : _sessionData.AccentColorHex.Trim();
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(raw));
        }
        catch
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallback));
        }
    }

    private void BtnPickAccentColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex) return;
        _sessionData.AccentColorHex = hex;
        if (AccentHexBox is not null) AccentHexBox.Text = hex;
        ApplyTheme(_sessionData.IsDarkTheme);
        SaveCurrentSessionState();
    }

    private void BtnApplyCustomAccentColor_Click(object sender, RoutedEventArgs e)
    {
        var raw = AccentHexBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            BtnResetAccentColor_Click(sender, e);
            return;
        }
        if (!raw.StartsWith('#')) raw = "#" + raw;
        try
        {
            _ = (Color)ColorConverter.ConvertFromString(raw);
        }
        catch
        {
            MessageBox.Show("Geçerli bir hex renk kodu girin (örn: #8B5CF6).", "Vurgu Rengi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _sessionData.AccentColorHex = raw;
        ApplyTheme(_sessionData.IsDarkTheme);
        SaveCurrentSessionState();
    }

    private void BtnResetAccentColor_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.AccentColorHex = string.Empty;
        if (AccentHexBox is not null) AccentHexBox.Clear();
        ApplyTheme(_sessionData.IsDarkTheme);
        SaveCurrentSessionState();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        System.Windows.Interop.HwndSource.FromHwnd(handle)?.AddHook(MainWindow_WndProc);
        _clipboardListenerRegistered = AddClipboardFormatListener(handle);
        CaptureClipboardText();
    }

    private IntPtr MainWindow_WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_CLIPBOARDUPDATE = 0x031D;
        const int WM_APPCOMMAND = 0x0319;
        const int APPCOMMAND_BROWSER_BACKWARD = 1;
        const int APPCOMMAND_BROWSER_FORWARD = 2;

        if (msg == WM_CLIPBOARDUPDATE)
        {
            Dispatcher.BeginInvoke(CaptureClipboardText);
            return IntPtr.Zero;
        }

        if (msg != WM_APPCOMMAND) return IntPtr.Zero;

        var cmd = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
        if (cmd != APPCOMMAND_BROWSER_BACKWARD && cmd != APPCOMMAND_BROWSER_FORWARD) return IntPtr.Zero;

        handled = true;
        TriggerMouseNavigation(goBack: cmd == APPCOMMAND_BROWSER_BACKWARD);
        return new IntPtr(1);
    }

    private void CaptureClipboardText()
    {
        try
        {
            if (!Clipboard.ContainsText()) return;
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20000) return;

            var existing = _clipboardHistory.FirstOrDefault(x => string.Equals(x.Text, text, StringComparison.Ordinal));
            if (existing is not null)
            {
                _clipboardHistory.Remove(existing);
            }
            _clipboardHistory.Insert(0, new ClipboardHistoryEntry
            {
                Text = text,
                CopiedAtText = DateTime.Now.ToString("HH:mm:ss")
            });
            while (_clipboardHistory.Count > 30)
            {
                _clipboardHistory.RemoveAt(_clipboardHistory.Count - 1);
            }
        }
        catch { }
    }

    /// <summary>
    /// Fare ileri/geri tuşu birden fazla kaynaktan (WPF, WebView betiği, WM_APPCOMMAND) gelebilir;
    /// tek basışın tek gezinme sayılması için 500 ms içindeki tekrarlar yok sayılır.
    /// </summary>
    private void TriggerMouseNavigation(bool goBack)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastMouseNavAt).TotalMilliseconds < 500) return;
        _lastMouseNavAt = now;

        if (goBack)
        {
            Dispatcher.BeginInvoke(() => BtnBack_Click(this, new RoutedEventArgs()));
        }
        else
        {
            Dispatcher.BeginInvoke(() => BtnForward_Click(this, new RoutedEventArgs()));
        }
    }

    private void ComponentDispatcher_ThreadFilterMessage(ref System.Windows.Interop.MSG msg, ref bool handled)
    {
        if (!IsVisible || !IsActive) return;

        const int WM_KEYDOWN = 0x0100;
        const int WM_XBUTTONDOWN = 0x020B;
        const int WM_APPCOMMAND = 0x0319;
        const int APPCOMMAND_BROWSER_BACKWARD = 1;
        const int APPCOMMAND_BROWSER_FORWARD = 2;

        if (msg.message == WM_KEYDOWN && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var vk = (int)msg.wParam;
            if (vk == 'H')
            {
                handled = true;
                Dispatcher.BeginInvoke(() => OpenHistoryDownloadsDrawer(showDownloads: false));
                return;
            }
            if (vk == 'J')
            {
                handled = true;
                Dispatcher.BeginInvoke(() => OpenHistoryDownloadsDrawer(showDownloads: true));
                return;
            }
            if (vk == 'K')
            {
                handled = true;
                Dispatcher.BeginInvoke(OpenCommandPalette);
                return;
            }
            if (vk == 'P')
            {
                handled = true;
                Dispatcher.BeginInvoke(PrintActiveTab);
                return;
            }
            if (vk == 'F')
            {
                handled = true;
                Dispatcher.BeginInvoke(() => _ = OpenFindUiAsync(toggleIfOpen: false));
                return;
            }
        }

        if (msg.message == WM_XBUTTONDOWN)
        {
            var xButton = (int)((msg.wParam.ToInt64() >> 16) & 0xFFFF);
            if (xButton == 1 || xButton == 2)
            {
                handled = true;
                TriggerMouseNavigation(goBack: xButton == 1);
            }
        }
        else if (msg.message == WM_APPCOMMAND)
        {
            var cmd = (int)((msg.lParam.ToInt64() >> 16) & 0x0FFF);
            if (cmd == APPCOMMAND_BROWSER_BACKWARD || cmd == APPCOMMAND_BROWSER_FORWARD)
            {
                handled = true;
                TriggerMouseNavigation(goBack: cmd == APPCOMMAND_BROWSER_BACKWARD);
            }
        }
    }

    // --- ADRES ÇUBUĞU VE ANA SAYFA ARAMA ÖNERİLERİ ---

    private async Task<List<string>> BuildCombinedSuggestionsAsync(string text)
    {
        var list = new List<string>();
        foreach (var bm in _bookmarks)
        {
            if (bm.Title.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                bm.Url.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(bm.Url);
            }
        }

        if (_activeTab?.IsIncognito == true)
        {
            return list.Take(8).ToList();
        }

        var google = await DashboardApiService.FetchSearchSuggestionsAsync(text);
        foreach (var item in google)
        {
            if (!list.Contains(item, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(item);
            }
        }
        return list.Take(8).ToList();
    }

    private void CancelPendingSuggestions()
    {
        _suggestCts?.Cancel();
        _suggestCts?.Dispose();
        _suggestCts = null;
    }

    private async void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUrlTextChanged || !UrlTextBox.IsFocused) return;
        var text = UrlTextBox.Text.Trim();
        if (text.Length < 2 || text.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            CancelPendingSuggestions();
            SuggestionsPopup.IsOpen = false;
            return;
        }

        CancelPendingSuggestions();
        _suggestCts = new CancellationTokenSource();
        var token = _suggestCts.Token;

        try
        {
            await Task.Delay(180, token);
            var suggestions = await BuildCombinedSuggestionsAsync(text);
            if (token.IsCancellationRequested) return;

            if (suggestions.Count > 0 && UrlTextBox.IsFocused)
            {
                SuggestionsListBox.ItemsSource = suggestions;
                SuggestionsPopup.IsOpen = true;
            }
            else
            {
                SuggestionsPopup.IsOpen = false;
            }
        }
        catch (TaskCanceledException) { }
    }

    private void SuggestionsListBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (SuggestionsListBox.SelectedItem is string selected)
        {
            NavigateActiveTab(selected);
        }
    }

    private void SuggestionsListBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SuggestionsListBox.SelectedItem is string selected)
        {
            NavigateActiveTab(selected);
        }
        else if (e.Key == Key.Tab && SuggestionsListBox.SelectedItem is string tabSel)
        {
            e.Handled = true;
            SetAddressBoxText(tabSel);
            UrlTextBox.CaretIndex = tabSel.Length;
            SuggestionsPopup.IsOpen = false;
            UrlTextBox.Focus();
        }
    }

    private void UrlTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!SuggestionsListBox.IsKeyboardFocusWithin)
            {
                SuggestionsPopup.IsOpen = false;
            }
        }));
    }

    // --- GEMİNİ ASİSTAN & SAYFA ÖZETLEME ---

    private async Task EnsureGeminiPanelOpenAsync()
    {
        GeminiDrawer.Visibility = Visibility.Visible;
        if (_geminiInitTask is not null)
        {
            await _geminiInitTask;
            return;
        }

        _geminiInitTask = InitializeGeminiWebViewAsync();
        try
        {
            await _geminiInitTask;
        }
        catch
        {
            _geminiInitTask = null;
            throw;
        }
    }

    private async Task InitializeGeminiWebViewAsync()
    {
        var env = _defaultEnv ?? await CoreWebView2Environment.CreateAsync(
            null, SessionStorageService.GetUserDataFolder(false));
        await GeminiWebView.EnsureCoreWebView2Async(env);
        if (GeminiWebView.CoreWebView2 is not null)
        {
            _geminiPrivacyController = await WebViewPrivacyService.ConfigureCoreWebViewAsync(
                GeminiWebView.CoreWebView2,
                () => ChkAdBlock.IsChecked == true,
                () => ChkBlockCookies.IsChecked == true,
                () => ChkFingerprint.IsChecked == true,
                IsUrlCompatible,
                initialUrl: "https://gemini.google.com/app");
            GeminiWebView.CoreWebView2.Navigate("https://gemini.google.com/app");
        }
    }

    private async void BtnGeminiToggle_Click(object sender, RoutedEventArgs e)
    {
        if (GeminiDrawer.Visibility == Visibility.Visible)
        {
            GeminiDrawer.Visibility = Visibility.Collapsed;
        }
        else
        {
            await EnsureGeminiPanelOpenAsync();
        }
    }

    private async void BtnSummarizePage_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView?.CoreWebView2 is null || _activeTab.IsHome)
        {
            MessageBox.Show("Özetlemek için önce bir web sayfası açın.", "Sayfayı Özetle", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var prompt = $"Bu web sayfasını Türkçe olarak maddeler halinde özetle: {_activeTab.Url}";
        await EnsureGeminiPanelOpenAsync();

        var promptJson = JsonSerializer.Serialize(prompt);
        var sent = false;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (GeminiWebView.CoreWebView2 is not null)
            {
                var injectScript = $$"""
                    (() => {
                      const editor = document.querySelector('rich-textarea .ql-editor, div[contenteditable="true"][role="textbox"], div[contenteditable="true"], textarea');
                      if (!editor) return 'not-ready';
                      editor.focus();
                      if (editor.tagName === 'TEXTAREA') {
                        editor.value = {{promptJson}};
                        editor.dispatchEvent(new Event('input', { bubbles: true }));
                      } else {
                        const sel = window.getSelection();
                        const range = document.createRange();
                        range.selectNodeContents(editor);
                        sel.removeAllRanges();
                        sel.addRange(range);
                        document.execCommand('insertText', false, {{promptJson}});
                      }
                      setTimeout(() => {
                        const sendBtn = document.querySelector('button[aria-label*="Gönder"], button[aria-label*="Send"], button.send-button, button[data-test-id="send-button"]');
                        if (sendBtn && !sendBtn.disabled) {
                          sendBtn.click();
                        } else {
                          editor.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true }));
                        }
                      }, 220);
                      return 'ok';
                    })();
                    """;
                var res = await GeminiWebView.CoreWebView2.ExecuteScriptAsync(injectScript);
                if (res.Contains("ok", StringComparison.Ordinal))
                {
                    sent = true;
                    break;
                }
            }
            await Task.Delay(500);
        }

        if (!sent)
        {
            Clipboard.SetText(prompt);
            MessageBox.Show(
                "Gemini sohbet kutusu henüz hazır değil (oturum açmanız gerekebilir). İstem panoya kopyalandı.",
                "✨ Sayfayı Özetle",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    // --- DASHBOARD: KONUM, YER İMLERİ, HATIRLATICILAR, NOTLAR ---

    private void BtnChangeLocation_Click(object sender, RoutedEventArgs e)
    {
        LocSearchBox.Clear();
        LocationResultsList.ItemsSource = null;
        WebAreaGrid.Visibility = Visibility.Hidden;
        LocationModalOverlay.Visibility = Visibility.Visible;
        LocSearchBox.Focus();
    }

    private void BtnCloseLocationModal_Click(object sender, RoutedEventArgs e)
    {
        LocationModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private async void BtnSearchLocation_Click(object sender, RoutedEventArgs e) => await PerformLocationSearchAsync();

    private async void BtnAutoLocate_Click(object sender, RoutedEventArgs e)
    {
        var detected = await DashboardApiService.AutoDetectLocationAsync();
        if (detected is null)
        {
            MessageBox.Show("Konum otomatik algılanamadı. Lütfen listeden arayın.", "Konum", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _sessionData.Location = new LocationConfig
        {
            DisplayName = detected.DisplayName,
            Latitude = detected.Latitude,
            Longitude = detected.Longitude
        };
        LocationModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        SaveCurrentSessionState();
        await RefreshWeatherAndPrayerAsync();
        _ = CheckForUpdatesOnStartupAsync();
    }

    private async void LocSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await PerformLocationSearchAsync();
    }

    private async Task PerformLocationSearchAsync()
    {
        _locationSearchResults = await DashboardApiService.SearchLocationsAsync(LocSearchBox.Text);
        LocationResultsList.ItemsSource = _locationSearchResults.Select(x => x.DisplayName).ToList();
    }

    private async void LocationResultsList_DoubleClick(object sender, MouseButtonEventArgs e) => await ApplySelectedLocationAsync();
    private async void BtnApplySelectedLocation_Click(object sender, RoutedEventArgs e) => await ApplySelectedLocationAsync();

    private async Task ApplySelectedLocationAsync()
    {
        var idx = LocationResultsList.SelectedIndex;
        if (idx < 0 || idx >= _locationSearchResults.Count) return;

        var chosen = _locationSearchResults[idx];
        _sessionData.Location = new LocationConfig
        {
            DisplayName = chosen.DisplayName,
            Latitude = chosen.Latitude,
            Longitude = chosen.Longitude
        };
        LocationModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        SaveCurrentSessionState();
        await RefreshWeatherAndPrayerAsync();
        _ = CheckForUpdatesOnStartupAsync();
    }

    private void BtnClosePrayerToast_Click(object sender, RoutedEventArgs e) => PrayerToast.Visibility = Visibility.Collapsed;

    private void BmBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BtnAddBookmark_Click(sender, e);
        }
    }

    private void BtnAddBookmark_Click(object sender, RoutedEventArgs e)
    {
        var title = BmTitleBox.Text.Trim();
        var url = BmUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) return;

        _bookmarks.Add(new BookmarkItem { Title = title, Url = NormalizeUrl(url) });
        BmTitleBox.Clear();
        BmUrlBox.Clear();
        SaveCurrentSessionState();
    }

    private void BookmarkItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is BookmarkItem bm)
        {
            NavigateActiveTab(bm.Url);
        }
    }

    private void BtnDeleteBookmark_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BookmarkItem bm)
        {
            _bookmarks.Remove(bm);
            SaveCurrentSessionState();
        }
    }

    private bool _isFormattingTime;

    private void RemTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormattingTime) return;
        var digits = new string(RemTimeBox.Text.Where(char.IsDigit).Take(4).ToArray());
        var formatted = digits.Length switch
        {
            >= 3 => $"{digits[..2]}:{digits[2..]}",
            _ => digits
        };

        if (RemTimeBox.Text != formatted)
        {
            _isFormattingTime = true;
            RemTimeBox.Text = formatted;
            RemTimeBox.CaretIndex = formatted.Length;
            _isFormattingTime = false;
        }
    }

    private void RemBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnAddReminder_Click(sender, e);
    }

    private static readonly string[] ReminderPalette =
    [
        "#00B37E", "#3B82F6", "#8B5CF6", "#EC4899",
        "#F59E0B", "#06B6D4", "#F97316", "#84CC16"
    ];

    private void RemModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RemDurationCombo is null || RemDateTimePanel is null) return;
        var isDuration = RemModeCombo.SelectedIndex == 0;
        RemDurationCombo.Visibility = isDuration ? Visibility.Visible : Visibility.Collapsed;
        RemDateTimePanel.Visibility = isDuration ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BtnAddReminder_Click(object sender, RoutedEventArgs e)
    {
        var text = RemTextBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;

        DateTime due;
        if (RemModeCombo.SelectedIndex == 0)
        {
            var raw = (RemDurationCombo.Text ?? string.Empty).Trim().ToLowerInvariant();
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var amount) || amount <= 0)
            {
                MessageBox.Show("Geçerli bir süre girin (örn: 15 dk veya 1 saat).", "Hatırlatıcı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var minutes = raw.Contains("saat") ? amount * 60 : amount;
            due = DateTime.Now.AddMinutes(minutes);
        }
        else
        {
            var timeInput = RemTimeBox.Text.Trim();
            var selectedDate = RemDatePicker.SelectedDate ?? DateTime.Today;
            if (string.IsNullOrEmpty(timeInput))
            {
                due = selectedDate.Date == DateTime.Today
                    ? DateTime.Now.AddMinutes(30)
                    : selectedDate.Date.AddHours(9);
            }
            else if (TimeSpan.TryParseExact(timeInput, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var onlyTime))
            {
                due = selectedDate.Date.Add(onlyTime);
            }
            else
            {
                MessageBox.Show("Geçerli bir saat girin (örn: 14:30).", "Hatırlatıcı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var colorHex = ReminderPalette[RandomNumberGenerator.GetInt32(ReminderPalette.Length)];
        _reminders.Add(new ReminderItem { Text = text, DueTime = due, ColorHex = colorHex });
        RemTextBox.Clear();
        RemTimeBox.Clear();
        RefreshRemindersList();
        SaveCurrentSessionState();
    }

    private void BtnCompleteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ReminderItem rem)
        {
            rem.IsCompleted = !rem.IsCompleted;
            rem.IsTriggered = rem.IsCompleted;
            RefreshRemindersList();
            SaveCurrentSessionState();
        }
    }

    private void BtnDeleteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ReminderItem rem)
        {
            _reminders.Remove(rem);
            RefreshRemindersList();
            SaveCurrentSessionState();
        }
    }

    private void BtnOpenReminderHistory_Click(object sender, RoutedEventArgs e)
    {
        ReminderHistorySearchBox.Clear();
        RefreshFilteredReminderHistory();
        SetModalsWebVisibility(false);
        RemindersHistoryModalOverlay.Visibility = Visibility.Visible;
        ReminderHistorySearchBox.Focus();
    }

    private void BtnCloseReminderHistory_Click(object sender, RoutedEventArgs e)
    {
        RemindersHistoryModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void ReminderHistorySearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => RefreshFilteredReminderHistory();

    private void BtnClearCompletedReminders_Click(object sender, RoutedEventArgs e)
    {
        var completed = _reminders.Where(r => r.IsCompleted).ToList();
        if (completed.Count == 0) return;
        foreach (var item in completed) _reminders.Remove(item);
        RefreshRemindersList();
        SaveCurrentSessionState();
    }

    private void BtnSetNoteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not StickyNoteItem note) return;
        _reminderNoteItem = note;
        NoteRemPreviewText.Text = note.Text;
        if (note.ReminderDueTime is { } existingDue)
        {
            NoteRemModeCombo.SelectedIndex = 1;
            NoteRemDatePicker.SelectedDate = existingDue.Date;
            NoteRemTimeBox.Text = existingDue.ToString("HH:mm");
        }
        else
        {
            NoteRemModeCombo.SelectedIndex = 1;
            NoteRemDurationCombo.Text = "15 dk";
            NoteRemDatePicker.SelectedDate = DateTime.Today;
            NoteRemTimeBox.Text = DateTime.Now.AddMinutes(30).ToString("HH:mm");
        }
        NoteRemModeCombo_SelectionChanged(this, null!);
        SetModalsWebVisibility(false);
        NoteReminderModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseNoteReminder_Click(object sender, RoutedEventArgs e)
    {
        _reminderNoteItem = null;
        NoteReminderModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void NoteRemModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NoteRemDurationCombo is null || NoteRemDateTimePanel is null) return;
        var isDuration = NoteRemModeCombo.SelectedIndex == 0;
        NoteRemDurationCombo.Visibility = isDuration ? Visibility.Visible : Visibility.Collapsed;
        NoteRemDateTimePanel.Visibility = isDuration ? Visibility.Collapsed : Visibility.Visible;
    }

    private void NoteRemTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormattingTime) return;
        var digits = new string(NoteRemTimeBox.Text.Where(char.IsDigit).Take(4).ToArray());
        var formatted = digits.Length switch
        {
            >= 3 => $"{digits[..2]}:{digits[2..]}",
            _ => digits
        };
        if (NoteRemTimeBox.Text != formatted)
        {
            _isFormattingTime = true;
            NoteRemTimeBox.Text = formatted;
            NoteRemTimeBox.CaretIndex = formatted.Length;
            _isFormattingTime = false;
        }
    }

    private void BtnSaveNoteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (_reminderNoteItem is null) return;
        DateTime due;
        if (NoteRemModeCombo.SelectedIndex == 0)
        {
            var raw = (NoteRemDurationCombo.Text ?? string.Empty).Trim().ToLowerInvariant();
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out var amount) || amount <= 0)
            {
                MessageBox.Show("Geçerli bir süre girin (örn: 15 dk veya 1 saat).", "Not Hatırlatıcısı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var minutes = raw.Contains("saat") ? amount * 60 : amount;
            due = DateTime.Now.AddMinutes(minutes);
        }
        else
        {
            var timeInput = NoteRemTimeBox.Text.Trim();
            var date = NoteRemDatePicker.SelectedDate ?? DateTime.Today;
            if (string.IsNullOrEmpty(timeInput))
            {
                due = date.Date == DateTime.Today ? DateTime.Now.AddMinutes(30) : date.Date.AddHours(9);
            }
            else if (TimeSpan.TryParseExact(timeInput, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var parsedTime))
            {
                due = date.Date.Add(parsedTime);
            }
            else
            {
                MessageBox.Show("Geçerli bir saat girin (örn: 14:30).", "Not Hatırlatıcısı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        _reminderNoteItem.ReminderDueTime = due;
        _reminderNoteItem.IsReminderCompleted = false;
        _reminderNoteItem.IsReminderTriggered = false;
        _reminderNoteItem = null;
        NoteReminderModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
        SaveCurrentSessionState();
    }

    private void BtnRemoveNoteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (_reminderNoteItem is null) return;
        _reminderNoteItem.ReminderDueTime = null;
        _reminderNoteItem.IsReminderCompleted = false;
        _reminderNoteItem.IsReminderTriggered = false;
        _reminderNoteItem = null;
        NoteReminderModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
        SaveCurrentSessionState();
    }

    private void BtnCompleteNoteReminder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StickyNoteItem note)
        {
            note.IsReminderCompleted = !note.IsReminderCompleted;
            note.IsReminderTriggered = note.IsReminderCompleted;
            SaveCurrentSessionState();
        }
    }

    private void BtnEditReminder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not ReminderItem rem) return;
        _editingReminderItem = rem;
        EditRemTextBox.Text = rem.Text;
        EditRemDatePicker.SelectedDate = rem.DueTime.Date;
        EditRemTimeBox.Text = rem.DueTime.ToString("HH:mm");
        _selectedReminderColorHex = string.IsNullOrWhiteSpace(rem.ColorHex) ? "#00B37E" : rem.ColorHex;
        SelectedRemColorPreview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_selectedReminderColorHex));
        SetModalsWebVisibility(false);
        EditReminderModalOverlay.Visibility = Visibility.Visible;
        EditRemTextBox.Focus();
    }

    private void BtnCloseEditReminder_Click(object sender, RoutedEventArgs e)
    {
        _editingReminderItem = null;
        EditReminderModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(RemindersHistoryModalOverlay.Visibility != Visibility.Visible);
    }

    private void BtnPickEditReminderColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _selectedReminderColorHex = hex;
            SelectedRemColorPreview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
    }

    private void EditRemTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormattingTime) return;
        var digits = new string(EditRemTimeBox.Text.Where(char.IsDigit).Take(4).ToArray());
        var formatted = digits.Length switch
        {
            >= 3 => $"{digits[..2]}:{digits[2..]}",
            _ => digits
        };
        if (EditRemTimeBox.Text != formatted)
        {
            _isFormattingTime = true;
            EditRemTimeBox.Text = formatted;
            EditRemTimeBox.CaretIndex = formatted.Length;
            _isFormattingTime = false;
        }
    }

    private void BtnSaveEditReminder_Click(object sender, RoutedEventArgs e)
    {
        if (_editingReminderItem is null) return;
        var text = EditRemTextBox.Text.Trim();
        var timeInput = EditRemTimeBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            MessageBox.Show("Hatırlatıcı metni boş bırakılamaz.", "Hatırlatıcı Düzenle", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TimeSpan.TryParseExact(timeInput, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var parsedTime))
        {
            MessageBox.Show("Geçerli bir saat girin (örn: 14:30).", "Hatırlatıcı Düzenle", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var date = EditRemDatePicker.SelectedDate ?? DateTime.Today;
        var newDue = date.Date.Add(parsedTime);

        _editingReminderItem.Text = text;
        _editingReminderItem.DueTime = newDue;
        _editingReminderItem.ColorHex = _selectedReminderColorHex;
        if (newDue > DateTime.Now)
        {
            _editingReminderItem.IsTriggered = false;
            _editingReminderItem.IsCompleted = false;
        }

        _editingReminderItem = null;
        EditReminderModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(RemindersHistoryModalOverlay.Visibility != Visibility.Visible);
        RefreshRemindersList();
        SaveCurrentSessionState();
    }

    private void NoteInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

        if (HandleNoteFormatShortcut(NoteInputBox, e, ctrl, shift, alt, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode))
        {
            return;
        }

        if ((e.Key == Key.Enter || e.Key == Key.Return) && shift)
        {
            if (HandleChecklistEnter(NoteInputBox))
            {
                UpdateNotePlaceholder(NoteInputBox, NoteInputPlaceholder);
                e.Handled = true;
            }
            return;
        }

        if ((e.Key == Key.Enter || e.Key == Key.Return) && !shift)
        {
            AddStickyNote();
            e.Handled = true;
        }
    }

    private void NewNoteRemTimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddStickyNote();
    }

    private void NoteInputBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateNoteFormatButtons(NoteInputBox, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);
    }

    private void NoteInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateNotePlaceholder(NoteInputBox, NoteInputPlaceholder);
    }

    private void BtnNewNoteBold_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(NoteInputBox, NoteFormatKind.Bold, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);

    private void BtnNewNoteItalic_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(NoteInputBox, NoteFormatKind.Italic, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);

    private void BtnNewNoteUnderline_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(NoteInputBox, NoteFormatKind.Underline, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);

    private void BtnNewNoteHighlight_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(NoteInputBox, NoteFormatKind.Highlight, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);

    private void BtnNewNoteCode_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(NoteInputBox, NoteFormatKind.Code, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);

    private void BtnNewNoteChecklist_Click(object sender, RoutedEventArgs e)
        => ToggleChecklistOnCurrentParagraph(NoteInputBox, NoteInputPlaceholder);

    private void BtnAddNote_Click(object sender, RoutedEventArgs e) => AddStickyNote();

    private void NoteTitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NoteInputBox.Focus();
            e.Handled = true;
        }
    }

    private void ChkNewNoteAlarm_Changed(object sender, RoutedEventArgs e)
    {
        if (NewNoteAlarmPanel is null) return;
        var enabled = ChkNewNoteAlarm.IsChecked == true;
        NewNoteAlarmPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (enabled)
        {
            if (NewNoteRemDatePicker.SelectedDate is null) NewNoteRemDatePicker.SelectedDate = DateTime.Today;
            if (string.IsNullOrWhiteSpace(NewNoteRemTimeBox.Text))
            {
                NewNoteRemTimeBox.Text = DateTime.Now.AddMinutes(30).ToString("HH:mm");
            }
        }
    }

    private void NewNoteRemTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isFormattingTime) return;
        var digits = new string(NewNoteRemTimeBox.Text.Where(char.IsDigit).Take(4).ToArray());
        var formatted = digits.Length switch
        {
            >= 3 => $"{digits[..2]}:{digits[2..]}",
            _ => digits
        };
        if (NewNoteRemTimeBox.Text != formatted)
        {
            _isFormattingTime = true;
            NewNoteRemTimeBox.Text = formatted;
            NewNoteRemTimeBox.CaretIndex = formatted.Length;
            _isFormattingTime = false;
        }
    }

    private void AddStickyNote()
    {
        var (text, runs) = ExtractNoteContent(NoteInputBox.Document);
        if (string.IsNullOrEmpty(text)) return;

        DateTime? reminderDue = null;
        if (ChkNewNoteAlarm.IsChecked == true)
        {
            var date = NewNoteRemDatePicker.SelectedDate ?? DateTime.Today;
            var timeInput = NewNoteRemTimeBox.Text.Trim();
            if (string.IsNullOrEmpty(timeInput))
            {
                reminderDue = date.Date == DateTime.Today ? DateTime.Now.AddMinutes(30) : date.Date.AddHours(9);
            }
            else if (TimeSpan.TryParseExact(timeInput, ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var parsedTime))
            {
                reminderDue = date.Date.Add(parsedTime);
            }
            else
            {
                MessageBox.Show("Geçerli bir alarm saati girin (örn: 14:30).", "Yapışkan Not Alarmı", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        string[] palette = ["#FEF08A", "#BBF7D0", "#BAE6FD", "#FBCFE8", "#DDD6FE"];
        var color = palette[_notes.Count % palette.Length];
        InsertNoteRespectingPin(new StickyNoteItem
        {
            Title = NoteTitleBox.Text.Trim(),
            Text = text,
            Runs = runs,
            ColorHex = color,
            ReminderDueTime = reminderDue
        });
        NoteTitleBox.Clear();
        ClearNoteRichTextBox(NoteInputBox, NoteInputPlaceholder, BtnNewNoteBold, BtnNewNoteItalic, BtnNewNoteUnderline, BtnNewNoteHighlight, BtnNewNoteCode);
        ChkNewNoteAlarm.IsChecked = false;
        NewNoteRemTimeBox.Clear();
        SaveCurrentSessionState();
    }

    private void AddStickyNoteFromWeb(string? snippetOrTitle, string? sourceUrl, bool boldFirstLine)
    {
        var cleanText = (snippetOrTitle ?? string.Empty).Trim();
        var cleanUrl = (sourceUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanText) && string.IsNullOrEmpty(cleanUrl)) return;

        var runs = new List<StickyNoteRun>();
        if (!string.IsNullOrEmpty(cleanText))
        {
            runs.Add(new StickyNoteRun { Text = cleanText, IsBold = boldFirstLine });
        }
        if (IsHttpOrHttpsUrl(cleanUrl))
        {
            if (runs.Count > 0)
            {
                runs.Add(new StickyNoteRun { Text = boldFirstLine ? "\n" : "\n\n" });
            }
            runs.Add(new StickyNoteRun { Text = cleanUrl });
        }

        var (plainText, normalizedRuns) = NormalizeAndTrimRuns(runs);
        if (string.IsNullOrEmpty(plainText)) return;

        string[] palette = ["#FEF08A", "#BBF7D0", "#BAE6FD", "#FBCFE8", "#DDD6FE"];
        InsertNoteRespectingPin(new StickyNoteItem
        {
            Text = plainText,
            Runs = normalizedRuns,
            ColorHex = palette[_notes.Count % palette.Length]
        });
        SaveCurrentSessionState();
    }

    private void InsertNoteRespectingPin(StickyNoteItem note)
    {
        int insertIndex = note.IsPinned ? 0 : _notes.Count(n => n.IsPinned);
        _notes.Insert(insertIndex, note);
        RefreshStickyNotesView();
    }

    private void BtnPinNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not StickyNoteItem note) return;
        note.IsPinned = !note.IsPinned;
        var currentIdx = _notes.IndexOf(note);
        if (currentIdx >= 0)
        {
            int targetIdx = note.IsPinned
                ? 0
                : Math.Max(0, _notes.Count(n => n.IsPinned));
            if (targetIdx > currentIdx) targetIdx = Math.Max(0, targetIdx - 1);
            if (targetIdx != currentIdx && targetIdx < _notes.Count)
            {
                _notes.Move(currentIdx, targetIdx);
            }
        }
        RefreshStickyNotesView();
        SaveCurrentSessionState();
    }

    private void StickyNoteResizeThumb_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.Thumb thumb && thumb.Tag is StickyNoteItem note)
        {
            _noteResizeStartWidth = note.CardWidth;
            _noteResizeStartScreenX = Mouse.GetPosition(this).X;
        }
    }

    private void StickyNoteResizeThumb_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.Thumb thumb && thumb.Tag is StickyNoteItem note)
        {
            var deltaX = Mouse.GetPosition(this).X - _noteResizeStartScreenX;
            note.CardWidth = Math.Clamp(_noteResizeStartWidth + deltaX, 260, 780);
        }
    }

    private void StickyNoteResizeThumb_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        SaveCurrentSessionState();
    }

    private void StickyNoteResizeThumb_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.Thumb thumb && thumb.Tag is StickyNoteItem note)
        {
            note.CardWidth = 290;
            SaveCurrentSessionState();
            e.Handled = true;
        }
    }

    private void BtnToggleNoteWidth_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StickyNoteItem note)
        {
            note.CardWidth = note.IsWideCard ? 290 : 520;
            SaveCurrentSessionState();
        }
    }

    private void BtnResetNoteWidth_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi &&
            (mi.Tag as StickyNoteItem ?? mi.DataContext as StickyNoteItem) is { } note)
        {
            note.CardWidth = 290;
            SaveCurrentSessionState();
        }
    }

    private void NoteSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshStickyNotesView();

    private void BtnNoteFilterColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex) return;
        _noteColorFilterHex = string.Equals(_noteColorFilterHex, hex, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : hex;

        if (BtnFilterNoteAll is not null)
        {
            var isAll = string.IsNullOrEmpty(_noteColorFilterHex);
            BtnFilterNoteAll.Background = isAll
                ? (Brush)Resources["AccentBrush"]
                : (Brush)Resources["AppBgBrush"];
            BtnFilterNoteAll.Foreground = isAll
                ? Brushes.White
                : (Brush)Resources["TextPrimaryBrush"];
        }
        RefreshStickyNotesView();
    }

    private bool FilterStickyNote(object obj)
    {
        if (obj is not StickyNoteItem note) return false;
        if (!string.IsNullOrEmpty(_noteColorFilterHex) &&
            !string.Equals(note.ColorHex, _noteColorFilterHex, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var query = NoteSearchBox?.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(query) &&
            !(note.Title ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase) &&
            !StickyNoteSecretParser.StripSecretsForSearch(note.Text).Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    private void RefreshStickyNotesView()
    {
        CollectionViewSource.GetDefaultView(_notes)?.Refresh();
    }

    private void BtnNoteColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string colorHex && btn.DataContext is StickyNoteItem note)
        {
            note.ColorHex = colorHex;
            RefreshStickyNotesView();
            SaveCurrentSessionState();
        }
    }

    private static readonly Regex NoteUrlRegex = new(
        @"(https?://[^\s<>""]+|www\.[^\s<>""]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed record StickyNoteCardSubscription(StickyNoteItem Note, PropertyChangedEventHandler Handler);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RichTextBox, StickyNoteCardSubscription> _stickyNoteCardSubscriptions = new();

    private void StickyNoteRichBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is RichTextBox rtb && rtb.DataContext is StickyNoteItem note)
        {
            AttachStickyNoteRichBox(rtb, note);
        }
    }

    private void StickyNoteRichBox_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is RichTextBox rtb)
        {
            DetachStickyNoteRichBox(rtb);
        }
    }

    private void StickyNoteRichBox_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not RichTextBox rtb) return;

        if (e.NewValue is StickyNoteItem newNote)
        {
            AttachStickyNoteRichBox(rtb, newNote);
        }
        else
        {
            DetachStickyNoteRichBox(rtb);
        }
    }

    private void AttachStickyNoteRichBox(RichTextBox rtb, StickyNoteItem note)
    {
        if (_stickyNoteCardSubscriptions.TryGetValue(rtb, out var existing))
        {
            if (ReferenceEquals(existing.Note, note))
            {
                PopulateStickyNoteDocument(rtb, note);
                return;
            }
            existing.Note.PropertyChanged -= existing.Handler;
            _stickyNoteCardSubscriptions.Remove(rtb);
        }

        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(StickyNoteItem.Text) ||
                args.PropertyName == nameof(StickyNoteItem.Runs))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(rtb.DataContext, note))
                    {
                        PopulateStickyNoteDocument(rtb, note);
                    }
                });
            }
        };

        note.PropertyChanged += handler;
        _stickyNoteCardSubscriptions.AddOrUpdate(rtb, new StickyNoteCardSubscription(note, handler));
        PopulateStickyNoteDocument(rtb, note);
    }

    private void DetachStickyNoteRichBox(RichTextBox rtb)
    {
        if (_stickyNoteCardSubscriptions.TryGetValue(rtb, out var existing))
        {
            existing.Note.PropertyChanged -= existing.Handler;
            _stickyNoteCardSubscriptions.Remove(rtb);
        }
    }

    private void RefreshStickyNoteCardVisual(StickyNoteItem note)
    {
        if (StickyNotesItemsControl.ItemContainerGenerator.ContainerFromItem(note) is DependencyObject container)
        {
            var rtb = FindVisualChild<RichTextBox>(container);
            if (rtb is not null)
            {
                AttachStickyNoteRichBox(rtb, note);
                rtb.InvalidateMeasure();
                rtb.InvalidateVisual();
                return;
            }
        }
        RefreshStickyNotesView();
    }

    private void PopulateStickyNoteDocument(RichTextBox rtb, StickyNoteItem note)
    {
        BuildNoteDocument(rtb.Document, note, enableInteractiveFeatures: true, hostRichTextBox: rtb);
    }

    private void StickyNoteRichBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not RichTextBox rtb) return;
        var sv = FindVisualChild<ScrollViewer>(rtb);
        if (sv is null || sv.ScrollableHeight <= 0 ||
            (e.Delta > 0 && sv.VerticalOffset <= 0) ||
            (e.Delta < 0 && sv.VerticalOffset >= sv.ScrollableHeight))
        {
            e.Handled = true;
            var args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            (VisualTreeHelper.GetParent(rtb) as UIElement)?.RaiseEvent(args);
        }
    }

    private void BtnCopyFullNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi &&
            (mi.Tag as StickyNoteItem ?? mi.DataContext as StickyNoteItem) is { } note &&
            !string.IsNullOrEmpty(note.Text))
        {
            Clipboard.SetText(note.Text);
        }
    }

    private enum NoteFormatKind
    {
        Bold,
        Italic,
        Underline,
        Highlight,
        Code
    }

    private static bool IsRichTextEmpty(RichTextBox rtb)
    {
        var doc = rtb.Document;
        if (doc.Blocks.Count > 1) return false;
        if (doc.Blocks.FirstBlock is Paragraph p && p.Inlines.OfType<LineBreak>().Any()) return false;
        var text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
        return string.IsNullOrEmpty(text.TrimEnd('\r', '\n'));
    }

    private static void UpdateNotePlaceholder(RichTextBox rtb, TextBlock? placeholder)
    {
        if (placeholder is null) return;
        placeholder.Visibility = IsRichTextEmpty(rtb) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static bool IsSelectionFormatted(RichTextBox rtb, NoteFormatKind kind)
    {
        return kind switch
        {
            NoteFormatKind.Bold => rtb.Selection.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight fw &&
                                   fw.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight(),
            NoteFormatKind.Italic => rtb.Selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle fs &&
                                     fs == FontStyles.Italic,
            NoteFormatKind.Underline => rtb.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection td &&
                                        td.Contains(TextDecorations.Underline[0]),
            NoteFormatKind.Highlight => rtb.Selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush sb &&
                                        sb.Color == NoteHighlightBrush.Color,
            NoteFormatKind.Code => (rtb.Selection.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily ff &&
                                    ff.Source.Contains("Consolas", StringComparison.OrdinalIgnoreCase)) ||
                                   (rtb.Selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush codeBg &&
                                    codeBg.Color == NoteInlineCodeBgBrush.Color),
            _ => false
        };
    }

    private static void UpdateNoteFormatButtons(
        RichTextBox rtb,
        System.Windows.Controls.Primitives.ToggleButton? boldBtn,
        System.Windows.Controls.Primitives.ToggleButton? italicBtn,
        System.Windows.Controls.Primitives.ToggleButton? underlineBtn,
        System.Windows.Controls.Primitives.ToggleButton? highlightBtn,
        System.Windows.Controls.Primitives.ToggleButton? codeBtn = null)
    {
        if (boldBtn is not null) boldBtn.IsChecked = IsSelectionFormatted(rtb, NoteFormatKind.Bold);
        if (italicBtn is not null) italicBtn.IsChecked = IsSelectionFormatted(rtb, NoteFormatKind.Italic);
        if (underlineBtn is not null) underlineBtn.IsChecked = IsSelectionFormatted(rtb, NoteFormatKind.Underline);
        if (highlightBtn is not null) highlightBtn.IsChecked = IsSelectionFormatted(rtb, NoteFormatKind.Highlight);
        if (codeBtn is not null) codeBtn.IsChecked = IsSelectionFormatted(rtb, NoteFormatKind.Code);
    }

    private static void ToggleNoteFormat(
        RichTextBox rtb,
        NoteFormatKind kind,
        System.Windows.Controls.Primitives.ToggleButton? boldBtn,
        System.Windows.Controls.Primitives.ToggleButton? italicBtn,
        System.Windows.Controls.Primitives.ToggleButton? underlineBtn,
        System.Windows.Controls.Primitives.ToggleButton? highlightBtn,
        System.Windows.Controls.Primitives.ToggleButton? codeBtn = null)
    {
        if (!rtb.IsKeyboardFocusWithin)
        {
            rtb.Focus();
        }
        var nextState = !IsSelectionFormatted(rtb, kind);
        switch (kind)
        {
            case NoteFormatKind.Bold:
                rtb.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, nextState ? FontWeights.Bold : FontWeights.Normal);
                break;
            case NoteFormatKind.Italic:
                rtb.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, nextState ? FontStyles.Italic : FontStyles.Normal);
                break;
            case NoteFormatKind.Underline:
                rtb.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, nextState ? TextDecorations.Underline : null);
                break;
            case NoteFormatKind.Highlight:
                rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, nextState ? NoteHighlightBrush : Brushes.Transparent);
                break;
            case NoteFormatKind.Code:
                if (nextState)
                {
                    rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, NoteCodeFont);
                    rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, NoteInlineCodeBgBrush);
                    rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, NoteInlineCodeFgBrush);
                }
                else
                {
                    rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, rtb.FontFamily);
                    rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
                    rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, rtb.Foreground ?? Brushes.White);
                }
                break;
        }
        UpdateNoteFormatButtons(rtb, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
    }

    private static bool HandleNoteFormatShortcut(
        RichTextBox rtb,
        KeyEventArgs e,
        bool ctrl,
        bool shift,
        bool alt,
        System.Windows.Controls.Primitives.ToggleButton? boldBtn,
        System.Windows.Controls.Primitives.ToggleButton? italicBtn,
        System.Windows.Controls.Primitives.ToggleButton? underlineBtn,
        System.Windows.Controls.Primitives.ToggleButton? highlightBtn,
        System.Windows.Controls.Primitives.ToggleButton? codeBtn = null)
    {
        if (!ctrl || alt) return false;
        if (!shift && e.Key == Key.B)
        {
            ToggleNoteFormat(rtb, NoteFormatKind.Bold, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
            e.Handled = true;
            return true;
        }
        if (!shift && e.Key == Key.I)
        {
            ToggleNoteFormat(rtb, NoteFormatKind.Italic, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
            e.Handled = true;
            return true;
        }
        if (!shift && e.Key == Key.U)
        {
            ToggleNoteFormat(rtb, NoteFormatKind.Underline, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
            e.Handled = true;
            return true;
        }
        if (shift && e.Key == Key.H)
        {
            ToggleNoteFormat(rtb, NoteFormatKind.Highlight, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
            e.Handled = true;
            return true;
        }
        if (shift && e.Key == Key.C)
        {
            ToggleNoteFormat(rtb, NoteFormatKind.Code, boldBtn, italicBtn, underlineBtn, highlightBtn, codeBtn);
            e.Handled = true;
            return true;
        }
        return false;
    }

    private static TextPointer GetTextPointerAtCharOffset(TextPointer start, int charCount)
    {
        var current = start;
        int remaining = charCount;
        while (current is not null && remaining > 0)
        {
            if (current.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var runText = current.GetTextInRun(LogicalDirection.Forward);
                if (runText.Length >= remaining)
                {
                    return current.GetPositionAtOffset(remaining);
                }
                remaining -= runText.Length;
                current = current.GetPositionAtOffset(runText.Length);
            }
            else
            {
                current = current.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        return current ?? start;
    }

    private static void ToggleChecklistOnCurrentParagraph(RichTextBox rtb, TextBlock? placeholder)
    {
        if (!rtb.IsKeyboardFocusWithin) rtb.Focus();
        var p = rtb.CaretPosition.Paragraph ?? rtb.Document.Blocks.OfType<Paragraph>().FirstOrDefault();
        if (p is null) return;

        var pText = new TextRange(p.ContentStart, p.ContentEnd).Text;
        if (pText.StartsWith("[ ] ", StringComparison.Ordinal) ||
            pText.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
        {
            var afterPrefix = GetTextPointerAtCharOffset(p.ContentStart, 4);
            new TextRange(p.ContentStart, afterPrefix).Text = string.Empty;
        }
        else
        {
            var wasAtStart = p.ContentStart.CompareTo(rtb.CaretPosition) >= 0;
            new TextRange(p.ContentStart, p.ContentStart).Text = "[ ] ";
            if (wasAtStart)
            {
                rtb.CaretPosition = GetTextPointerAtCharOffset(p.ContentStart, 4);
            }
        }
        UpdateNotePlaceholder(rtb, placeholder);
    }

    private static bool HandleChecklistEnter(RichTextBox rtb)
    {
        var p = rtb.CaretPosition.Paragraph;
        if (p is null) return false;
        var pText = new TextRange(p.ContentStart, p.ContentEnd).Text.TrimEnd('\r', '\n');
        var isChecklist = pText.StartsWith("[ ] ", StringComparison.Ordinal) ||
                          pText.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase) ||
                          pText == "[ ]" ||
                          string.Equals(pText, "[x]", StringComparison.OrdinalIgnoreCase);
        if (!isChecklist) return false;

        if (pText.Length <= 4)
        {
            new TextRange(p.ContentStart, p.ContentEnd).Text = string.Empty;
            return true;
        }

        EditingCommands.EnterParagraphBreak.Execute(null, rtb);
        var caret = rtb.CaretPosition;
        new TextRange(caret, caret).Text = "[ ] ";
        if (caret.Paragraph is { } newPara)
        {
            rtb.CaretPosition = GetTextPointerAtCharOffset(newPara.ContentStart, 4);
        }
        return true;
    }

    private static void ClearNoteRichTextBox(
        RichTextBox rtb,
        TextBlock? placeholder,
        params System.Windows.Controls.Primitives.ToggleButton?[] formatButtons)
    {
        rtb.Document.Blocks.Clear();
        rtb.Document.PagePadding = new Thickness(0);
        rtb.Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
        rtb.CaretPosition = rtb.Document.ContentStart;
        rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, rtb.FontFamily);
        rtb.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
        rtb.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
        rtb.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, null);
        rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
        rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, rtb.Foreground ?? Brushes.White);
        foreach (var btn in formatButtons)
        {
            if (btn is not null) btn.IsChecked = false;
        }
        UpdateNotePlaceholder(rtb, placeholder);
    }

    private void LoadNoteIntoRichTextBox(
        RichTextBox rtb,
        StickyNoteItem note,
        TextBlock? placeholder,
        params System.Windows.Controls.Primitives.ToggleButton?[] formatButtons)
    {
        BuildNoteDocument(rtb.Document, note, enableInteractiveFeatures: false);
        rtb.CaretPosition = rtb.Document.ContentEnd;
        if (formatButtons.Length >= 4)
        {
            UpdateNoteFormatButtons(
                rtb,
                formatButtons[0],
                formatButtons[1],
                formatButtons[2],
                formatButtons[3],
                formatButtons.Length > 4 ? formatButtons[4] : null);
        }
        UpdateNotePlaceholder(rtb, placeholder);
    }

    private static List<List<StickyNoteRun>> SplitNoteRunsIntoLines(StickyNoteItem note)
    {
        IEnumerable<StickyNoteRun> sourceRuns = note.Runs is { Count: > 0 }
            ? note.Runs
            : [new StickyNoteRun { Text = note.Text ?? string.Empty }];

        var lines = new List<List<StickyNoteRun>> { new() };
        foreach (var run in sourceRuns)
        {
            var parts = (run.Text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    lines.Add(new List<StickyNoteRun>());
                }
                if (!string.IsNullOrEmpty(parts[i]))
                {
                    lines[^1].Add(run.CloneWithText(parts[i]));
                }
            }
        }
        return lines;
    }

    private static void StripPrefixFromLineRuns(List<StickyNoteRun> lineRuns, int count)
    {
        int remaining = count;
        while (lineRuns.Count > 0 && remaining > 0)
        {
            var first = lineRuns[0];
            if (first.Text.Length <= remaining)
            {
                remaining -= first.Text.Length;
                lineRuns.RemoveAt(0);
            }
            else
            {
                first.Text = first.Text[remaining..];
                remaining = 0;
            }
        }
    }

    private void ToggleStickyNoteChecklistLine(StickyNoteItem note, int targetLineIdx)
    {
        var lines = SplitNoteRunsIntoLines(note);
        if (targetLineIdx < 0 || targetLineIdx >= lines.Count) return;

        var lineRuns = lines[targetLineIdx];
        var plain = string.Concat(lineRuns.Select(r => r.Text));
        if (plain.StartsWith("[ ] ", StringComparison.Ordinal))
        {
            StripPrefixFromLineRuns(lineRuns, 4);
            lineRuns.Insert(0, new StickyNoteRun { Text = "[x] " });
        }
        else if (plain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
        {
            StripPrefixFromLineRuns(lineRuns, 4);
            lineRuns.Insert(0, new StickyNoteRun { Text = "[ ] " });
        }
        else
        {
            return;
        }

        var rebuilt = new List<StickyNoteRun>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) rebuilt.Add(new StickyNoteRun { Text = "\n" });
            rebuilt.AddRange(lines[i]);
        }

        var (newText, newRuns) = NormalizeAndTrimRuns(rebuilt);
        note.Runs = newRuns;
        note.Text = newText;
        RefreshStickyNoteCardVisual(note);
        SaveCurrentSessionState();
    }

    private static readonly Regex NoteInlineBacktickRegex = new(@"`([^`\r\n]+)`", RegexOptions.Compiled);
    private static readonly Regex NoteMarkdownHeadingRegex = new(@"^(#{1,3})\s+(.+)$", RegexOptions.Compiled);

    private void BuildNoteDocument(
        FlowDocument doc,
        StickyNoteItem note,
        bool enableInteractiveFeatures,
        RichTextBox? hostRichTextBox = null,
        bool autoGroupPlainCodeLines = false)
    {
        doc.Blocks.Clear();
        doc.PagePadding = new Thickness(0);

        var lines = SplitNoteRunsIntoLines(note);
        if (!enableInteractiveFeatures)
        {
            foreach (var lineRuns in lines)
            {
                var p = new Paragraph { Margin = new Thickness(0) };
                foreach (var seg in lineRuns)
                {
                    if (string.IsNullOrEmpty(seg.Text)) continue;
                    var r = CreateNoteSegmentRun(
                        seg.Text,
                        seg.IsBold ? FontWeights.Bold : FontWeights.Normal,
                        seg.IsItalic ? FontStyles.Italic : FontStyles.Normal,
                        seg.IsCode,
                        seg.IsHighlight,
                        BuildTextDecorations(seg.IsUnderline, false),
                        foreground: null);
                    p.Inlines.Add(r);
                }
                doc.Blocks.Add(p);
            }
            return;
        }

        for (int lineIdx = 0; lineIdx < lines.Count; lineIdx++)
        {
            var lineRuns = lines[lineIdx];
            var rawLinePlain = string.Concat(lineRuns.Select(r => r.Text));
            var trimmedLine = rawLinePlain.Trim();

            // 1) Markdown fenced code block: ```lang ... ``` (çok satırlı veya tek satırlı)
            if (trimmedLine.StartsWith("```", StringComparison.Ordinal))
            {
                if (trimmedLine.Length > 6 && trimmedLine.EndsWith("```", StringComparison.Ordinal))
                {
                    var singleCode = trimmedLine[3..^3].Trim();
                    doc.Blocks.Add(CreateStickyNoteCodeBlock(singleCode, null, hostRichTextBox));
                    continue;
                }

                var lang = trimmedLine.Length > 3 ? trimmedLine[3..].Trim() : null;
                var codeLines = new List<string>();
                int closeIdx = -1;
                for (int j = lineIdx + 1; j < lines.Count; j++)
                {
                    var nextPlain = string.Concat(lines[j].Select(r => r.Text));
                    if (nextPlain.Trim().StartsWith("```", StringComparison.Ordinal))
                    {
                        closeIdx = j;
                        break;
                    }
                    codeLines.Add(nextPlain);
                }

                if (closeIdx >= 0)
                {
                    doc.Blocks.Add(CreateStickyNoteCodeBlock(string.Join("\n", codeLines), lang, hostRichTextBox));
                    lineIdx = closeIdx;
                    continue;
                }
            }

            // 2) Markdown başlıkları: # Başlık, ## Başlık, ### Başlık (temiz görünüm)
            var headingMatch = NoteMarkdownHeadingRegex.Match(trimmedLine);
            if (headingMatch.Success)
            {
                var level = headingMatch.Groups[1].Value.Length;
                var headingText = headingMatch.Groups[2].Value.Trim();
                var headingPara = new Paragraph
                {
                    Margin = new Thickness(0, lineIdx == 0 ? 0 : 6, 0, 4),
                    FontWeight = FontWeights.Bold,
                    FontSize = level switch { 1 => 15.5, 2 => 14.5, _ => 13.5 }
                };
                var headingSecretSpans = StickyNoteSecretParser.FindSecretSpans(headingText);
                if (headingSecretSpans.Count == 0)
                {
                    AppendTextWithLinks(
                        headingPara.Inlines,
                        headingText,
                        FontWeights.Bold,
                        FontStyles.Normal,
                        isHighlight: false,
                        decorations: null,
                        foreground: null,
                        hostRichTextBox);
                }
                else
                {
                    int hPos = 0;
                    foreach (var span in headingSecretSpans)
                    {
                        if (span.Start > hPos)
                        {
                            AppendTextWithLinks(
                                headingPara.Inlines,
                                headingText[hPos..span.Start],
                                FontWeights.Bold,
                                FontStyles.Normal,
                                isHighlight: false,
                                decorations: null,
                                foreground: null,
                                hostRichTextBox);
                        }
                        headingPara.Inlines.Add(CreateStickyNoteSecretInline(span.SecretValue, hostRichTextBox));
                        hPos = span.Start + span.Length;
                    }
                    if (hPos < headingText.Length)
                    {
                        AppendTextWithLinks(
                            headingPara.Inlines,
                            headingText[hPos..],
                            FontWeights.Bold,
                            FontStyles.Normal,
                            isHighlight: false,
                            decorations: null,
                            foreground: null,
                            hostRichTextBox);
                    }
                }
                doc.Blocks.Add(headingPara);
                continue;
            }

            // 3) Araç çubuğundan bütünüyle "Kod" olarak biçimlendirilmiş veya (Karalama'da) otomatik algılanan kod satır(ları)
            bool isFormattedCodeLine = IsWholeLineFormattedAsCode(lineRuns, rawLinePlain);
            bool isPlainCodeLine = autoGroupPlainCodeLines && LooksLikeCodeLine(rawLinePlain);
            if (isFormattedCodeLine || isPlainCodeLine)
            {
                var blockLines = new List<string> { rawLinePlain };
                while (lineIdx + 1 < lines.Count)
                {
                    var nextRuns = lines[lineIdx + 1];
                    var nextPlain = string.Concat(nextRuns.Select(r => r.Text));
                    if (NoteMarkdownHeadingRegex.IsMatch(nextPlain.Trim()) || nextPlain.Trim().StartsWith("```", StringComparison.Ordinal))
                        break;
                    var nextIsCode = IsWholeLineFormattedAsCode(nextRuns, nextPlain) ||
                                     (autoGroupPlainCodeLines && LooksLikeCodeLine(nextPlain));
                    if (!nextIsCode) break;
                    blockLines.Add(nextPlain);
                    lineIdx++;
                }

                doc.Blocks.Add(CreateStickyNoteCodeBlock(string.Join("\n", blockLines), null, hostRichTextBox));
                continue;
            }

            // 4) Standart paragraf (liste kutusu + satır içi `kod` + URL linkleri)
            var p = new Paragraph { Margin = new Thickness(0, 1, 0, 1) };
            bool isChecklistLine = false;
            bool isChecklistChecked = false;

            if (rawLinePlain.StartsWith("[ ] ", StringComparison.Ordinal) ||
                rawLinePlain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
            {
                isChecklistLine = true;
                isChecklistChecked = rawLinePlain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase);
                StripPrefixFromLineRuns(lineRuns, 4);

                var capturedLineIdx = lineIdx;
                var cb = new CheckBox
                {
                    IsChecked = isChecklistChecked,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    ToolTip = isChecklistChecked ? "Tamamlanmadı olarak işaretle" : "Tamamlandı olarak işaretle"
                };
                cb.Click += (_, _) => ToggleStickyNoteChecklistLine(note, capturedLineIdx);
                p.Inlines.Add(new InlineUIContainer(cb) { BaselineAlignment = BaselineAlignment.Center });
            }

            var linePlain = string.Concat(lineRuns.Select(r => r.Text));
            var protectedRanges = new List<(int Start, int Length)>();
            int runOffset = 0;
            foreach (var seg in lineRuns)
            {
                if (seg.IsCode && !string.IsNullOrEmpty(seg.Text))
                {
                    protectedRanges.Add((runOffset, seg.Text.Length));
                }
                runOffset += seg.Text?.Length ?? 0;
            }

            var secretSpans = StickyNoteSecretParser.FindSecretSpans(
                linePlain,
                protectedRanges.Count > 0 ? protectedRanges : null);

            if (secretSpans.Count == 0)
            {
                AppendNoteRunsToParagraph(p.Inlines, lineRuns, isChecklistLine, isChecklistChecked, hostRichTextBox);
            }
            else
            {
                int linePos = 0;
                foreach (var span in secretSpans)
                {
                    if (span.Start > linePos)
                    {
                        var prefixRuns = SliceLineRuns(lineRuns, linePos, span.Start - linePos);
                        AppendNoteRunsToParagraph(p.Inlines, prefixRuns, isChecklistLine, isChecklistChecked, hostRichTextBox);
                    }

                    p.Inlines.Add(CreateStickyNoteSecretInline(span.SecretValue, hostRichTextBox));
                    linePos = span.Start + span.Length;
                }

                if (linePos < linePlain.Length)
                {
                    var suffixRuns = SliceLineRuns(lineRuns, linePos, linePlain.Length - linePos);
                    AppendNoteRunsToParagraph(p.Inlines, suffixRuns, isChecklistLine, isChecklistChecked, hostRichTextBox);
                }
            }

            doc.Blocks.Add(p);
        }
    }

    private void AppendNoteRunsToParagraph(
        InlineCollection inlines,
        List<StickyNoteRun> runs,
        bool isChecklistLine,
        bool isChecklistChecked,
        RichTextBox? hostRichTextBox)
    {
        foreach (var seg in runs)
        {
            var text = seg.Text;
            if (string.IsNullOrEmpty(text)) continue;

            var weight = seg.IsBold ? FontWeights.Bold : FontWeights.Normal;
            var style = seg.IsItalic ? FontStyles.Italic : FontStyles.Normal;
            var decorations = BuildTextDecorations(seg.IsUnderline, isChecklistLine && isChecklistChecked);
            var checkedFg = isChecklistLine && isChecklistChecked ? NoteCheckedBrush : null;

            if (seg.IsCode)
            {
                inlines.Add(CreateNoteSegmentRun(text, weight, style, isCode: true, isHighlight: false, decorations, checkedFg));
                continue;
            }

            // Normal metin içindeki `satır içi kod` bölümlerini ayırarak özel vurgula
            int pos = 0;
            foreach (Match codeMatch in NoteInlineBacktickRegex.Matches(text))
            {
                if (codeMatch.Index > pos)
                {
                    AppendTextWithLinks(
                        inlines,
                        text[pos..codeMatch.Index],
                        weight,
                        style,
                        seg.IsHighlight,
                        decorations,
                        checkedFg,
                        hostRichTextBox);
                }

                inlines.Add(CreateNoteSegmentRun(
                    codeMatch.Groups[1].Value,
                    weight,
                    style,
                    isCode: true,
                    isHighlight: false,
                    decorations,
                    checkedFg));

                pos = codeMatch.Index + codeMatch.Length;
            }

            if (pos < text.Length)
            {
                AppendTextWithLinks(
                    inlines,
                    text[pos..],
                    weight,
                    style,
                    seg.IsHighlight,
                    decorations,
                    checkedFg,
                    hostRichTextBox);
            }
        }
    }

    private static List<StickyNoteRun> SliceLineRuns(List<StickyNoteRun> lineRuns, int sliceStart, int sliceLength)
    {
        var result = new List<StickyNoteRun>();
        if (sliceLength <= 0) return result;

        int sliceEnd = sliceStart + sliceLength;
        int cursor = 0;
        foreach (var run in lineRuns)
        {
            var text = run.Text ?? string.Empty;
            int runStart = cursor;
            int runEnd = runStart + text.Length;
            cursor = runEnd;

            if (runEnd <= sliceStart) continue;
            if (runStart >= sliceEnd) break;

            int overlapStart = Math.Max(runStart, sliceStart) - runStart;
            int overlapEnd = Math.Min(runEnd, sliceEnd) - runStart;
            if (overlapEnd > overlapStart)
            {
                result.Add(run.CloneWithText(text[overlapStart..overlapEnd]));
            }
        }

        return result;
    }

    private static readonly Brush NoteSecretMaskedBgBrush = CreateFrozenBrush("#2264748B");
    private static readonly Brush NoteSecretRevealedBgBrush = CreateFrozenBrush("#3338BDF8");
    private static readonly Brush NoteSecretBorderBrush = CreateFrozenBrush("#5564748B");
    private static readonly Brush NoteSecretRevealedBorderBrush = CreateFrozenBrush("#990284C7");

    private InlineUIContainer CreateStickyNoteSecretInline(string secretValue, RichTextBox? hostRichTextBox)
    {
        var textBrush = hostRichTextBox?.Foreground ?? NoteCheckedBrush;
        const string maskedPlaceholder = "••••••••";
        bool isRevealed = false;

        var secretText = new TextBlock
        {
            Text = maskedPlaceholder,
            FontFamily = NoteCodeFont,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = textBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 5, 0)
        };

        var eyeBtn = new Button
        {
            Content = "👁",
            FontSize = 11,
            Padding = new Thickness(3, 0, 3, 0),
            Background = Brushes.Transparent,
            Foreground = textBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Şifreyi göster (15 sn sonra otomatik gizlenir)"
        };

        var copyBtn = new Button
        {
            Content = "📋",
            FontSize = 11,
            Padding = new Thickness(3, 0, 2, 0),
            Background = Brushes.Transparent,
            Foreground = textBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Şifreyi açmadan panoya kopyala"
        };

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        buttonsPanel.Children.Add(eyeBtn);
        buttonsPanel.Children.Add(copyBtn);

        var pillGrid = new Grid();
        pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(secretText, 0);
        Grid.SetColumn(buttonsPanel, 1);
        pillGrid.Children.Add(secretText);
        pillGrid.Children.Add(buttonsPanel);

        var pillBorder = new Border
        {
            Background = NoteSecretMaskedBgBrush,
            BorderBrush = NoteSecretBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 1, 4, 1),
            Margin = new Thickness(2, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = pillGrid
        };

        if (hostRichTextBox is not null)
        {
            void ApplyMaxWidth()
            {
                var w = hostRichTextBox.ActualWidth;
                if (w > 60)
                    pillBorder.MaxWidth = Math.Max(140, w - 24);
            }
            ApplyMaxWidth();

            var weakBorder = new WeakReference<Border>(pillBorder);
            SizeChangedEventHandler? sizeHandler = null;
            sizeHandler = (_, _) =>
            {
                if (weakBorder.TryGetTarget(out var target))
                {
                    var w = hostRichTextBox.ActualWidth;
                    if (w > 60)
                        target.MaxWidth = Math.Max(140, w - 24);
                }
                else
                {
                    hostRichTextBox.SizeChanged -= sizeHandler;
                }
            };
            hostRichTextBox.SizeChanged += sizeHandler;
        }

        var autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        var copyFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };

        void SetRevealed(bool reveal)
        {
            isRevealed = reveal;
            secretText.Text = reveal ? secretValue : maskedPlaceholder;
            pillBorder.Background = reveal ? NoteSecretRevealedBgBrush : NoteSecretMaskedBgBrush;
            pillBorder.BorderBrush = reveal ? NoteSecretRevealedBorderBrush : NoteSecretBorderBrush;
            eyeBtn.Opacity = reveal ? 1.0 : 0.75;
            eyeBtn.ToolTip = reveal
                ? "Şifreyi gizle"
                : "Şifreyi göster (15 sn sonra otomatik gizlenir)";

            autoHideTimer.Stop();
            if (reveal)
            {
                autoHideTimer.Start();
            }
        }

        autoHideTimer.Tick += (_, _) => SetRevealed(false);
        copyFeedbackTimer.Tick += (_, _) =>
        {
            copyFeedbackTimer.Stop();
            copyBtn.Content = "📋";
        };

        eyeBtn.Click += (_, _) => SetRevealed(!isRevealed);
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(secretValue);
            }
            catch
            {
                return;
            }
            copyBtn.Content = "✓";
            copyFeedbackTimer.Stop();
            copyFeedbackTimer.Start();
        };

        pillBorder.Unloaded += (_, _) =>
        {
            autoHideTimer.Stop();
            copyFeedbackTimer.Stop();
        };

        return new InlineUIContainer(pillBorder) { BaselineAlignment = BaselineAlignment.Center };
    }

    private static bool IsWholeLineFormattedAsCode(List<StickyNoteRun> lineRuns, string rawLinePlain)
    {
        if (string.IsNullOrWhiteSpace(rawLinePlain)) return false;
        if (rawLinePlain.StartsWith("[ ] ", StringComparison.Ordinal) ||
            rawLinePlain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return lineRuns.All(r => r.IsCode || string.IsNullOrWhiteSpace(r.Text)) &&
               lineRuns.Any(r => r.IsCode && !string.IsNullOrWhiteSpace(r.Text));
    }

    private BlockUIContainer CreateStickyNoteCodeBlock(string codeText, string? languageLabel, RichTextBox? hostRichTextBox = null)
    {
        var label = string.IsNullOrWhiteSpace(languageLabel) ? "</> KOD" : $"</> {languageLabel.ToUpperInvariant()}";

        var headerLabel = new TextBlock
        {
            Text = label,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            FontFamily = NoteCodeFont,
            Foreground = NoteCodeBlockAccentBrush,
            VerticalAlignment = VerticalAlignment.Center
        };

        var copyBtn = new Button
        {
            Content = "📋 Kopyala",
            FontSize = 10,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Background = Brushes.Transparent,
            Foreground = NoteCodeBlockTextBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Kodu panoya kopyala"
        };
        copyBtn.Click += (_, e) =>
        {
            e.Handled = true;
            try
            {
                Clipboard.SetText(codeText);
                copyBtn.Content = "✓";
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                t.Tick += (_, _) => { t.Stop(); copyBtn.Content = "📋 Kopyala"; };
                t.Start();
            }
            catch { }
        };

        var runTerminalBtn = new Button
        {
            Content = ">_ Terminale",
            FontSize = 10,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(2, 0, 0, 0),
            Background = Brushes.Transparent,
            Foreground = NoteCodeBlockAccentBrush,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Terminal komut satırına gönder"
        };
        runTerminalBtn.Click += (_, e) =>
        {
            e.Handled = true;
            var cmdLines = codeText.Replace("\r\n", "\n")
                .Split('\n')
                .Select(StripInlineShellComment)
                .Where(l => !string.IsNullOrWhiteSpace(l));
            var singleLine = string.Join("; ", cmdLines);
            if (string.IsNullOrWhiteSpace(singleLine)) singleLine = codeText.Trim();
            if (TerminalDrawer.Visibility != Visibility.Visible)
                ToggleTerminalDrawer();
            TerminalInputBox.Text = singleLine;
            TerminalInputBox.Focus();
            TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
        };

        var rightButtons = new StackPanel { Orientation = Orientation.Horizontal };
        rightButtons.Children.Add(copyBtn);
        rightButtons.Children.Add(runTerminalBtn);
        DockPanel.SetDock(rightButtons, Dock.Right);

        var headerDock = new DockPanel();
        headerDock.Children.Add(rightButtons);
        headerDock.Children.Add(headerLabel);

        var headerBorder = new Border
        {
            Background = NoteCodeBlockHeaderBrush,
            Padding = new Thickness(8, 3, 6, 3),
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Child = headerDock
        };

        var codeDoc = BuildSyntaxHighlightedCodeDocument(codeText);
        var codeBox = new RichTextBox(codeDoc)
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            IsDocumentEnabled = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = NoteCodeBlockTextBrush,
            CaretBrush = Brushes.Transparent,
            SelectionBrush = CreateFrozenBrush("#2563EB"),
            SelectionOpacity = 0.35,
            FontFamily = NoteCodeFont,
            FontSize = 11.5,
            Padding = new Thickness(8, 6, 8, 6),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Cursor = Cursors.IBeam
        };
        codeBox.PreviewMouseWheel += StickyNoteRichBox_PreviewMouseWheel;

        var cardGrid = new Grid();
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(headerBorder, 0);
        Grid.SetRow(codeBox, 1);
        cardGrid.Children.Add(headerBorder);
        cardGrid.Children.Add(codeBox);

        var outerBorder = new Border
        {
            Background = NoteCodeBlockBgBrush,
            BorderBrush = NoteCodeBlockAccentBrush,
            BorderThickness = new Thickness(3, 1, 1, 1),
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 4, 0, 4),
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = cardGrid
        };

        if (hostRichTextBox is not null)
        {
            void ApplyMaxWidth()
            {
                var w = hostRichTextBox.ActualWidth;
                if (w > 60)
                    outerBorder.MaxWidth = Math.Max(180, w - 20);
            }
            ApplyMaxWidth();

            var weakBorder = new WeakReference<Border>(outerBorder);
            SizeChangedEventHandler? sizeHandler = null;
            sizeHandler = (_, _) =>
            {
                if (weakBorder.TryGetTarget(out var target))
                {
                    var w = hostRichTextBox.ActualWidth;
                    if (w > 60)
                        target.MaxWidth = Math.Max(180, w - 20);
                }
                else
                {
                    hostRichTextBox.SizeChanged -= sizeHandler;
                }
            };
            hostRichTextBox.SizeChanged += sizeHandler;
        }

        return new BlockUIContainer(outerBorder) { Margin = new Thickness(0, 2, 0, 2) };
    }

    private static readonly Brush CodeCommentBrush = CreateFrozenBrush("#86EFAC");
    private static readonly Brush CodeKeywordBrush = CreateFrozenBrush("#38BDF8");

    private static FlowDocument BuildSyntaxHighlightedCodeDocument(string codeText)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = NoteCodeFont,
            FontSize = 11.5,
            Foreground = NoteCodeBlockTextBrush
        };

        var rawLines = (codeText ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        foreach (var rawLine in rawLines)
        {
            var p = new Paragraph
            {
                Margin = new Thickness(0, 1.5, 0, 1.5),
                LineHeight = 17
            };

            int commentIdx = FindInlineShellCommentIndex(rawLine);
            if (commentIdx >= 0)
            {
                var codePart = rawLine[..commentIdx].TrimEnd();
                var commentPart = rawLine[commentIdx..];

                if (!string.IsNullOrEmpty(codePart))
                {
                    AppendHighlightedCommandRuns(p.Inlines, codePart);
                    p.Inlines.Add(new Run("  "));
                }

                p.Inlines.Add(new Run(commentPart)
                {
                    Foreground = CodeCommentBrush,
                    FontStyle = FontStyles.Italic
                });
            }
            else if (!string.IsNullOrEmpty(rawLine))
            {
                AppendHighlightedCommandRuns(p.Inlines, rawLine);
            }

            doc.Blocks.Add(p);
        }

        return doc;
    }

    private static void AppendHighlightedCommandRuns(InlineCollection inlines, string codePart)
    {
        var leadingLen = 0;
        while (leadingLen < codePart.Length && char.IsWhiteSpace(codePart[leadingLen]))
            leadingLen++;

        if (leadingLen > 0)
            inlines.Add(new Run(codePart[..leadingLen]));

        var rest = codePart[leadingLen..];
        var spaceIdx = rest.IndexOfAny([' ', '\t']);
        if (spaceIdx > 0)
        {
            inlines.Add(new Run(rest[..spaceIdx])
            {
                Foreground = CodeKeywordBrush,
                FontWeight = FontWeights.SemiBold
            });
            inlines.Add(new Run(rest[spaceIdx..])
            {
                Foreground = NoteCodeBlockTextBrush
            });
        }
        else if (!string.IsNullOrEmpty(rest))
        {
            inlines.Add(new Run(rest)
            {
                Foreground = CodeKeywordBrush,
                FontWeight = FontWeights.SemiBold
            });
        }
    }

    private static int FindInlineShellCommentIndex(string line)
    {
        if (string.IsNullOrEmpty(line)) return -1;
        bool inSingle = false;
        bool inDouble = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && (inDouble || !inSingle))
            {
                i++;
                continue;
            }
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
                continue;
            }
            if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
                continue;
            }

            if (!inSingle && !inDouble && c == '#')
            {
                if (i == 0)
                {
                    if (line.StartsWith("#!", StringComparison.Ordinal) ||
                        line.StartsWith("#region", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("#endregion", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("#pragma", StringComparison.OrdinalIgnoreCase))
                    {
                        return -1;
                    }
                    return 0;
                }
                if (char.IsWhiteSpace(line[i - 1]))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static string StripInlineShellComment(string line)
    {
        int idx = FindInlineShellCommentIndex(line);
        return idx >= 0 ? line[..idx].Trim() : line.Trim();
    }

    private void AppendTextWithLinks(
        InlineCollection inlines,
        string text,
        FontWeight weight,
        FontStyle style,
        bool isHighlight,
        TextDecorationCollection? decorations,
        Brush? foreground,
        RichTextBox? hostRichTextBox)
    {
        int lastIndex = 0;
        foreach (Match match in NoteUrlRegex.Matches(text))
        {
            if (match.Index > lastIndex)
            {
                inlines.Add(CreateNoteSegmentRun(
                    text[lastIndex..match.Index],
                    weight,
                    style,
                    isCode: false,
                    isHighlight,
                    decorations,
                    foreground));
            }

            var rawUrl = match.Value.TrimEnd('.', ',', ';', ')', ']');
            var targetUrl = rawUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? rawUrl
                : "https://" + rawUrl;

            var link = new Hyperlink(CreateNoteSegmentRun(rawUrl, weight, style, isCode: false, isHighlight, TextDecorations.Underline, null))
            {
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1D4ED8")),
                Cursor = Cursors.Hand,
                TextDecorations = TextDecorations.Underline,
                ToolTip = $"Tıklayarak aç: {targetUrl}"
            };
            if (hostRichTextBox is not null)
            {
                Point? linkDownPos = null;
                link.PreviewMouseLeftButtonDown += (_, mouseArgs) =>
                {
                    linkDownPos = mouseArgs.GetPosition(hostRichTextBox);
                };
                link.PreviewMouseLeftButtonUp += async (_, mouseArgs) =>
                {
                    if (linkDownPos is { } startPos)
                    {
                        var upPos = mouseArgs.GetPosition(hostRichTextBox);
                        var dragged = Math.Abs(upPos.X - startPos.X) > SystemParameters.MinimumHorizontalDragDistance ||
                                      Math.Abs(upPos.Y - startPos.Y) > SystemParameters.MinimumVerticalDragDistance;
                        linkDownPos = null;
                        if (!dragged && hostRichTextBox.Selection.IsEmpty)
                        {
                            mouseArgs.Handled = true;
                            await CreateTabAsync(targetUrl, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, switchTo: true);
                        }
                    }
                };
            }
            inlines.Add(link);
            lastIndex = match.Index + rawUrl.Length;
        }

        if (lastIndex < text.Length)
        {
            inlines.Add(CreateNoteSegmentRun(
                text[lastIndex..],
                weight,
                style,
                isCode: false,
                isHighlight,
                decorations,
                foreground));
        }
    }

    private static Run CreateNoteSegmentRun(
        string text,
        FontWeight weight,
        FontStyle style,
        bool isCode,
        bool isHighlight,
        TextDecorationCollection? decorations,
        Brush? foreground)
    {
        var run = new Run(text)
        {
            FontWeight = weight,
            FontStyle = style,
            Background = isCode ? NoteInlineCodeBgBrush : (isHighlight ? NoteHighlightBrush : Brushes.Transparent),
            TextDecorations = decorations
        };
        if (isCode)
        {
            run.FontFamily = NoteCodeFont;
            run.Foreground = NoteInlineCodeFgBrush;
        }
        else if (foreground is not null)
        {
            run.Foreground = foreground;
        }
        return run;
    }

    private static TextDecorationCollection? BuildTextDecorations(bool underline, bool strikethrough)
    {
        if (!underline && !strikethrough) return null;
        var col = new TextDecorationCollection();
        if (underline) col.Add(TextDecorations.Underline[0]);
        if (strikethrough) col.Add(TextDecorations.Strikethrough[0]);
        return col;
    }

    private static (string PlainText, List<StickyNoteRun>? Runs) ExtractNoteContent(FlowDocument doc)
    {
        var rawRuns = new List<StickyNoteRun>();
        bool firstBlock = true;

        foreach (var block in doc.Blocks)
        {
            if (!firstBlock)
            {
                rawRuns.Add(new StickyNoteRun { Text = "\n" });
            }
            firstBlock = false;

            if (block is Paragraph paragraph)
            {
                CollectInlineRuns(paragraph.Inlines, rawRuns);
            }
            else if (block is Section section)
            {
                var range = new TextRange(section.ContentStart, section.ContentEnd);
                if (!string.IsNullOrEmpty(range.Text))
                {
                    rawRuns.Add(new StickyNoteRun { Text = range.Text.Replace("\r\n", "\n") });
                }
            }
        }

        return NormalizeAndTrimRuns(rawRuns);
    }

    private static void CollectInlineRuns(InlineCollection inlines, List<StickyNoteRun> output)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    if (!string.IsNullOrEmpty(run.Text))
                    {
                        var fw = run.GetValue(TextElement.FontWeightProperty) is FontWeight weight
                            ? weight
                            : run.FontWeight;
                        var fs = run.GetValue(TextElement.FontStyleProperty) is FontStyle style
                            ? style
                            : run.FontStyle;
                        var td = run.GetValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
                        var bg = run.GetValue(TextElement.BackgroundProperty) as SolidColorBrush;
                        var ff = run.GetValue(TextElement.FontFamilyProperty) as FontFamily ?? run.FontFamily;
                        var isCode = (ff is not null && ff.Source.Contains("Consolas", StringComparison.OrdinalIgnoreCase)) ||
                                     (bg is not null && bg.Color == NoteInlineCodeBgBrush.Color);

                        output.Add(new StickyNoteRun
                        {
                            Text = run.Text.Replace("\r\n", "\n"),
                            IsBold = fw.ToOpenTypeWeight() >= FontWeights.Bold.ToOpenTypeWeight(),
                            IsItalic = fs == FontStyles.Italic,
                            IsUnderline = td is not null && td.Contains(TextDecorations.Underline[0]),
                            IsHighlight = !isCode && bg is not null && bg.Color == NoteHighlightBrush.Color,
                            IsCode = isCode
                        });
                    }
                    break;
                case LineBreak:
                    output.Add(new StickyNoteRun { Text = "\n" });
                    break;
                case Span span:
                    CollectInlineRuns(span.Inlines, output);
                    break;
            }
        }
    }

    private static (string PlainText, List<StickyNoteRun>? Runs) NormalizeAndTrimRuns(List<StickyNoteRun> rawRuns)
    {
        var merged = new List<StickyNoteRun>();
        foreach (var run in rawRuns)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            if (merged.Count > 0 && merged[^1].SameStyleAs(run))
            {
                merged[^1].Text += run.Text;
            }
            else
            {
                merged.Add(run.CloneWithText(run.Text));
            }
        }

        while (merged.Count > 0)
        {
            var trimmed = merged[0].Text.TrimStart();
            if (string.IsNullOrEmpty(trimmed))
            {
                merged.RemoveAt(0);
            }
            else
            {
                merged[0].Text = trimmed;
                break;
            }
        }

        while (merged.Count > 0)
        {
            var trimmed = merged[^1].Text.TrimEnd();
            if (string.IsNullOrEmpty(trimmed))
            {
                merged.RemoveAt(merged.Count - 1);
            }
            else
            {
                merged[^1].Text = trimmed;
                break;
            }
        }

        if (merged.Count == 0)
        {
            return (string.Empty, null);
        }

        var finalRuns = new List<StickyNoteRun>();
        foreach (var run in merged)
        {
            if (finalRuns.Count > 0 && finalRuns[^1].SameStyleAs(run))
            {
                finalRuns[^1].Text += run.Text;
            }
            else
            {
                finalRuns.Add(run);
            }
        }

        var plainText = string.Concat(finalRuns.Select(r => r.Text));
        var hasFormatting = finalRuns.Any(r => r.HasFormatting);
        return (plainText, hasFormatting ? finalRuns : null);
    }

    private static void NoteRichTextBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not RichTextBox rtb) return;
        e.CancelCommand();
        e.Handled = true;

        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            var text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if (!string.IsNullOrEmpty(text))
            {
                var wasBold = IsSelectionFormatted(rtb, NoteFormatKind.Bold);
                var wasItalic = IsSelectionFormatted(rtb, NoteFormatKind.Italic);
                var wasUnderline = IsSelectionFormatted(rtb, NoteFormatKind.Underline);
                var wasHighlight = IsSelectionFormatted(rtb, NoteFormatKind.Highlight);
                var wasCode = IsSelectionFormatted(rtb, NoteFormatKind.Code);
                rtb.Selection.Text = text.Replace("\r\n", "\n");
                rtb.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, wasBold ? FontWeights.Bold : FontWeights.Normal);
                rtb.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, wasItalic ? FontStyles.Italic : FontStyles.Normal);
                rtb.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, wasUnderline ? TextDecorations.Underline : null);
                if (wasCode)
                {
                    rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, NoteCodeFont);
                    rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, NoteInlineCodeBgBrush);
                    rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, NoteInlineCodeFgBrush);
                }
                else
                {
                    rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, rtb.FontFamily);
                    rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, wasHighlight ? NoteHighlightBrush : Brushes.Transparent);
                    rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, rtb.Foreground ?? Brushes.White);
                }
                rtb.CaretPosition = rtb.Selection.End;
            }
        }
    }

    private void StickyNote_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Visual dep && FindVisualParent<Button>(dep) is not null)
        {
            _dragPendingNote = null;
            return;
        }

        if (sender is FrameworkElement fe && fe.DataContext is StickyNoteItem note)
        {
            _dragPendingNote = note;
            _noteDragStartPoint = e.GetPosition(null);
        }
        else
        {
            _dragPendingNote = null;
        }
    }

    private void BtnIncognitoSearch_Click(object sender, RoutedEventArgs e)
    {
        NavigateActiveTab(IncognitoSearchBox.Text);
        IncognitoSearchBox.Clear();
    }

    private void IncognitoSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NavigateActiveTab(IncognitoSearchBox.Text);
            IncognitoSearchBox.Clear();
        }
    }

    private void StickyNote_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragPendingNote = null;
            return;
        }
        if (sender is not FrameworkElement fe || fe.DataContext is not StickyNoteItem note || _dragPendingNote != note)
        {
            return;
        }

        var diff = _noteDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _dragPendingNote = null;
            note.IsDragging = true;
            try
            {
                DragDrop.DoDragDrop(fe, note, DragDropEffects.Move);
            }
            finally
            {
                note.IsDragging = false;
                foreach (var n in _notes) n.IsDragTarget = false;
            }
        }
    }

    private void StickyNote_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(StickyNoteItem)) is StickyNoteItem sourceNote &&
            sender is FrameworkElement fe && fe.DataContext is StickyNoteItem targetNote &&
            sourceNote != targetNote)
        {
            targetNote.IsDragTarget = true;
        }
    }

    private void StickyNote_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is StickyNoteItem targetNote)
        {
            targetNote.IsDragTarget = false;
        }
    }

    private void StickyNote_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(StickyNoteItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void StickyNote_Drop(object sender, DragEventArgs e)
    {
        foreach (var n in _notes)
        {
            n.IsDragging = false;
            n.IsDragTarget = false;
        }

        if (e.Data.GetData(typeof(StickyNoteItem)) is not StickyNoteItem sourceNote) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not StickyNoteItem targetNote) return;
        if (sourceNote == targetNote) return;

        var oldIdx = _notes.IndexOf(sourceNote);
        var newIdx = _notes.IndexOf(targetNote);
        if (oldIdx >= 0 && newIdx >= 0)
        {
            var pinnedCount = _notes.Count(n => n.IsPinned);
            newIdx = sourceNote.IsPinned
                ? Math.Clamp(newIdx, 0, Math.Max(0, pinnedCount - 1))
                : Math.Clamp(newIdx, Math.Min(pinnedCount, _notes.Count - 1), _notes.Count - 1);
            if (oldIdx != newIdx)
            {
                _notes.Move(oldIdx, newIdx);
                RefreshStickyNotesView();
                SaveCurrentSessionState();
            }
        }
    }

    private void ClearAllGroupDragStates()
    {
        foreach (var g in _groups)
        {
            g.IsDragging = false;
            g.IsDragTarget = false;
        }
    }

    private void MoveGroupToIndex(TabGroup sourceGroup, int targetIndex)
    {
        var oldIdx = _groups.IndexOf(sourceGroup);
        if (oldIdx < 0) return;

        var clampedTarget = Math.Clamp(targetIndex, 0, _groups.Count - 1);
        if (oldIdx == clampedTarget) return;

        _groups.Move(oldIdx, clampedTarget);
        SortTabsByGroup();
        RefreshTabBarVisibility();
        SaveCurrentSessionState();
    }

    private void GroupMenuMoveLeft_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is TabGroup group)
        {
            var idx = _groups.IndexOf(group);
            if (idx > 0) MoveGroupToIndex(group, idx - 1);
        }
    }

    private void GroupMenuMoveRight_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is TabGroup group)
        {
            var idx = _groups.IndexOf(group);
            if (idx >= 0 && idx < _groups.Count - 1) MoveGroupToIndex(group, idx + 1);
        }
    }

    private void GroupPill_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is TabGroup group)
        {
            _groupDragStartPoint = e.GetPosition(this);
            _groupDragCandidate = group;
            _groupDragStarted = false;
        }
    }

    private void GroupPill_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _groupDragCandidate is null || _groupDragStarted)
            return;

        var pos = e.GetPosition(this);
        var diff = _groupDragStartPoint - pos;
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            if (sender is FrameworkElement fe && fe.Tag is TabGroup group && group == _groupDragCandidate)
            {
                _groupDragStarted = true;
                group.IsDragging = true;
                try
                {
                    DragDrop.DoDragDrop(fe, group, DragDropEffects.Move);
                }
                finally
                {
                    ClearAllGroupDragStates();
                    _groupDragCandidate = null;
                    _groupDragStarted = false;
                }
            }
        }
    }

    private void GroupPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_groupDragStarted &&
            _groupDragCandidate is not null &&
            sender is FrameworkElement fe &&
            fe.Tag is TabGroup group &&
            group == _groupDragCandidate)
        {
            ToggleGroupCollapse(group);
        }
        _groupDragCandidate = null;
        _groupDragStarted = false;
    }

    private void GroupMenuToggleCollapse_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is TabGroup group)
        {
            ToggleGroupCollapse(group);
        }
    }

    private void GroupMenuSleep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not TabGroup group) return;

        var groupTabs = _tabs.Where(t => !t.IsIncognito && t.GroupId == group.Id).ToList();
        if (groupTabs.Count == 0) return;

        if (_tabs.Count <= 1)
        {
            MessageBox.Show("Açık olan tek sekme uyutulamaz.", "Sekme Uyut", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_activeTab is not null && groupTabs.Contains(_activeTab))
        {
            var other = _tabs.FirstOrDefault(t => t.IsIncognito || t.GroupId != group.Id);
            if (other is not null) SwitchToTab(other);
        }

        foreach (var tab in groupTabs)
        {
            if (tab == _activeTab) continue;
            SleepTab(tab);
        }

        RefreshWebViewHosts();
    }

    private void ToggleGroupCollapse(TabGroup group)
    {
        group.IsCollapsed = !group.IsCollapsed;
        if (group.IsCollapsed && _activeTab is not null && !_activeTab.IsIncognito && _activeTab.GroupId == group.Id)
        {
            var otherVisible = _tabs.FirstOrDefault(t =>
                !t.IsIncognito && t.GroupId != group.Id && !(_groups.FirstOrDefault(g => g.Id == t.GroupId)?.IsCollapsed ?? false));
            if (otherVisible is not null) SwitchToTab(otherVisible);
        }
        else if (!group.IsCollapsed)
        {
            var firstTab = _tabs.FirstOrDefault(t => !t.IsIncognito && t.GroupId == group.Id);
            if (firstTab is not null) SwitchToTab(firstTab);
        }
        RefreshTabBarVisibility();
        SaveCurrentSessionState();
    }

    private void GroupMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not TabGroup group) return;
        if (group.Id == "general")
        {
            MessageBox.Show("Varsayılan 'Genel' grubu silinemez.", "Gruplar", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var general = _groups.FirstOrDefault(g => g.Id == "general") ?? _groups.First();
        var movedAny = false;
        foreach (var tab in _tabs.Where(t => !t.IsIncognito && t.GroupId == group.Id).ToList())
        {
            group.Tabs.Remove(tab);
            if (!general.Tabs.Contains(tab)) general.Tabs.Add(tab);
            tab.GroupId = general.Id;
            tab.GroupColorHex = general.ColorHex;
            movedAny = true;
        }
        if (movedAny && general.IsCollapsed) general.IsCollapsed = false;

        _groups.Remove(group);
        SortTabsByGroup();
        RefreshTabBarVisibility();
        SaveCurrentSessionState();
    }

    private void TabContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var tab = (menu.PlacementTarget as FrameworkElement)?.DataContext as BrowserTabItem;
        var moveItem = menu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Name == "MoveToGroupMenuItem");
        if (moveItem is null || tab is null) return;

        if (tab.IsIncognito)
        {
            moveItem.Visibility = Visibility.Collapsed;
            return;
        }

        moveItem.Visibility = Visibility.Visible;
        moveItem.Items.Clear();
        foreach (var group in _groups)
        {
            var sub = new MenuItem
            {
                Header = group.Name,
                IsChecked = tab.GroupId == group.Id
            };
            sub.Click += (_, _) => MoveTabToGroup(tab, group);
            moveItem.Items.Add(sub);
        }
    }

    private void MoveTabToGroup(BrowserTabItem tab, TabGroup group)
    {
        if (tab.IsIncognito) return;
        foreach (var g in _groups) g.Tabs.Remove(tab);
        if (!group.Tabs.Contains(tab)) group.Tabs.Add(tab);

        tab.GroupId = group.Id;
        tab.GroupColorHex = group.ColorHex;
        group.IsCollapsed = false;
        SortTabsByGroup();
        RefreshTabBarVisibility();
        SaveCurrentSessionState();
    }

    private void SortTabsByGroup()
    {
        var orderMap = _groups
            .Select((g, i) => (g.Id, i))
            .ToDictionary(x => x.Id, x => x.i);

        var sorted = _tabs
            .OrderBy(t => orderMap.TryGetValue(t.GroupId, out var idx) ? idx : int.MaxValue)
            .ThenByDescending(t => t.IsPinned)
            .ToList();

        for (int targetIdx = 0; targetIdx < sorted.Count; targetIdx++)
        {
            var currentIdx = _tabs.IndexOf(sorted[targetIdx]);
            if (currentIdx != targetIdx && currentIdx >= 0)
            {
                _tabs.Move(currentIdx, targetIdx);
            }
        }

        foreach (var g in _groups)
        {
            var gSorted = g.Tabs.OrderByDescending(t => t.IsPinned).ToList();
            for (int i = 0; i < gSorted.Count; i++)
            {
                var cur = g.Tabs.IndexOf(gSorted[i]);
                if (cur != i && cur >= 0) g.Tabs.Move(cur, i);
            }
        }
    }

    private void RefreshTabBarVisibility()
    {
        foreach (var g in _groups)
        {
            g.TabCount = _tabs.Count(t => !t.IsIncognito && t.GroupId == g.Id);
        }

        foreach (var tab in _tabs)
        {
            if (tab.IsIncognito)
            {
                tab.IsVisibleInTabBar = true;
                continue;
            }
            var grp = _groups.FirstOrDefault(g => g.Id == tab.GroupId);
            var collapsed = grp?.IsCollapsed ?? false;
            tab.IsVisibleInTabBar = !collapsed || tab == _activeTab;
        }

        UpdateDynamicTabWidths();
    }

    private void UpdateDynamicTabWidths()
    {
        var visibleTabs = _tabs.Where(t => t.IsVisibleInTabBar).ToList();
        if (visibleTabs.Count == 0) return;

        var pinnedCount = visibleTabs.Count(t => t.IsPinned);
        var unpinnedCount = visibleTabs.Count - pinnedCount;
        if (unpinnedCount <= 0) return;

        var totalWindowWidth = ActualWidth > 0 ? ActualWidth : Width;
        var reserved = 140 + (_groups.Count * 105) + (pinnedCount * 48);
        var availableWidth = Math.Max(260, totalWindowWidth - reserved);
        var targetWidth = Math.Clamp(Math.Floor(availableWidth / unpinnedCount) - 4, 68, 200);

        foreach (var tab in visibleTabs)
        {
            tab.TabWidth = targetWidth;
        }
    }

    private void ScrollTabIntoView(BrowserTabItem tab)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                if (tab.IsIncognito)
                {
                    if (IncognitoTabsItemsControl.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement incEl)
                    {
                        incEl.BringIntoView();
                    }
                    return;
                }

                var group = _groups.FirstOrDefault(g => g.Id == tab.GroupId);
                if (group is null) return;
                if (GroupsItemsControl.ItemContainerGenerator.ContainerFromItem(group) is FrameworkElement grpContainer)
                {
                    var childItemsControl = FindVisualChild<ItemsControl>(grpContainer);
                    if (childItemsControl?.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement tabEl)
                    {
                        tabEl.BringIntoView();
                    }
                }
            }
            catch { }
        }));
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) return typed;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void TabsScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (TabsScrollViewer.ScrollableWidth > 0)
        {
            TabsScrollViewer.ScrollToHorizontalOffset(TabsScrollViewer.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private void BtnDeleteNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StickyNoteItem note)
        {
            _notes.Remove(note);
            SaveCurrentSessionState();
        }
    }

    private void BtnEditNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not StickyNoteItem note) return;
        _editingNoteItem = note;
        EditNoteTitleBox.Text = note.Title ?? string.Empty;
        LoadNoteIntoRichTextBox(EditNoteTextBox, note, EditNotePlaceholder, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);
        WebAreaGrid.Visibility = Visibility.Hidden;
        EditNoteModalOverlay.Visibility = Visibility.Visible;
        EditNoteTextBox.Focus();
    }

    private void EditNoteTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

        if (HandleNoteFormatShortcut(EditNoteTextBox, e, ctrl, shift, alt, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode))
        {
            return;
        }

        if (ctrl && !shift && !alt && (e.Key == Key.Enter || e.Key == Key.Return))
        {
            BtnSaveEditNote_Click(sender, e);
            e.Handled = true;
            return;
        }

        if (!ctrl && !alt && (e.Key == Key.Enter || e.Key == Key.Return))
        {
            if (HandleChecklistEnter(EditNoteTextBox))
            {
                UpdateNotePlaceholder(EditNoteTextBox, EditNotePlaceholder);
                e.Handled = true;
            }
        }
    }

    private void EditNoteTextBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateNoteFormatButtons(EditNoteTextBox, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);
    }

    private void EditNoteTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateNotePlaceholder(EditNoteTextBox, EditNotePlaceholder);
    }

    private void BtnEditNoteBold_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(EditNoteTextBox, NoteFormatKind.Bold, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);

    private void BtnEditNoteItalic_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(EditNoteTextBox, NoteFormatKind.Italic, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);

    private void BtnEditNoteUnderline_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(EditNoteTextBox, NoteFormatKind.Underline, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);

    private void BtnEditNoteHighlight_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(EditNoteTextBox, NoteFormatKind.Highlight, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);

    private void BtnEditNoteCode_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(EditNoteTextBox, NoteFormatKind.Code, BtnEditNoteBold, BtnEditNoteItalic, BtnEditNoteUnderline, BtnEditNoteHighlight, BtnEditNoteCode);

    private void BtnEditNoteChecklist_Click(object sender, RoutedEventArgs e)
        => ToggleChecklistOnCurrentParagraph(EditNoteTextBox, EditNotePlaceholder);

    // --- ANA SAYFA DUVAR KAĞIDI & DİNAMİK RENK ARKA PLANI ---

    private void BtnOpenWallpaperModal_Click(object sender, RoutedEventArgs e)
    {
        WallpaperHexBox.Text = _sessionData.DashboardBgColor;
        UpdateWallpaperModalStatus();
        SetModalsWebVisibility(false);
        WallpaperModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseWallpaperModal_Click(object sender, RoutedEventArgs e)
    {
        WallpaperModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void BtnSelectBgMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string mode) return;
        _sessionData.DashboardBgMode = mode;
        ApplyDashboardBackground();
        UpdateWallpaperModalStatus();
        SaveCurrentSessionState();
    }

    private void BtnPickBgColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex) return;
        _sessionData.DashboardBgMode = "color";
        _sessionData.DashboardBgColor = hex;
        WallpaperHexBox.Text = hex;
        ApplyDashboardBackground();
        UpdateWallpaperModalStatus();
        SaveCurrentSessionState();
    }

    private void BtnApplyCustomBgColor_Click(object sender, RoutedEventArgs e)
    {
        var raw = WallpaperHexBox.Text.Trim();
        if (!raw.StartsWith('#')) raw = "#" + raw;
        try
        {
            _ = (Color)ColorConverter.ConvertFromString(raw);
        }
        catch
        {
            MessageBox.Show("Geçerli bir hex renk kodu girin (örn: #0F766E).", "Arka Plan Rengi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _sessionData.DashboardBgMode = "color";
        _sessionData.DashboardBgColor = raw;
        ApplyDashboardBackground();
        UpdateWallpaperModalStatus();
        SaveCurrentSessionState();
    }

    private void BtnPickCustomWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Görsel Dosyaları (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp"
        };
        if (dlg.ShowDialog() == true)
        {
            _sessionData.DashboardBgMode = "custom_image";
            _sessionData.DashboardCustomImagePath = dlg.FileName;
            ApplyDashboardBackground();
            UpdateWallpaperModalStatus();
            SaveCurrentSessionState();
        }
    }

    private void UpdateWallpaperModalStatus()
    {
        if (WallpaperStatusText is null) return;
        WallpaperStatusText.Text = _sessionData.DashboardBgMode switch
        {
            "dynamic_time" => "Aktif mod: Günün saatine göre otomatik renk geçişi",
            "color" => $"Aktif mod: Özel renk/gradyan ({_sessionData.DashboardBgColor})",
            "daily_wallpaper" => "Aktif mod: Günlük Duvar Kağıdı (Bing Günün Fotoğrafı)",
            "custom_image" => $"Aktif mod: Özel Görsel ({Path.GetFileName(_sessionData.DashboardCustomImagePath)})",
            _ => "Aktif mod: Varsayılan Tema"
        };
    }

    private void ApplyDashboardBackground()
    {
        if (HomePageColorBg is null || HomePageImageBg is null || HomePageScrimBg is null) return;

        var mode = _sessionData.DashboardBgMode ?? "default";
        var isDark = _sessionData.IsDarkTheme;

        HomePageImageBg.Visibility = Visibility.Collapsed;
        HomePageImageBg.Source = null;

        switch (mode)
        {
            case "dynamic_time":
            {
                var hour = DateTime.Now.Hour;
                _lastDynamicBgHour = hour;
                var (c1, c2, label) = hour switch
                {
                    >= 5 and < 12 => isDark ? ("#0C4A6E", "#065F46", "Sabah") : ("#38BDF8", "#34D399", "Sabah"),
                    >= 12 and < 17 => isDark ? ("#1E3A8A", "#0F766E", "Öğle") : ("#60A5FA", "#2DD4BF", "Öğle"),
                    >= 17 and < 21 => isDark ? ("#7C2D12", "#581C87", "Akşam") : ("#FB923C", "#C084FC", "Akşam"),
                    _ => isDark ? ("#1E1B4B", "#090D16", "Gece") : ("#4338CA", "#312E81", "Gece")
                };
                HomePageColorBg.Background = BuildLinearGradient(c1, c2);
                HomePageScrimBg.Background = CreateFrozenBrush(isDark ? "#26000000" : "#18FFFFFF");
                HomePageScrimBg.Visibility = Visibility.Visible;
                if (HomeBgModeBadgeText is not null) HomeBgModeBadgeText.Text = $"Dinamik ({label})";
                break;
            }
            case "color":
            {
                var hex = string.IsNullOrWhiteSpace(_sessionData.DashboardBgColor) ? "#0F766E" : _sessionData.DashboardBgColor;
                Color baseCol;
                try { baseCol = (Color)ColorConverter.ConvertFromString(hex); }
                catch { baseCol = (Color)ColorConverter.ConvertFromString("#0F766E"); }

                var endCol = Color.FromRgb(
                    (byte)Math.Max(0, baseCol.R * 0.55),
                    (byte)Math.Max(0, baseCol.G * 0.62),
                    (byte)Math.Min(255, baseCol.B * 0.85 + 22));
                var brush = new LinearGradientBrush(baseCol, endCol, new Point(0, 0), new Point(1, 1));
                brush.Freeze();
                HomePageColorBg.Background = brush;
                HomePageScrimBg.Background = CreateFrozenBrush(isDark ? "#2A000000" : "#1AFFFFFF");
                HomePageScrimBg.Visibility = Visibility.Visible;
                if (HomeBgModeBadgeText is not null) HomeBgModeBadgeText.Text = "Renk Teması";
                break;
            }
            case "daily_wallpaper":
            {
                HomePageColorBg.Background = BuildLinearGradient(isDark ? "#0F172A" : "#38BDF8", isDark ? "#1E293B" : "#818CF8");
                HomePageScrimBg.Background = CreateFrozenBrush(isDark ? "#44000000" : "#22FFFFFF");
                HomePageScrimBg.Visibility = Visibility.Visible;
                if (HomeBgModeBadgeText is not null) HomeBgModeBadgeText.Text = "Günlük Duvar Kağıdı";

                var dailyPath = GetDailyWallpaperCachePath();
                if (File.Exists(dailyPath))
                {
                    SetDashboardImageFromFile(dailyPath);
                }
                if (!File.Exists(dailyPath) || File.GetLastWriteTime(dailyPath).Date != DateTime.Today)
                {
                    _ = FetchAndApplyDailyWallpaperAsync(dailyPath);
                }
                break;
            }
            case "custom_image":
            {
                HomePageColorBg.Background = (Brush)Resources["AppBgBrush"];
                HomePageScrimBg.Background = CreateFrozenBrush(isDark ? "#44000000" : "#22FFFFFF");
                HomePageScrimBg.Visibility = Visibility.Visible;
                if (HomeBgModeBadgeText is not null) HomeBgModeBadgeText.Text = "Özel Duvar Kağıdı";
                if (!string.IsNullOrWhiteSpace(_sessionData.DashboardCustomImagePath) &&
                    File.Exists(_sessionData.DashboardCustomImagePath))
                {
                    SetDashboardImageFromFile(_sessionData.DashboardCustomImagePath);
                }
                break;
            }
            default:
            {
                HomePageColorBg.Background = (Brush)Resources["AppBgBrush"];
                HomePageScrimBg.Visibility = Visibility.Collapsed;
                if (HomeBgModeBadgeText is not null) HomeBgModeBadgeText.Text = "Arka Plan";
                break;
            }
        }
    }

    private static LinearGradientBrush BuildLinearGradient(string startHex, string endHex)
    {
        var c1 = (Color)ColorConverter.ConvertFromString(startHex);
        var c2 = (Color)ColorConverter.ConvertFromString(endHex);
        var brush = new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static string GetDailyWallpaperCachePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OzelTarayici",
        "daily_wallpaper.jpg");

    private void SetDashboardImageFromFile(string filePath)
    {
        try
        {
            var bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            HomePageImageBg.Source = bmp;
            HomePageImageBg.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private async Task FetchAndApplyDailyWallpaperAsync(string cachePath)
    {
        try
        {
            var json = await WallpaperHttp.GetStringAsync(
                "https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=tr-TR");
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("images", out var images) || images.GetArrayLength() == 0) return;
            var urlRel = images[0].GetProperty("url").GetString();
            if (string.IsNullOrWhiteSpace(urlRel)) return;
            var fullUrl = urlRel.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? urlRel
                : "https://www.bing.com" + urlRel;

            var imgBytes = await WallpaperHttp.GetByteArrayAsync(fullUrl);
            if (imgBytes.Length < 4096) return;

            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = cachePath + ".tmp";
            await File.WriteAllBytesAsync(tmp, imgBytes);
            File.Move(tmp, cachePath, overwrite: true);

            await Dispatcher.InvokeAsync(() =>
            {
                if (_sessionData.DashboardBgMode == "daily_wallpaper")
                {
                    SetDashboardImageFromFile(cachePath);
                }
            });
        }
        catch { }
    }

    private void BtnCloseEditNote_Click(object sender, RoutedEventArgs e)
    {
        _editingNoteItem = null;
        EditNoteModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BtnSaveEditNote_Click(object sender, RoutedEventArgs e)
    {
        if (_editingNoteItem is null) return;
        var (text, runs) = ExtractNoteContent(EditNoteTextBox.Document);
        if (string.IsNullOrEmpty(text))
        {
            MessageBox.Show("Not içeriği boş bırakılamaz.", "Yapışkan Not", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var savedNote = _editingNoteItem;
        savedNote.Title = EditNoteTitleBox.Text.Trim();
        savedNote.Runs = runs;
        savedNote.Text = text;
        _editingNoteItem = null;
        EditNoteModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        RefreshStickyNoteCardVisual(savedNote);
        SaveCurrentSessionState();
    }

    // --- ŞİFRE KASASI & VERİ YEDEKLEME ---

    private void PwdSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshFilteredPasswords();

    private void BtnGeneratePwd_Click(object sender, RoutedEventArgs e)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!@#$%^&*_-+";
        var buffer = new char[16];
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }
        PwdPassBox.Text = new string(buffer);
    }

    private void HandleWebJsonMessage(string json, string verifiedHost, bool isIncognito = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var t)) return;
            var msgType = t.GetString();

            if (msgType == "__link_preview")
            {
                var previewUrl = root.TryGetProperty("url", out var urlEl) ? urlEl.GetString() ?? string.Empty : string.Empty;
                var previewTitle = root.TryGetProperty("title", out var titleEl) ? titleEl.GetString() ?? string.Empty : string.Empty;
                if (IsHttpOrHttpsUrl(previewUrl))
                {
                    _ = OpenLinkPreviewAsync(previewUrl, previewTitle);
                }
                return;
            }

            if (msgType == "__page_error")
            {
                var kind = root.TryGetProperty("kind", out var k) ? k.GetString() ?? "JS" : "JS";
                var message = root.TryGetProperty("message", out var m) ? m.GetString() ?? string.Empty : string.Empty;
                var src = root.TryGetProperty("source", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(message)) return;

                var hostLabel = isIncognito ? "incognito" : verifiedHost;
                var details = string.IsNullOrWhiteSpace(src) || isIncognito
                    ? $"({hostLabel}) {message}"
                    : $"({hostLabel}) {message} [{src}]";
                ErrorLogService.LogError($"WebPage.{kind}", details);
                return;
            }

            if (isIncognito || msgType != "__pwd_capture") return;

            var site = verifiedHost;
            var user = root.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "";
            var pass = root.TryGetProperty("pass", out var p) ? p.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(site) || string.IsNullOrWhiteSpace(pass)) return;

            var existing = _sessionData.SavedPasswords.FirstOrDefault(x =>
                string.Equals(x.Site, site, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Username, user, StringComparison.OrdinalIgnoreCase));

            if (existing is not null && existing.Password == pass) return;

            _pendingCapturedPassword = new SavedPasswordItem
            {
                Site = site,
                Username = user,
                Password = pass
            };

            var actionText = existing is not null ? "güncellensin mi?" : "kasaya kaydedilsin mi?";
            var userLabel = string.IsNullOrWhiteSpace(user) ? "Bu hesap" : $"'{user}'";
            PasswordSavePromptText.Text = $"🔐 {site} için {userLabel} şifresi {actionText}";
            PasswordSaveBar.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void BtnSaveCapturedPwd_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingCapturedPassword is null) return;
        UpsertPassword(_pendingCapturedPassword.Site, _pendingCapturedPassword.Username, _pendingCapturedPassword.Password);
        _pendingCapturedPassword = null;
        PasswordSaveBar.Visibility = Visibility.Collapsed;
    }

    private void BtnDismissCapturedPwd_Click(object sender, RoutedEventArgs e)
    {
        _pendingCapturedPassword = null;
        PasswordSaveBar.Visibility = Visibility.Collapsed;
    }

    private void UpsertPassword(string site, string user, string pass)
    {
        var existing = _sessionData.SavedPasswords.FirstOrDefault(x =>
            string.Equals(x.Site, site, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Username, user, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Password = pass;
        }
        else
        {
            _sessionData.SavedPasswords.Add(new SavedPasswordItem
            {
                Site = site,
                Username = user,
                Password = pass
            });
        }

        RefreshFilteredPasswords();
        SaveCurrentSessionState();
    }

    private void BtnAddPwd_Click(object sender, RoutedEventArgs e)
    {
        var site = PwdSiteBox.Text.Trim();
        var user = PwdUserBox.Text.Trim();
        var pass = PwdPassBox.Text;
        if (string.IsNullOrEmpty(site) || string.IsNullOrEmpty(pass)) return;

        UpsertPassword(site, user, pass);
        PwdSiteBox.Clear();
        PwdUserBox.Clear();
        PwdPassBox.Clear();
    }

    private async void BtnAutofillPwd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SavedPasswordItem item &&
            _activeTab?.WebView?.CoreWebView2 is not null && !_activeTab.IsHome)
        {
            await InjectCredentialsAsync(_activeTab.WebView.CoreWebView2, item);
        }
    }

    private async void BtnCopyPwd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SavedPasswordItem item)
        {
            var copied = item.Password;
            Clipboard.SetText(copied);
            await Task.Delay(TimeSpan.FromSeconds(25));
            try
            {
                if (Clipboard.ContainsText() && Clipboard.GetText() == copied)
                {
                    Clipboard.Clear();
                }
            }
            catch { }
        }
    }

    private void BtnDeletePwd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SavedPasswordItem item)
        {
            _sessionData.SavedPasswords.Remove(item);
            RefreshFilteredPasswords();
            SaveCurrentSessionState();
        }
    }

    private void BtnTogglePwdVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SavedPasswordItem item)
        {
            item.IsPasswordVisible = !item.IsPasswordVisible;
        }
    }

    private void BtnEditPwd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not SavedPasswordItem item) return;
        _editingPasswordItem = item;
        EditPwdSiteBox.Text = item.Site;
        EditPwdUserBox.Text = item.Username;
        EditPwdPassBox.Text = item.Password;
        WebAreaGrid.Visibility = Visibility.Hidden;
        EditPasswordModalOverlay.Visibility = Visibility.Visible;
        EditPwdPassBox.Focus();
    }

    private void BtnCloseEditPwd_Click(object sender, RoutedEventArgs e)
    {
        _editingPasswordItem = null;
        EditPasswordModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BtnGenerateEditPwd_Click(object sender, RoutedEventArgs e)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!@#$%^&*_-+";
        var buffer = new char[16];
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }
        EditPwdPassBox.Text = new string(buffer);
    }

    private void BtnSaveEditPwd_Click(object sender, RoutedEventArgs e)
    {
        if (_editingPasswordItem is null) return;
        var site = EditPwdSiteBox.Text.Trim();
        var user = EditPwdUserBox.Text.Trim();
        var pass = EditPwdPassBox.Text;

        if (string.IsNullOrEmpty(site) || string.IsNullOrEmpty(pass))
        {
            MessageBox.Show("Site ve şifre alanları boş bırakılamaz.", "Şifre Düzenle", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _editingPasswordItem.Site = site;
        _editingPasswordItem.Username = user;
        _editingPasswordItem.Password = pass;
        _editingPasswordItem = null;

        EditPasswordModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        RefreshFilteredPasswords();
        SaveCurrentSessionState();
    }

    private void ShowMasterPasswordPrompt(string title, string description, Action<string> onConfirm)
    {
        MasterPwdTitleText.Text = title;
        MasterPwdDescText.Text = description;
        MasterPwdBox.Clear();
        _masterPwdCallback = onConfirm;
        WebAreaGrid.Visibility = Visibility.Hidden;
        MasterPasswordModalOverlay.Visibility = Visibility.Visible;
        MasterPwdBox.Focus();
    }

    private void BtnCancelMasterPwd_Click(object sender, RoutedEventArgs e)
    {
        _masterPwdCallback = null;
        MasterPasswordModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void MasterPwdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnConfirmMasterPwd_Click(sender, e);
    }

    private void BtnConfirmMasterPwd_Click(object sender, RoutedEventArgs e)
    {
        var pwd = MasterPwdBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            MessageBox.Show("Lütfen bir ana parola girin.", "Ana Parola", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cb = _masterPwdCallback;
        _masterPwdCallback = null;
        MasterPasswordModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        cb?.Invoke(pwd);
    }

    private void BtnExportPasswords_Click(object sender, RoutedEventArgs e)
    {
        if (_sessionData.SavedPasswords.Count == 0)
        {
            MessageBox.Show("Dışa aktarılacak kayıtlı şifre bulunmuyor.", "Şifre Kasası", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Filter = "Şifreli Kasa - AES-256 (*.ozelpwd)|*.ozelpwd|Chrome / Edge Uyumlu CSV (*.csv)|*.csv|JSON (*.json)|*.json",
            FileName = $"OzelTarayici_Sifreler_{DateTime.Now:yyyyMMdd}"
        };

        if (dlg.ShowDialog() != true) return;

        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext == ".ozelpwd")
        {
            ShowMasterPasswordPrompt(
                "🔐 Şifreli Kasa Dışa Aktar",
                "Bu yedek dosyasını AES-256-GCM ile şifrelemek için bir ana parola belirleyin (başka bir bilgisayarda açarken bu parola gerekecektir):",
                masterPwd =>
                {
                    try
                    {
                        PasswordPortabilityService.ExportEncrypted(dlg.FileName, _sessionData.SavedPasswords, masterPwd);
                        MessageBox.Show($"{_sessionData.SavedPasswords.Count} şifre AES-256 ile şifrelenerek dışa aktarıldı.", "Dışa Aktarma Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Dışa aktarma başarısız: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                });
        }
        else if (ext == ".csv")
        {
            var confirm = MessageBox.Show(
                "CSV dosyaları şifresiz (düz metin) olarak kaydedilir. Ayrıca Excel gibi uygulamalarda açılması güvenlik riski oluşturabilir. Devam etmek istiyor musunuz?",
                "Güvenlik Uyarısı",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                PasswordPortabilityService.ExportCsv(dlg.FileName, _sessionData.SavedPasswords);
                MessageBox.Show($"{_sessionData.SavedPasswords.Count} şifre Chrome/Edge uyumlu CSV olarak dışa aktarıldı.", "Dışa Aktarma Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"CSV dışa aktarılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        else
        {
            var confirm = MessageBox.Show(
                "JSON dosyaları şifresiz (düz metin) olarak kaydedilir. Güvenlik için .ozelpwd formatı önerilir. Devam etmek istiyor musunuz?",
                "Güvenlik Uyarısı",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                PasswordPortabilityService.ExportJson(dlg.FileName, _sessionData.SavedPasswords);
                MessageBox.Show($"{_sessionData.SavedPasswords.Count} şifre JSON olarak dışa aktarıldı.", "Dışa Aktarma Başarılı", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"JSON dışa aktarılamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnImportPasswords_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Desteklenen Şifre Dosyaları (*.ozelpwd;*.csv;*.json)|*.ozelpwd;*.csv;*.json|Şifreli Kasa (*.ozelpwd)|*.ozelpwd|Chrome / Edge CSV (*.csv)|*.csv|JSON (*.json)|*.json"
        };

        if (dlg.ShowDialog() != true) return;

        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext == ".ozelpwd")
        {
            ShowMasterPasswordPrompt(
                "🔓 Şifreli Kasa İçe Aktar",
                "Şifreli yedek dosyasını çözmek için ana parolayı girin:",
                masterPwd =>
                {
                    try
                    {
                        var imported = PasswordPortabilityService.ImportEncrypted(dlg.FileName, masterPwd);
                        FinalizePasswordImport(imported);
                    }
                    catch
                    {
                        MessageBox.Show("Ana parola hatalı veya dosya bozuk.", "İçe Aktarma Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                });
        }
        else if (ext == ".csv")
        {
            try
            {
                var imported = PasswordPortabilityService.ImportCsv(dlg.FileName);
                FinalizePasswordImport(imported);
            }
            catch
            {
                MessageBox.Show("CSV dosyası okunamadı.", "İçe Aktarma Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        else
        {
            try
            {
                var imported = PasswordPortabilityService.ImportJson(dlg.FileName);
                FinalizePasswordImport(imported);
            }
            catch
            {
                MessageBox.Show("JSON dosyası okunamadı.", "İçe Aktarma Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void FinalizePasswordImport(List<SavedPasswordItem> imported)
    {
        var report = PasswordPortabilityService.MergeInto(_sessionData.SavedPasswords, imported);
        RefreshFilteredPasswords();
        SaveCurrentSessionState();
        MessageBox.Show(
            $"İçe aktarma tamamlandı:\n\n• {report.Added} yeni şifre eklendi\n• {report.Updated} mevcut şifre güncellendi\n• {report.Skipped} aynı kayıt atlandı",
            "Şifre İçe Aktarma Raporu",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void BtnExportData_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentSessionState();
        var dlg = new SaveFileDialog
        {
            Filter = "JSON Yedeği (*.json)|*.json",
            FileName = $"OzelTarayici_Yedek_{DateTime.Now:yyyyMMdd}.json"
        };
        if (dlg.ShowDialog() == true)
        {
            var exportPayload = new AppSessionData
            {
                Groups = _sessionData.Groups,
                Tabs = new List<SavedTabState>(),
                Bookmarks = _sessionData.Bookmarks,
                Reminders = _sessionData.Reminders,
                StickyNotes = _sessionData.StickyNotes,
                SavedPasswords = _sessionData.SavedPasswords,
                History = new List<HistoryEntry>(),
                Downloads = new List<DownloadRecord>(),
                SidebarApps = _sessionData.SidebarApps,
                CompatibleDomains = _sessionData.CompatibleDomains,
                Location = _sessionData.Location,
                ActiveTabIndex = 0,
                IsDarkTheme = _sessionData.IsDarkTheme,
                IsAdBlockEnabled = _sessionData.IsAdBlockEnabled,
                IsCookieBannerBlockerEnabled = _sessionData.IsCookieBannerBlockerEnabled,
                BlockAllCookies = _sessionData.BlockAllCookies,
                IsAntiFingerprintEnabled = _sessionData.IsAntiFingerprintEnabled,
                DashboardBgMode = _sessionData.DashboardBgMode,
                DashboardBgColor = _sessionData.DashboardBgColor,
                DashboardCustomImagePath = _sessionData.DashboardCustomImagePath,
                AccentColorHex = _sessionData.AccentColorHex,
                SiteZoomLevels = _sessionData.SiteZoomLevels,
                SiteNotes = _sessionData.SiteNotes,
                ShowFinanceTicker = _sessionData.ShowFinanceTicker,
                FinanceSymbols = _sessionData.FinanceSymbols,
                ShowRssFeed = _sessionData.ShowRssFeed,
                RssFeeds = _sessionData.RssFeeds,
                ScratchpadText = _sessionData.ScratchpadText,
                ScratchpadRuns = _sessionData.ScratchpadRuns,
                DashboardColumns = _sessionData.DashboardColumns,
                DashboardModules = _sessionData.DashboardModules,
                RememberTabs = _sessionData.RememberTabs,
                MinimizeToTrayOnClose = _sessionData.MinimizeToTrayOnClose,
                AutoSleepInactiveTabs = _sessionData.AutoSleepInactiveTabs,
                RunOnWindowsStartup = _sessionData.RunOnWindowsStartup,
                IsSidebarPinned = _sessionData.IsSidebarPinned
            };
            var json = JsonSerializer.Serialize(exportPayload, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dlg.FileName, json);
            MessageBox.Show("Yer imleri, hatırlatıcılar, notlar, şifreler ve ayarlar dışa aktarıldı (açık sekmeler ve geçmiş hariç tutuldu).", "Yedekleme", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void BtnImportData_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "JSON Yedeği (*.json)|*.json" };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                var raw = File.ReadAllText(dlg.FileName);
                var imported = JsonSerializer.Deserialize<AppSessionData>(raw);
                if (imported is not null)
                {
                    foreach (var pwd in imported.SavedPasswords)
                    {
                        if (string.IsNullOrEmpty(pwd.Password) && !string.IsNullOrEmpty(pwd.EncryptedPassword))
                        {
                            pwd.Password = SessionStorageService.UnprotectString(pwd.EncryptedPassword);
                        }
                    }
                    imported.SidebarApps = imported.SidebarApps
                        .Where(a => IsHttpOrHttpsUrl(a.Url))
                        .ToList();

                    if (imported.Tabs.Count == 0)
                    {
                        imported.Tabs = _sessionData.Tabs;
                        imported.ActiveTabIndex = _sessionData.ActiveTabIndex;
                    }
                    if (imported.History.Count == 0) imported.History = _sessionData.History;
                    if (imported.Downloads.Count == 0) imported.Downloads = _sessionData.Downloads;
                    imported.DashboardModules = SessionStorageService.EnsureAllDashboardModules(
                        imported.DashboardModules,
                        imported.ShowFinanceTicker,
                        imported.ShowRssFeed);
                    if (imported.DashboardColumns < 1 || imported.DashboardColumns > 3) imported.DashboardColumns = 2;

                    _sessionData = imported;
                    SyncCollectionsFromSession();
                    ApplyTheme(_sessionData.IsDarkTheme);
                    SaveCurrentSessionState();
                    await RefreshWeatherAndPrayerAsync();
                    _ = RefreshFinanceTickersAsync();
                    _ = RefreshRssFeedsAsync();
                    MessageBox.Show("Veriler başarıyla içe aktarıldı.", "Yedekleme", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch
            {
                MessageBox.Show("Geçersiz yedek dosyası.", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    // --- TEMEL TARAYICI OLAYLARI ---

    private async void BtnNewTab_Click(object sender, RoutedEventArgs e)
        => await CreateTabAsync("homepage", _activeTab?.GroupId ?? "general", false, true);

    private async void BtnRestoreTab_Click(object sender, RoutedEventArgs e)
    {
        if (_closedTabs.Count == 0) return;
        var saved = _closedTabs.Pop();
        if (_closedTabs.Count == 0) BtnRestoreTab.Visibility = Visibility.Collapsed;
        await CreateTabAsync(saved.Url, saved.GroupId, false, true);
    }

    private void TabItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is FrameworkElement fe && fe.DataContext is BrowserTabItem tab)
        {
            e.Handled = true;
            CloseTab(tab);
        }
    }

    private void TabItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _tabDragStartPoint = e.GetPosition(null);
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null) return;
        if (sender is FrameworkElement fe && fe.DataContext is BrowserTabItem tab)
        {
            SwitchToTab(tab);
        }
    }

    private void TabItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is Button) return;

        var diff = _tabDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            if (sender is FrameworkElement fe && fe.DataContext is BrowserTabItem tab)
            {
                tab.IsDragging = true;
                try
                {
                    DragDrop.DoDragDrop(fe, tab, DragDropEffects.Move);
                }
                finally
                {
                    tab.IsDragging = false;
                    foreach (var t in _tabs) t.IsDragTarget = false;
                }
            }
        }
    }

    private void TabItem_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabGroup)) is TabGroup sourceGroup &&
            sender is FrameworkElement gfe && gfe.DataContext is BrowserTabItem tTab && !tTab.IsIncognito)
        {
            var parentGroup = _groups.FirstOrDefault(g => g.Id == tTab.GroupId);
            if (parentGroup is not null && parentGroup != sourceGroup)
            {
                foreach (var g in _groups) g.IsDragTarget = g == parentGroup;
            }
            return;
        }

        if (e.Data.GetData(typeof(BrowserTabItem)) is BrowserTabItem sourceTab &&
            sender is FrameworkElement fe && fe.DataContext is BrowserTabItem targetTab &&
            sourceTab != targetTab &&
            sourceTab.IsIncognito == targetTab.IsIncognito)
        {
            targetTab.IsDragTarget = true;
        }
    }

    private void TabItem_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is BrowserTabItem targetTab)
        {
            targetTab.IsDragTarget = false;
        }
    }

    private void TabItem_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(TabGroup)))
        {
            if (sender is FrameworkElement fe && fe.DataContext is BrowserTabItem tTab && !tTab.IsIncognito)
            {
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
            return;
        }

        e.Effects = e.Data.GetDataPresent(typeof(BrowserTabItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TabItem_Drop(object sender, DragEventArgs e)
    {
        foreach (var t in _tabs)
        {
            t.IsDragging = false;
            t.IsDragTarget = false;
        }

        if (e.Data.GetData(typeof(TabGroup)) is TabGroup draggedGroup)
        {
            ClearAllGroupDragStates();
            if (sender is FrameworkElement gfe && gfe.DataContext is BrowserTabItem tTab && !tTab.IsIncognito)
            {
                var targetGroup = _groups.FirstOrDefault(g => g.Id == tTab.GroupId);
                if (targetGroup is not null && targetGroup != draggedGroup)
                {
                    var targetIdx = _groups.IndexOf(targetGroup);
                    if (targetIdx >= 0) MoveGroupToIndex(draggedGroup, targetIdx);
                }
            }
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(BrowserTabItem)) is not BrowserTabItem sourceTab) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not BrowserTabItem targetTab) return;
        if (sourceTab == targetTab || sourceTab.IsIncognito != targetTab.IsIncognito) return;

        e.Handled = true;

        if (sourceTab.IsIncognito)
        {
            var oldIdx = _incognitoTabs.IndexOf(sourceTab);
            var newIdx = _incognitoTabs.IndexOf(targetTab);
            if (oldIdx >= 0 && newIdx >= 0) _incognitoTabs.Move(oldIdx, newIdx);
            return;
        }

        if (sourceTab.GroupId != targetTab.GroupId)
        {
            var targetGroup = _groups.FirstOrDefault(g => g.Id == targetTab.GroupId);
            if (targetGroup is not null) MoveTabToGroup(sourceTab, targetGroup);
        }

        var grp = _groups.FirstOrDefault(g => g.Id == targetTab.GroupId);
        if (grp is not null)
        {
            var oldIdx = grp.Tabs.IndexOf(sourceTab);
            var newIdx = grp.Tabs.IndexOf(targetTab);
            if (oldIdx >= 0 && newIdx >= 0) grp.Tabs.Move(oldIdx, newIdx);
        }

        var allOldIdx = _tabs.IndexOf(sourceTab);
        var allNewIdx = _tabs.IndexOf(targetTab);
        if (allOldIdx >= 0 && allNewIdx >= 0) _tabs.Move(allOldIdx, allNewIdx);

        SaveCurrentSessionState();
    }

    private void GroupContainer_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabGroup)) is TabGroup sourceGroup &&
            sender is FrameworkElement fe && fe.Tag is TabGroup targetGroup &&
            sourceGroup != targetGroup)
        {
            foreach (var g in _groups) g.IsDragTarget = g == targetGroup;
        }
    }

    private void GroupContainer_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is TabGroup targetGroup)
        {
            targetGroup.IsDragTarget = false;
        }
    }

    private void GroupContainer_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(TabGroup)) || e.Data.GetDataPresent(typeof(BrowserTabItem)))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void GroupContainer_Drop(object sender, DragEventArgs e)
    {
        HandleGroupSurfaceDrop(sender, e);
    }

    private void GroupPill_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TabGroup)) is TabGroup sourceGroup &&
            sender is FrameworkElement fe && fe.Tag is TabGroup targetGroup &&
            sourceGroup != targetGroup)
        {
            foreach (var g in _groups) g.IsDragTarget = g == targetGroup;
        }
    }

    private void GroupPill_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is TabGroup targetGroup)
        {
            targetGroup.IsDragTarget = false;
        }
    }

    private void GroupPill_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(TabGroup)) || e.Data.GetDataPresent(typeof(BrowserTabItem)))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void GroupPill_Drop(object sender, DragEventArgs e)
    {
        HandleGroupSurfaceDrop(sender, e);
    }

    private void HandleGroupSurfaceDrop(object sender, DragEventArgs e)
    {
        foreach (var t in _tabs)
        {
            t.IsDragging = false;
            t.IsDragTarget = false;
        }
        ClearAllGroupDragStates();

        if (sender is not FrameworkElement fe || fe.Tag is not TabGroup targetGroup) return;

        if (e.Data.GetData(typeof(TabGroup)) is TabGroup sourceGroup)
        {
            if (sourceGroup != targetGroup)
            {
                var targetIdx = _groups.IndexOf(targetGroup);
                if (targetIdx >= 0) MoveGroupToIndex(sourceGroup, targetIdx);
            }
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(BrowserTabItem)) is BrowserTabItem sourceTab && !sourceTab.IsIncognito)
        {
            MoveTabToGroup(sourceTab, targetGroup);
            e.Handled = true;
        }
    }

    private void BtnCloseSpecificTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BrowserTabItem tab) CloseTab(tab);
    }

    private void BtnToggleTabMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BrowserTabItem tab && tab.WebView?.CoreWebView2 is not null)
        {
            tab.WebView.CoreWebView2.IsMuted = !tab.WebView.CoreWebView2.IsMuted;
            tab.IsMuted = tab.WebView.CoreWebView2.IsMuted;
        }
    }

    private async void BtnToggleTabMediaPlayback_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is Button btn && btn.Tag is BrowserTabItem tab && tab.WebView?.CoreWebView2 is not null)
            {
                await tab.WebView.CoreWebView2.ExecuteScriptAsync(WebViewPrivacyService.ToggleMediaPlaybackScript);
            }
        }
        catch { }
    }

    private void TabMenuMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab && tab.WebView?.CoreWebView2 is not null)
        {
            tab.WebView.CoreWebView2.IsMuted = !tab.WebView.CoreWebView2.IsMuted;
            tab.IsMuted = tab.WebView.CoreWebView2.IsMuted;
        }
    }

    private void TabMenuPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab)
        {
            tab.IsPinned = !tab.IsPinned;
            SortTabsByGroup();
            UpdateDynamicTabWidths();
            SaveCurrentSessionState();
        }
    }

    private void TabMenuSleep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab)
        {
            if (_tabs.Count <= 1)
            {
                MessageBox.Show("Açık olan tek sekme uyutulamaz.", "Sekme Uyut", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (tab == _activeTab)
            {
                var other = _tabs.FirstOrDefault(t => t != tab);
                if (other is not null) SwitchToTab(other);
            }
            SleepTab(tab);
            RefreshWebViewHosts();
        }
    }

    private async void TabMenuDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab)
        {
            await CreateTabAsync(tab.Url, tab.GroupId, tab.IsIncognito, true);
        }
    }

    private void TabMenuClose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab) CloseTab(tab);
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null) return;
        var now = DateTime.UtcNow;
        if ((now - _lastNavActionAt).TotalMilliseconds < 250) return;
        _lastNavActionAt = now;

        var core = _activeTab.WebView?.CoreWebView2;
        if (core is not null && core.CanGoBack)
        {
            core.GoBack();
        }
    }

    private void BtnForward_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastNavActionAt).TotalMilliseconds < 250) return;
        _lastNavActionAt = now;

        var core = _activeTab?.WebView?.CoreWebView2;
        if (core is not null && core.CanGoForward)
        {
            core.GoForward();
        }
    }

    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null || _activeTab.IsHome) return;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        if (shift)
        {
            _ = HardReloadActiveTabAsync();
        }
        else
        {
            _activeTab.WebView?.CoreWebView2?.Reload();
        }
    }

    private Task HardReloadActiveTabAsync()
    {
        if (_activeTab?.WebView?.CoreWebView2 is null || _activeTab.IsHome) return Task.CompletedTask;
        return HardReloadCoreAsync(_activeTab.WebView.CoreWebView2);
    }

    private static async Task HardReloadCoreAsync(CoreWebView2 core)
    {
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}");
        }
        catch
        {
            try { core.Reload(); } catch { }
        }
    }

    private void BtnHome_Click(object sender, RoutedEventArgs e) => NavigateActiveTab("homepage");
    private void BtnGo_Click(object sender, RoutedEventArgs e) => NavigateActiveTab(UrlTextBox.Text);

    private void UrlTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            NavigateActiveTab(UrlTextBox.Text);
        }
        else if (e.Key == Key.Down && SuggestionsPopup.IsOpen && SuggestionsListBox.Items.Count > 0)
        {
            e.Handled = true;
            var next = SuggestionsListBox.SelectedIndex + 1;
            if (next >= SuggestionsListBox.Items.Count) next = 0;
            SuggestionsListBox.SelectedIndex = next;
            if (SuggestionsListBox.SelectedItem is string val)
            {
                SuggestionsListBox.ScrollIntoView(val);
                SetAddressBoxText(val);
                UrlTextBox.CaretIndex = val.Length;
            }
        }
        else if (e.Key == Key.Up && SuggestionsPopup.IsOpen && SuggestionsListBox.Items.Count > 0)
        {
            e.Handled = true;
            var prev = SuggestionsListBox.SelectedIndex - 1;
            if (prev < 0) prev = SuggestionsListBox.Items.Count - 1;
            SuggestionsListBox.SelectedIndex = prev;
            if (SuggestionsListBox.SelectedItem is string val)
            {
                SuggestionsListBox.ScrollIntoView(val);
                SetAddressBoxText(val);
                UrlTextBox.CaretIndex = val.Length;
            }
        }
        else if (e.Key == Key.Tab && SuggestionsPopup.IsOpen && SuggestionsListBox.Items.Count > 0)
        {
            e.Handled = true;
            var first = (SuggestionsListBox.SelectedItem ?? SuggestionsListBox.Items[0])?.ToString() ?? string.Empty;
            SetAddressBoxText(first);
            UrlTextBox.CaretIndex = first.Length;
            SuggestionsPopup.IsOpen = false;
        }
        else if (e.Key == Key.Escape)
        {
            SuggestionsPopup.IsOpen = false;
        }
    }

    private void UrlTextBox_GotFocus(object sender, RoutedEventArgs e) => UrlTextBox.SelectAll();

    private void UrlTextBox_PreviewMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        UrlTextBox.Focus();
        UrlTextBox.SelectAll();
    }

    private void BtnTogglePrivacyShield_Click(object sender, RoutedEventArgs e)
    {
        var open = PrivacyShieldBody.Visibility != Visibility.Visible;
        PrivacyShieldBody.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PrivacyShieldChevron.Text = open ? "▼" : "▶";
    }

    private async void BtnSplitScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is not null)
        {
            _splitTab = null;
            RefreshWebViewHosts();
            return;
        }

        var candidate = _tabs.FirstOrDefault(t => t != _activeTab && !t.IsHome)
                        ?? _tabs.FirstOrDefault(t => t != _activeTab);
        if (candidate is null)
        {
            candidate = await CreateTabAsync("https://www.google.com", _activeTab?.GroupId ?? "general", false, switchTo: false);
        }
        await ToggleSplitScreenAsync(candidate);
    }

    private async void TabMenuSplit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is BrowserTabItem tab) await ToggleSplitScreenAsync(tab);
    }

    private async Task ToggleSplitScreenAsync(BrowserTabItem target)
    {
        if (target == _activeTab)
        {
            if (_splitTab is not null)
            {
                _splitTab = null;
                RefreshWebViewHosts();
            }
            else
            {
                BtnSplitScreen_Click(this, new RoutedEventArgs());
            }
            return;
        }

        if (_splitTab == target)
        {
            _splitTab = null;
        }
        else
        {
            if (target.IsSleeping)
            {
                await WakeTabAsync(target);
            }
            if (!_tabs.Contains(target) || target.WebView is null) return;
            _splitTab = target;
        }
        RefreshWebViewHosts();
    }

    private void BtnSwapSplitTabs_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is null || _activeTab is null || _splitTab == _activeTab) return;
        SwitchToTab(_splitTab);
    }

    private void BtnFocusSplitTab_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is null) return;
        var target = _splitTab;
        _splitTab = null;
        SwitchToTab(target);
    }

    private void BtnCloseSplitView_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is null) return;
        _splitTab = null;
        RefreshWebViewHosts();
    }

    private void BtnSnip_Click(object sender, RoutedEventArgs e) => ScreenCaptureService.StartRegionSnipWatcher(_ => { });

    private async void BtnMiniPip_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_activeTab?.WebView?.CoreWebView2 is null || _activeTab.IsHome)
            {
                MessageBox.Show("Mini Video (PiP) için önce bir video sayfası açın.", "Mini Video", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var raw = await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync(WebViewPrivacyService.PictureInPictureScript);
            var result = raw.Trim('"');
            if (result == "no-video")
            {
                MessageBox.Show("Bu sayfada oynatılabilir bir video algılanamadı.", "Mini Video", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Mini Video başlatılamadı: {ex.Message}", "Mini Video", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnFind_Click(object sender, RoutedEventArgs e)
    {
        await OpenFindUiAsync(toggleIfOpen: true);
    }

    private bool IsPdfTab(BrowserTabItem? tab)
    {
        if (tab is null || tab.IsHome) return false;
        return tab.IsPdfDocument ||
               WebViewPrivacyService.IsPdfUrl(tab.Url) ||
               WebViewPrivacyService.IsPdfUrl(tab.WebView?.CoreWebView2?.Source);
    }

    private async Task OpenFindUiAsync(bool toggleIfOpen)
    {
        if (_activeTab?.WebView?.CoreWebView2 is null || _activeTab.IsHome) return;

        if (IsPdfTab(_activeTab))
        {
            StopActiveFindSession(hideFindBar: true);
            await OpenNativePdfFindAsync(_activeTab.WebView.CoreWebView2, string.Empty);
            _activeTab.WebView.Focus();
            return;
        }

        if (toggleIfOpen && FindBar.Visibility == Visibility.Visible)
        {
            StopActiveFindSession(hideFindBar: true);
            return;
        }

        FindBar.Visibility = Visibility.Visible;
        FindTextBox.Focus();
        FindTextBox.SelectAll();

        if (!string.IsNullOrEmpty(FindTextBox.Text))
        {
            await ExecuteFindInPageAsync(forward: true, restartSession: true);
        }
        else
        {
            FindMatchCountText.Text = string.Empty;
        }
    }

    private async Task OpenNativePdfFindAsync(CoreWebView2 core, string initialTerm)
    {
        try
        {
            var options = core.Environment.CreateFindOptions();
            options.FindTerm = initialTerm;
            options.IsCaseSensitive = ChkFindCaseSensitive?.IsChecked == true;
            options.ShouldHighlightAllMatches = true;
            options.ShouldMatchWord = false;
            options.SuppressDefaultFindDialog = false;
            await core.Find.StartAsync(options);
        }
        catch { }
    }

    private void BtnFindClose_Click(object sender, RoutedEventArgs e)
    {
        StopActiveFindSession(hideFindBar: true);
    }

    private void StopActiveFindSession(bool hideFindBar)
    {
        _findDebounceCts?.Cancel();
        _findDebounceCts?.Dispose();
        _findDebounceCts = null;

        try
        {
            _activeFindTab?.WebView?.CoreWebView2?.Find.Stop();
        }
        catch { }

        if (_activeTab is not null && _activeTab != _activeFindTab && !IsPdfTab(_activeTab))
        {
            try
            {
                _activeTab.WebView?.CoreWebView2?.Find.Stop();
            }
            catch { }
        }

        _activeFindTab = null;
        _lastFindQuery = string.Empty;
        _isFindSessionActive = false;

        if (FindMatchCountText is not null)
        {
            FindMatchCountText.Text = string.Empty;
            FindMatchCountText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        }
        if (hideFindBar && FindBar is not null)
        {
            FindBar.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateFindMatchCountDisplay(BrowserTabItem tab)
    {
        if (FindMatchCountText is null || tab != _activeTab || FindBar.Visibility != Visibility.Visible) return;
        if (!_isFindSessionActive || string.IsNullOrEmpty(FindTextBox.Text))
        {
            FindMatchCountText.Text = string.Empty;
            return;
        }

        var core = tab.WebView?.CoreWebView2;
        if (core is null) return;

        try
        {
            var total = core.Find.MatchCount;
            var active = core.Find.ActiveMatchIndex;
            if (total <= 0)
            {
                FindMatchCountText.Text = "0 / 0";
                FindMatchCountText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#EF4444"));
            }
            else
            {
                var displayIndex = active > 0 ? active : 1;
                FindMatchCountText.Text = $"{displayIndex} / {total}";
                FindMatchCountText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            }
        }
        catch { }
    }

    private async void FindTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FindBar.Visibility != Visibility.Visible) return;

        _findDebounceCts?.Cancel();
        _findDebounceCts?.Dispose();
        _findDebounceCts = new CancellationTokenSource();
        var token = _findDebounceCts.Token;

        var query = FindTextBox.Text;
        if (string.IsNullOrEmpty(query))
        {
            StopActiveFindSession(hideFindBar: false);
            return;
        }

        try
        {
            await Task.Delay(120, token);
            if (token.IsCancellationRequested) return;
            await ExecuteFindInPageAsync(forward: true, restartSession: true);
        }
        catch (TaskCanceledException) { }
    }

    private async void ChkFindCaseSensitive_Changed(object sender, RoutedEventArgs e)
    {
        if (FindBar.Visibility != Visibility.Visible || string.IsNullOrEmpty(FindTextBox.Text)) return;
        await ExecuteFindInPageAsync(forward: true, restartSession: true);
    }

    private async void FindTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var backward = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            await ExecuteFindInPageAsync(forward: !backward);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            StopActiveFindSession(hideFindBar: true);
        }
    }

    private async void BtnFindNext_Click(object sender, RoutedEventArgs e) => await ExecuteFindInPageAsync(forward: true);
    private async void BtnFindPrev_Click(object sender, RoutedEventArgs e) => await ExecuteFindInPageAsync(forward: false);

    private async Task ExecuteFindInPageAsync(bool forward, bool restartSession = false)
    {
        var query = FindTextBox.Text;
        if (_activeTab?.WebView?.CoreWebView2 is null || _activeTab.IsHome) return;
        if (string.IsNullOrEmpty(query))
        {
            StopActiveFindSession(hideFindBar: false);
            return;
        }

        var core = _activeTab.WebView.CoreWebView2;

        if (IsPdfTab(_activeTab))
        {
            StopActiveFindSession(hideFindBar: true);
            await OpenNativePdfFindAsync(core, query);
            _activeTab.WebView.Focus();
            return;
        }

        var caseSensitive = ChkFindCaseSensitive?.IsChecked == true;
        try
        {
            if (!restartSession &&
                _isFindSessionActive &&
                _activeFindTab == _activeTab &&
                string.Equals(_lastFindQuery, query, StringComparison.Ordinal) &&
                _lastFindCaseSensitive == caseSensitive)
            {
                if (forward)
                    core.Find.FindNext();
                else
                    core.Find.FindPrevious();

                UpdateFindMatchCountDisplay(_activeTab);
                return;
            }

            if (_activeFindTab is not null && _activeFindTab != _activeTab)
            {
                try { _activeFindTab.WebView?.CoreWebView2?.Find.Stop(); } catch { }
            }

            var options = core.Environment.CreateFindOptions();
            options.FindTerm = query;
            options.IsCaseSensitive = caseSensitive;
            options.ShouldHighlightAllMatches = true;
            options.ShouldMatchWord = false;
            options.SuppressDefaultFindDialog = true;

            await core.Find.StartAsync(options);

            _activeFindTab = _activeTab;
            _lastFindQuery = query;
            _lastFindCaseSensitive = caseSensitive;
            _isFindSessionActive = true;

            if (!forward && core.Find.MatchCount > 1)
            {
                core.Find.FindPrevious();
            }

            UpdateFindMatchCountDisplay(_activeTab);
        }
        catch
        {
            // Eski WebView2 çalışma zamanı yedek araması
            var escaped = JsonSerializer.Serialize(query);
            var backwardsJs = forward ? "false" : "true";
            var caseJs = caseSensitive ? "true" : "false";
            try { await core.ExecuteScriptAsync($"window.find({escaped}, {caseJs}, {backwardsJs}, true);"); } catch { }
        }
    }

    private void AttachRichContextMenu(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        var env = core.Environment;
        var menuItems = args.MenuItems;
        int insertAt = 0;

        if (args.ContextMenuTarget.HasSelection && !string.IsNullOrWhiteSpace(args.ContextMenuTarget.SelectionText))
        {
            var selected = args.ContextMenuTarget.SelectionText.Trim();
            var preview = selected.Length > 24 ? selected[..24] + "..." : selected;

            var trItem = env.CreateContextMenuItem($"🌐 Türkçeye Çevir: \"{preview}\"", null, CoreWebView2ContextMenuItemKind.Command);
            trItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = TranslateAndShowAsync(selected, "tr"));
            menuItems.Insert(insertAt++, trItem);

            var enItem = env.CreateContextMenuItem($"🇬🇧 İngilizceye Çevir: \"{preview}\"", null, CoreWebView2ContextMenuItemKind.Command);
            enItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = TranslateAndShowAsync(selected, "en"));
            menuItems.Insert(insertAt++, enItem);

            var searchItem = env.CreateContextMenuItem($"🔍 Google'da Ara: \"{preview}\"", null, CoreWebView2ContextMenuItemKind.Command);
            searchItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = CreateTabAsync(selected, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, true));
            menuItems.Insert(insertAt++, searchItem);

            var geminiItem = env.CreateContextMenuItem($"✨ Gemini'ye Sor", null, CoreWebView2ContextMenuItemKind.Command);
            geminiItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = AskGeminiTextAsync(selected));
            menuItems.Insert(insertAt++, geminiItem);

            var sendNoteItem = env.CreateContextMenuItem($"📌 Yapışkan Nota Gönder", null, CoreWebView2ContextMenuItemKind.Command);
            var sourceUrlForNote = core.Source ?? string.Empty;
            sendNoteItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => AddStickyNoteFromWeb(selected, sourceUrlForNote, boldFirstLine: false));
            menuItems.Insert(insertAt++, sendNoteItem);

            menuItems.Insert(insertAt++, env.CreateContextMenuItem(string.Empty, null, CoreWebView2ContextMenuItemKind.Separator));
        }

        if (args.ContextMenuTarget.HasLinkUri && !string.IsNullOrWhiteSpace(args.ContextMenuTarget.LinkUri))
        {
            var linkUri = args.ContextMenuTarget.LinkUri;
            var previewLinkItem = env.CreateContextMenuItem("👁️ Bağlantıyı Önizle (Alt+Tık)", null, CoreWebView2ContextMenuItemKind.Command);
            previewLinkItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = OpenLinkPreviewAsync(linkUri, string.Empty));
            menuItems.Insert(insertAt++, previewLinkItem);

            var openTabItem = env.CreateContextMenuItem("↗️ Bağlantıyı Yeni Sekmede Aç", null, CoreWebView2ContextMenuItemKind.Command);
            openTabItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = CreateTabAsync(linkUri, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, true));
            menuItems.Insert(insertAt++, openTabItem);

            var openIncItem = env.CreateContextMenuItem("🕶️ Bağlantıyı Gizli Sekmede Aç", null, CoreWebView2ContextMenuItemKind.Command);
            openIncItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = CreateTabAsync(linkUri, "general", true, true));
            menuItems.Insert(insertAt++, openIncItem);

            menuItems.Insert(insertAt++, env.CreateContextMenuItem(string.Empty, null, CoreWebView2ContextMenuItemKind.Separator));
        }

        var pageTrItem = env.CreateContextMenuItem("🌐 Tüm Sayfayı Türkçeye Çevir", null, CoreWebView2ContextMenuItemKind.Command);
        pageTrItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            var pageUrl = core.Source;
            if (!string.IsNullOrWhiteSpace(pageUrl) && pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var translateUrl = $"https://translate.google.com/translate?sl=auto&tl=tr&u={Uri.EscapeDataString(pageUrl)}";
                _ = CreateTabAsync(translateUrl, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, true);
            }
        });
        menuItems.Add(env.CreateContextMenuItem(string.Empty, null, CoreWebView2ContextMenuItemKind.Separator));
        menuItems.Add(pageTrItem);

        var readerItem = env.CreateContextMenuItem("📖 Okuma Modu", null, CoreWebView2ContextMenuItemKind.Command);
        readerItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => BtnReaderMode_Click(this, new RoutedEventArgs()));
        menuItems.Add(readerItem);

        var shotItem = env.CreateContextMenuItem("📷 Sayfa Ekran Görüntüsü", null, CoreWebView2ContextMenuItemKind.Command);
        shotItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => BtnScreenshot_Click(this, new RoutedEventArgs()));
        menuItems.Add(shotItem);

        var currentPageUrl = core.Source;
        if (IsHttpOrHttpsUrl(currentPageUrl))
        {
            var pageNoteItem = env.CreateContextMenuItem("📌 Bu Sayfayı Yapışkan Nota Ekle", null, CoreWebView2ContextMenuItemKind.Command);
            var pageTitleForNote = string.IsNullOrWhiteSpace(core.DocumentTitle) ? currentPageUrl : core.DocumentTitle;
            pageNoteItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => AddStickyNoteFromWeb(pageTitleForNote, currentPageUrl, boldFirstLine: true));
            menuItems.Add(pageNoteItem);

            var savePdfItem = env.CreateContextMenuItem("📄 Sayfayı PDF Olarak Kaydet", null, CoreWebView2ContextMenuItemKind.Command);
            savePdfItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = SaveCorePageAsPdfAsync(core, _activeTab?.Title));
            menuItems.Add(savePdfItem);

            var isCompat = IsUrlCompatible(currentPageUrl);
            var shieldLabel = isCompat
                ? "🛡️ Bu Site İçin Kalkanı Tekrar Aç"
                : "🔓 Bu Site İçin Kalkanı Kapat (Uyumluluk Modu)";
            var shieldItem = env.CreateContextMenuItem(shieldLabel, null, CoreWebView2ContextMenuItemKind.Command);
            shieldItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = ToggleSiteCompatibilityForUrlAsync(currentPageUrl, _activeTab));
            menuItems.Add(env.CreateContextMenuItem(string.Empty, null, CoreWebView2ContextMenuItemKind.Separator));
            menuItems.Add(shieldItem);

            var extItem = env.CreateContextMenuItem("↗️ Bu Sayfayı Varsayılan Tarayıcıda Aç", null, CoreWebView2ContextMenuItemKind.Command);
            extItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => OpenUrlInDefaultBrowser(currentPageUrl));
            menuItems.Add(extItem);
        }
    }

    private async Task TranslateAndShowAsync(string text, string targetLang)
    {
        _lastTranslateSource = text;
        _currentTranslateTargetLang = targetLang;
        TranslateSourceBox.Text = text;
        TranslateResultBox.Text = "Çevriliyor...";
        TranslateTargetLabel.Text = targetLang == "tr" ? "Türkçe Çeviri:" : "İngilizce Çeviri:";
        WebAreaGrid.Visibility = Visibility.Hidden;
        TranslateModalOverlay.Visibility = Visibility.Visible;

        var res = await DashboardApiService.TranslateTextAsync(text, targetLang);
        if (res is null)
        {
            TranslateResultBox.Text = "Çeviri alınamadı. İnternet bağlantınızı kontrol edin.";
            return;
        }

        TranslateHeaderText.Text = $"🌐 Çeviri ({res.Value.DetectedLang.ToUpperInvariant()} → {targetLang.ToUpperInvariant()})";
        TranslateResultBox.Text = res.Value.TranslatedText;
    }

    private void PrintActiveTab()
    {
        if (_activeTab?.WebView?.CoreWebView2 is not null && !_activeTab.IsHome)
        {
            _activeTab.WebView.CoreWebView2.ShowPrintUI();
        }
    }

    private async Task SaveCorePageAsPdfAsync(CoreWebView2 core, string? title)
    {
        try
        {
            var rawName = string.IsNullOrWhiteSpace(title) ? "sayfa" : title.Trim();
            foreach (var ch in Path.GetInvalidFileNameChars())
            {
                rawName = rawName.Replace(ch, '_');
            }
            if (rawName.Length > 80) rawName = rawName[..80].Trim();
            if (string.IsNullOrWhiteSpace(rawName)) rawName = "sayfa";

            var dlg = new SaveFileDialog
            {
                Title = "Sayfayı PDF Olarak Kaydet",
                Filter = "PDF Dosyası (*.pdf)|*.pdf",
                InitialDirectory = SessionStorageService.GetDownloadsFolder(),
                FileName = $"{rawName}.pdf"
            };
            if (dlg.ShowDialog() != true) return;

            var settings = core.Environment.CreatePrintSettings();
            settings.ShouldPrintBackgrounds = true;
            var ok = await core.PrintToPdfAsync(dlg.FileName, settings);
            if (ok)
            {
                _lastDownloadPath = dlg.FileName;
                DownloadFileNameText.Text = Path.GetFileName(dlg.FileName);
                DownloadProgressBar.Value = 100;
                DownloadPercentText.Text = "Tamam";
                BtnOpenDownloadFolder.Visibility = Visibility.Visible;
                DownloadPill.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            ErrorLogService.LogError("PdfExport", "Sayfa PDF olarak kaydedilemedi", ex);
            MessageBox.Show($"PDF kaydedilemedi:\n{ex.Message}", "PDF Kaydet", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // --- QR KOD ÜRETİCİ ---

    private void BtnQrCode_Click(object sender, RoutedEventArgs e)
    {
        var url = _activeTab is not null && !_activeTab.IsHome && !string.IsNullOrWhiteSpace(_activeTab.Url)
            ? _activeTab.Url
            : "https://www.google.com";

        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.Q);
        using var pngQr = new QRCoder.PngByteQRCode(data);
        _lastQrPngBytes = pngQr.GetGraphic(10);

        using var ms = new MemoryStream(_lastQrPngBytes);
        var bmp = new System.Windows.Media.Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();

        QrCodeImage.Source = bmp;
        QrUrlText.Text = url;
        WebAreaGrid.Visibility = Visibility.Hidden;
        QrModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseQrModal_Click(object sender, RoutedEventArgs e)
    {
        QrModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BtnSaveQrPng_Click(object sender, RoutedEventArgs e)
    {
        if (_lastQrPngBytes is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "PNG Görseli (*.png)|*.png",
            FileName = $"QR_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllBytes(dlg.FileName, _lastQrPngBytes);
            ScreenCaptureService.RevealInExplorer(dlg.FileName);
        }
    }

    // --- SOL KAYAR / SABİTLENEBİLİR YAN UYGULAMA BARI ---

    private void UpdateSidebarPinnedState()
    {
        if (_sessionData.IsSidebarPinned)
        {
            SidebarRail.Visibility = Visibility.Visible;
            SidebarHoverTrigger.Visibility = Visibility.Collapsed;
            BtnPinSidebar.Content = "📌";
        }
        else
        {
            SidebarRail.Visibility = Visibility.Collapsed;
            SidebarHoverTrigger.Visibility = Visibility.Visible;
            BtnPinSidebar.Content = "📍";
        }
    }

    private void BtnPinSidebar_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.IsSidebarPinned = !_sessionData.IsSidebarPinned;
        UpdateSidebarPinnedState();
        SaveCurrentSessionState();
    }

    private void SidebarHoverTrigger_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_sessionData.IsSidebarPinned)
        {
            SidebarRail.Visibility = Visibility.Visible;
        }
    }

    private void SidebarArea_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_sessionData.IsSidebarPinned)
        {
            SidebarRail.Visibility = Visibility.Collapsed;
        }
    }

    private async void BtnSidebarApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not SidebarAppItem app) return;
        if (!IsHttpOrHttpsUrl(app.Url))
        {
            MessageBox.Show("Yalnızca http veya https adresleri açılabilir.", "Yan Bar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SidebarWebDrawer.Visibility == Visibility.Visible &&
            string.Equals(_currentSidebarAppUrl, app.Url, StringComparison.OrdinalIgnoreCase))
        {
            SidebarWebDrawer.Visibility = Visibility.Collapsed;
            return;
        }

        _currentSidebarAppUrl = app.Url;
        SidebarDrawerTitleText.Text = $"{app.Icon} {app.Name}";
        ClipboardDrawer.Visibility = Visibility.Collapsed;
        SidebarWebDrawer.Visibility = Visibility.Visible;

        if (_sidebarInitTask is null)
        {
            _sidebarInitTask = InitializeSidebarWebViewAsync();
        }
        try
        {
            await _sidebarInitTask;
        }
        catch
        {
            _sidebarInitTask = null;
            return;
        }

        SidebarWebView.CoreWebView2?.Navigate(app.Url);
    }

    private async Task InitializeSidebarWebViewAsync()
    {
        var env = _defaultEnv ?? await CoreWebView2Environment.CreateAsync(null, SessionStorageService.GetUserDataFolder(false));
        await SidebarWebView.EnsureCoreWebView2Async(env);
        if (SidebarWebView.CoreWebView2 is not null)
        {
            _sidebarPrivacyController = await WebViewPrivacyService.ConfigureCoreWebViewAsync(
                SidebarWebView.CoreWebView2,
                () => ChkAdBlock.IsChecked == true,
                () => ChkBlockCookies.IsChecked == true,
                () => ChkFingerprint.IsChecked == true,
                IsUrlCompatible);
            await SidebarWhatsAppMobileService.ConfigureAsync(SidebarWebView.CoreWebView2);
        }
    }

    private void BtnCloseSidebarDrawer_Click(object sender, RoutedEventArgs e) => SidebarWebDrawer.Visibility = Visibility.Collapsed;
    private void BtnReloadSidebarDrawer_Click(object sender, RoutedEventArgs e) => SidebarWebView.CoreWebView2?.Reload();

    private async void SidebarMenuOpenTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is SidebarAppItem app)
        {
            await CreateTabAsync(app.Url, _activeTab?.GroupId ?? "general", false, true);
        }
    }

    private void SidebarMenuRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is SidebarAppItem app)
        {
            _sidebarApps.Remove(app);
            SaveCurrentSessionState();
        }
    }

    private void BtnOpenAddSidebarApp_Click(object sender, RoutedEventArgs e)
    {
        SidebarAppIconBox.Text = "🌐";
        SidebarAppNameBox.Clear();
        SidebarAppUrlBox.Clear();
        WebAreaGrid.Visibility = Visibility.Hidden;
        AddSidebarAppModalOverlay.Visibility = Visibility.Visible;
        SidebarAppNameBox.Focus();
    }

    private void BtnCloseAddSidebarApp_Click(object sender, RoutedEventArgs e)
    {
        AddSidebarAppModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BtnSaveSidebarApp_Click(object sender, RoutedEventArgs e)
    {
        var icon = string.IsNullOrWhiteSpace(SidebarAppIconBox.Text) ? "🌐" : SidebarAppIconBox.Text.Trim();
        var name = SidebarAppNameBox.Text.Trim();
        var url = SidebarAppUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
        {
            MessageBox.Show("Uygulama adı ve URL adresi gereklidir.", "Yan Bar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var newApp = new SidebarAppItem { Icon = icon, Name = name, Url = NormalizeUrl(url) };
        _sidebarApps.Add(newApp);
        AddSidebarAppModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
        SaveCurrentSessionState();
        _ = LoadSidebarFaviconsAsync();
    }

    // --- MASAÜSTÜ & BAŞLAT MENÜSÜ KISAYOLU ---

    private void BtnCreateShortcuts_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exePath)) return;

            var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Özel Tarayıcı.lnk");
            var startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
            Directory.CreateDirectory(startMenuDir);
            var startMenuLnk = Path.Combine(startMenuDir, "Özel Tarayıcı.lnk");

            CreateWindowsShortcut(desktopLnk, exePath);
            CreateWindowsShortcut(startMenuLnk, exePath);

            MessageBox.Show(
                "Masaüstü ve Başlat Menüsü kısayolları oluşturuldu!",
                "Kurulum / Kısayol",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Kısayol oluşturulamadı: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void CreateWindowsShortcut(string shortcutPath, string targetExePath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;
        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetExePath;
        shortcut.WorkingDirectory = Path.GetDirectoryName(targetExePath);
        shortcut.IconLocation = targetExePath;
        shortcut.Description = "Özel Tarayıcı";
        shortcut.Save();
    }

    private void BtnCloseTranslateModal_Click(object sender, RoutedEventArgs e)
    {
        TranslateModalOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BtnCopyTranslation_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(TranslateResultBox.Text))
        {
            Clipboard.SetText(TranslateResultBox.Text);
        }
    }

    private async void BtnSwapTranslateLang_Click(object sender, RoutedEventArgs e)
    {
        var nextLang = _currentTranslateTargetLang == "tr" ? "en" : "tr";
        await TranslateAndShowAsync(_lastTranslateSource, nextLang);
    }

    private async Task AskGeminiTextAsync(string text)
    {
        var prompt = $"Şu metni Türkçe olarak açıkla ve özetle:\n\n{text}";
        await EnsureGeminiPanelOpenAsync();
        var promptJson = JsonSerializer.Serialize(prompt);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (GeminiWebView.CoreWebView2 is not null)
            {
                var injectScript = $$"""
                    (() => {
                      const editor = document.querySelector('rich-textarea .ql-editor, div[contenteditable="true"][role="textbox"], div[contenteditable="true"], textarea');
                      if (!editor) return 'not-ready';
                      editor.focus();
                      const sel = window.getSelection();
                      const range = document.createRange();
                      range.selectNodeContents(editor);
                      sel.removeAllRanges();
                      sel.addRange(range);
                      document.execCommand('insertText', false, {{promptJson}});
                      setTimeout(() => {
                        const sendBtn = document.querySelector('button[aria-label*="Gönder"], button[aria-label*="Send"], button.send-button, button[data-test-id="send-button"]');
                        if (sendBtn && !sendBtn.disabled) sendBtn.click();
                      }, 220);
                      return 'ok';
                    })();
                    """;
                var res = await GeminiWebView.CoreWebView2.ExecuteScriptAsync(injectScript);
                if (res.Contains("ok", StringComparison.Ordinal)) break;
            }
            await Task.Delay(450);
        }
    }

    private void BtnDownloads_Click(object sender, RoutedEventArgs e) => OpenHistoryDownloadsDrawer(showDownloads: true);

    private void BtnHistory_Click(object sender, RoutedEventArgs e) => OpenHistoryDownloadsDrawer(showDownloads: false);

    private void OpenHistoryDownloadsDrawer(bool showDownloads)
    {
        if (HistoryDownloadsDrawer.Visibility == Visibility.Visible &&
            ((showDownloads && DownloadsPanel.Visibility == Visibility.Visible) ||
             (!showDownloads && HistoryPanel.Visibility == Visibility.Visible)))
        {
            HistoryDownloadsDrawer.Visibility = Visibility.Collapsed;
            return;
        }

        SettingsDrawer.Visibility = Visibility.Collapsed;
        GeminiDrawer.Visibility = Visibility.Collapsed;
        HistoryDownloadsDrawer.Visibility = Visibility.Visible;
        if (showDownloads) BtnSwitchToDownloadsTab_Click(this, new RoutedEventArgs());
        else BtnSwitchToHistoryTab_Click(this, new RoutedEventArgs());
    }

    private void BtnCloseHistoryDrawer_Click(object sender, RoutedEventArgs e) => HistoryDownloadsDrawer.Visibility = Visibility.Collapsed;

    private void BtnSwitchToHistoryTab_Click(object sender, RoutedEventArgs e)
    {
        HistoryPanel.Visibility = Visibility.Visible;
        DownloadsPanel.Visibility = Visibility.Collapsed;
        RefreshFilteredHistory();
    }

    private void BtnSwitchToDownloadsTab_Click(object sender, RoutedEventArgs e)
    {
        HistoryPanel.Visibility = Visibility.Collapsed;
        DownloadsPanel.Visibility = Visibility.Visible;
    }

    private void HistorySearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshFilteredHistory();

    private async void HistoryItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is HistoryEntry entry)
        {
            HistoryDownloadsDrawer.Visibility = Visibility.Collapsed;
            await CreateTabAsync(entry.Url, _activeTab?.GroupId ?? "general", false, true);
        }
    }

    private void BtnClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.History.Clear();
        RefreshFilteredHistory();
        SaveCurrentSessionState();
    }

    private void BtnOpenDownloadsRoot_Click(object sender, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo(SessionStorageService.GetDownloadsFolder()) { UseShellExecute = true });

    private void BtnRevealDownloadItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is DownloadRecord rec)
        {
            ScreenCaptureService.RevealInExplorer(rec.SavePath);
        }
    }

    private void BtnClearDownloadsList_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.Downloads.Clear();
        _downloads.Clear();
        SaveCurrentSessionState();
    }

    // --- KOMUT PALETİ (Ctrl+K) ---

    private void BtnCommandPalette_Click(object sender, RoutedEventArgs e) => OpenCommandPalette();

    private void OpenCommandPalette()
    {
        CmdPaletteSearchBox.Clear();
        BuildCommandPaletteResults(string.Empty);
        WebAreaGrid.Visibility = Visibility.Hidden;
        CommandPaletteOverlay.Visibility = Visibility.Visible;
        CmdPaletteSearchBox.Focus();
    }

    private void BtnCloseCommandPalette_Click(object sender, RoutedEventArgs e)
    {
        CommandPaletteOverlay.Visibility = Visibility.Collapsed;
        WebAreaGrid.Visibility = Visibility.Visible;
    }

    private void BuildCommandPaletteResults(string query)
    {
        var all = new List<CommandPaletteEntry>
        {
            new("➕ Yeni Sekme Aç (Ctrl+T)", () => _ = CreateTabAsync("homepage", _activeTab?.GroupId ?? "general", false, true)),
            new("🕶️ Gizli Sekme Aç", () => _ = CreateTabAsync("homepage", "general", true, true)),
            new("📜 Tarama Geçmişini Aç (Ctrl+H)", () => OpenHistoryDownloadsDrawer(false)),
            new("📥 İndirilenleri Aç (Ctrl+J)", () => OpenHistoryDownloadsDrawer(true)),
            new("🌓 Tema Değiştir (Koyu / Açık)", () => ApplyTheme(!_sessionData.IsDarkTheme)),
            new("⚙️ Ayarlar Çekmecesini Aç", () => BtnSettings_Click(this, new RoutedEventArgs())),
            new("✨ Gemini Asistan Panelini Aç", () => _ = EnsureGeminiPanelOpenAsync()),
            new("💻 Entegre Terminal (PowerShell / CMD) Aç / Kapat", ToggleTerminalDrawer)
        };

        if (_activeTab is not null && !_activeTab.IsHome && IsHttpOrHttpsUrl(_activeTab.Url))
        {
            var activeUrl = _activeTab.Url;
            var activeTabRef = _activeTab;
            var compatLabel = IsUrlCompatible(activeUrl)
                ? "🛡️ Aktif Site İçin Kalkanı Tekrar Aç"
                : "🔓 Aktif Site İçin Uyumluluk Modunu Aç (Kalkanı Kapat)";
            all.Insert(0, new CommandPaletteEntry(compatLabel, () => _ = ToggleSiteCompatibilityForUrlAsync(activeUrl, activeTabRef)));
            all.Insert(1, new CommandPaletteEntry("↗️ Aktif Sayfayı Varsayılan Tarayıcıda Aç", () => OpenUrlInDefaultBrowser(activeUrl)));
        }

        foreach (var tab in _tabs)
        {
            var t = tab;
            all.Add(new CommandPaletteEntry($"🪟 Sekmeye Git: {t.Title}", () => SwitchToTab(t)));
        }
        foreach (var bm in _bookmarks)
        {
            var b = bm;
            all.Add(new CommandPaletteEntry($"🔖 Yer İmi: {b.Title} ({b.Url})", () => NavigateActiveTab(b.Url)));
        }
        foreach (var h in _sessionData.History.Take(30))
        {
            var entry = h;
            all.Add(new CommandPaletteEntry($"📜 Geçmiş: {entry.Title}", () => _ = CreateTabAsync(entry.Url, _activeTab?.GroupId ?? "general", false, true)));
        }

        _commandEntries = string.IsNullOrWhiteSpace(query)
            ? all.Take(20).ToList()
            : all.Where(x => x.Label.Contains(query, StringComparison.OrdinalIgnoreCase)).Take(20).ToList();

        CmdPaletteResultsList.ItemsSource = _commandEntries;
        if (_commandEntries.Count > 0) CmdPaletteResultsList.SelectedIndex = 0;
    }

    private void CmdPaletteSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        => BuildCommandPaletteResults(CmdPaletteSearchBox.Text.Trim());

    private void CmdPaletteSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && CmdPaletteResultsList.Items.Count > 0)
        {
            e.Handled = true;
            var next = (CmdPaletteResultsList.SelectedIndex + 1) % CmdPaletteResultsList.Items.Count;
            CmdPaletteResultsList.SelectedIndex = next;
            CmdPaletteResultsList.ScrollIntoView(CmdPaletteResultsList.SelectedItem);
        }
        else if (e.Key == Key.Up && CmdPaletteResultsList.Items.Count > 0)
        {
            e.Handled = true;
            var prev = CmdPaletteResultsList.SelectedIndex - 1;
            if (prev < 0) prev = CmdPaletteResultsList.Items.Count - 1;
            CmdPaletteResultsList.SelectedIndex = prev;
            CmdPaletteResultsList.ScrollIntoView(CmdPaletteResultsList.SelectedItem);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteSelectedCommandPaletteEntry();
        }
    }

    private void CmdPaletteResultsList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => ExecuteSelectedCommandPaletteEntry();

    private void ExecuteSelectedCommandPaletteEntry()
    {
        if (CmdPaletteResultsList.SelectedItem is CommandPaletteEntry entry)
        {
            CloseAllOverlaysAndPopups();
            entry.Execute();
        }
    }

    private void BtnOpenDownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastDownloadPath)) ScreenCaptureService.RevealInExplorer(_lastDownloadPath);
    }

    private void BtnCloseDownloadPill_Click(object sender, RoutedEventArgs e) => DownloadPill.Visibility = Visibility.Collapsed;

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        var open = SettingsDrawer.Visibility != Visibility.Visible;
        SettingsDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            MemoryUsageText.Text = $"{GetTotalBrowserMemoryMb()} MB ({_tabs.Count} sekme)";
            RefreshVersionAndLogSummary();
        }
    }

    private void RefreshVersionAndLogSummary()
    {
        try
        {
            var appVer = ErrorLogService.GetAppVersionString();
            AppVersionBadgeText.Text = appVer;

            string runtimeVer;
            try
            {
                runtimeVer = CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch
            {
                runtimeVer = "Bilinmiyor";
            }
            WebView2RuntimeText.Text = $"WebView2: {runtimeVer}";

            var errCount = ErrorLogService.GetTodayErrorCount();
            ErrorLogSummaryText.Text = errCount == 0
                ? "Bugünkü hata/uyarı kaydı: 0"
                : $"Bugünkü hata/uyarı kaydı: {errCount}";

            if (!_versionCheckedFromGitHub)
            {
                _versionCheckedFromGitHub = true;
                _ = CheckForAppUpdateAsync(showUpToDateMessage: false, openModalIfAvailable: false);
            }
        }
        catch { }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            await Task.Delay(3000);
            if (_versionCheckedFromGitHub) return;
            _versionCheckedFromGitHub = true;
            await CheckForAppUpdateAsync(showUpToDateMessage: false, openModalIfAvailable: true);
        }
        catch { }
    }

    private async void BtnCheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckUpdates.IsEnabled = false;
        BtnCheckUpdates.Content = "⏳ Kontrol ediliyor...";
        try
        {
            _versionCheckedFromGitHub = true;
            await CheckForAppUpdateAsync(showUpToDateMessage: true, openModalIfAvailable: true);
        }
        finally
        {
            BtnCheckUpdates.IsEnabled = true;
            BtnCheckUpdates.Content = "🔄 Güncellemeleri Kontrol Et";
        }
    }

    private async Task CheckForAppUpdateAsync(bool showUpToDateMessage, bool openModalIfAvailable)
    {
        var currentVer = ErrorLogService.GetAppVersionString();
        var result = await AppUpdateService.CheckForUpdateAsync(currentVer);

        await Dispatcher.InvokeAsync(() =>
        {
            if (result.IsUpdateAvailable && result.UpdateInfo is not null)
            {
                AppVersionBadgeText.Text = $"{currentVer} → {result.UpdateInfo.TagName}!";
                if (openModalIfAvailable)
                {
                    ShowUpdateModal(result.CurrentVersion, result.UpdateInfo);
                }
            }
            else if (result.UpdateInfo is not null)
            {
                AppVersionBadgeText.Text = $"{currentVer} ✓";
                if (showUpToDateMessage)
                {
                    MessageBox.Show(
                        $"Özel Tarayıcı güncel! (v{result.CurrentVersion})",
                        "Güncelleme Kontrolü",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            else if (showUpToDateMessage)
            {
                MessageBox.Show(
                    $"Güncelleme kontrol edilemedi: {result.ErrorMessage ?? "Bilinmeyen hata"}",
                    "Güncelleme Kontrolü",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        });
    }

    private void ShowUpdateModal(string currentVer, ReleaseUpdateInfo info)
    {
        _pendingReleaseUpdate = info;
        UpdateVersionSummaryText.Text = $"Mevcut sürüm: v{currentVer} → Yeni sürüm: {info.TagName}";
        UpdateSizeText.Text = info.ExeSizeBytes > 0
            ? $"İndirme boyutu: {info.ExeSizeBytes / (1024.0 * 1024.0):F1} MB"
            : "Doğrudan .exe paketi Release içinde bulunamadı; GitHub sayfasından indirilebilir.";
        UpdateNotesBox.Text = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? "Bu sürüm için sürüm notu eklenmemiş."
            : info.ReleaseNotes;

        UpdateProgressPanel.Visibility = Visibility.Collapsed;
        UpdateDownloadProgress.Value = 0;
        UpdateStatusText.Text = string.Empty;

        BtnStartUpdateDownload.IsEnabled = !string.IsNullOrWhiteSpace(info.ExeDownloadUrl);
        BtnStartUpdateDownload.Visibility = string.IsNullOrWhiteSpace(info.ExeDownloadUrl)
            ? Visibility.Collapsed
            : Visibility.Visible;
        BtnCancelUpdate.Content = "Sonra";

        CloseAllOverlaysAndPopups();
        SetModalsWebVisibility(false);
        UpdateModalOverlay.Visibility = Visibility.Visible;
    }

    private async void BtnStartUpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloadingUpdate || _pendingReleaseUpdate?.ExeDownloadUrl is not { } downloadUrl) return;

        _isDownloadingUpdate = true;
        _updateDownloadCts = new CancellationTokenSource();
        BtnStartUpdateDownload.IsEnabled = false;
        BtnCancelUpdate.Content = "İptal";
        UpdateProgressPanel.Visibility = Visibility.Visible;
        UpdateDownloadProgress.Value = 0;
        UpdateStatusText.Text = "İndirme başlatılıyor...";

        try
        {
            var progress = new Progress<(long Downloaded, long Total)>(p =>
            {
                if (p.Total > 0)
                {
                    var pct = Math.Clamp((double)p.Downloaded / p.Total * 100.0, 0, 100);
                    UpdateDownloadProgress.IsIndeterminate = false;
                    UpdateDownloadProgress.Value = pct;
                    UpdateStatusText.Text =
                        $"İndiriliyor: %{pct:F0} ({p.Downloaded / (1024.0 * 1024.0):F1} / {p.Total / (1024.0 * 1024.0):F1} MB)";
                }
                else
                {
                    UpdateDownloadProgress.IsIndeterminate = true;
                    UpdateStatusText.Text = $"İndiriliyor: {p.Downloaded / (1024.0 * 1024.0):F1} MB";
                }
            });

            var tempExePath = await AppUpdateService.DownloadUpdateAsync(downloadUrl, progress, _updateDownloadCts.Token);
            UpdateDownloadProgress.IsIndeterminate = false;
            UpdateDownloadProgress.Value = 100;
            UpdateStatusText.Text = "Güncelleme uygulanıyor, uygulama yeniden başlatılıyor...";

            AppUpdateService.LaunchSelfUpdateAndRestart(tempExePath);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText.Text = "İndirme iptal edildi.";
        }
        catch (Exception ex)
        {
            ErrorLogService.LogError("Updater", "Güncelleme indirilemedi", ex);
            MessageBox.Show($"Güncelleme indirilemedi:\n{ex.Message}", "Güncelleme Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isDownloadingUpdate = false;
            _updateDownloadCts?.Dispose();
            _updateDownloadCts = null;
            BtnStartUpdateDownload.IsEnabled = true;
            BtnCancelUpdate.Content = "Sonra";
        }
    }

    private void BtnCloseUpdateModal_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloadingUpdate)
        {
            _updateDownloadCts?.Cancel();
        }
        UpdateModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private async void BtnOpenReleasePage_Click(object sender, RoutedEventArgs e)
    {
        var url = _pendingReleaseUpdate?.HtmlUrl ?? "https://github.com/bytuna/Ozel_Tarayici_Win/releases";
        UpdateModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
        await CreateTabAsync(url, _activeTab?.GroupId ?? "general", false, true);
    }

    private void BtnOpenErrorLogModal_Click(object sender, RoutedEventArgs e)
    {
        ErrorLogModalVersionText.Text = $"({ErrorLogService.GetAppVersionString()})";
        ErrorLogPathText.Text = $"Klasör: {ErrorLogService.GetLogDirectory()}";
        ErrorLogContentBox.Text = ErrorLogService.ReadRecentLogs(400);
        ErrorLogContentBox.ScrollToEnd();
        SetModalsWebVisibility(false);
        ErrorLogModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseErrorLogModal_Click(object sender, RoutedEventArgs e)
    {
        ErrorLogModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void BtnRefreshErrorLogs_Click(object sender, RoutedEventArgs e)
    {
        ErrorLogContentBox.Text = ErrorLogService.ReadRecentLogs(400);
        ErrorLogContentBox.ScrollToEnd();
        RefreshVersionAndLogSummary();
    }

    private void BtnCopyErrorLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(ErrorLogContentBox.Text))
            {
                Clipboard.SetText(ErrorLogContentBox.Text);
            }
        }
        catch { }
    }

    private void BtnOpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = ErrorLogService.GetLogDirectory();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorLogService.LogError("Logs", "Log klasörü açılamadı", ex);
        }
    }

    private void BtnClearErrorLogs_Click(object sender, RoutedEventArgs e)
    {
        var deleted = ErrorLogService.ClearLogs();
        ErrorLogContentBox.Text = "Henüz kaydedilmiş bir hata veya olay logu bulunmuyor.";
        RefreshVersionAndLogSummary();
        MessageBox.Show($"🧹 {deleted} log dosyası temizlendi.", "Hata Logları", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnToggleTheme_Click(object sender, RoutedEventArgs e) => ApplyTheme(!_sessionData.IsDarkTheme);

    private async void BtnReaderMode_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView?.CoreWebView2 is not null && !_activeTab.IsHome)
        {
            await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync(WebViewPrivacyService.ReaderModeScript);
        }
    }

    private async void BtnScreenshot_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView is not null && !_activeTab.IsHome)
        {
            await ScreenCaptureService.CaptureWebViewAsync(_activeTab.WebView);
        }
        else
        {
            MessageBox.Show("Ekran görüntüsü almak için bir web sayfası açın.", "Ekran Görüntüsü", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void BtnNewIncognitoTab_Click(object sender, RoutedEventArgs e)
    {
        SettingsDrawer.Visibility = Visibility.Collapsed;
        await CreateTabAsync("homepage", "general", isIncognito: true, switchTo: true);
    }

    private void PrivacyCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingSession) return;
        SaveCurrentSessionState();
        _ = RefreshAllWebViewPoliciesAsync();
    }

    private bool IsUrlCompatible(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        lock (_compatibleDomainsSync)
        {
            return WebViewPrivacyService.IsUrlInDomains(url, _sessionData.CompatibleDomains);
        }
    }

    private void RefreshCompatibleDomainsUi()
    {
        List<string> normalized;
        lock (_compatibleDomainsSync)
        {
            normalized = _sessionData.CompatibleDomains
                .Select(WebViewPrivacyService.NormalizeSiteKey)
                .Where(d => !string.IsNullOrEmpty(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _sessionData.CompatibleDomains = normalized;
        }

        _compatibleDomains.Clear();
        foreach (var domain in normalized) _compatibleDomains.Add(domain);

        if (CompatibleDomainsEmptyText is not null)
        {
            CompatibleDomainsEmptyText.Visibility = _compatibleDomains.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        if (CompatibleDomainsCountText is not null)
        {
            CompatibleDomainsCountText.Text = _compatibleDomains.Count.ToString();
        }
    }

    private void BtnOpenCompatibleDomains_Click(object sender, RoutedEventArgs e)
    {
        RefreshCompatibleDomainsUi();
        SetModalsWebVisibility(false);
        CompatibleDomainsModalOverlay.Visibility = Visibility.Visible;
    }

    private void BtnCloseCompatibleDomains_Click(object sender, RoutedEventArgs e)
    {
        CompatibleDomainsModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void UpdateSiteShieldAndExternalButtons()
    {
        if (BtnSiteShield is null || BtnOpenExternal is null) return;

        if (_activeTab is null || _activeTab.IsHome || !IsHttpOrHttpsUrl(_activeTab.Url))
        {
            BtnSiteShield.Visibility = Visibility.Collapsed;
            BtnSiteNote.Visibility = Visibility.Collapsed;
            BtnOpenExternal.Visibility = Visibility.Collapsed;
            return;
        }

        var siteKey = WebViewPrivacyService.NormalizeSiteKey(_activeTab.Url);
        if (string.IsNullOrEmpty(siteKey))
        {
            BtnSiteShield.Visibility = Visibility.Collapsed;
            BtnSiteNote.Visibility = Visibility.Collapsed;
            BtnOpenExternal.Visibility = Visibility.Collapsed;
            return;
        }

        BtnOpenExternal.Visibility = Visibility.Visible;
        BtnSiteShield.Visibility = Visibility.Visible;
        BtnSiteNote.Visibility = Visibility.Visible;

        if (_sessionData.SiteNotes.TryGetValue(siteKey, out var siteNote) && !string.IsNullOrWhiteSpace(siteNote))
        {
            BtnSiteNote.Background = (Brush)Resources["AccentBrush"];
            SiteNoteBadgeText.Text = "📝 Not";
            SiteNoteBadgeText.Foreground = Brushes.White;
            BtnSiteNote.ToolTip = $"Site Notu ({siteKey}):\n{siteNote}";
        }
        else
        {
            BtnSiteNote.Background = (Brush)Resources["SurfaceBgBrush"];
            SiteNoteBadgeText.Text = "📝";
            SiteNoteBadgeText.Foreground = (Brush)Resources["TextPrimaryBrush"];
            BtnSiteNote.ToolTip = $"Bu site için kalıcı özel not ekle ({siteKey})";
        }

        var isCompat = IsUrlCompatible(_activeTab.Url);
        if (isCompat)
        {
            BtnSiteShield.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D97706"));
            SiteShieldText.Text = "🔓 Uyumlu";
            BtnSiteShield.ToolTip = $"Uyumluluk Modu Aktif ({siteKey})\nReklam engelleyici, çerez silme ve özel scriptler bu sitede kapalı.\nKalkanı tekrar açmak için tıklayın.";
        }
        else
        {
            BtnSiteShield.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#059669"));
            SiteShieldText.Text = _activeTab.BlockedCount > 0 ? $"🛡️ {_activeTab.BlockedCount}" : "🛡️";
            var summary = _activeTab.GetBlockedSummaryText();
            var blockLine = _activeTab.BlockedCount > 0
                ? $"\nEngellenen reklam/izleyici: {_activeTab.BlockedCount}" + (string.IsNullOrEmpty(summary) ? string.Empty : $"\n({summary})")
                : "\nEngellenen istek: 0";
            BtnSiteShield.ToolTip = $"Kalkan Açık ({siteKey}){blockLine}\nSite erişim engeli veriyorsa tıklayıp Uyumluluk Modu'na geçin.";
        }
    }

    private async void BtnSiteShield_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null || _activeTab.IsHome || !IsHttpOrHttpsUrl(_activeTab.Url)) return;
        await ToggleSiteCompatibilityForUrlAsync(_activeTab.Url, _activeTab);
    }

    private async Task ToggleSiteCompatibilityForUrlAsync(string? url, BrowserTabItem? tabToReload)
    {
        var siteKey = WebViewPrivacyService.NormalizeSiteKey(url);
        if (string.IsNullOrEmpty(siteKey)) return;

        lock (_compatibleDomainsSync)
        {
            var existingIdx = _sessionData.CompatibleDomains.FindIndex(
                d => string.Equals(d, siteKey, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                _sessionData.CompatibleDomains.RemoveAt(existingIdx);
            }
            else
            {
                _sessionData.CompatibleDomains.Add(siteKey);
            }
        }

        RefreshCompatibleDomainsUi();
        UpdateSiteShieldAndExternalButtons();
        SaveCurrentSessionState();
        await RefreshAllWebViewPoliciesAsync();

        if (tabToReload?.WebView?.CoreWebView2 is not null && !tabToReload.IsHome)
        {
            await HardReloadCoreAsync(tabToReload.WebView.CoreWebView2);
        }
    }

    private async void BtnRemoveCompatibleDomain_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string domain) return;

        lock (_compatibleDomainsSync)
        {
            _sessionData.CompatibleDomains.RemoveAll(
                d => string.Equals(d, domain, StringComparison.OrdinalIgnoreCase));
        }

        RefreshCompatibleDomainsUi();
        UpdateSiteShieldAndExternalButtons();
        SaveCurrentSessionState();
        await RefreshAllWebViewPoliciesAsync();

        if (_activeTab?.WebView?.CoreWebView2 is not null &&
            !_activeTab.IsHome &&
            Uri.TryCreate(_activeTab.Url, UriKind.Absolute, out var uri) &&
            WebViewPrivacyService.IsHostOrSubdomain(uri.Host, domain))
        {
            await HardReloadCoreAsync(_activeTab.WebView.CoreWebView2);
        }
    }

    private async Task RefreshAllWebViewPoliciesAsync()
    {
        var tasks = new List<Task>();
        foreach (var tab in _tabs.ToList())
        {
            if (tab.PrivacyController is not null)
            {
                tasks.Add(tab.PrivacyController.RefreshPolicyAsync());
            }
        }
        if (_sidebarPrivacyController is not null)
        {
            tasks.Add(_sidebarPrivacyController.RefreshPolicyAsync());
        }
        if (_geminiPrivacyController is not null)
        {
            tasks.Add(_geminiPrivacyController.RefreshPolicyAsync());
        }
        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks);
        }
        ApplyProfileTrackingPrevention(_activeTab?.WebView?.CoreWebView2, _activeTab?.Url);
    }

    private void ApplyProfileTrackingPrevention(CoreWebView2? core, string? activeUrl)
    {
        try
        {
            var targetCore = core ?? _tabs.FirstOrDefault(t => !t.IsIncognito && t.WebView?.CoreWebView2 is not null)?.WebView?.CoreWebView2;
            if (targetCore is null) return;

            var isCompat = !string.IsNullOrWhiteSpace(activeUrl) && IsUrlCompatible(activeUrl);
            var enabled = ChkFingerprint.IsChecked == true && !isCompat;

            // Basic seviyesi kötü amaçlı parmak izi/kripto madencilerini engellerken
            // siteler arası SSO giriş çerezlerini (passport.jlc.com <-> jlcpcb.com vb.) bozmaz.
            targetCore.Profile.PreferredTrackingPreventionLevel = enabled
                ? CoreWebView2TrackingPreventionLevel.Basic
                : CoreWebView2TrackingPreventionLevel.None;
        }
        catch { }
    }

    private void BtnOpenExternal_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null || _activeTab.IsHome) return;
        OpenUrlInDefaultBrowser(_activeTab.Url);
    }

    private static void OpenUrlInDefaultBrowser(string? url)
    {
        if (!IsHttpOrHttpsUrl(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url!.Trim()) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Varsayılan tarayıcı açılamadı:\n{ex.Message}",
                "Özel Tarayıcı",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ChkRunOnStartup_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingSession) return;
        var enable = ChkRunOnStartup.IsChecked == true;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is not null)
            {
                if (enable)
                {
                    var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath)) key.SetValue("OzelTarayici", $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue("OzelTarayici", throwOnMissingValue: false);
                }
            }
        }
        catch { }
        SaveCurrentSessionState();
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private long GetTotalBrowserMemoryMb()
    {
        using var current = Process.GetCurrentProcess();
        long totalBytes = current.WorkingSet64;
        try
        {
            foreach (var p in Process.GetProcessesByName("msedgewebview2"))
            {
                using (p)
                {
                    totalBytes += p.WorkingSet64;
                }
            }
        }
        catch { }
        return totalBytes / (1024 * 1024);
    }

    private async void BtnOptimizeRam_Click(object sender, RoutedEventArgs e)
    {
        var beforeMb = GetTotalBrowserMemoryMb();
        int sleptCount = 0;

        foreach (var tab in _tabs.ToList())
        {
            if (tab == _activeTab || tab == _splitTab || tab.IsPinned || tab.IsHome || tab.IsSleeping || tab.IsPlayingAudio)
                continue;
            SleepTab(tab);
            sleptCount++;
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect();

        try
        {
            using var current = Process.GetCurrentProcess();
            EmptyWorkingSet(current.Handle);
            foreach (var p in Process.GetProcessesByName("msedgewebview2"))
            {
                using (p)
                {
                    try { EmptyWorkingSet(p.Handle); } catch { }
                }
            }
        }
        catch { }

        await Task.Delay(250);
        var afterMb = GetTotalBrowserMemoryMb();
        var savedMb = Math.Max(0, beforeMb - afterMb);

        MemoryUsageText.Text = $"{afterMb} MB ({_tabs.Count} sekme)";
        MemoryCleanResultText.Text = $"✅ {sleptCount} arka plan sekmesi uyutuldu • {savedMb} MB bellek boşaltıldı ({beforeMb} MB → {afterMb} MB)";
        MemoryCleanResultText.Visibility = Visibility.Visible;
    }

    private async void BtnClearHistoryRange_Click(object sender, RoutedEventArgs e)
    {
        var rangeTag = (ClearHistoryRangeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        var now = DateTime.Now;
        DateTime cutoff = rangeTag switch
        {
            "1h" => now.AddHours(-1),
            "1d" => now.AddDays(-1),
            "7d" => now.AddDays(-7),
            _ => DateTime.MinValue
        };

        int removedCount;
        if (rangeTag == "all")
        {
            removedCount = _sessionData.History.Count;
            _sessionData.History.Clear();
        }
        else
        {
            removedCount = _sessionData.History.RemoveAll(h => h.VisitedAt >= cutoff);
        }

        RefreshFilteredHistory();
        SaveCurrentSessionState();

        var webViewTarget = _tabs.FirstOrDefault(t => !t.IsIncognito && t.WebView?.CoreWebView2 is not null)?.WebView?.CoreWebView2;
        if (webViewTarget is not null)
        {
            try
            {
                const CoreWebView2BrowsingDataKinds kinds =
                    CoreWebView2BrowsingDataKinds.BrowsingHistory |
                    CoreWebView2BrowsingDataKinds.DownloadHistory;

                if (rangeTag == "all")
                {
                    await webViewTarget.Profile.ClearBrowsingDataAsync(kinds);
                }
                else
                {
                    await webViewTarget.Profile.ClearBrowsingDataAsync(kinds, cutoff.ToUniversalTime(), DateTime.UtcNow);
                }
            }
            catch { }
        }

        var label = (ClearHistoryRangeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Seçili aralık";
        MessageBox.Show(
            $"🧹 {label} için geçmiş temizlendi.\nSilinen kayıt sayısı: {removedCount}",
            "Geçmiş Temizlendi",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private async void BtnClearData_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.History.Clear();
        RefreshFilteredHistory();
        SaveCurrentSessionState();

        var normalCore = _tabs.FirstOrDefault(t => !t.IsIncognito && t.WebView?.CoreWebView2 is not null)?.WebView?.CoreWebView2;
        if (normalCore is not null)
        {
            await normalCore.Profile.ClearBrowsingDataAsync();
        }
        MessageBox.Show("Tarama geçmişi, önbellek ve çerezler temizlendi.", "Gizlilik", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task LoadSidebarFaviconsAsync()
    {
        foreach (var app in _sidebarApps.ToList())
        {
            if (app.FaviconSource is not null) continue;
            var icon = await DashboardApiService.FetchSiteFaviconAsync(app.Url);
            if (icon is not null)
            {
                app.FaviconSource = icon;
            }
        }
    }

    private void BtnPickGroupColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _selectedGroupColorHex = hex;
            SelectedGroupColorPreview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
    }

    private void RefreshPresetGroupsModal()
    {
        var items = PresetGroupCatalog
            .Select(p => new PresetGroupOption
            {
                Icon = p.Icon,
                Name = p.Name,
                ColorHex = p.ColorHex,
                IsAlreadyCreated = _groups.Any(g => string.Equals(g.Name, p.Name, StringComparison.OrdinalIgnoreCase))
            })
            .ToList();
        PresetGroupsItemsControl.ItemsSource = items;
    }

    private TabGroup CreateNewGroupAtRightEnd(string name, string colorHex, bool moveActiveTab)
    {
        var group = new TabGroup { Name = name, ColorHex = colorHex };
        _groups.Add(group);

        if (moveActiveTab && _activeTab is not null && !_activeTab.IsIncognito)
        {
            MoveTabToGroup(_activeTab, group);
        }
        else
        {
            SortTabsByGroup();
            RefreshTabBarVisibility();
            SaveCurrentSessionState();
        }

        Dispatcher.BeginInvoke(() => TabsScrollViewer.ScrollToRightEnd(), DispatcherPriority.Background);
        return group;
    }

    private void BtnQuickPresetGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not PresetGroupOption preset) return;

        var moveActiveTab = ChkMoveActiveTabToNewGroup.IsChecked == true;
        var existing = _groups.FirstOrDefault(g => string.Equals(g.Name, preset.Name, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.IsCollapsed = false;
            if (moveActiveTab && _activeTab is not null && !_activeTab.IsIncognito)
            {
                MoveTabToGroup(_activeTab, existing);
            }
            else
            {
                if (existing.Tabs.Count > 0) SwitchToTab(existing.Tabs[0]);
                RefreshTabBarVisibility();
                SaveCurrentSessionState();
            }
        }
        else
        {
            CreateNewGroupAtRightEnd(preset.Name, preset.ColorHex, moveActiveTab);
        }

        GroupModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void GroupNameTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            BtnSaveGroup_Click(sender, new RoutedEventArgs());
        }
    }

    private void BtnCreateGroup_Click(object sender, RoutedEventArgs e)
    {
        _editingGroup = null;
        GroupModalTitleText.Text = "Yeni Çalışma Grubu";
        CustomGroupSectionLabel.Text = "✏️ Veya Kendi Özel Grubunuzu Oluşturun:";
        BtnSaveGroup.Content = "Özel Grubu Oluştur";
        PresetGroupsSection.Visibility = Visibility.Visible;
        ChkMoveActiveTabToNewGroup.Visibility = Visibility.Visible;
        ChkMoveActiveTabToNewGroup.IsChecked = true;
        RefreshPresetGroupsModal();

        GroupNameTextBox.Clear();
        _selectedGroupColorHex = "#00B37E";
        SelectedGroupColorPreview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_selectedGroupColorHex));
        SetModalsWebVisibility(false);
        GroupModalOverlay.Visibility = Visibility.Visible;
        GroupNameTextBox.Focus();
    }

    private void GroupMenuEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not TabGroup group) return;
        _editingGroup = group;
        GroupModalTitleText.Text = "Grubu Düzenle";
        CustomGroupSectionLabel.Text = "Grup Adı:";
        BtnSaveGroup.Content = "Değişiklikleri Kaydet";
        PresetGroupsSection.Visibility = Visibility.Collapsed;
        ChkMoveActiveTabToNewGroup.Visibility = Visibility.Collapsed;
        GroupNameTextBox.Text = group.Name;
        _selectedGroupColorHex = group.ColorHex;
        SelectedGroupColorPreview.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_selectedGroupColorHex));

        SetModalsWebVisibility(false);
        GroupModalOverlay.Visibility = Visibility.Visible;
        GroupNameTextBox.Focus();
    }

    private void BtnCloseGroupModal_Click(object sender, RoutedEventArgs e)
    {
        _editingGroup = null;
        GroupModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void BtnSaveGroup_Click(object sender, RoutedEventArgs e)
    {
        var name = GroupNameTextBox.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;

        var color = _selectedGroupColorHex;

        if (_editingGroup is not null)
        {
            _editingGroup.Name = name;
            _editingGroup.ColorHex = color;
            foreach (var tab in _editingGroup.Tabs)
            {
                tab.GroupColorHex = color;
            }
            _editingGroup = null;
            RefreshTabBarVisibility();
            SaveCurrentSessionState();
        }
        else
        {
            var existing = _groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.IsCollapsed = false;
                if (ChkMoveActiveTabToNewGroup.IsChecked == true && _activeTab is not null && !_activeTab.IsIncognito)
                {
                    MoveTabToGroup(_activeTab, existing);
                }
                else
                {
                    RefreshTabBarVisibility();
                    SaveCurrentSessionState();
                }
            }
            else
            {
                CreateNewGroupAtRightEnd(name, color, ChkMoveActiveTabToNewGroup.IsChecked == true);
            }
        }

        GroupModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private async void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

        if (ctrl && !shift && !alt && e.Key == Key.T)
        {
            e.Handled = true;
            await CreateTabAsync("homepage", _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, true);
        }
        else if (ctrl && shift && !alt && e.Key == Key.T)
        {
            e.Handled = true;
            BtnRestoreTab_Click(sender, e);
        }
        else if (ctrl && !shift && !alt && e.Key == Key.W)
        {
            e.Handled = true;
            if (_activeTab is not null) CloseTab(_activeTab);
        }
        else if ((ctrl && shift && !alt && e.Key == Key.R) || (ctrl && !shift && !alt && e.Key == Key.F5))
        {
            e.Handled = true;
            await HardReloadActiveTabAsync();
        }
        else if ((ctrl && !shift && !alt && e.Key == Key.R) || e.Key == Key.F5)
        {
            e.Handled = true;
            BtnReload_Click(sender, e);
        }
        else if (ctrl && !shift && !alt && e.Key == Key.L)
        {
            e.Handled = true;
            UrlTextBox.Focus();
            UrlTextBox.SelectAll();
        }
        else if (ctrl && !shift && !alt && e.Key == Key.F)
        {
            e.Handled = true;
            await OpenFindUiAsync(toggleIfOpen: false);
        }
        else if (ctrl && !shift && !alt && e.Key == Key.D)
        {
            e.Handled = true;
            BookmarkCurrentTab();
        }
        else if (ctrl && !alt && e.Key == Key.Tab)
        {
            e.Handled = true;
            SwitchRelativeTab(shift ? -1 : 1);
        }
        else if (ctrl && !shift && !alt && e.Key >= Key.D1 && e.Key <= Key.D9)
        {
            e.Handled = true;
            SwitchToTabNumber((e.Key - Key.D1) + 1);
        }
        else if (!ctrl && !shift && alt && e.Key == Key.Left)
        {
            e.Handled = true;
            BtnBack_Click(sender, e);
        }
        else if (!ctrl && !shift && alt && e.Key == Key.Right)
        {
            e.Handled = true;
            BtnForward_Click(sender, e);
        }
        else if (ctrl && shift && !alt && e.Key == Key.A)
        {
            e.Handled = true;
            OpenTabSearchModal();
        }
        else if (ctrl && !shift && !alt && (e.Key == Key.OemPlus || e.Key == Key.Add))
        {
            e.Handled = true;
            if (_activeTab?.WebView is not null)
            {
                SetActiveTabZoom(_activeTab.WebView.ZoomFactor + 0.1);
            }
        }
        else if (ctrl && !shift && !alt && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
        {
            e.Handled = true;
            if (_activeTab?.WebView is not null)
            {
                SetActiveTabZoom(_activeTab.WebView.ZoomFactor - 0.1);
            }
        }
        else if (ctrl && !shift && !alt && (e.Key == Key.D0 || e.Key == Key.NumPad0))
        {
            e.Handled = true;
            if (_activeTab?.WebView is not null)
            {
                SetActiveTabZoom(1.0);
            }
        }
        else if (ctrl && !shift && !alt && (e.Key == Key.Oem3 || e.Key == Key.Oem8))
        {
            e.Handled = true;
            ToggleTerminalDrawer();
        }
        else if (e.Key == Key.Escape)
        {
            CloseAllOverlaysAndPopups();
        }
    }

    private void SaveCurrentSessionState()
    {
        _sessionData.Groups = _groups.ToList();
        _sessionData.Bookmarks = _bookmarks.ToList();
        _sessionData.Reminders = _reminders.ToList();
        _sessionData.StickyNotes = _notes.ToList();
        _sessionData.SidebarApps = _sidebarApps.ToList();
        lock (_compatibleDomainsSync)
        {
            _sessionData.CompatibleDomains = _compatibleDomains.ToList();
        }
        _sessionData.RememberTabs = ChkRememberTabs.IsChecked == true;
        _sessionData.IsAdBlockEnabled = ChkAdBlock.IsChecked == true;
        _sessionData.IsCookieBannerBlockerEnabled = ChkCookieBannerBlocker.IsChecked == true;
        _sessionData.IsAntiFingerprintEnabled = ChkFingerprint.IsChecked == true;
        _sessionData.BlockAllCookies = ChkBlockCookies.IsChecked == true;
        _sessionData.AutoSleepInactiveTabs = ChkAutoSleepTabs.IsChecked == true;
        _sessionData.MinimizeToTrayOnClose = ChkMinimizeToTray.IsChecked == true;
        _sessionData.ShowFinanceTicker = ChkShowFinanceTicker.IsChecked == true;
        _sessionData.ShowRssFeed = ChkShowRssFeed.IsChecked == true;
        _sessionData.RunOnWindowsStartup = ChkRunOnStartup.IsChecked == true;
        if (ScratchpadBox is not null)
        {
            SyncActiveScratchpadFromEditor();
            _sessionData.Scratchpads = _scratchpads.ToList();
            _sessionData.ActiveScratchpadId = _activeScratchpad?.Id ?? string.Empty;
        }

        if (_sessionData.RememberTabs)
        {
            var normalTabs = _tabs.Where(t => !t.IsIncognito).ToList();
            _sessionData.Tabs = normalTabs
                .Select(t => new SavedTabState
                {
                    Url = t.Url,
                    Title = t.Title,
                    IsHome = t.IsHome,
                    IsPinned = t.IsPinned,
                    GroupId = t.GroupId
                })
                .ToList();
            _sessionData.ActiveTabIndex = _activeTab is not null && !_activeTab.IsIncognito
                ? Math.Max(0, normalTabs.IndexOf(_activeTab))
                : 0;
        }
        else
        {
            _sessionData.Tabs.Clear();
        }

        if (!_isApplyingCloudSync && !_isInitializingSession)
        {
            _sessionData.LocalUpdatedAt = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(_sessionData.EncryptedGoogleRefreshToken))
            {
                ScheduleCloudUpload();
            }
        }

        SessionStorageService.Save(_sessionData);
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        var hasPendingReminders = _reminders.Any(r => !r.IsCompleted) ||
                                  _notes.Any(n => n.ReminderDueTime.HasValue && !n.IsReminderCompleted);

        if (!_forceExit && (ChkMinimizeToTray.IsChecked == true || hasPendingReminders))
        {
            e.Cancel = true;
            SaveCurrentSessionState();
            Hide();
            if (ChkMinimizeToTray.IsChecked != true && hasPendingReminders && _trayIcon is not null)
            {
                try
                {
                    _trayIcon.ShowBalloonTip(2500, "Özel Tarayıcı", "Aktif hatırlatıcılar olduğu için arka planda çalışmaya devam ediyor.", WinForms.ToolTipIcon.Info);
                }
                catch { }
            }
            return;
        }

        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage -= ComponentDispatcher_ThreadFilterMessage;
        _clockTimer.Stop();
        DisposeAllTerminalSessions();
        CancelPendingSuggestions();
        _financeSuggestCts?.Cancel();
        _financeSuggestCts?.Dispose();
        _financeSuggestCts = null;
        _cloudSyncDebounceCts?.Cancel();
        _cloudSyncDebounceCts?.Dispose();
        _cloudSyncDebounceCts = null;

        foreach (var alert in _openAlerts.ToList())
        {
            try { alert.Close(); } catch { }
        }
        _openAlerts.Clear();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        SaveCurrentSessionState();

        foreach (var tab in _tabs.ToList())
        {
            if (tab.WebView is not null)
            {
                try { tab.WebView.Dispose(); } catch { }
                tab.WebView = null;
            }
            tab.PrivacyController = null;
        }
        try { SidebarWebView.Dispose(); } catch { }
        try { GeminiWebView.Dispose(); } catch { }
        try { LinkPreviewWebView.Dispose(); } catch { }
        if (_clipboardListenerRegistered)
        {
            try
            {
                RemoveClipboardFormatListener(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            }
            catch { }
            _clipboardListenerRegistered = false;
        }

        SessionStorageService.CleanupIncognitoFolder();
    }

    private void SetModalsWebVisibility(bool visible)
    {
        var vis = visible ? Visibility.Visible : Visibility.Hidden;
        WebAreaGrid.Visibility = vis;
        if (SidebarWebDrawer.Visibility == Visibility.Visible) SidebarWebView.Visibility = vis;
        if (GeminiDrawer.Visibility == Visibility.Visible) GeminiWebView.Visibility = vis;
    }

    private void CloseAllOverlaysAndPopups()
    {
        SuggestionsPopup.IsOpen = false;
        FinanceSuggestionsPopup.IsOpen = false;
        StopActiveFindSession(hideFindBar: true);
        SettingsDrawer.Visibility = Visibility.Collapsed;
        HistoryDownloadsDrawer.Visibility = Visibility.Collapsed;
        GroupModalOverlay.Visibility = Visibility.Collapsed;
        LocationModalOverlay.Visibility = Visibility.Collapsed;
        MasterPasswordModalOverlay.Visibility = Visibility.Collapsed;
        EditPasswordModalOverlay.Visibility = Visibility.Collapsed;
        CommandPaletteOverlay.Visibility = Visibility.Collapsed;
        TranslateModalOverlay.Visibility = Visibility.Collapsed;
        QrModalOverlay.Visibility = Visibility.Collapsed;
        AddSidebarAppModalOverlay.Visibility = Visibility.Collapsed;
        EditNoteModalOverlay.Visibility = Visibility.Collapsed;
        RemindersHistoryModalOverlay.Visibility = Visibility.Collapsed;
        EditReminderModalOverlay.Visibility = Visibility.Collapsed;
        NoteReminderModalOverlay.Visibility = Visibility.Collapsed;
        CompatibleDomainsModalOverlay.Visibility = Visibility.Collapsed;
        ErrorLogModalOverlay.Visibility = Visibility.Collapsed;
        WeatherDetailModalOverlay.Visibility = Visibility.Collapsed;
        TabSearchModalOverlay.Visibility = Visibility.Collapsed;
        UpdateModalOverlay.Visibility = Visibility.Collapsed;
        WallpaperModalOverlay.Visibility = Visibility.Collapsed;
        SiteNoteModalOverlay.Visibility = Visibility.Collapsed;
        if (LinkPreviewModalOverlay.Visibility == Visibility.Visible)
        {
            LinkPreviewModalOverlay.Visibility = Visibility.Collapsed;
            try { LinkPreviewWebView.CoreWebView2?.Navigate("about:blank"); } catch { }
        }
        _editingNoteItem = null;
        _reminderNoteItem = null;
        _editingPasswordItem = null;
        _editingReminderItem = null;
        _masterPwdCallback = null;
        _editingGroup = null;
        SetModalsWebVisibility(true);
    }

    private static bool IsHttpOrHttpsUrl(string? url)
    {
        return !string.IsNullOrWhiteSpace(url) &&
               Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private void SwitchRelativeTab(int delta)
    {
        if (_tabs.Count <= 1 || _activeTab is null) return;
        var idx = _tabs.IndexOf(_activeTab);
        if (idx < 0) return;
        var next = (idx + delta + _tabs.Count) % _tabs.Count;
        SwitchToTab(_tabs[next]);
        ScrollTabIntoView(_tabs[next]);
    }

    private void SwitchToTabNumber(int number1Based)
    {
        if (_tabs.Count == 0) return;
        var target = number1Based == 9
            ? _tabs[^1]
            : _tabs[Math.Clamp(number1Based - 1, 0, _tabs.Count - 1)];
        SwitchToTab(target);
        ScrollTabIntoView(target);
    }

    private void BookmarkCurrentTab()
    {
        if (_activeTab is null || _activeTab.IsHome || !IsHttpOrHttpsUrl(_activeTab.Url)) return;
        if (_bookmarks.Any(b => string.Equals(b.Url, _activeTab.Url, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("Bu sayfa zaten yer imlerinizde kayıtlı.", "Yer İmleri", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var bm = new BookmarkItem { Title = string.IsNullOrWhiteSpace(_activeTab.Title) ? _activeTab.Url : _activeTab.Title, Url = _activeTab.Url };
        _bookmarks.Add(bm);
        SaveCurrentSessionState();
        MessageBox.Show($"⭐ '{bm.Title}' yer imlerine eklendi.", "Yer İmleri", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    // --- GOOGLE OAUTH 2.0 (ŞİFRESİZ) & DRIVE APPDATA SENKRONİZASYONU ---

    private void UpdateGoogleSyncUi()
    {
        if (GoogleClientIdBox is null) return;
        GoogleClientIdBox.Text = _sessionData.GoogleClientId;
        GoogleClientSecretBox.Text = _sessionData.GoogleClientSecret;

        var isSignedIn = !string.IsNullOrEmpty(_sessionData.EncryptedGoogleRefreshToken) &&
                         !string.IsNullOrEmpty(_sessionData.GoogleUserEmail);

        BtnGoogleSignIn.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;
        GoogleSignedInActions.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;

        if (isSignedIn)
        {
            var label = string.IsNullOrWhiteSpace(_sessionData.GoogleUserName)
                ? _sessionData.GoogleUserEmail
                : $"{_sessionData.GoogleUserName} ({_sessionData.GoogleUserEmail})";
            GoogleSyncStatusText.Text = $"✅ {label}";
            GoogleSyncLastTimeText.Text = _sessionData.LastSyncedAt > DateTime.MinValue
                ? $"Son eşitleme: {_sessionData.LastSyncedAt.ToLocalTime():dd.MM.yyyy HH:mm}"
                : "Şifre kaydedilmez • Eşitlenmeye hazır";
        }
        else
        {
            GoogleSyncStatusText.Text = "Bağlı değil (Yerel mod)";
            GoogleSyncLastTimeText.Text = "Şifre kaydedilmez • OAuth 2.0 + Drive AppData";
        }
    }

    private void BtnToggleGoogleConfig_Click(object sender, RoutedEventArgs e)
    {
        GoogleConfigPanel.Visibility = GoogleConfigPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void BtnGoogleSignIn_Click(object sender, RoutedEventArgs e)
    {
        var clientId = GoogleClientIdBox.Text.Trim();
        var clientSecret = GoogleClientSecretBox.Text.Trim();
        if (string.IsNullOrEmpty(clientId))
        {
            GoogleConfigPanel.Visibility = Visibility.Visible;
            MessageBox.Show("Lütfen Google OAuth Client ID girin.", "Google Girişi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _sessionData.GoogleClientId = clientId;
        _sessionData.GoogleClientSecret = clientSecret;

        BtnGoogleSignIn.IsEnabled = false;
        GoogleSyncStatusText.Text = "Tarayıcıda Google girişi bekleniyor...";

        try
        {
            var auth = await GoogleSyncService.SignInWithGoogleAsync(clientId, clientSecret);
            _sessionData.GoogleUserEmail = auth.Email;
            _sessionData.GoogleUserName = auth.Name;
            if (!string.IsNullOrEmpty(auth.RefreshToken))
            {
                _sessionData.EncryptedGoogleRefreshToken = SessionStorageService.ProtectString(auth.RefreshToken);
            }
            UpdateGoogleSyncUi();
            SessionStorageService.Save(_sessionData);

            await SyncWithGoogleAsync(autoOnStartup: false, initialAccessToken: auth.AccessToken);
            MessageBox.Show($"Google hesabıyla giriş yapıldı:\n{auth.Email}", "Google Senkronizasyonu", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            UpdateGoogleSyncUi();
            var msg = ex.Message.Contains("client_secret", StringComparison.OrdinalIgnoreCase)
                ? "Google bu Desktop Client için Client Secret istedi. ⚙️ simgesine tıklayıp Client Secret bilgisini girerek tekrar deneyin."
                : $"Google girişi tamamlanamadı:\n{ex.Message}";
            if (ex.Message.Contains("client_secret", StringComparison.OrdinalIgnoreCase))
            {
                GoogleConfigPanel.Visibility = Visibility.Visible;
            }
            MessageBox.Show(msg, "Google Girişi", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnGoogleSignIn.IsEnabled = true;
        }
    }

    private async void BtnGoogleSyncNow_Click(object sender, RoutedEventArgs e)
        => await SyncWithGoogleAsync(autoOnStartup: false);

    private async void BtnGooglePull_Click(object sender, RoutedEventArgs e)
        => await SyncWithGoogleAsync(autoOnStartup: false, forceDownload: true);

    private async void BtnGooglePush_Click(object sender, RoutedEventArgs e)
        => await SyncWithGoogleAsync(autoOnStartup: false, forceUpload: true);

    private void OpenTabSearchModal()
    {
        TabSearchBox.Clear();
        RefreshTabSearchResults();
        SetModalsWebVisibility(false);
        TabSearchModalOverlay.Visibility = Visibility.Visible;
        TabSearchBox.Focus();
    }

    private void BtnCloseTabSearch_Click(object sender, RoutedEventArgs e)
    {
        TabSearchModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void RefreshTabSearchResults()
    {
        var query = TabSearchBox?.Text?.Trim() ?? string.Empty;
        var matches = _tabs
            .Where(t => string.IsNullOrEmpty(query) ||
                        t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        t.Url.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        TabSearchResultsList.ItemsSource = matches;
        if (matches.Count > 0) TabSearchResultsList.SelectedIndex = 0;
    }

    private void TabSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshTabSearchResults();

    private void TabSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            BtnCloseTabSearch_Click(sender, e);
        }
        else if (e.Key == Key.Down && TabSearchResultsList.Items.Count > 0)
        {
            e.Handled = true;
            TabSearchResultsList.SelectedIndex = (TabSearchResultsList.SelectedIndex + 1) % TabSearchResultsList.Items.Count;
            TabSearchResultsList.ScrollIntoView(TabSearchResultsList.SelectedItem);
        }
        else if (e.Key == Key.Up && TabSearchResultsList.Items.Count > 0)
        {
            e.Handled = true;
            var prev = TabSearchResultsList.SelectedIndex - 1;
            TabSearchResultsList.SelectedIndex = prev < 0 ? TabSearchResultsList.Items.Count - 1 : prev;
            TabSearchResultsList.ScrollIntoView(TabSearchResultsList.SelectedItem);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            JumpToSelectedTabSearchResult();
        }
    }

    private void TabSearchResultsList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => JumpToSelectedTabSearchResult();

    private void JumpToSelectedTabSearchResult()
    {
        if (TabSearchResultsList.SelectedItem is BrowserTabItem tab)
        {
            TabSearchModalOverlay.Visibility = Visibility.Collapsed;
            SetModalsWebVisibility(true);
            if (!tab.IsIncognito)
            {
                var grp = _groups.FirstOrDefault(g => g.Id == tab.GroupId);
                if (grp is not null && grp.IsCollapsed) grp.IsCollapsed = false;
            }
            SwitchToTab(tab);
            ScrollTabIntoView(tab);
        }
    }

    private void BtnGoogleSignOut_Click(object sender, RoutedEventArgs e)
    {
        _cloudSyncDebounceCts?.Cancel();
        _driveSyncFileId = null;
        _sessionData.GoogleUserEmail = string.Empty;
        _sessionData.GoogleUserName = string.Empty;
        _sessionData.EncryptedGoogleRefreshToken = string.Empty;
        _sessionData.LastSyncedAt = DateTime.MinValue;
        UpdateGoogleSyncUi();
        SessionStorageService.Save(_sessionData);
    }

    private void ScheduleCloudUpload()
    {
        _cloudSyncDebounceCts?.Cancel();
        _cloudSyncDebounceCts?.Dispose();
        _cloudSyncDebounceCts = new CancellationTokenSource();
        var token = _cloudSyncDebounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), token);
                if (token.IsCancellationRequested) return;
                await Dispatcher.InvokeAsync(async () => await SyncWithGoogleAsync(autoOnStartup: false, forceUpload: true));
            }
            catch (TaskCanceledException) { }
            catch { }
        }, token);
    }

    private GoogleSyncPayload BuildSyncPayload()
    {
        return new GoogleSyncPayload
        {
            UpdatedAtUtc = _sessionData.LocalUpdatedAt == default ? DateTime.UtcNow : _sessionData.LocalUpdatedAt,
            Groups = _sessionData.Groups,
            Bookmarks = _sessionData.Bookmarks,
            Reminders = _sessionData.Reminders,
            StickyNotes = _sessionData.StickyNotes,
            SidebarApps = _sessionData.SidebarApps,
            CompatibleDomains = _sessionData.CompatibleDomains,
            Location = _sessionData.Location,
            IsDarkTheme = _sessionData.IsDarkTheme,
            IsAdBlockEnabled = _sessionData.IsAdBlockEnabled,
            IsCookieBannerBlockerEnabled = _sessionData.IsCookieBannerBlockerEnabled,
            BlockAllCookies = _sessionData.BlockAllCookies,
            IsAntiFingerprintEnabled = _sessionData.IsAntiFingerprintEnabled,
            DashboardBgMode = _sessionData.DashboardBgMode,
            DashboardBgColor = _sessionData.DashboardBgColor,
            AccentColorHex = _sessionData.AccentColorHex,
            SiteZoomLevels = _sessionData.SiteZoomLevels,
            SiteNotes = _sessionData.SiteNotes,
            ShowFinanceTicker = _sessionData.ShowFinanceTicker,
            FinanceSymbols = _sessionData.FinanceSymbols,
            ShowRssFeed = _sessionData.ShowRssFeed,
            RssFeeds = _sessionData.RssFeeds,
            DashboardColumns = _sessionData.DashboardColumns,
            DashboardModules = _sessionData.DashboardModules,
            RememberTabs = _sessionData.RememberTabs,
            MinimizeToTrayOnClose = _sessionData.MinimizeToTrayOnClose,
            AutoSleepInactiveTabs = _sessionData.AutoSleepInactiveTabs,
            RunOnWindowsStartup = _sessionData.RunOnWindowsStartup,
            IsSidebarPinned = _sessionData.IsSidebarPinned
        };
    }

    private void ApplySyncPayload(GoogleSyncPayload cloud)
    {
        _isApplyingCloudSync = true;
        try
        {
            _sessionData.Groups = cloud.Groups.Count > 0
                ? cloud.Groups
                : [new TabGroup { Id = "general", Name = "Genel", ColorHex = "#00B37E" }];
            _sessionData.Bookmarks = cloud.Bookmarks;
            _sessionData.Reminders = cloud.Reminders;
            _sessionData.StickyNotes = cloud.StickyNotes;
            _sessionData.SidebarApps = cloud.SidebarApps.Where(a => IsHttpOrHttpsUrl(a.Url)).ToList();
            _sessionData.CompatibleDomains = cloud.CompatibleDomains;
            _sessionData.Location = cloud.Location ?? new LocationConfig();
            _sessionData.IsDarkTheme = cloud.IsDarkTheme;
            _sessionData.IsAdBlockEnabled = cloud.IsAdBlockEnabled;
            _sessionData.IsCookieBannerBlockerEnabled = cloud.IsCookieBannerBlockerEnabled;
            _sessionData.BlockAllCookies = cloud.BlockAllCookies;
            _sessionData.IsAntiFingerprintEnabled = cloud.IsAntiFingerprintEnabled;
            _sessionData.DashboardBgMode = string.IsNullOrWhiteSpace(cloud.DashboardBgMode) ? "default" : cloud.DashboardBgMode;
            _sessionData.DashboardBgColor = string.IsNullOrWhiteSpace(cloud.DashboardBgColor) ? "#0F766E" : cloud.DashboardBgColor;
            _sessionData.AccentColorHex = cloud.AccentColorHex ?? string.Empty;
            _sessionData.SiteZoomLevels = cloud.SiteZoomLevels ?? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            _sessionData.SiteNotes = cloud.SiteNotes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _sessionData.ShowFinanceTicker = cloud.ShowFinanceTicker;
            if (cloud.FinanceSymbols is { Count: > 0 }) _sessionData.FinanceSymbols = cloud.FinanceSymbols;
            _sessionData.ShowRssFeed = cloud.ShowRssFeed;
            if (cloud.RssFeeds is not null) _sessionData.RssFeeds = cloud.RssFeeds;
            if (cloud.DashboardColumns is >= 1 and <= 3) _sessionData.DashboardColumns = cloud.DashboardColumns;
            _sessionData.DashboardModules = SessionStorageService.EnsureAllDashboardModules(
                cloud.DashboardModules,
                _sessionData.ShowFinanceTicker,
                _sessionData.ShowRssFeed);
            _sessionData.RememberTabs = cloud.RememberTabs;
            _sessionData.MinimizeToTrayOnClose = cloud.MinimizeToTrayOnClose;
            _sessionData.AutoSleepInactiveTabs = cloud.AutoSleepInactiveTabs;
            _sessionData.RunOnWindowsStartup = cloud.RunOnWindowsStartup;
            _sessionData.IsSidebarPinned = cloud.IsSidebarPinned;
            _sessionData.LocalUpdatedAt = cloud.UpdatedAtUtc;

            SyncCollectionsFromSession();
            ApplyTheme(_sessionData.IsDarkTheme);
            _ = LoadSidebarFaviconsAsync();
            _ = RefreshWeatherAndPrayerAsync();
            _ = RefreshFinanceTickersAsync();
            _ = RefreshRssFeedsAsync();
        }
        finally
        {
            _isApplyingCloudSync = false;
        }
    }

    // --- GENEL SES KONTROLÜ, SİTE NOTU, ÖNİZLEME, PANO, PİYASALAR, RSS ---

    private void BtnGlobalMute_Click(object sender, RoutedEventArgs e)
    {
        _isGlobalMuteActive = !_isGlobalMuteActive;
        if (GlobalMuteIconText is not null)
        {
            GlobalMuteIconText.Text = _isGlobalMuteActive ? "🔇" : "🔊";
        }
        if (BtnGlobalMute is not null)
        {
            BtnGlobalMute.Background = _isGlobalMuteActive
                ? CreateFrozenBrush("#DC2626")
                : (Brush)Resources["SurfaceBgBrush"];
            BtnGlobalMute.ToolTip = _isGlobalMuteActive
                ? "Tüm Sekmeler Susturuldu (Açmak için tıklayın)"
                : "Tüm Sekmelerin Sesini Sustur";
        }

        foreach (var tab in _tabs)
        {
            if (tab.WebView?.CoreWebView2 is not null)
            {
                tab.WebView.CoreWebView2.IsMuted = _isGlobalMuteActive;
                tab.IsMuted = _isGlobalMuteActive;
            }
        }
    }

    private void BtnSiteNote_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is null || _activeTab.IsHome || !IsHttpOrHttpsUrl(_activeTab.Url)) return;
        var siteKey = WebViewPrivacyService.NormalizeSiteKey(_activeTab.Url);
        if (string.IsNullOrEmpty(siteKey)) return;

        _editingSiteNoteKey = siteKey;
        SiteNoteModalTitle.Text = $"📝 Site Notu — {siteKey}";
        SiteNoteTextBox.Text = _sessionData.SiteNotes.TryGetValue(siteKey, out var existing) ? existing : string.Empty;
        SetModalsWebVisibility(false);
        SiteNoteModalOverlay.Visibility = Visibility.Visible;
        SiteNoteTextBox.Focus();
        SiteNoteTextBox.CaretIndex = SiteNoteTextBox.Text.Length;
    }

    private void BtnCloseSiteNoteModal_Click(object sender, RoutedEventArgs e)
    {
        SiteNoteModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
    }

    private void BtnSaveSiteNote_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_editingSiteNoteKey)) return;
        var text = SiteNoteTextBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            _sessionData.SiteNotes.Remove(_editingSiteNoteKey);
        }
        else
        {
            _sessionData.SiteNotes[_editingSiteNoteKey] = text;
        }
        SiteNoteModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
        UpdateSiteShieldAndExternalButtons();
        SaveCurrentSessionState();
    }

    private void BtnDeleteSiteNote_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_editingSiteNoteKey))
        {
            _sessionData.SiteNotes.Remove(_editingSiteNoteKey);
        }
        SiteNoteModalOverlay.Visibility = Visibility.Collapsed;
        SetModalsWebVisibility(true);
        UpdateSiteShieldAndExternalButtons();
        SaveCurrentSessionState();
    }

    private async Task OpenLinkPreviewAsync(string url, string titleHint)
    {
        if (!IsHttpOrHttpsUrl(url)) return;
        _currentLinkPreviewUrl = url;
        LinkPreviewTitleText.Text = string.IsNullOrWhiteSpace(titleHint) ? "👁️ Bağlantı Önizleme" : $"👁️ {titleHint}";
        LinkPreviewUrlText.Text = url;
        SetModalsWebVisibility(false);
        LinkPreviewModalOverlay.Visibility = Visibility.Visible;

        _linkPreviewInitTask ??= InitializeLinkPreviewWebViewAsync();
        try
        {
            await _linkPreviewInitTask;
        }
        catch
        {
            _linkPreviewInitTask = null;
            return;
        }

        LinkPreviewWebView.CoreWebView2?.Navigate(url);
    }

    private async Task InitializeLinkPreviewWebViewAsync()
    {
        var env = _defaultEnv ?? await CoreWebView2Environment.CreateAsync(null, SessionStorageService.GetUserDataFolder(false));
        await LinkPreviewWebView.EnsureCoreWebView2Async(env);
        if (LinkPreviewWebView.CoreWebView2 is { } core)
        {
            core.DocumentTitleChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(core.DocumentTitle) &&
                    LinkPreviewModalOverlay.Visibility == Visibility.Visible)
                {
                    LinkPreviewTitleText.Text = $"👁️ {core.DocumentTitle}";
                }
            });
            await WebViewPrivacyService.ConfigureCoreWebViewAsync(
                core,
                () => ChkAdBlock.IsChecked == true,
                () => ChkBlockCookies.IsChecked == true,
                () => ChkFingerprint.IsChecked == true,
                IsUrlCompatible,
                isCookieBannerBlockerEnabled: () => ChkCookieBannerBlocker.IsChecked == true);
        }
    }

    private async void BtnOpenPreviewInTab_Click(object sender, RoutedEventArgs e)
    {
        var url = _currentLinkPreviewUrl;
        BtnCloseLinkPreview_Click(sender, e);
        if (IsHttpOrHttpsUrl(url))
        {
            await CreateTabAsync(url, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, switchTo: true);
        }
    }

    private void BtnCloseLinkPreview_Click(object sender, RoutedEventArgs e)
    {
        LinkPreviewModalOverlay.Visibility = Visibility.Collapsed;
        try { LinkPreviewWebView.CoreWebView2?.Navigate("about:blank"); } catch { }
        SetModalsWebVisibility(true);
    }

    private void BtnToggleClipboardDrawer_Click(object sender, RoutedEventArgs e)
    {
        var opening = ClipboardDrawer.Visibility != Visibility.Visible;
        if (opening)
        {
            SidebarWebDrawer.Visibility = Visibility.Collapsed;
            ClipboardDrawer.Visibility = Visibility.Visible;
        }
        else
        {
            ClipboardDrawer.Visibility = Visibility.Collapsed;
        }
    }

    private void BtnCloseClipboardDrawer_Click(object sender, RoutedEventArgs e)
        => ClipboardDrawer.Visibility = Visibility.Collapsed;

    private readonly ObservableCollection<ScratchpadNoteEntry> _scratchpads = new();
    private ScratchpadNoteEntry? _activeScratchpad;
    private bool _suppressScratchpadSync;
    private bool _isScratchpadEditing = true;

    private static string DeriveScratchpadTitle(string? text, int fallbackIndex)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            foreach (var rawLine in lines)
            {
                var t = rawLine.Trim();
                if (string.IsNullOrEmpty(t) || t.StartsWith("```", StringComparison.Ordinal)) continue;
                t = Regex.Replace(t, @"^#{1,3}\s+", string.Empty).Trim('`', ' ');
                if (string.IsNullOrEmpty(t)) continue;
                return t.Length > 34 ? t[..34] + "..." : t;
            }
        }
        return $"Yeni Karalama #{Math.Max(1, fallbackIndex)}";
    }

    private void LoadScratchpadFromSession()
    {
        _suppressScratchpadSync = true;
        try
        {
            _scratchpads.Clear();
            if (_sessionData.Scratchpads is { Count: > 0 })
            {
                foreach (var sp in _sessionData.Scratchpads)
                {
                    if (sp is null) continue;
                    sp.Runs = StripLegacyCodeHighlightRuns(sp.Runs);
                    if (string.IsNullOrWhiteSpace(sp.Title))
                        sp.Title = DeriveScratchpadTitle(sp.Text, _scratchpads.Count + 1);
                    _scratchpads.Add(sp);
                }
            }

            if (_scratchpads.Count == 0)
            {
                var first = new ScratchpadNoteEntry
                {
                    Text = _sessionData.ScratchpadText ?? string.Empty,
                    Runs = StripLegacyCodeHighlightRuns(_sessionData.ScratchpadRuns),
                    Title = DeriveScratchpadTitle(_sessionData.ScratchpadText, 1)
                };
                _scratchpads.Add(first);
                _sessionData.ActiveScratchpadId = first.Id;
            }

            var target = _scratchpads.FirstOrDefault(s => string.Equals(s.Id, _sessionData.ActiveScratchpadId, StringComparison.Ordinal))
                         ?? _scratchpads[0];

            SelectAndDisplayScratchpad(target);
        }
        finally
        {
            _suppressScratchpadSync = false;
        }
    }

    private static List<StickyNoteRun>? StripLegacyCodeHighlightRuns(List<StickyNoteRun>? runs)
    {
        return runs?
            .Select(r =>
            {
                var c = r.CloneWithText(r.Text);
                c.IsCode = false;
                return c;
            })
            .ToList();
    }

    private void SelectAndDisplayScratchpad(ScratchpadNoteEntry entry)
    {
        _suppressScratchpadSync = true;
        try
        {
            _activeScratchpad = entry;
            _sessionData.ActiveScratchpadId = entry.Id;
            _sessionData.ScratchpadText = entry.Text ?? string.Empty;
            _sessionData.ScratchpadRuns = entry.Runs;

            if (ScratchpadSelectorCombo.SelectedItem != entry)
                ScratchpadSelectorCombo.SelectedItem = entry;

            if (ScratchpadTitleBox is not null)
            {
                ScratchpadTitleBox.Text = entry.IsCustomTitle ? entry.Title : string.Empty;
            }

            var tempNote = new StickyNoteItem
            {
                Text = entry.Text ?? string.Empty,
                Runs = entry.Runs
            };
            LoadNoteIntoRichTextBox(
                ScratchpadBox,
                tempNote,
                ScratchpadPlaceholder,
                BtnScratchpadBold,
                null,
                null,
                BtnScratchpadHighlight);

            SetScratchpadMode(isEditing: string.IsNullOrWhiteSpace(entry.Text));
        }
        finally
        {
            _suppressScratchpadSync = false;
        }
    }

    private void SyncActiveScratchpadFromEditor()
    {
        if (ScratchpadBox is null) return;
        var (spText, spRuns) = ExtractNoteContent(ScratchpadBox.Document);
        _sessionData.ScratchpadText = spText;
        _sessionData.ScratchpadRuns = spRuns;

        if (_activeScratchpad is not null)
        {
            _activeScratchpad.Text = spText;
            _activeScratchpad.Runs = spRuns;
            _activeScratchpad.UpdatedAt = DateTime.Now;
            var customTitle = ScratchpadTitleBox?.Text?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(customTitle))
            {
                _activeScratchpad.IsCustomTitle = true;
                _activeScratchpad.Title = customTitle;
            }
            else
            {
                _activeScratchpad.IsCustomTitle = false;
                var idx = Math.Max(1, _scratchpads.IndexOf(_activeScratchpad) + 1);
                _activeScratchpad.Title = DeriveScratchpadTitle(spText, idx);
            }
        }
    }

    private void ScratchpadTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializingSession || _suppressScratchpadSync || _activeScratchpad is null) return;
        var customTitle = ScratchpadTitleBox.Text.Trim();
        if (!string.IsNullOrEmpty(customTitle))
        {
            _activeScratchpad.IsCustomTitle = true;
            _activeScratchpad.Title = customTitle;
        }
        else
        {
            _activeScratchpad.IsCustomTitle = false;
            var idx = Math.Max(1, _scratchpads.IndexOf(_activeScratchpad) + 1);
            _activeScratchpad.Title = DeriveScratchpadTitle(_activeScratchpad.Text, idx);
        }
        _activeScratchpad.UpdatedAt = DateTime.Now;
    }

    private void ScratchpadSelectorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressScratchpadSync) return;
        if (ScratchpadSelectorCombo.SelectedItem is not ScratchpadNoteEntry selected || ReferenceEquals(selected, _activeScratchpad))
            return;

        SyncActiveScratchpadFromEditor();
        SelectAndDisplayScratchpad(selected);
        SaveCurrentSessionState();
    }

    private void BtnNewScratchpad_Click(object sender, RoutedEventArgs e)
    {
        SyncActiveScratchpadFromEditor();

        // Halihazırda boş bir aktif karalama varsa yenisini yığmak yerine ona odaklan
        if (_activeScratchpad is not null && string.IsNullOrWhiteSpace(_activeScratchpad.Text))
        {
            SetScratchpadMode(isEditing: true);
            ScratchpadBox.Focus();
            return;
        }

        var fresh = new ScratchpadNoteEntry
        {
            Title = $"Yeni Karalama #{_scratchpads.Count + 1}",
            IsCustomTitle = false
        };
        _scratchpads.Insert(0, fresh);
        SelectAndDisplayScratchpad(fresh);
        SetScratchpadMode(isEditing: true);
        SaveCurrentSessionState();
        ScratchpadTitleBox.Focus();
    }

    private void BtnDeleteScratchpad_Click(object sender, RoutedEventArgs e)
    {
        if (_activeScratchpad is null) return;

        if (_scratchpads.Count <= 1)
        {
            _activeScratchpad.Text = string.Empty;
            _activeScratchpad.Runs = null;
            _activeScratchpad.IsCustomTitle = false;
            _activeScratchpad.Title = "Yeni Karalama #1";
            SelectAndDisplayScratchpad(_activeScratchpad);
            SetScratchpadMode(isEditing: true);
            SaveCurrentSessionState();
            ScratchpadBox.Focus();
            return;
        }

        var idx = _scratchpads.IndexOf(_activeScratchpad);
        _scratchpads.Remove(_activeScratchpad);
        var next = _scratchpads[Math.Clamp(idx, 0, _scratchpads.Count - 1)];
        SelectAndDisplayScratchpad(next);
        SaveCurrentSessionState();
    }

    private void SetScratchpadMode(bool isEditing)
    {
        _isScratchpadEditing = isEditing;
        if (ScratchpadBox is null || ScratchpadPreviewBox is null || ScratchpadEditToolbar is null) return;

        if (isEditing)
        {
            ScratchpadPreviewBox.Visibility = Visibility.Collapsed;
            ScratchpadBox.Visibility = Visibility.Visible;
            ScratchpadEditToolbar.Visibility = Visibility.Visible;
            BtnScratchpadToggleMode.Content = "👁️ Önizle";
            UpdateNotePlaceholder(ScratchpadBox, ScratchpadPlaceholder);
        }
        else
        {
            ScratchpadBox.Visibility = Visibility.Collapsed;
            ScratchpadEditToolbar.Visibility = Visibility.Collapsed;
            ScratchpadPlaceholder.Visibility = Visibility.Collapsed;
            ScratchpadPreviewBox.Visibility = Visibility.Visible;
            BtnScratchpadToggleMode.Content = "✏️ Düzenle";

            var (spText, spRuns) = ExtractNoteContent(ScratchpadBox.Document);
            var previewNote = new StickyNoteItem
            {
                Text = spText,
                Runs = spRuns
            };
            BuildNoteDocument(
                ScratchpadPreviewBox.Document,
                previewNote,
                enableInteractiveFeatures: true,
                hostRichTextBox: ScratchpadPreviewBox,
                autoGroupPlainCodeLines: true);
        }

        UpdateScratchpadCodeIndicator();
    }

    private void BtnScratchpadToggleMode_Click(object sender, RoutedEventArgs e)
    {
        SetScratchpadMode(!_isScratchpadEditing);
        if (_isScratchpadEditing)
            ScratchpadBox.Focus();
    }

    private void BtnScratchpadApplyPreview_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentSessionState();
        SetScratchpadMode(isEditing: false);
    }

    private void ScratchpadPreviewBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        SetScratchpadMode(isEditing: true);
        ScratchpadBox.Focus();
    }

    private void ScratchpadBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

        if (ctrl && !shift && !alt && (e.Key == Key.Enter || e.Key == Key.Return))
        {
            e.Handled = true;
            BtnScratchpadApplyPreview_Click(sender, e);
            return;
        }

        if (ctrl && shift && !alt && e.Key == Key.C)
        {
            e.Handled = true;
            WrapScratchpadSelectionAsMarkdownCode();
            return;
        }

        HandleNoteFormatShortcut(
            ScratchpadBox,
            e,
            ctrl,
            shift,
            alt,
            BtnScratchpadBold,
            null,
            null,
            BtnScratchpadHighlight);
    }

    private void ScratchpadBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateNoteFormatButtons(ScratchpadBox, BtnScratchpadBold, null, null, BtnScratchpadHighlight);
    }

    private void ScratchpadBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ScratchpadPlaceholder is not null && _isScratchpadEditing)
        {
            UpdateNotePlaceholder(ScratchpadBox, ScratchpadPlaceholder);
        }
        UpdateScratchpadCodeIndicator();
        if (_isInitializingSession || _suppressScratchpadSync) return;
        SyncActiveScratchpadFromEditor();
    }

    private void ScratchpadBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not RichTextBox rtb) return;
        e.CancelCommand();
        e.Handled = true;

        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        var text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        if (string.IsNullOrEmpty(text)) return;

        var wasBold = IsSelectionFormatted(rtb, NoteFormatKind.Bold);
        var wasHighlight = IsSelectionFormatted(rtb, NoteFormatKind.Highlight);
        rtb.Selection.Text = text.Replace("\r\n", "\n");
        rtb.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, wasBold ? FontWeights.Bold : FontWeights.Normal);
        rtb.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
        rtb.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, null);
        rtb.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, rtb.FontFamily);
        rtb.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, wasHighlight ? NoteHighlightBrush : Brushes.Transparent);
        rtb.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, rtb.Foreground ?? Brushes.White);
        rtb.CaretPosition = rtb.Selection.End;
        UpdateScratchpadCodeIndicator();
    }

    private void BtnScratchpadBold_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(ScratchpadBox, NoteFormatKind.Bold, BtnScratchpadBold, null, null, BtnScratchpadHighlight);

    private void BtnScratchpadHighlight_Click(object sender, RoutedEventArgs e)
        => ToggleNoteFormat(ScratchpadBox, NoteFormatKind.Highlight, BtnScratchpadBold, null, null, BtnScratchpadHighlight);

    private void BtnScratchpadCode_Click(object sender, RoutedEventArgs e)
    {
        WrapScratchpadSelectionAsMarkdownCode();
        ScratchpadBox.Focus();
    }

    private void WrapScratchpadSelectionAsMarkdownCode()
    {
        var selected = (ScratchpadBox.Selection.Text ?? string.Empty).Replace("\r\n", "\n");
        if (string.IsNullOrEmpty(selected))
        {
            const string template = "```\n\n```";
            ScratchpadBox.Selection.Text = template;
            ScratchpadBox.CaretPosition = GetTextPointerAtCharOffset(ScratchpadBox.Selection.Start, 4);
        }
        else if (selected.Contains('\n'))
        {
            ScratchpadBox.Selection.Text = $"```\n{selected.Trim('\n')}\n```";
            ScratchpadBox.CaretPosition = ScratchpadBox.Selection.End;
        }
        else
        {
            ScratchpadBox.Selection.Text = $"`{selected}`";
            ScratchpadBox.CaretPosition = ScratchpadBox.Selection.End;
        }
        UpdateScratchpadCodeIndicator();
    }

    private void UpdateScratchpadCodeIndicator()
    {
        if (ScratchpadBox is null || ScratchpadCardBorder is null || ScratchpadCodeStatusBadge is null) return;

        var (text, _) = ExtractNoteContent(ScratchpadBox.Document);
        if (string.IsNullOrEmpty(text))
        {
            ScratchpadCodeStatusBadge.Visibility = Visibility.Collapsed;
            ScratchpadCardBorder.BorderBrush = (Brush)Resources["BorderBrushSubtle"];
            return;
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        bool hasBackticks = text.Contains('`', StringComparison.Ordinal);
        int detectedCodeLines = lines.Count(LooksLikeCodeLine);

        if (hasBackticks || detectedCodeLines > 0)
        {
            ScratchpadCodeStatusText.Text = detectedCodeLines > 0
                ? $"</> Kod ({detectedCodeLines} satır)"
                : "</> Kod İçeriyor";
            ScratchpadCodeStatusBadge.Visibility = Visibility.Visible;
            ScratchpadCardBorder.BorderBrush = NoteCodeBlockAccentBrush;
        }
        else
        {
            ScratchpadCodeStatusBadge.Visibility = Visibility.Collapsed;
            ScratchpadCardBorder.BorderBrush = (Brush)Resources["BorderBrushSubtle"];
        }
    }

    private static readonly Regex ScratchpadCodeLineRegex = new(
        @"^(\s*(?:```|git\s+|dotnet\s+|npm\s+|npx\s+|yarn\s+|pnpm\s+|pip\s+|python\s+|node\s+|cd\s+|ls(?:\s|$)|dir(?:\s|$)|mkdir\s+|rm\s+|cp\s+|mv\s+|cat\s+|grep\s+|curl\s+|wget\s+|ssh\s+|scp\s+|docker\s+|kubectl\s+|powershell(?:\.exe)?\s+|pwsh(?:\.exe)?\s+|winget\s+|choco\s+|gh\s+|sudo\s+|public\s+|private\s+|protected\s+|internal\s+|class\s+|struct\s+|record\s+|interface\s+|namespace\s+|using\s+|import\s+|export\s+|function\s+|const\s+|let\s+|var\s+|async\s+|def\s+|SELECT\s+|INSERT\s+|UPDATE\s+|DELETE\s+|CREATE\s+|#!/|<[A-Za-z][^>]*>)|.*(?:=>|&&|\|\||;\s*$|{\s*$|^\s*}\s*|\w+\([^)]*\)\s*;?\s*$))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool LooksLikeCodeLine(string line)
    {
        var t = line.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        if (t.StartsWith("# ", StringComparison.Ordinal) ||
            t.StartsWith("## ", StringComparison.Ordinal) ||
            t.StartsWith("### ", StringComparison.Ordinal) ||
            t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return ScratchpadCodeLineRegex.IsMatch(line);
    }

    private void BtnCopyScratchpad_Click(object sender, RoutedEventArgs e)
    {
        var (text, _) = ExtractNoteContent(ScratchpadBox.Document);
        if (!string.IsNullOrEmpty(text))
        {
            try { Clipboard.SetText(text); } catch { }
        }
    }

    private void BtnScratchpadToTerminal_Click(object sender, RoutedEventArgs e)
    {
        var (text, _) = ExtractNoteContent(ScratchpadBox.Document);
        if (string.IsNullOrWhiteSpace(text)) return;

        var lines = text.Replace("\r\n", "\n")
            .Split('\n')
            .Where(l => !l.Trim().StartsWith("```", StringComparison.Ordinal) &&
                        !NoteMarkdownHeadingRegex.IsMatch(l.Trim()))
            .Select(StripInlineShellComment)
            .Where(l => !string.IsNullOrEmpty(l))
            .ToList();

        var cmdLines = lines.Where(LooksLikeCodeLine).ToList();
        var chosen = cmdLines.Count > 0 ? cmdLines : lines;
        var commandText = string.Join("; ", chosen);
        if (string.IsNullOrEmpty(commandText)) return;

        if (TerminalDrawer.Visibility != Visibility.Visible)
            ToggleTerminalDrawer();
        TerminalInputBox.Text = commandText;
        TerminalInputBox.Focus();
        TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
    }

    private void BtnScratchpadToNote_Click(object sender, RoutedEventArgs e)
    {
        var (txt, runs) = ExtractNoteContent(ScratchpadBox.Document);
        if (string.IsNullOrEmpty(txt)) return;

        var title = ScratchpadTitleBox?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(title) && _activeScratchpad is { IsCustomTitle: true })
        {
            title = _activeScratchpad.Title;
        }

        string[] palette = ["#FEF08A", "#BBF7D0", "#BAE6FD", "#FBCFE8", "#DDD6FE"];
        InsertNoteRespectingPin(new StickyNoteItem
        {
            Title = title,
            Text = txt,
            Runs = runs,
            ColorHex = palette[_notes.Count % palette.Length]
        });
        SaveCurrentSessionState();
    }

    private void BtnCopyClipboardEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ClipboardHistoryEntry entry)
        {
            try { Clipboard.SetText(entry.Text); } catch { }
        }
    }

    private void ClipboardEntryText_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ClipboardHistoryEntry entry)
        {
            try { Clipboard.SetText(entry.Text); } catch { }
        }
    }

    private void BtnClipboardEntryToNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ClipboardHistoryEntry entry)
        {
            AddStickyNoteFromWeb(entry.Text, string.Empty, boldFirstLine: false);
        }
    }

    private void BtnDeleteClipboardEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is ClipboardHistoryEntry entry)
        {
            _clipboardHistory.Remove(entry);
        }
    }

    private void BtnClearClipboardHistory_Click(object sender, RoutedEventArgs e)
        => _clipboardHistory.Clear();

    private void DashboardWidgetToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingSession) return;
        UpdateDashboardWidgetsVisibility();
        SaveCurrentSessionState();
    }

    private void UpdateDashboardWidgetsVisibility()
    {
        var financeMod = GetModuleConfig("finance");
        if (financeMod is not null && ChkShowFinanceTicker is not null)
        {
            financeMod.IsVisible = ChkShowFinanceTicker.IsChecked == true;
        }
        var rssMod = GetModuleConfig("rss");
        if (rssMod is not null && ChkShowRssFeed is not null)
        {
            rssMod.IsVisible = ChkShowRssFeed.IsChecked == true;
        }
        ReflowDashboardModules();
    }

    private async Task RefreshFinanceTickersAsync()
    {
        if (_sessionData.FinanceSymbols.Count == 0)
        {
            _financeTickers.Clear();
            return;
        }
        var items = await DashboardApiService.FetchFinanceTickersAsync(_sessionData.FinanceSymbols);
        _financeTickers.Clear();
        foreach (var item in items) _financeTickers.Add(item);
    }

    private async void FinanceSymbolInputBox_GotFocus(object sender, RoutedEventArgs e)
    {
        await UpdateFinanceSuggestionsAsync(FinanceSymbolInputBox.Text);
    }

    private void FinanceSymbolInputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!FinanceSuggestionsListBox.IsKeyboardFocusWithin && !FinanceSymbolInputBox.IsKeyboardFocusWithin)
            {
                FinanceSuggestionsPopup.IsOpen = false;
            }
        }, DispatcherPriority.Background);
    }

    private async void FinanceSymbolInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        await UpdateFinanceSuggestionsAsync(FinanceSymbolInputBox.Text);
    }

    private async Task UpdateFinanceSuggestionsAsync(string? rawQuery)
    {
        _financeSuggestCts?.Cancel();
        _financeSuggestCts?.Dispose();
        _financeSuggestCts = new CancellationTokenSource();
        var ct = _financeSuggestCts.Token;

        var query = (rawQuery ?? string.Empty).Trim();
        var instant = DashboardApiService.GetCuratedFinanceSuggestions(query, limit: 8);
        ShowFinanceSuggestions(instant);

        if (query.Length < 2) return;

        try
        {
            await Task.Delay(220, ct);
            var combined = await DashboardApiService.SearchFinanceSymbolsAsync(query, ct);
            if (!ct.IsCancellationRequested && FinanceSymbolInputBox.IsKeyboardFocusWithin)
            {
                ShowFinanceSuggestions(combined);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void ShowFinanceSuggestions(List<DashboardApiService.FinanceSuggestion> items)
    {
        if (items.Count == 0)
        {
            FinanceSuggestionsPopup.IsOpen = false;
            return;
        }
        FinanceSuggestionsListBox.ItemsSource = items;
        FinanceSuggestionsListBox.SelectedIndex = 0;
        FinanceSuggestionsPopup.IsOpen = true;
    }

    private void FinanceSymbolInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && FinanceSuggestionsPopup.IsOpen && FinanceSuggestionsListBox.Items.Count > 0)
        {
            var next = Math.Min(FinanceSuggestionsListBox.SelectedIndex + 1, FinanceSuggestionsListBox.Items.Count - 1);
            FinanceSuggestionsListBox.SelectedIndex = next;
            FinanceSuggestionsListBox.ScrollIntoView(FinanceSuggestionsListBox.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && FinanceSuggestionsPopup.IsOpen && FinanceSuggestionsListBox.Items.Count > 0)
        {
            var prev = Math.Max(FinanceSuggestionsListBox.SelectedIndex - 1, 0);
            FinanceSuggestionsListBox.SelectedIndex = prev;
            FinanceSuggestionsListBox.ScrollIntoView(FinanceSuggestionsListBox.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && FinanceSuggestionsPopup.IsOpen)
        {
            FinanceSuggestionsPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (FinanceSuggestionsPopup.IsOpen &&
                FinanceSuggestionsListBox.SelectedItem is DashboardApiService.FinanceSuggestion picked)
            {
                _ = AddValidatedFinanceSymbolAsync(picked.Symbol, alreadyVerified: true);
            }
            else
            {
                BtnAddFinanceSymbol_Click(sender, e);
            }
        }
    }

    private void FinanceSuggestionsListBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FinanceSuggestionsListBox.SelectedItem is DashboardApiService.FinanceSuggestion picked)
        {
            _ = AddValidatedFinanceSymbolAsync(picked.Symbol, alreadyVerified: true);
        }
    }

    private void FinanceSuggestionsListBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter &&
            FinanceSuggestionsListBox.SelectedItem is DashboardApiService.FinanceSuggestion picked)
        {
            e.Handled = true;
            _ = AddValidatedFinanceSymbolAsync(picked.Symbol, alreadyVerified: true);
        }
        else if (e.Key == Key.Escape)
        {
            FinanceSuggestionsPopup.IsOpen = false;
            FinanceSymbolInputBox.Focus();
            e.Handled = true;
        }
    }

    private void BtnAddFinanceSymbol_Click(object sender, RoutedEventArgs e)
    {
        var input = FinanceSymbolInputBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return;
        _ = AddValidatedFinanceSymbolAsync(input, alreadyVerified: false);
    }

    private async Task AddValidatedFinanceSymbolAsync(string rawInput, bool alreadyVerified)
    {
        FinanceSuggestionsPopup.IsOpen = false;
        _financeSuggestCts?.Cancel();

        if (BtnAddFinanceSymbol is not null) BtnAddFinanceSymbol.IsEnabled = false;
        try
        {
            string? resolved = alreadyVerified
                ? rawInput.Trim().ToUpperInvariant()
                : await DashboardApiService.ResolveAndValidateFinanceSymbolAsync(rawInput);

            if (string.IsNullOrEmpty(resolved))
            {
                MessageBox.Show(
                    $"'{rawInput}' için geçerli bir piyasa verisi bulunamadı.\nYazarken açılan listeden seçin veya geçerli bir sembol girin (örn: USD/TRY, GAU/TRY, THYAO.IS, AAPL).",
                    "Piyasalar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                FinanceSymbolInputBox.Focus();
                FinanceSymbolInputBox.SelectAll();
                return;
            }

            if (!_sessionData.FinanceSymbols.Contains(resolved, StringComparer.OrdinalIgnoreCase))
            {
                _sessionData.FinanceSymbols.Add(resolved);
                SaveCurrentSessionState();
            }
            FinanceSymbolInputBox.Clear();
            await RefreshFinanceTickersAsync();
        }
        finally
        {
            if (BtnAddFinanceSymbol is not null) BtnAddFinanceSymbol.IsEnabled = true;
        }
    }

    private void BtnRemoveFinanceSymbol_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is FinanceTickerItem item)
        {
            _sessionData.FinanceSymbols.RemoveAll(s => string.Equals(s, item.Symbol, StringComparison.OrdinalIgnoreCase));
            _financeTickers.Remove(item);
            SaveCurrentSessionState();
        }
    }

    private void BtnRefreshFinance_Click(object sender, RoutedEventArgs e) => _ = RefreshFinanceTickersAsync();

    private void FinanceTicker_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Visual dep && FindVisualParent<Button>(dep) is not null)
        {
            _financeDragPendingItem = null;
            return;
        }
        if (sender is FrameworkElement fe && fe.DataContext is FinanceTickerItem item)
        {
            _financeDragPendingItem = item;
            _financeDragStartPoint = e.GetPosition(null);
        }
        else
        {
            _financeDragPendingItem = null;
        }
    }

    private void FinanceTicker_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _financeDragPendingItem = null;
            return;
        }
        if (sender is not FrameworkElement fe || fe.DataContext is not FinanceTickerItem item || _financeDragPendingItem != item)
        {
            return;
        }

        var diff = _financeDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _financeDragPendingItem = null;
            item.IsDragging = true;
            try
            {
                DragDrop.DoDragDrop(fe, item, DragDropEffects.Move);
            }
            finally
            {
                item.IsDragging = false;
                foreach (var t in _financeTickers) t.IsDragTarget = false;
            }
        }
    }

    private void FinanceTicker_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(FinanceTickerItem)) is FinanceTickerItem source &&
            sender is FrameworkElement fe && fe.DataContext is FinanceTickerItem target &&
            source != target)
        {
            target.IsDragTarget = true;
        }
    }

    private void FinanceTicker_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is FinanceTickerItem target)
        {
            target.IsDragTarget = false;
        }
    }

    private void FinanceTicker_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(FinanceTickerItem)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void FinanceTicker_Drop(object sender, DragEventArgs e)
    {
        foreach (var t in _financeTickers)
        {
            t.IsDragging = false;
            t.IsDragTarget = false;
        }

        if (e.Data.GetData(typeof(FinanceTickerItem)) is not FinanceTickerItem source) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not FinanceTickerItem target) return;
        if (source == target) return;

        var oldIdx = _financeTickers.IndexOf(source);
        var newIdx = _financeTickers.IndexOf(target);
        if (oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx)
        {
            _financeTickers.Move(oldIdx, newIdx);
            _sessionData.FinanceSymbols = _financeTickers.Select(t => t.Symbol).ToList();
            SaveCurrentSessionState();
        }
    }

    private async Task RefreshRssFeedsAsync()
    {
        _rssSources.Clear();
        foreach (var src in _sessionData.RssFeeds) _rssSources.Add(src);

        if (_sessionData.RssFeeds.Count == 0)
        {
            _rssArticles.Clear();
            ApplyRssFilter();
            return;
        }

        var tasks = _sessionData.RssFeeds.Select(async src =>
        {
            var (feedTitle, articles) = await DashboardApiService.FetchRssFeedAsync(src);
            if (string.IsNullOrWhiteSpace(src.Title) && !string.IsNullOrWhiteSpace(feedTitle))
            {
                src.Title = feedTitle;
            }
            return articles;
        });

        var allLists = await Task.WhenAll(tasks);
        _rssArticles.Clear();
        foreach (var article in allLists.SelectMany(x => x).OrderByDescending(x => x.PublishedAt))
        {
            _rssArticles.Add(article);
        }
        _rssSources.Clear();
        foreach (var src in _sessionData.RssFeeds) _rssSources.Add(src);
        ApplyRssFilter();
    }

    private void ApplyRssFilter()
    {
        _filteredRssArticles.Clear();
        foreach (var art in _rssArticles)
        {
            if (string.IsNullOrEmpty(_rssFilterSourceId) ||
                string.Equals(art.SourceId, _rssFilterSourceId, StringComparison.Ordinal))
            {
                _filteredRssArticles.Add(art);
                if (_filteredRssArticles.Count >= 16) break;
            }
        }
        if (BtnRssFilterAll is not null)
        {
            var isAll = string.IsNullOrEmpty(_rssFilterSourceId);
            BtnRssFilterAll.Background = isAll ? (Brush)Resources["AccentBrush"] : (Brush)Resources["SurfaceBgBrush"];
            BtnRssFilterAll.Foreground = isAll ? Brushes.White : (Brush)Resources["TextPrimaryBrush"];
        }
    }

    private void RssInputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) BtnAddRssFeed_Click(sender, e);
    }

    private async void BtnAddRssFeed_Click(object sender, RoutedEventArgs e)
    {
        var url = RssUrlInputBox.Text.Trim();
        if (string.IsNullOrEmpty(url)) return;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }
        if (!IsHttpOrHttpsUrl(url))
        {
            MessageBox.Show("Geçerli bir RSS adresi girin.", "RSS Akışı", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var title = RssTitleInputBox.Text.Trim();
        if (string.IsNullOrEmpty(title) && Uri.TryCreate(url, UriKind.Absolute, out var u))
        {
            title = u.Host.Replace("www.", string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        var newSource = new RssFeedSource { Title = title, Url = url };
        _sessionData.RssFeeds.Add(newSource);
        RssTitleInputBox.Clear();
        RssUrlInputBox.Clear();
        SaveCurrentSessionState();
        await RefreshRssFeedsAsync();
    }

    private void BtnRemoveRssFeed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is RssFeedSource src)
        {
            _sessionData.RssFeeds.RemoveAll(f => f.Id == src.Id);
            if (_rssFilterSourceId == src.Id) _rssFilterSourceId = string.Empty;
            SaveCurrentSessionState();
            _ = RefreshRssFeedsAsync();
        }
    }

    private void RssSourceChip_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is RssFeedSource src)
        {
            _rssFilterSourceId = _rssFilterSourceId == src.Id ? string.Empty : src.Id;
            ApplyRssFilter();
        }
    }

    private void BtnFilterRssSource_Click(object sender, RoutedEventArgs e)
    {
        _rssFilterSourceId = string.Empty;
        ApplyRssFilter();
    }

    private void BtnRefreshRss_Click(object sender, RoutedEventArgs e) => _ = RefreshRssFeedsAsync();

    private async void RssArticle_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is RssArticleItem article && IsHttpOrHttpsUrl(article.Url))
        {
            await CreateTabAsync(article.Url, _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, switchTo: true);
        }
    }

    // --- MODÜLER ANA SAYFA: SÜRÜKLE-BIRAK, TAM GENİŞLİK, OTOMATİK DÜZENLE & SIRALA ---

    private DashboardModuleConfig? GetModuleConfig(string? id) =>
        string.IsNullOrEmpty(id)
            ? null
            : _sessionData.DashboardModules.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    private Border? GetDashboardModuleElement(string id) => id.ToLowerInvariant() switch
    {
        "hero" => ModuleHero,
        "finance" => FinanceTickerBar,
        "bookmarks" => ModuleBookmarks,
        "reminders" => ModuleReminders,
        "notes" => ModuleNotes,
        "rss" => RssFeedCard,
        _ => null
    };

    private static string GetDashboardModuleTitle(string id) => id.ToLowerInvariant() switch
    {
        "hero" => "Hava, Saat & Vakitler",
        "finance" => "Piyasalar",
        "bookmarks" => "Hızlı Yer İmleri",
        "reminders" => "Zamanlı Hatırlatıcılar",
        "notes" => "Yapışkan Notlar",
        "rss" => "RSS Haber Akışı",
        _ => id
    };

    private void ReflowDashboardModules()
    {
        if (DashboardModulesGrid is null) return;

        _sessionData.DashboardModules = SessionStorageService.EnsureAllDashboardModules(
            _sessionData.DashboardModules,
            _sessionData.ShowFinanceTicker,
            _sessionData.ShowRssFeed);

        int cols = Math.Clamp(_sessionData.DashboardColumns, 1, 3);
        DashboardModulesGrid.ColumnDefinitions.Clear();
        for (int c = 0; c < cols; c++)
        {
            if (c > 0) DashboardModulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            DashboardModulesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        DashboardModulesGrid.RowDefinitions.Clear();
        int row = 0;
        int col = 0;
        int totalGridCols = cols * 2 - 1;

        foreach (var mod in _sessionData.DashboardModules)
        {
            var el = GetDashboardModuleElement(mod.Id);
            if (el is null) continue;

            if (!mod.IsVisible)
            {
                el.Visibility = Visibility.Collapsed;
                continue;
            }
            el.Visibility = Visibility.Visible;

            if (mod.IsFullWidth || cols == 1)
            {
                if (col > 0)
                {
                    row++;
                    col = 0;
                }
                while (DashboardModulesGrid.RowDefinitions.Count <= row)
                {
                    DashboardModulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                Grid.SetRow(el, row);
                Grid.SetColumn(el, 0);
                Grid.SetColumnSpan(el, totalGridCols);
                el.Margin = new Thickness(0, 0, 0, 18);
                row++;
                col = 0;
            }
            else
            {
                while (DashboardModulesGrid.RowDefinitions.Count <= row)
                {
                    DashboardModulesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                Grid.SetRow(el, row);
                Grid.SetColumn(el, col * 2);
                Grid.SetColumnSpan(el, 1);
                el.Margin = new Thickness(0, 0, 0, 18);
                col++;
                if (col >= cols)
                {
                    col = 0;
                    row++;
                }
            }
        }
    }

    private void ModuleHero_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (HeroInnerGrid is null || HeroWeatherPanel is null || HeroClockPanel is null || HeroPrayerPanel is null) return;
        bool compact = e.NewSize.Width < 920;

        if (compact)
        {
            HeroCol0.Width = new GridLength(1, GridUnitType.Star);
            HeroCol1.Width = GridLength.Auto;
            HeroCol2.Width = GridLength.Auto;
            Grid.SetRow(HeroWeatherPanel, 0); Grid.SetColumn(HeroWeatherPanel, 0); Grid.SetColumnSpan(HeroWeatherPanel, 3);
            Grid.SetRow(HeroClockPanel, 1); Grid.SetColumn(HeroClockPanel, 0); Grid.SetColumnSpan(HeroClockPanel, 3);
            Grid.SetRow(HeroPrayerPanel, 2); Grid.SetColumn(HeroPrayerPanel, 0); Grid.SetColumnSpan(HeroPrayerPanel, 3);
            HeroWeatherPanel.Margin = new Thickness(0, 0, 0, 14);
            HeroClockPanel.Margin = new Thickness(0, 0, 0, 14);
            HeroPrayerPanel.Margin = new Thickness(0);
            ClockTimeText.FontSize = 38;
        }
        else
        {
            HeroCol0.Width = new GridLength(1.1, GridUnitType.Star);
            HeroCol1.Width = new GridLength(1.3, GridUnitType.Star);
            HeroCol2.Width = new GridLength(1.5, GridUnitType.Star);
            Grid.SetRow(HeroWeatherPanel, 0); Grid.SetColumn(HeroWeatherPanel, 0); Grid.SetColumnSpan(HeroWeatherPanel, 1);
            Grid.SetRow(HeroClockPanel, 0); Grid.SetColumn(HeroClockPanel, 1); Grid.SetColumnSpan(HeroClockPanel, 1);
            Grid.SetRow(HeroPrayerPanel, 0); Grid.SetColumn(HeroPrayerPanel, 2); Grid.SetColumnSpan(HeroPrayerPanel, 1);
            HeroWeatherPanel.Margin = new Thickness(0, 0, 16, 0);
            HeroClockPanel.Margin = new Thickness(0);
            HeroPrayerPanel.Margin = new Thickness(18, 0, 0, 0);
            ClockTimeText.FontSize = 56;
        }
    }

    private void RssFeedCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (RssArticlesItemsControl is null) return;
        var ug = FindVisualChild<System.Windows.Controls.Primitives.UniformGrid>(RssArticlesItemsControl);
        if (ug is null) return;
        ug.Columns = e.NewSize.Width < 680 ? 1 : (e.NewSize.Width > 1380 ? 3 : 2);
    }

    private static bool IsInteractiveInputControl(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button or TextBox or RichTextBox or CheckBox or ComboBox or DatePicker or System.Windows.Controls.Primitives.ToggleButton or Slider)
            {
                return true;
            }
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    private static Border? FindDashboardModuleBorder(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Border b && b.Tag is string tag &&
                tag is "hero" or "finance" or "bookmarks" or "reminders" or "notes" or "rss")
            {
                return b;
            }
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return null;
    }

    private void DashboardModuleHeader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInteractiveInputControl(dep))
        {
            _moduleDragPendingId = null;
            return;
        }

        var moduleBorder = FindDashboardModuleBorder(sender as DependencyObject);
        if (moduleBorder?.Tag is string modId)
        {
            _moduleDragPendingId = modId;
            _moduleDragStartPoint = e.GetPosition(null);
        }
        else
        {
            _moduleDragPendingId = null;
        }
    }

    private void DashboardModuleHeader_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _moduleDragPendingId = null;
            return;
        }
        if (string.IsNullOrEmpty(_moduleDragPendingId)) return;

        var moduleBorder = FindDashboardModuleBorder(sender as DependencyObject);
        if (moduleBorder?.Tag is not string modId || modId != _moduleDragPendingId) return;

        var diff = _moduleDragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            _moduleDragPendingId = null;
            moduleBorder.Opacity = 0.45;
            try
            {
                DragDrop.DoDragDrop(moduleBorder, new DashboardModuleDrag(modId), DragDropEffects.Move);
            }
            finally
            {
                ResetDashboardModuleDragVisuals();
            }
        }
    }

    private void ResetDashboardModuleDragVisuals()
    {
        var defaultBorder = (Brush)Resources["BorderBrushSubtle"];
        foreach (var mod in _sessionData.DashboardModules)
        {
            var el = GetDashboardModuleElement(mod.Id);
            if (el is null) continue;
            el.Opacity = 1.0;
            el.BorderBrush = defaultBorder;
            el.BorderThickness = new Thickness(1);
        }
    }

    private void DashboardModule_DragEnter(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(DashboardModuleDrag))) return;
        if (e.Data.GetData(typeof(DashboardModuleDrag)) is DashboardModuleDrag drag &&
            sender is Border targetBorder &&
            targetBorder.Tag is string targetId &&
            drag.ModuleId != targetId)
        {
            targetBorder.BorderBrush = (Brush)Resources["AccentBrush"];
            targetBorder.BorderThickness = new Thickness(2.5);
        }
    }

    private void DashboardModule_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border targetBorder)
        {
            targetBorder.BorderBrush = (Brush)Resources["BorderBrushSubtle"];
            targetBorder.BorderThickness = new Thickness(1);
        }
    }

    private void DashboardModule_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(DashboardModuleDrag)))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void DashboardModule_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(DashboardModuleDrag)) is not DashboardModuleDrag drag) return;
        e.Handled = true;
        ResetDashboardModuleDragVisuals();

        if (sender is not Border targetBorder || targetBorder.Tag is not string targetId) return;
        MoveDashboardModule(drag.ModuleId, targetId);
    }

    private void HomePageOverlay_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(DashboardModuleDrag)))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void HomePageOverlay_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(DashboardModuleDrag)) is not DashboardModuleDrag drag) return;
        e.Handled = true;
        ResetDashboardModuleDragVisuals();

        var oldIdx = _sessionData.DashboardModules.FindIndex(m => m.Id == drag.ModuleId);
        if (oldIdx < 0 || oldIdx == _sessionData.DashboardModules.Count - 1) return;

        var item = _sessionData.DashboardModules[oldIdx];
        _sessionData.DashboardModules.RemoveAt(oldIdx);
        _sessionData.DashboardModules.Add(item);
        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void MoveDashboardModule(string sourceId, string targetId)
    {
        if (string.Equals(sourceId, targetId, StringComparison.OrdinalIgnoreCase)) return;
        var oldIdx = _sessionData.DashboardModules.FindIndex(m => m.Id == sourceId);
        var newIdx = _sessionData.DashboardModules.FindIndex(m => m.Id == targetId);
        if (oldIdx < 0 || newIdx < 0 || oldIdx == newIdx) return;

        var item = _sessionData.DashboardModules[oldIdx];
        _sessionData.DashboardModules.RemoveAt(oldIdx);
        _sessionData.DashboardModules.Insert(newIdx, item);
        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void BtnToggleModuleWidth_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id)
        {
            ToggleModuleWidthById(id);
        }
    }

    private void ToggleModuleWidthById(string id)
    {
        var mod = GetModuleConfig(id);
        if (mod is null) return;
        mod.IsFullWidth = !mod.IsFullWidth;
        if (_sessionData.DashboardColumns < 2 && !mod.IsFullWidth)
        {
            _sessionData.DashboardColumns = 2;
        }
        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void HomePageOverlay_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var modBorder = FindDashboardModuleBorder(e.OriginalSource as DependencyObject);
        _ctxTargetModuleId = modBorder?.Tag as string ?? string.Empty;
    }

    private void HomePageContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (CtxCol1 is not null) CtxCol1.IsChecked = _sessionData.DashboardColumns == 1;
        if (CtxCol2 is not null) CtxCol2.IsChecked = _sessionData.DashboardColumns == 2;
        if (CtxCol3 is not null) CtxCol3.IsChecked = _sessionData.DashboardColumns == 3;

        if (CtxShowHero is not null) CtxShowHero.IsChecked = GetModuleConfig("hero")?.IsVisible ?? true;
        if (CtxShowFinance is not null) CtxShowFinance.IsChecked = GetModuleConfig("finance")?.IsVisible ?? true;
        if (CtxShowBookmarks is not null) CtxShowBookmarks.IsChecked = GetModuleConfig("bookmarks")?.IsVisible ?? true;
        if (CtxShowReminders is not null) CtxShowReminders.IsChecked = GetModuleConfig("reminders")?.IsVisible ?? true;
        if (CtxShowNotes is not null) CtxShowNotes.IsChecked = GetModuleConfig("notes")?.IsVisible ?? true;
        if (CtxShowRss is not null) CtxShowRss.IsChecked = GetModuleConfig("rss")?.IsVisible ?? true;

        if (CtxToggleModuleWidthItem is not null)
        {
            var targetMod = GetModuleConfig(_ctxTargetModuleId);
            if (targetMod is not null)
            {
                var label = GetDashboardModuleTitle(targetMod.Id);
                CtxToggleModuleWidthItem.Header = targetMod.IsFullWidth
                    ? $"↔ '{label}': Sütun Genişliği Yap"
                    : $"↔ '{label}': Tam Genişlik Yap";
                CtxToggleModuleWidthItem.Visibility = Visibility.Visible;
            }
            else
            {
                CtxToggleModuleWidthItem.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void BtnCtxToggleModuleWidth_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_ctxTargetModuleId))
        {
            ToggleModuleWidthById(_ctxTargetModuleId);
        }
    }

    private void BtnCtxToggleModuleVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string id) return;
        var mod = GetModuleConfig(id);
        if (mod is null) return;
        mod.IsVisible = !mod.IsVisible;

        _isInitializingSession = true;
        try
        {
            if (id == "finance" && ChkShowFinanceTicker is not null)
            {
                ChkShowFinanceTicker.IsChecked = mod.IsVisible;
                _sessionData.ShowFinanceTicker = mod.IsVisible;
            }
            else if (id == "rss" && ChkShowRssFeed is not null)
            {
                ChkShowRssFeed.IsChecked = mod.IsVisible;
                _sessionData.ShowRssFeed = mod.IsVisible;
            }
        }
        finally
        {
            _isInitializingSession = false;
        }

        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void BtnDashboardSetColumns_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string s && int.TryParse(s, out var cols))
        {
            _sessionData.DashboardColumns = Math.Clamp(cols, 1, 3);
            if (cols == 3)
            {
                foreach (var m in _sessionData.DashboardModules)
                {
                    if (m.Id is "bookmarks" or "reminders" or "finance") m.IsFullWidth = false;
                }
            }
            ReflowDashboardModules();
            SaveCurrentSessionState();
        }
    }

    private void BtnDashboardAutoArrange_Click(object sender, RoutedEventArgs e)
    {
        if (_sessionData.DashboardColumns < 2) _sessionData.DashboardColumns = 2;
        int cols = _sessionData.DashboardColumns;

        var byId = _sessionData.DashboardModules.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        if (cols == 3)
        {
            if (byId.TryGetValue("hero", out var hero)) hero.IsFullWidth = true;
            if (byId.TryGetValue("finance", out var fin)) fin.IsFullWidth = false;
            if (byId.TryGetValue("bookmarks", out var bm)) bm.IsFullWidth = false;
            if (byId.TryGetValue("reminders", out var rem)) rem.IsFullWidth = false;
            if (byId.TryGetValue("notes", out var notes)) notes.IsFullWidth = true;
            if (byId.TryGetValue("rss", out var rss)) rss.IsFullWidth = true;
        }
        else
        {
            // Dengeli 2 sütun yerleşimi: tek kalan yarım satır bırakmaz
            if (byId.TryGetValue("hero", out var hero)) hero.IsFullWidth = true;
            if (byId.TryGetValue("finance", out var fin)) fin.IsFullWidth = true;
            if (byId.TryGetValue("bookmarks", out var bm)) bm.IsFullWidth = false;
            if (byId.TryGetValue("reminders", out var rem)) rem.IsFullWidth = false;
            if (byId.TryGetValue("notes", out var notes)) notes.IsFullWidth = true;
            if (byId.TryGetValue("rss", out var rss)) rss.IsFullWidth = true;

            var halfVisible = _sessionData.DashboardModules.Where(m => m.IsVisible && !m.IsFullWidth).ToList();
            if (halfVisible.Count % 2 == 1)
            {
                halfVisible[^1].IsFullWidth = true;
            }
        }

        // Yarım genişlikli modülleri yan yana gelecek şekilde grupla
        var ordered = new List<DashboardModuleConfig>();
        var fulls = _sessionData.DashboardModules.Where(m => m.IsFullWidth).ToList();
        var halves = _sessionData.DashboardModules.Where(m => !m.IsFullWidth).ToList();

        if (fulls.FirstOrDefault(m => m.Id == "hero") is { } hMod)
        {
            ordered.Add(hMod);
            fulls.Remove(hMod);
        }
        if (fulls.FirstOrDefault(m => m.Id == "finance") is { } fMod)
        {
            ordered.Add(fMod);
            fulls.Remove(fMod);
        }
        ordered.AddRange(halves);
        ordered.AddRange(fulls);
        _sessionData.DashboardModules = ordered;

        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void BtnDashboardSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem mi || mi.Tag is not string preset) return;

        string[] order = preset switch
        {
            "productivity" => ["notes", "reminders", "bookmarks", "hero", "finance", "rss"],
            "news" => ["finance", "rss", "hero", "notes", "bookmarks", "reminders"],
            "alpha" => _sessionData.DashboardModules
                .Select(m => m.Id)
                .OrderBy(GetDashboardModuleTitle, StringComparer.Create(new CultureInfo("tr-TR"), false))
                .ToArray(),
            _ => ["hero", "finance", "bookmarks", "reminders", "notes", "rss"]
        };

        var rank = order.Select((id, idx) => (id, idx)).ToDictionary(x => x.id, x => x.idx, StringComparer.OrdinalIgnoreCase);
        _sessionData.DashboardModules = _sessionData.DashboardModules
            .OrderBy(m => rank.TryGetValue(m.Id, out var r) ? r : 99)
            .ToList();

        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void BtnResetDashboardLayout_Click(object sender, RoutedEventArgs e)
    {
        _sessionData.DashboardColumns = 2;
        _sessionData.DashboardModules = AppSessionData.CreateDefaultDashboardModules();
        _isInitializingSession = true;
        try
        {
            _sessionData.ShowFinanceTicker = true;
            _sessionData.ShowRssFeed = true;
            if (ChkShowFinanceTicker is not null) ChkShowFinanceTicker.IsChecked = true;
            if (ChkShowRssFeed is not null) ChkShowRssFeed.IsChecked = true;
        }
        finally
        {
            _isInitializingSession = false;
        }
        ReflowDashboardModules();
        SaveCurrentSessionState();
    }

    private void UpdateHomeFooterVersions()
    {
        try
        {
            if (HomeFooterAppVersionText is not null)
            {
                HomeFooterAppVersionText.Text = $"Sürüm: {ErrorLogService.GetAppVersionString()}";
            }
            if (HomeFooterWebViewText is not null)
            {
                string wvVer;
                try { wvVer = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
                catch { wvVer = "Bilinmiyor"; }
                HomeFooterWebViewText.Text = $"WebView2: {wvVer}";
            }
            if (HomeFooterDotNetText is not null)
            {
                HomeFooterDotNetText.Text = $".NET {Environment.Version.Major}.{Environment.Version.Minor}";
            }
        }
        catch { }
    }

    private async void FooterDeveloperLink_Click(object sender, MouseButtonEventArgs e)
    {
        await CreateTabAsync("https://github.com/bytuna/Ozel_Tarayici_Win", _activeTab?.GroupId ?? "general", _activeTab?.IsIncognito ?? false, switchTo: true);
    }

    private async Task SyncWithGoogleAsync(bool autoOnStartup = false, bool forceUpload = false, string? initialAccessToken = null, bool forceDownload = false)
    {
        if (_isCloudSyncInFlight) return;
        var refreshToken = SessionStorageService.UnprotectString(_sessionData.EncryptedGoogleRefreshToken);
        if (string.IsNullOrEmpty(initialAccessToken) && string.IsNullOrEmpty(refreshToken)) return;

        _isCloudSyncInFlight = true;
        if (BtnGoogleSyncNow is not null) BtnGoogleSyncNow.IsEnabled = false;
        if (!autoOnStartup && GoogleSyncLastTimeText is not null)
        {
            GoogleSyncLastTimeText.Text = "Eşitleniyor...";
        }

        try
        {
            var accessToken = !string.IsNullOrEmpty(initialAccessToken)
                ? initialAccessToken
                : await GoogleSyncService.RefreshAccessTokenAsync(_sessionData.GoogleClientId, _sessionData.GoogleClientSecret, refreshToken);

            var (cloudPayload, fileId) = await GoogleSyncService.DownloadSyncAsync(accessToken);
            if (!string.IsNullOrEmpty(fileId)) _driveSyncFileId = fileId;

            var shouldApplyCloud = cloudPayload is not null &&
                                   !forceUpload &&
                                   (forceDownload || _sessionData.LastSyncedAt == DateTime.MinValue || cloudPayload.UpdatedAtUtc > _sessionData.LocalUpdatedAt);

            if (shouldApplyCloud && cloudPayload is not null)
            {
                ApplySyncPayload(cloudPayload);
            }
            else
            {
                var localPayload = BuildSyncPayload();
                _driveSyncFileId = await GoogleSyncService.UploadSyncAsync(accessToken, localPayload, _driveSyncFileId);
            }

            _sessionData.LastSyncedAt = DateTime.UtcNow;
            SessionStorageService.Save(_sessionData);
            UpdateGoogleSyncUi();
        }
        catch (Exception ex)
        {
            var isExpired = ex.Message.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase) ||
                            ex.Message.Contains("expired or revoked", StringComparison.OrdinalIgnoreCase);
            if (isExpired)
            {
                _sessionData.EncryptedGoogleRefreshToken = string.Empty;
                SessionStorageService.Save(_sessionData);
                UpdateGoogleSyncUi();
                GoogleSyncStatusText.Text = "⚠️ Oturum süresi doldu (Yeniden giriş yapın)";
                if (!autoOnStartup)
                {
                    var res = MessageBox.Show(
                        "Google oturumunuzun süresi dolmuş veya iptal edilmiş. Şimdi yeniden giriş yapmak ister misiniz?",
                        "Google Senkronizasyonu",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (res == MessageBoxResult.Yes)
                    {
                        _isCloudSyncInFlight = false;
                        BtnGoogleSignIn_Click(this, new RoutedEventArgs());
                        return;
                    }
                }
            }
            else
            {
                if (!autoOnStartup)
                {
                    MessageBox.Show($"Senkronizasyon hatası:\n{ex.Message}", "Google Senkronizasyonu", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                UpdateGoogleSyncUi();
            }
        }
        finally
        {
            _isCloudSyncInFlight = false;
            if (BtnGoogleSyncNow is not null) BtnGoogleSyncNow.IsEnabled = true;
        }
    }

    #region Entegre Terminal (PowerShell, CMD, Bash, WSL)

    private void InitializeTerminalFeature()
    {
        _terminalShellProfiles = IntegratedTerminalService.DiscoverAvailableShells();
        _suppressShellComboAutoOpen = true;
        TerminalShellComboBox.ItemsSource = _terminalShellProfiles;
        if (_terminalShellProfiles.Count > 0)
            TerminalShellComboBox.SelectedIndex = 0;
        _suppressShellComboAutoOpen = false;
        TerminalShellComboBox.SelectionChanged += TerminalShellComboBox_SelectionChanged;
    }

    private void BtnTerminalToggle_Click(object sender, RoutedEventArgs e) => ToggleTerminalDrawer();

    private void ToggleTerminalDrawer()
    {
        if (TerminalDrawer.Visibility == Visibility.Visible)
        {
            if (!_isTerminalMaximized && TerminalPanelRow.ActualHeight > 90)
                _lastTerminalHeight = TerminalPanelRow.ActualHeight;

            BrowserContentRow.Height = new GridLength(1, GridUnitType.Star);
            TerminalPanelRow.Height = new GridLength(0);
            TerminalPanelRow.MinHeight = 0;
            TerminalGridSplitter.Visibility = Visibility.Collapsed;
            TerminalDrawer.Visibility = Visibility.Collapsed;
            _isTerminalMaximized = false;
            BtnTerminalMaximize.Content = "⤢";
            return;
        }

        TerminalDrawer.Visibility = Visibility.Visible;
        TerminalGridSplitter.Visibility = Visibility.Visible;
        _isTerminalMaximized = false;
        BtnTerminalMaximize.Content = "⤢";
        BrowserContentRow.Height = new GridLength(1, GridUnitType.Star);
        TerminalPanelRow.MinHeight = 140;
        TerminalPanelRow.Height = new GridLength(Math.Clamp(_lastTerminalHeight, 180, 520));

        if (_terminalSessions.Count == 0)
        {
            var profile = TerminalShellComboBox.SelectedItem as TerminalShellProfile
                          ?? _terminalShellProfiles.FirstOrDefault();
            if (profile is not null)
                CreateAndActivateTerminalSession(profile);
        }
        else if (_activeTerminalSession is not null)
        {
            ActivateTerminalSession(_activeTerminalSession);
        }

        Dispatcher.BeginInvoke(() => TerminalInputBox.Focus());
    }

    private void BtnNewTerminalTab_Click(object sender, RoutedEventArgs e)
    {
        var profile = TerminalShellComboBox.SelectedItem as TerminalShellProfile
                      ?? _terminalShellProfiles.FirstOrDefault();
        if (profile is null) return;

        var startDir = _activeTerminalSession?.WorkingDirectory;
        CreateAndActivateTerminalSession(profile, startDir);
        TerminalInputBox.Focus();
    }

    private void TerminalShellComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressShellComboAutoOpen) return;
        if (TerminalDrawer.Visibility != Visibility.Visible) return;
        if (TerminalShellComboBox.SelectedItem is not TerminalShellProfile selected) return;

        if (_activeTerminalSession?.Profile.Id == selected.Id) return;

        var startDir = _activeTerminalSession?.WorkingDirectory;
        CreateAndActivateTerminalSession(selected, startDir);
        TerminalInputBox.Focus();
    }

    private void CreateAndActivateTerminalSession(TerminalShellProfile profile, string? workingDir = null)
    {
        var dir = !string.IsNullOrEmpty(workingDir) && Directory.Exists(workingDir)
            ? workingDir
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var sameShellCount = _terminalSessions.Count(s => s.Profile.Kind == profile.Kind) + 1;
        var session = new TerminalTabSession(profile, dir)
        {
            TabTitle = sameShellCount > 1 ? $"{profile.DisplayName} ({sameShellCount})" : profile.DisplayName
        };

        _terminalSessions.Add(session);
        StartTerminalProcessForSession(session);
        ActivateTerminalSession(session);
    }

    private void StartTerminalProcessForSession(TerminalTabSession session)
    {
        IntegratedTerminalService.StartSession(
            session,
            onWorkingDirChanged: updated =>
            {
                if (_activeTerminalSession == updated)
                {
                    TerminalCwdText.Text = updated.WorkingDirectory;
                }
            },
            onOutputAppended: updated =>
            {
                if (_activeTerminalSession == updated && TerminalDrawer.Visibility == Visibility.Visible)
                {
                    TerminalOutputBox.ScrollToEnd();
                }
            },
            onProcessExited: (updated, _) =>
            {
                if (_activeTerminalSession == updated)
                {
                    RefreshTerminalTabsUi();
                }
            });
    }

    private void ActivateTerminalSession(TerminalTabSession session)
    {
        _activeTerminalSession = session;
        TerminalOutputBox.Document = session.Document;
        TerminalPromptBadge.Text = session.Profile.ShortTag;
        TerminalCwdText.Text = session.WorkingDirectory;

        _suppressShellComboAutoOpen = true;
        TerminalShellComboBox.SelectedItem = session.Profile;
        _suppressShellComboAutoOpen = false;

        RefreshTerminalTabsUi();
        TerminalOutputBox.ScrollToEnd();
    }

    private void RefreshTerminalTabsUi()
    {
        TerminalTabsBarPanel.Children.Clear();
        foreach (var session in _terminalSessions)
        {
            var isActive = session == _activeTerminalSession;
            var border = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 5, 3),
                Margin = new Thickness(0, 0, 5, 0),
                Background = isActive
                    ? new SolidColorBrush(Color.FromRgb(30, 41, 59))
                    : new SolidColorBrush(Color.FromRgb(22, 27, 34)),
                BorderBrush = isActive
                    ? (Brush)Resources["AccentBrush"]
                    : new SolidColorBrush(Color.FromRgb(48, 54, 61)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal };

            var tagText = new TextBlock
            {
                Text = session.Profile.ShortTag,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Consolas"),
                Foreground = session.IsRunning
                    ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                    : new SolidColorBrush(Color.FromRgb(248, 113, 113)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };

            var titleText = new TextBlock
            {
                Text = session.TabTitle,
                FontSize = 11.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };

            var closeBtn = new Button
            {
                Content = "✕",
                FontSize = 10,
                Padding = new Thickness(4, 0, 4, 0),
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Bu terminal sekmesini kapat"
            };
            closeBtn.Click += (_, e) =>
            {
                e.Handled = true;
                CloseTerminalSession(session);
            };

            row.Children.Add(tagText);
            row.Children.Add(titleText);
            row.Children.Add(closeBtn);
            border.Child = row;
            border.MouseLeftButtonUp += (_, _) =>
            {
                ActivateTerminalSession(session);
                TerminalInputBox.Focus();
            };

            TerminalTabsBarPanel.Children.Add(border);
        }
    }

    private void CloseTerminalSession(TerminalTabSession session)
    {
        var idx = _terminalSessions.IndexOf(session);
        if (idx < 0) return;

        _terminalSessions.RemoveAt(idx);
        session.Dispose();

        if (_terminalSessions.Count == 0)
        {
            _activeTerminalSession = null;
            TerminalOutputBox.Document = new FlowDocument();
            RefreshTerminalTabsUi();
            ToggleTerminalDrawer();
            return;
        }

        if (_activeTerminalSession == session)
        {
            var nextIdx = Math.Clamp(idx, 0, _terminalSessions.Count - 1);
            ActivateTerminalSession(_terminalSessions[nextIdx]);
        }
        else
        {
            RefreshTerminalTabsUi();
        }
    }

    private void BtnTerminalRunCommand_Click(object sender, RoutedEventArgs e)
    {
        ExecuteTerminalInput();
        TerminalInputBox.Focus();
    }

    private void ExecuteTerminalInput()
    {
        if (_activeTerminalSession is null) return;

        var command = TerminalInputBox.Text;
        TerminalInputBox.Clear();
        ResetTerminalTabCompletion();

        IntegratedTerminalService.SendCommand(
            _activeTerminalSession,
            command,
            _ => TerminalOutputBox.ScrollToEnd());
    }

    private void TerminalInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_activeTerminalSession is null) return;

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        if (e.Key == Key.Enter && !shift)
        {
            e.Handled = true;
            ExecuteTerminalInput();
            return;
        }

        if (ctrl && e.Key == Key.L)
        {
            e.Handled = true;
            IntegratedTerminalService.ClearDocument(_activeTerminalSession);
            return;
        }

        if (ctrl && e.Key == Key.C && TerminalInputBox.SelectionLength == 0)
        {
            e.Handled = true;
            IntegratedTerminalService.StopRunningChildProcesses(
                _activeTerminalSession,
                _ => TerminalOutputBox.ScrollToEnd());
            return;
        }

        if (e.Key == Key.Up)
        {
            var hist = _activeTerminalSession.CommandHistory;
            if (hist.Count > 0)
            {
                if (_activeTerminalSession.HistoryCursor > 0)
                    _activeTerminalSession.HistoryCursor--;
                else if (_activeTerminalSession.HistoryCursor < 0)
                    _activeTerminalSession.HistoryCursor = hist.Count - 1;

                if (_activeTerminalSession.HistoryCursor >= 0 && _activeTerminalSession.HistoryCursor < hist.Count)
                {
                    TerminalInputBox.Text = hist[_activeTerminalSession.HistoryCursor];
                    TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
                }
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Down)
        {
            var hist = _activeTerminalSession.CommandHistory;
            if (hist.Count > 0)
            {
                if (_activeTerminalSession.HistoryCursor < hist.Count - 1)
                {
                    _activeTerminalSession.HistoryCursor++;
                    TerminalInputBox.Text = hist[_activeTerminalSession.HistoryCursor];
                    TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
                }
                else
                {
                    _activeTerminalSession.HistoryCursor = hist.Count;
                    TerminalInputBox.Clear();
                }
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Tab)
        {
            e.Handled = true;
            ApplyTerminalTabCompletion();
            return;
        }

        if (e.Key != Key.LeftShift && e.Key != Key.RightShift && e.Key != Key.LeftCtrl && e.Key != Key.RightCtrl)
        {
            ResetTerminalTabCompletion();
        }
    }

    private void ResetTerminalTabCompletion()
    {
        _terminalTabPrefix = string.Empty;
        _terminalTabMatches.Clear();
        _terminalTabIndex = -1;
    }

    private void ApplyTerminalTabCompletion()
    {
        if (_activeTerminalSession is null) return;
        var text = TerminalInputBox.Text;

        if (_terminalTabMatches.Count > 0 && _terminalTabIndex >= 0)
        {
            _terminalTabIndex = (_terminalTabIndex + 1) % _terminalTabMatches.Count;
            TerminalInputBox.Text = _terminalTabPrefix + _terminalTabMatches[_terminalTabIndex];
            TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
            return;
        }

        var lastSpace = text.LastIndexOf(' ');
        var prefix = lastSpace >= 0 ? text[..(lastSpace + 1)] : string.Empty;
        var token = (lastSpace >= 0 ? text[(lastSpace + 1)..] : text).Trim('"', '\'');

        try
        {
            bool isUnixShell = _activeTerminalSession.Profile.Kind is TerminalShellKind.GitBash or TerminalShellKind.Wsl;
            var dirSep = isUnixShell ? "/" : "\\";
            var baseDir = _activeTerminalSession.WorkingDirectory;
            var searchDir = baseDir;
            var namePrefix = token;
            var typedParent = string.Empty;

            var lastSep = Math.Max(token.LastIndexOf('\\'), token.LastIndexOf('/'));
            if (lastSep >= 0)
            {
                typedParent = token[..(lastSep + 1)];
                namePrefix = token[(lastSep + 1)..];
                var resolveParent = typedParent;
                if (resolveParent.Length >= 3 && resolveParent[0] == '/' && char.IsLetter(resolveParent[1]) && resolveParent[2] == '/')
                {
                    resolveParent = $"{char.ToUpperInvariant(resolveParent[1])}:{resolveParent[2..].Replace('/', '\\')}";
                }
                else if (resolveParent.Length >= 3 && (resolveParent[0] == '\\' || resolveParent[0] == '/') && char.IsLetter(resolveParent[1]) && resolveParent[2] == ':')
                {
                    resolveParent = resolveParent[1..];
                }

                var candidateDir = Path.IsPathRooted(resolveParent)
                    ? resolveParent
                    : Path.GetFullPath(Path.Combine(baseDir, resolveParent));
                if (Directory.Exists(candidateDir))
                    searchDir = candidateDir;
            }

            if (!Directory.Exists(searchDir)) return;

            var entries = Directory.EnumerateFileSystemEntries(searchDir)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrEmpty(n) && n.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Take(30)
                .Select(n =>
                {
                    var full = Path.Combine(searchDir, n!);
                    var normalizedParent = isUnixShell ? typedParent.Replace('\\', '/') : typedParent;
                    var combined = normalizedParent + n + (Directory.Exists(full) ? dirSep : string.Empty);
                    return combined.Contains(' ') ? $"\"{combined}\"" : combined;
                })
                .ToList();

            if (entries.Count == 0) return;

            _terminalTabPrefix = prefix;
            _terminalTabMatches = entries;
            _terminalTabIndex = 0;
            TerminalInputBox.Text = prefix + entries[0];
            TerminalInputBox.CaretIndex = TerminalInputBox.Text.Length;
        }
        catch { }
    }

    private void BtnTerminalPickDir_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTerminalSession is null) return;
        using var dialog = new WinForms.FolderBrowserDialog
        {
            Description = "Terminal çalışma dizinini seçin",
            InitialDirectory = Directory.Exists(_activeTerminalSession.WorkingDirectory)
                ? _activeTerminalSession.WorkingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == WinForms.DialogResult.OK && Directory.Exists(dialog.SelectedPath))
        {
            IntegratedTerminalService.ChangeWorkingDirectory(
                _activeTerminalSession,
                dialog.SelectedPath,
                _ => TerminalOutputBox.ScrollToEnd());
            TerminalCwdText.Text = _activeTerminalSession.WorkingDirectory;
            TerminalInputBox.Focus();
        }
    }

    private void BtnTerminalStop_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTerminalSession is null) return;
        IntegratedTerminalService.StopRunningChildProcesses(
            _activeTerminalSession,
            _ => TerminalOutputBox.ScrollToEnd());
        TerminalInputBox.Focus();
    }

    private void BtnTerminalClear_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTerminalSession is null) return;
        IntegratedTerminalService.ClearDocument(_activeTerminalSession);
        TerminalInputBox.Focus();
    }

    private void BtnTerminalRestart_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTerminalSession is null) return;
        IntegratedTerminalService.ClearDocument(_activeTerminalSession);
        StartTerminalProcessForSession(_activeTerminalSession);
        RefreshTerminalTabsUi();
        TerminalInputBox.Focus();
    }

    private void BtnTerminalOpenExternal_Click(object sender, RoutedEventArgs e)
    {
        var profile = _activeTerminalSession?.Profile
                      ?? TerminalShellComboBox.SelectedItem as TerminalShellProfile
                      ?? _terminalShellProfiles.FirstOrDefault();
        if (profile is null) return;

        var dir = _activeTerminalSession?.WorkingDirectory
                  ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        IntegratedTerminalService.OpenExternalTerminal(profile, dir);
    }

    private void BtnTerminalMaximize_Click(object sender, RoutedEventArgs e)
    {
        if (TerminalDrawer.Visibility != Visibility.Visible) return;

        if (!_isTerminalMaximized)
        {
            if (TerminalPanelRow.ActualHeight > 90)
                _lastTerminalHeight = TerminalPanelRow.ActualHeight;
            BrowserContentRow.Height = new GridLength(0);
            TerminalPanelRow.Height = new GridLength(1, GridUnitType.Star);
            TerminalGridSplitter.Visibility = Visibility.Collapsed;
            _isTerminalMaximized = true;
            BtnTerminalMaximize.Content = "🗗";
        }
        else
        {
            BrowserContentRow.Height = new GridLength(1, GridUnitType.Star);
            TerminalPanelRow.Height = new GridLength(Math.Clamp(_lastTerminalHeight, 180, 520));
            TerminalGridSplitter.Visibility = Visibility.Visible;
            _isTerminalMaximized = false;
            BtnTerminalMaximize.Content = "⤢";
        }

        TerminalInputBox.Focus();
    }

    private void BtnTerminalCopyCwd_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTerminalSession is null) return;
        try { Clipboard.SetText(_activeTerminalSession.WorkingDirectory); } catch { }
    }

    private void DisposeAllTerminalSessions()
    {
        foreach (var s in _terminalSessions.ToList())
        {
            s.Dispose();
        }
        _terminalSessions.Clear();
        _activeTerminalSession = null;
    }

    #endregion
}
