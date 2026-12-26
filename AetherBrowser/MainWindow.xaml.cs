using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Path = System.IO.Path;

namespace AetherBrowser;

public class BrowserTab
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string ProfileId { get; set; } = "default";
    public string Url { get; set; } = "aether://newtab";
    public string Title { get; set; } = "Nový panel";
    public bool IsLoading { get; set; }
    public bool CanGoBack { get; set; }
    public bool CanGoForward { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public WebView2? View { get; set; }
    public bool IsReady { get; set; }
}

public partial class MainWindow : Window
{
    private const string NewTabUrl = "aether://newtab";
    private const string VirtualNewTabHost = "aether.local";
    private const string VirtualNewTabUri = "https://aether.local/newtab.html";

    private static readonly string[] ProfileColors =
    {
        "#00E5FF", "#7C5CFF", "#00F5A0", "#FF4FD8", "#FFB020", "#4285F4", "#FF5577"
    };

    private static readonly Dictionary<string, CoreWebView2Environment> _environments = new();
    private static readonly List<MainWindow> OpenWindows = new();
    private static string? _mediaPlayerScript;

    private AppDataStore _store = new();
    private readonly List<BrowserTab> _tabs = new();
    private readonly Stack<string> _closedTabUrls = new();
    private readonly List<DownloadItem> _downloads = new();

    private readonly string? _initialProfileId;
    private readonly string? _initialUrl;
    private readonly string? _initialTitle;

    // Tab Drag & Tear-off State
    private BrowserTab? _draggedTab;
    private Border? _draggedTabBorder;
    private Point _tabDragStartScreen;
    private bool _isTabDragging;
    private bool _isTearOffActive;
    private MainWindow? _dockTargetWindow;

    private string? _activeTabId;
    private string? _drawerMode;
    private string _selectedProfileColor = "#00E5FF";
    private string _assetsDir = "";
    private DispatcherTimer? _toastTimer;
    private int _suggestionIndex = -1;
    private readonly List<(string Kind, string Title, string Url, bool IsSearch)> _suggestions = new();
    private bool _suppressOmniboxChange;
    private string _omniboxTypedText = "";
    private CancellationTokenSource? _suggestCts;
    private readonly Dictionary<string, List<string>> _suggestCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient SuggestHttp = new() { Timeout = TimeSpan.FromSeconds(4) };
    private static readonly HttpClient DownloadHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    public MainWindow() : this(null, null, null) { }

    public MainWindow(string? initialProfileId, string? initialUrl, string? initialTitle = null)
    {
        InitializeComponent();
        _initialProfileId = initialProfileId;
        _initialUrl = initialUrl;
        _initialTitle = initialTitle;
        _assetsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets");
        _store = StorageService.Load();
        if (!string.IsNullOrWhiteSpace(_initialProfileId) && _store.Profiles.Any(p => p.Id == _initialProfileId))
        {
            _store.ActiveProfileId = _initialProfileId;
        }
        OpenWindows.Add(this);
        Closed += (_, _) =>
        {
            OpenWindows.Remove(this);
            foreach (var t in _tabs.ToList())
            {
                try { t.View?.Dispose(); } catch { }
            }
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyAccent(_store.Settings.Accent);
        RenderBookmarksBar();
        RenderProfileUI();
        RenderGoogleApps("");
        RenderProfileSwatches();
        UpdateMaximizeIcon();
        var startUrl = string.IsNullOrWhiteSpace(_initialUrl) ? NewTabUrl : _initialUrl;
        var tab = await CreateTabAsync(startUrl, true);
        if (!string.IsNullOrWhiteSpace(_initialTitle) && startUrl != NewTabUrl)
        {
            tab.Title = _initialTitle;
            RenderTabs();
        }
        if (string.IsNullOrWhiteSpace(_initialUrl))
        {
            _ = AutoDetectGoogleProfileOnStartupAsync();
        }
    }

    private ProfileInfo ActiveProfile =>
        _store.Profiles.FirstOrDefault(p => p.Id == _store.ActiveProfileId) ?? _store.Profiles[0];

    private BrowserTab? ActiveTab =>
        _tabs.FirstOrDefault(t => t.Id == _activeTabId);

    // =========================================================================
    //  ENVIRONMENT & WEBVIEW2 CREATION (Isolated per profile!)
    // =========================================================================
    private async Task<CoreWebView2Environment> GetEnvironmentAsync(string profileId)
    {
        if (_environments.TryGetValue(profileId, out var existing))
            return existing;

        var folder = StorageService.GetProfileFolder(profileId);
        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: folder);
        _environments[profileId] = env;
        return env;
    }

    private async Task EnsureWebViewAsync(BrowserTab tab)
    {
        if (tab.View != null) return;

        var wv = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 6, 9, 17),
            Visibility = Visibility.Collapsed
        };
        WebViewHost.Children.Add(wv);
        tab.View = wv;

        CoreWebView2Environment? env = null;
        try
        {
            env = await GetEnvironmentAsync(tab.ProfileId);
            await wv.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            ShowToast($"Chyba WebView2: {ex.Message}");
            return;
        }

        var core = wv.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = true;
        core.Settings.IsZoomControlEnabled = true;

        if (Directory.Exists(_assetsDir))
        {
            core.SetVirtualHostNameToFolderMapping(
                VirtualNewTabHost,
                _assetsDir,
                CoreWebView2HostResourceAccessKind.Allow
            );
        }

        // Inject custom Aether YouTube-style HTML5 video player overlay
        try
        {
            if (_mediaPlayerScript == null)
            {
                var scriptPath = Path.Combine(_assetsDir, "media-player.js");
                _mediaPlayerScript = File.Exists(scriptPath) ? await File.ReadAllTextAsync(scriptPath) : "";
            }
            if (!string.IsNullOrWhiteSpace(_mediaPlayerScript))
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(_mediaPlayerScript);
            }
        }
        catch
        {
            // Non-fatal if script injection fails
        }

        tab.IsReady = true;

        core.NavigationStarting += (_, args) =>
        {
            tab.IsLoading = true;
            if (tab.Id == _activeTabId)
            {
                LoadProgressBar.Visibility = Visibility.Visible;
                UpdateToolbarForTab(tab);
            }
            RenderTabs();
        };

        core.SourceChanged += (_, _) =>
        {
            var src = core.Source ?? "";
            if (src.StartsWith(VirtualNewTabUri, StringComparison.OrdinalIgnoreCase))
            {
                tab.Url = NewTabUrl;
                tab.Title = "Nový panel";
            }
            else if (!string.IsNullOrWhiteSpace(src) && src != "about:blank")
            {
                tab.Url = src;
            }
            tab.CanGoBack = core.CanGoBack;
            tab.CanGoForward = core.CanGoForward;
            if (tab.Id == _activeTabId)
                UpdateToolbarForTab(tab);
            RenderTabs();
        };

        core.NavigationCompleted += (_, _) =>
        {
            tab.IsLoading = false;
            tab.CanGoBack = core.CanGoBack;
            tab.CanGoForward = core.CanGoForward;
            if (tab.Id == _activeTabId)
            {
                LoadProgressBar.Visibility = Visibility.Collapsed;
                UpdateToolbarForTab(tab);
            }
            if (tab.Url == NewTabUrl)
            {
                PushNewTabState(tab);
            }
            else
            {
                RecordHistory(tab);
                _ = PollGoogleSyncForTabAsync(tab);
            }
            RenderTabs();
        };

        core.DocumentTitleChanged += (_, _) =>
        {
            if (tab.Url == NewTabUrl)
            {
                tab.Title = "Nový panel";
            }
            else
            {
                var docTitle = core.DocumentTitle;
                tab.Title = string.IsNullOrWhiteSpace(docTitle) ? GetHost(tab.Url) : docTitle;
                RecordHistory(tab);
            }
            RenderTabs();
        };

        core.HistoryChanged += (_, _) =>
        {
            tab.CanGoBack = core.CanGoBack;
            tab.CanGoForward = core.CanGoForward;
            if (tab.Id == _activeTabId)
                UpdateToolbarForTab(tab);
        };

        wv.ZoomFactorChanged += (_, _) =>
        {
            tab.ZoomFactor = wv.ZoomFactor;
            if (tab.Id == _activeTabId)
                UpdateToolbarForTab(tab);
        };

        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            SetFullscreen(core.ContainsFullScreenElement);
        };

        core.NewWindowRequested += async (_, args) =>
        {
            var uri = args.Uri ?? "";
            if (IsAuthPopupUrl(uri) && args.IsUserInitiated && env != null)
            {
                var deferral = args.GetDeferral();
                try
                {
                    var popup = await OpenAuthPopupWindowAsync(tab.ProfileId, env);
                    args.NewWindow = popup.CoreWebView2;
                    args.Handled = true;
                }
                catch
                {
                    args.Handled = true;
                    _ = CreateTabAsync(uri, true);
                }
                finally
                {
                    deferral.Complete();
                }
            }
            else
            {
                args.Handled = true;
                if (!string.IsNullOrWhiteSpace(uri) && uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    _ = CreateTabAsync(uri, true);
                }
            }
        };

        core.DownloadStarting += (_, args) =>
        {
            var op = args.DownloadOperation;
            var item = new DownloadItem
            {
                FileName = Path.GetFileName(args.ResultFilePath),
                FilePath = args.ResultFilePath,
                Url = op.Uri,
                TotalBytes = op.TotalBytesToReceive ?? 0UL,
                ReceivedBytes = (ulong)Math.Max(0L, op.BytesReceived),
                State = "progressing",
                OperationRef = op
            };
            _downloads.Insert(0, item);
            if (_downloads.Count > 50) _downloads.RemoveAt(_downloads.Count - 1);
            UpdateDownloadsBadge();
            if (_drawerMode == "downloads") RenderDrawer();

            op.BytesReceivedChanged += (_, _) =>
            {
                Dispatcher.Invoke(() =>
                {
                    item.ReceivedBytes = (ulong)Math.Max(0L, op.BytesReceived);
                    item.TotalBytes = op.TotalBytesToReceive ?? item.TotalBytes;
                    if (_drawerMode == "downloads") RenderDrawer();
                });
            };

            op.StateChanged += (_, _) =>
            {
                Dispatcher.Invoke(() =>
                {
                    item.FilePath = op.ResultFilePath;
                    item.FileName = Path.GetFileName(op.ResultFilePath);
                    item.ReceivedBytes = (ulong)Math.Max(0L, op.BytesReceived);
                    item.TotalBytes = op.TotalBytesToReceive ?? item.TotalBytes;
                    if (op.State == CoreWebView2DownloadState.Completed)
                    {
                        item.State = "completed";
                        item.OperationRef = null;
                        ShowToast($"Staženo: {item.FileName}");
                    }
                    else if (op.State == CoreWebView2DownloadState.Interrupted)
                    {
                        item.State = "interrupted";
                        item.OperationRef = null;
                    }
                    UpdateDownloadsBadge();
                    if (_drawerMode == "downloads") RenderDrawer();
                });
            };
        };

        core.WebMessageReceived += (_, args) =>
        {
            try
            {
                var raw = args.TryGetWebMessageAsString();
                using var doc = JsonDocument.Parse(raw);
                var type = doc.RootElement.GetProperty("type").GetString();
                var value = doc.RootElement.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "";

                if (type == "downloadMedia" && !string.IsNullOrWhiteSpace(value))
                {
                    if (Uri.TryCreate(value, UriKind.Absolute, out var mediaUri)
                        && (mediaUri.Scheme == Uri.UriSchemeHttp || mediaUri.Scheme == Uri.UriSchemeHttps))
                    {
                        _ = DownloadMediaUrlAsync(mediaUri);
                    }
                    return;
                }

                if (tab.Url != NewTabUrl) return;

                if (type == "ready")
                {
                    PushNewTabState(tab);
                }
                else if (type == "navigate" && !string.IsNullOrWhiteSpace(value))
                {
                    NavigateActiveTab(value);
                }
                else if (type == "addBookmark")
                {
                    ShowAddBookmarkDialog();
                }
                else if (type == "signInGoogle")
                {
                    NavigateActiveTab("https://accounts.google.com");
                }
                else if (type == "suggest")
                {
                    _ = HandleNewTabSuggestAsync(tab, value);
                }
            }
            catch
            {
                // Ignore malformed messages
            }
        };
    }

    private async Task<WebView2> OpenAuthPopupWindowAsync(string profileId, CoreWebView2Environment env)
    {
        var popupWin = new Window
        {
            Title = "Přihlášení — Aether",
            Width = 520,
            Height = 680,
            Background = new SolidColorBrush(Color.FromRgb(10, 14, 24)),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this
        };
        var popupWv = new WebView2();
        popupWin.Content = popupWv;
        popupWin.Show();
        await popupWv.EnsureCoreWebView2Async(env);
        popupWv.CoreWebView2.WindowCloseRequested += (_, _) => popupWin.Close();
        return popupWv;
    }

    private static bool IsAuthPopupUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        var full = url.ToLowerInvariant();
        return host == "accounts.google.com"
               || host.EndsWith(".accounts.google.com")
               || full.Contains("/oauth")
               || full.Contains("/signin")
               || host.Contains("login.microsoftonline.com");
    }

    private void PushNewTabState(BrowserTab tab)
    {
        if (tab.View?.CoreWebView2 == null || tab.Url != NewTabUrl) return;
        var profile = ActiveProfile;
        var payload = new
        {
            accent = _store.Settings.Accent,
            profileName = profile.DisplayName,
            googleEmail = profile.GoogleEmail ?? "",
            avatarUrl = profile.GoogleAvatarUrl ?? "",
            isSignedIn = profile.IsGoogleSignedIn,
            bookmarks = _store.Bookmarks.Select(b => new { title = b.Title, url = b.Url, color = b.Color })
        };
        var json = JsonSerializer.Serialize(payload);
        tab.View.CoreWebView2.PostWebMessageAsJson(json);
    }

    private async Task PollGoogleSyncForTabAsync(BrowserTab tab)
    {
        if (await TrySyncGoogleAccountFromTabAsync(tab, false)) return;
        await Task.Delay(1200);
        if (await TrySyncGoogleAccountFromTabAsync(tab, false)) return;
        await Task.Delay(1800);
        await TrySyncGoogleAccountFromTabAsync(tab, false);
    }

    private async Task AutoDetectGoogleProfileOnStartupAsync()
    {
        try
        {
            var profile = ActiveProfile;
            if (profile.IsGoogleSignedIn) return;

            var env = await GetEnvironmentAsync(profile.Id);
            var probe = new WebView2
            {
                Width = 1,
                Height = 1,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-100, -100, 0, 0),
                IsHitTestVisible = false
            };
            WebViewHost.Children.Add(probe);
            await probe.EnsureCoreWebView2Async(env);

            var tcs = new TaskCompletionSource<bool>();
            probe.CoreWebView2.NavigationCompleted += (_, _) => tcs.TrySetResult(true);
            probe.CoreWebView2.Navigate("https://www.google.com");

            await Task.WhenAny(tcs.Task, Task.Delay(6000));
            await Task.Delay(800);

            var tempTab = new BrowserTab { ProfileId = profile.Id, Url = probe.CoreWebView2.Source ?? "https://www.google.com", View = probe, IsReady = true };
            await TrySyncGoogleAccountFromTabAsync(tempTab, false);

            WebViewHost.Children.Remove(probe);
            probe.Dispose();
        }
        catch
        {
            // Non-blocking background check
        }
    }

    private async Task<bool> TrySyncGoogleAccountFromTabAsync(BrowserTab tab, bool notifyIfFound)
    {
        if (tab.View?.CoreWebView2 == null) return false;
        if (!Uri.TryCreate(tab.Url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        if (!(host.Contains(".google.") || host == "google.com" || host == "google.cz" || host.EndsWith("youtube.com")))
            return false;

        try
        {
            const string script = @"(function(){
                try {
                    const selectors = [
                        'a[aria-label*=""Účet Google""]',
                        'a[aria-label*=""Google Account""]',
                        'button[aria-label*=""Účet Google""]',
                        'button[aria-label*=""Google Account""]',
                        'a[href*=""SignOutOptions""]',
                        'a[href*=""myaccount.google.com""][aria-label]'
                    ];
                    let el = null;
                    for (const s of selectors) {
                        const found = document.querySelector(s);
                        if (found) { el = found; break; }
                    }
                    let name = '', email = '', avatar = '';
                    if (el) {
                        const lbl = (el.getAttribute('aria-label') || '').replace(/\s+/g, ' ').trim();
                        const emailMatch = lbl.match(/[\w.+-]+@[\w-]+\.[\w.-]+/);
                        if (emailMatch) email = emailMatch[0];
                        const clean = lbl
                            .replace(/^(Účet Google|Google Account)\s*:\s*/i, '')
                            .replace(/\(.*?@.*?\)/g, '')
                            .replace(/,\s*$/, '')
                            .trim();
                        if (clean && !clean.includes('@')) name = clean;
                        const img = el.querySelector('img');
                        if (img && img.src) avatar = img.src;
                    }
                    if (!avatar) {
                        const av = document.querySelector('img[src*=""googleusercontent.com/a/""], img[src*=""googleusercontent.com/a-""], img[src*=""googleusercontent.com/ogw/""]');
                        if (av && av.src) avatar = av.src;
                    }
                    if (!email && location.hostname === 'myaccount.google.com') {
                        const bodyText = document.body ? document.body.innerText : '';
                        const m = bodyText.match(/[\w.+-]+@[\w-]+\.[\w.-]+/);
                        if (m) email = m[0];
                        const h1 = document.querySelector('h1');
                        if (h1 && h1.innerText) {
                            const t = h1.innerText.replace(/^(Vítejte|Welcome),?\s*/i, '').trim();
                            if (t && t.length < 48) name = t;
                        }
                    }
                    if (name || email || avatar) {
                        return JSON.stringify({ name, email, avatar });
                    }
                    return '';
                } catch { return ''; }
            })();";

            var rawResult = await tab.View.CoreWebView2.ExecuteScriptAsync(script);
            if (string.IsNullOrWhiteSpace(rawResult) || rawResult == "null" || rawResult == "\"\"")
                return false;

            var innerJson = JsonSerializer.Deserialize<string>(rawResult);
            if (string.IsNullOrWhiteSpace(innerJson)) return false;

            using var doc = JsonDocument.Parse(innerJson);
            var gName = doc.RootElement.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
            var gEmail = doc.RootElement.TryGetProperty("email", out var eEl) ? eEl.GetString() : null;
            var gAvatar = doc.RootElement.TryGetProperty("avatar", out var aEl) ? aEl.GetString() : null;

            var profile = _store.Profiles.FirstOrDefault(p => p.Id == tab.ProfileId);
            if (profile == null) return false;

            bool changed = false;
            if (!string.IsNullOrWhiteSpace(gName) && gName != profile.GoogleName)
            {
                profile.GoogleName = gName.Trim();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(gEmail) && gEmail != profile.GoogleEmail)
            {
                profile.GoogleEmail = gEmail.Trim();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(gAvatar) && gAvatar != profile.GoogleAvatarUrl)
            {
                profile.GoogleAvatarUrl = gAvatar.Trim();
                changed = true;
            }

            if (changed)
            {
                StorageService.Save(_store);
                RenderProfileUI();
                PushNewTabStateToAll();
                if (notifyIfFound || !string.IsNullOrWhiteSpace(gEmail))
                {
                    ShowToast($"Google profil synchronizován: {profile.DisplayName}");
                }
            }
            else if (notifyIfFound)
            {
                ShowToast($"Profil je aktuální: {profile.DisplayName}");
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void PushNewTabStateToAll()
    {
        foreach (var t in _tabs.Where(x => x.Url == NewTabUrl && x.IsReady))
        {
            PushNewTabState(t);
        }
    }

    // =========================================================================
    //  TABS MANAGEMENT
    // =========================================================================
    private async Task<BrowserTab> CreateTabAsync(string rawInput = NewTabUrl, bool activate = true)
    {
        var url = ParseInputToUrl(rawInput);
        var tab = new BrowserTab
        {
            ProfileId = _store.ActiveProfileId,
            Url = url,
            Title = url == NewTabUrl ? "Nový panel" : GetHost(url)
        };
        _tabs.Add(tab);

        if (activate)
        {
            _activeTabId = tab.Id;
        }

        RenderTabs();
        await EnsureWebViewAsync(tab);
        NavigateTabCore(tab, url);

        if (activate)
        {
            ActivateTab(tab.Id);
        }
        return tab;
    }

    private void NavigateTabCore(BrowserTab tab, string url)
    {
        if (tab.View?.CoreWebView2 == null) return;
        tab.Url = url;
        if (url == NewTabUrl)
        {
            tab.Title = "Nový panel";
            tab.View.CoreWebView2.Navigate(VirtualNewTabUri);
        }
        else
        {
            tab.Title = GetHost(url);
            tab.View.CoreWebView2.Navigate(url);
        }
    }

    private void ActivateTab(string tabId)
    {
        var tab = _tabs.FirstOrDefault(t => t.Id == tabId);
        if (tab == null) return;
        _activeTabId = tab.Id;

        foreach (var t in _tabs)
        {
            if (t.View != null)
            {
                t.View.Visibility = t.Id == tab.Id ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        LoadProgressBar.Visibility = tab.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        UpdateToolbarForTab(tab);
        RenderTabs();
    }

    private async void NavigateActiveTab(string rawInput)
    {
        var tab = ActiveTab;
        if (tab == null)
        {
            await CreateTabAsync(rawInput, true);
            return;
        }
        var url = ParseInputToUrl(rawInput);
        await EnsureWebViewAsync(tab);
        NavigateTabCore(tab, url);
        ActivateTab(tab.Id);
    }

    private async void CloseTab(string tabId, bool silent = false)
    {
        var idx = _tabs.FindIndex(t => t.Id == tabId);
        if (idx < 0) return;
        var tab = _tabs[idx];

        if (!string.IsNullOrEmpty(tab.Url) && tab.Url != NewTabUrl)
            _closedTabUrls.Push(tab.Url);

        if (tab.View != null)
        {
            WebViewHost.Children.Remove(tab.View);
            tab.View.Dispose();
        }
        _tabs.RemoveAt(idx);

        if (silent) return;

        var profileTabs = _tabs.Where(t => t.ProfileId == _store.ActiveProfileId).ToList();
        if (profileTabs.Count == 0)
        {
            await CreateTabAsync(NewTabUrl, true);
        }
        else if (_activeTabId == tabId)
        {
            var next = profileTabs[Math.Clamp(idx, 0, profileTabs.Count - 1)];
            ActivateTab(next.Id);
        }
        else
        {
            RenderTabs();
        }
    }

    private void RenderTabs()
    {
        TabsPanel.Children.Clear();
        var visible = _tabs.Where(t => t.ProfileId == _store.ActiveProfileId).ToList();
        var accentBrush = (Brush)Resources["AccentGradient"];

        foreach (var tab in visible)
        {
            var isAct = tab.Id == _activeTabId;
            var outer = new Border
            {
                Width = Math.Clamp(1150.0 / Math.Max(visible.Count, 1), 120, 215),
                Height = 33,
                Margin = new Thickness(0, 0, 4, 0),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Background = isAct
                    ? new SolidColorBrush(Color.FromRgb(10, 14, 24))
                    : new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)),
                BorderBrush = isAct
                    ? (Brush)Resources["BorderSubtle"]
                    : Brushes.Transparent,
                BorderThickness = new Thickness(1, 1, 1, 0),
                Cursor = Cursors.Hand,
                ToolTip = tab.Title
            };

            var grid = new Grid();
            if (isAct)
            {
                grid.Children.Add(new Border
                {
                    Height = 2,
                    Margin = new Thickness(12, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(0, 0, 2, 2),
                    Background = accentBrush
                });
            }

            var content = new DockPanel { Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

            // Close button
            var closeBtn = new Button
            {
                Width = 18,
                Height = 18,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Color.FromRgb(120, 134, 168)),
                Content = "✕",
                FontSize = 10,
                Cursor = Cursors.Hand,
                ToolTip = "Zavřít panel (Ctrl+W)"
            };
            DockPanel.SetDock(closeBtn, Dock.Right);
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                CloseTab(tab.Id);
            };
            content.Children.Add(closeBtn);

            // Indicator dot
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Margin = new Thickness(0, 0, 8, 0),
                Fill = tab.IsLoading
                    ? (Brush)Resources["AccentBrush"]
                    : new SolidColorBrush(Color.FromRgb(isAct ? (byte)0 : (byte)95, isAct ? (byte)229 : (byte)112, isAct ? (byte)255 : (byte)148)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dot, Dock.Left);
            content.Children.Add(dot);

            // Title
            var titleBlock = new TextBlock
            {
                Text = tab.Title,
                FontSize = 12,
                Foreground = new SolidColorBrush(isAct ? Color.FromRgb(238, 242, 255) : Color.FromRgb(154, 167, 199)),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            content.Children.Add(titleBlock);
            grid.Children.Add(content);
            outer.Child = grid;

            outer.Tag = tab;
            outer.ContextMenu = BuildTabContextMenu(tab);

            outer.PreviewMouseLeftButtonDown += (_, ev) =>
            {
                if (IsVisualDescendantOf(ev.OriginalSource as DependencyObject, closeBtn))
                    return;

                ActivateTab(tab.Id);
                _draggedTab = tab;
                _draggedTabBorder = outer;
                _tabDragStartScreen = outer.PointToScreen(ev.GetPosition(outer));
                _isTabDragging = false;
                _isTearOffActive = false;
                _dockTargetWindow = null;
                outer.CaptureMouse();
                ev.Handled = true;
            };

            outer.PreviewMouseMove += (_, ev) =>
            {
                if (_draggedTab != tab || _draggedTabBorder != outer) return;
                if (ev.LeftButton != MouseButtonState.Pressed)
                {
                    EndTabDrag(outer, cancelOnly: true);
                    return;
                }

                var screenPt = outer.PointToScreen(ev.GetPosition(outer));
                var dx = screenPt.X - _tabDragStartScreen.X;
                var dy = screenPt.Y - _tabDragStartScreen.Y;

                if (!_isTabDragging)
                {
                    if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6) return;
                    _isTabDragging = true;
                    outer.Opacity = 0.88;
                    outer.BorderBrush = (Brush)Resources["AccentBrush"];
                }

                var relTitle = PointFromScreen(screenPt);
                var profileTabCount = _tabs.Count(t => t.ProfileId == _store.ActiveProfileId);
                var verticalDist = relTitle.Y;
                var outsideVertically = verticalDist > TitleBar.ActualHeight + 28 || verticalDist < -28;

                if (outsideVertically && profileTabCount > 1)
                {
                    _isTearOffActive = true;
                    _dockTargetWindow = FindDockTargetWindow(screenPt);

                    var dipPt = ScreenToDip(screenPt);
                    TabDragGhostPopup.HorizontalOffset = dipPt.X + 14;
                    TabDragGhostPopup.VerticalOffset = dipPt.Y + 12;
                    if (_dockTargetWindow != null)
                    {
                        TabDragGhostBadge.Text = "↙";
                        TabDragGhostText.Text = $"Připojit do okna: {tab.Title}";
                    }
                    else
                    {
                        TabDragGhostBadge.Text = "↗";
                        TabDragGhostText.Text = $"Nové okno: {tab.Title}";
                    }
                    TabDragGhostPopup.IsOpen = true;
                }
                else
                {
                    _isTearOffActive = false;
                    _dockTargetWindow = null;
                    TabDragGhostPopup.IsOpen = false;
                    ReorderDraggedTab(tab, outer, ev.GetPosition(TabsPanel).X);
                }
            };

            outer.PreviewMouseLeftButtonUp += (_, ev) =>
            {
                if (_draggedTab != tab || _draggedTabBorder != outer) return;
                var screenPt = outer.PointToScreen(ev.GetPosition(outer));
                var shouldTearOff = _isTearOffActive;
                var dockTarget = _dockTargetWindow;
                EndTabDrag(outer, cancelOnly: false);

                if (shouldTearOff)
                {
                    if (dockTarget != null)
                    {
                        DockTabToWindow(tab, dockTarget);
                    }
                    else
                    {
                        TearOffTabToNewWindow(tab, screenPt);
                    }
                }
                else
                {
                    RenderTabs();
                }
            };

            outer.LostMouseCapture += (_, _) =>
            {
                if (_draggedTab == tab && _draggedTabBorder == outer)
                {
                    EndTabDrag(outer, cancelOnly: true);
                }
            };

            outer.MouseDown += (_, ev) =>
            {
                if (ev.ChangedButton == MouseButton.Middle)
                    CloseTab(tab.Id);
            };

            TabsPanel.Children.Add(outer);
        }
    }

    private ContextMenu BuildTabContextMenu(BrowserTab tab)
    {
        var menu = new ContextMenu();

        var miNew = new MenuItem { Header = "Nový panel" };
        miNew.Click += async (_, _) => await CreateTabAsync(NewTabUrl, true);

        var miDup = new MenuItem { Header = "Duplikovat panel" };
        miDup.Click += async (_, _) => await CreateTabAsync(tab.Url, true);

        var miMove = new MenuItem
        {
            Header = "Přesunout do nového okna",
            IsEnabled = _tabs.Count(t => t.ProfileId == tab.ProfileId) > 1
        };
        miMove.Click += (_, _) =>
        {
            TearOffTabToNewWindow(tab, PointToScreen(new Point(220, 56)));
        };

        var miClose = new MenuItem { Header = "Zavřít panel" };
        miClose.Click += (_, _) => CloseTab(tab.Id);

        var miCloseOthers = new MenuItem
        {
            Header = "Zavřít ostatní panely",
            IsEnabled = _tabs.Count(t => t.ProfileId == tab.ProfileId) > 1
        };
        miCloseOthers.Click += (_, _) =>
        {
            foreach (var other in _tabs.Where(t => t.ProfileId == tab.ProfileId && t.Id != tab.Id).ToList())
                CloseTab(other.Id, true);
            ActivateTab(tab.Id);
        };

        menu.Items.Add(miNew);
        menu.Items.Add(miDup);
        menu.Items.Add(miMove);
        menu.Items.Add(new Separator());
        menu.Items.Add(miClose);
        menu.Items.Add(miCloseOthers);
        return menu;
    }

    private static bool IsVisualDescendantOf(DependencyObject? child, DependencyObject target)
    {
        while (child != null)
        {
            if (ReferenceEquals(child, target)) return true;
            child = VisualTreeHelper.GetParent(child);
        }
        return false;
    }

    private Point ScreenToDip(Point screenPt)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            return source.CompositionTarget.TransformFromDevice.Transform(screenPt);
        }
        return screenPt;
    }

    private MainWindow? FindDockTargetWindow(Point screenPt)
    {
        var dip = ScreenToDip(screenPt);
        foreach (var win in OpenWindows.ToList())
        {
            if (win == this || !win.IsVisible) continue;
            var left = win.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Left : win.Left;
            var top = win.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Top : win.Top;
            var width = win.ActualWidth;
            if (dip.X >= left && dip.X <= left + width && dip.Y >= top && dip.Y <= top + 72)
            {
                return win;
            }
        }
        return null;
    }

    private void ReorderDraggedTab(BrowserTab dragged, Border draggedEl, double mouseXInPanel)
    {
        var currentIndex = TabsPanel.Children.IndexOf(draggedEl);
        if (currentIndex < 0 || TabsPanel.Children.Count < 2) return;

        int targetIndex = currentIndex;
        double accX = 0;
        for (int i = 0; i < TabsPanel.Children.Count; i++)
        {
            if (TabsPanel.Children[i] is not FrameworkElement fe) continue;
            var w = fe.ActualWidth + fe.Margin.Left + fe.Margin.Right;
            if (mouseXInPanel >= accX && mouseXInPanel <= accX + w)
            {
                targetIndex = i;
                break;
            }
            accX += w;
        }
        if (mouseXInPanel > accX)
            targetIndex = TabsPanel.Children.Count - 1;

        if (targetIndex == currentIndex) return;

        // Reorder visual elements in-place so mouse capture stays alive
        TabsPanel.Children.RemoveAt(currentIndex);
        TabsPanel.Children.Insert(targetIndex, draggedEl);

        // Mirror exact order inside _tabs for active profile
        var visible = _tabs.Where(t => t.ProfileId == _store.ActiveProfileId).ToList();
        var oldTabIdx = visible.IndexOf(dragged);
        if (oldTabIdx < 0) return;
        visible.RemoveAt(oldTabIdx);
        visible.Insert(Math.Clamp(targetIndex, 0, visible.Count), dragged);

        var otherTabs = _tabs.Where(t => t.ProfileId != _store.ActiveProfileId).ToList();
        _tabs.Clear();
        _tabs.AddRange(otherTabs);
        _tabs.AddRange(visible);
    }

    private void EndTabDrag(Border outer, bool cancelOnly)
    {
        TabDragGhostPopup.IsOpen = false;
        outer.Opacity = 1.0;
        if (outer.IsMouseCaptured)
            outer.ReleaseMouseCapture();
        _draggedTab = null;
        _draggedTabBorder = null;
        _isTabDragging = false;
        _isTearOffActive = false;
        _dockTargetWindow = null;
        if (cancelOnly) RenderTabs();
    }

    private void TearOffTabToNewWindow(BrowserTab tab, Point screenPt)
    {
        if (_tabs.Count(t => t.ProfileId == tab.ProfileId) <= 1)
        {
            ShowToast("Pro oddělení do nového okna otevři alespoň dva panely");
            return;
        }

        var dip = ScreenToDip(screenPt);
        var win = new MainWindow(tab.ProfileId, tab.Url, tab.Title)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Math.Max(0, dip.X - 190),
            Top = Math.Max(0, dip.Y - 22),
            Width = Math.Min(Math.Max(Width, 960), SystemParameters.WorkArea.Width),
            Height = Math.Min(Math.Max(Height, 620), SystemParameters.WorkArea.Height)
        };
        win.Show();
        win.Activate();

        CloseTab(tab.Id, silent: false);
    }

    private async void DockTabToWindow(BrowserTab tab, MainWindow targetWindow)
    {
        if (_tabs.Count(t => t.ProfileId == tab.ProfileId) <= 1)
        {
            await targetWindow.AcceptDroppedTabAsync(tab.ProfileId, tab.Url, tab.Title);
            targetWindow.Activate();
            Close();
            return;
        }
        await targetWindow.AcceptDroppedTabAsync(tab.ProfileId, tab.Url, tab.Title);
        targetWindow.Activate();
        CloseTab(tab.Id, silent: false);
    }

    public async Task AcceptDroppedTabAsync(string profileId, string url, string title)
    {
        if (_store.ActiveProfileId != profileId && _store.Profiles.Any(p => p.Id == profileId))
        {
            _store.ActiveProfileId = profileId;
            RenderProfileUI();
        }
        var newTab = await CreateTabAsync(url, true);
        if (!string.IsNullOrWhiteSpace(title) && url != NewTabUrl)
        {
            newTab.Title = title;
            RenderTabs();
        }
    }

    private async Task DownloadMediaUrlAsync(Uri uri)
    {
        var downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(downloadsDir);

        string fileName = "video.mp4";
        try
        {
            var rawName = Uri.UnescapeDataString(Path.GetFileName(uri.LocalPath));
            if (!string.IsNullOrWhiteSpace(rawName))
            {
                fileName = string.Concat(rawName.Split(Path.GetInvalidFileNameChars()));
            }
        }
        catch { }

        if (!Path.HasExtension(fileName)) fileName += ".mp4";

        var savePath = Path.Combine(downloadsDir, fileName);
        int copyIdx = 1;
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        while (File.Exists(savePath))
        {
            savePath = Path.Combine(downloadsDir, $"{baseName} ({copyIdx++}){ext}");
        }

        var item = new DownloadItem
        {
            FileName = Path.GetFileName(savePath),
            FilePath = savePath,
            Url = uri.ToString(),
            State = "progressing"
        };

        var cts = new CancellationTokenSource();
        item.OperationRef = cts;
        _downloads.Insert(0, item);
        UpdateDownloadsBadge();
        if (_drawerMode == "downloads") RenderDrawer();
        ShowToast($"Stahuji: {item.FileName}");

        try
        {
            using var resp = await DownloadHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            resp.EnsureSuccessStatusCode();
            if (resp.Content.Headers.ContentLength.HasValue)
                item.TotalBytes = (ulong)Math.Max(0L, resp.Content.Headers.ContentLength.Value);

            await using var srcStream = await resp.Content.ReadAsStreamAsync(cts.Token);
            await using var dstStream = File.Create(savePath);
            var buf = new byte[65536];
            int read;
            long lastUi = 0;
            while ((read = await srcStream.ReadAsync(buf, cts.Token)) > 0)
            {
                await dstStream.WriteAsync(buf.AsMemory(0, read), cts.Token);
                item.ReceivedBytes += (ulong)read;
                var now = Environment.TickCount64;
                if (now - lastUi > 180)
                {
                    lastUi = now;
                    if (_drawerMode == "downloads") RenderDrawer();
                }
            }

            item.State = "completed";
            item.TotalBytes = item.TotalBytes > 0 ? item.TotalBytes : item.ReceivedBytes;
            item.OperationRef = null;
            ShowToast($"Staženo: {item.FileName}");
        }
        catch
        {
            item.State = "interrupted";
            item.OperationRef = null;
            try { if (File.Exists(savePath)) File.Delete(savePath); } catch { }
            ShowToast("Stahování bylo přerušeno");
        }
        finally
        {
            cts.Dispose();
            UpdateDownloadsBadge();
            if (_drawerMode == "downloads") RenderDrawer();
        }
    }

    private void UpdateToolbarForTab(BrowserTab tab)
    {
        var isNewTab = tab.Url == NewTabUrl;

        if (!OmniboxInput.IsFocused)
        {
            _suppressOmniboxChange = true;
            OmniboxInput.Text = isNewTab ? "" : tab.Url;
            _suppressOmniboxChange = false;
        }
        OmniboxPlaceholder.Visibility = string.IsNullOrEmpty(OmniboxInput.Text) ? Visibility.Visible : Visibility.Collapsed;

        // Security / search icon
        if (tab.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !isNewTab)
        {
            OmniboxIcon.Data = Geometry.Parse("M3,6 L3,4 A3,3 0 1 1 9,4 L9,6 M2,6 L10,6 L10,12 L2,12 Z");
            OmniboxIcon.Stroke = new SolidColorBrush(Color.FromRgb(0, 245, 160));
            OmniboxIcon.ToolTip = "Zabezpečené připojení (HTTPS)";
        }
        else
        {
            OmniboxIcon.Data = Geometry.Parse("M6,1 A5,5 0 1 0 6,11 A5,5 0 1 0 6,1 Z M9.8,9.8 L13.5,13.5");
            OmniboxIcon.Stroke = new SolidColorBrush(Color.FromRgb(101, 114, 147));
            OmniboxIcon.ToolTip = "Vyhledávání Google";
        }

        BtnBack.IsEnabled = tab.CanGoBack;
        BtnForward.IsEnabled = tab.CanGoForward;

        ReloadIcon.Data = tab.IsLoading
            ? Geometry.Parse("M3,3 L11,11 M11,3 L3,11")
            : Geometry.Parse("M13,8 A5,5 0 1 1 11.4,4.2 M11.8,1.5 L11.8,4.6 L8.7,4.6");
        BtnReload.ToolTip = tab.IsLoading ? "Zastavit načítání" : "Obnovit (Ctrl+R)";

        var starred = !isNewTab && _store.Bookmarks.Any(b => b.Url.Equals(tab.Url, StringComparison.OrdinalIgnoreCase));
        StarPath.Fill = starred ? new SolidColorBrush(Color.FromRgb(251, 191, 36)) : Brushes.Transparent;
        StarPath.Stroke = starred
            ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
            : new SolidColorBrush(Color.FromRgb(154, 167, 199));

        var pct = (int)Math.Round(tab.ZoomFactor * 100);
        MenuZoomLabel.Text = $"{pct} %";
        if (pct != 100)
        {
            BtnZoomBadge.Content = $"{pct}%";
            BtnZoomBadge.Visibility = Visibility.Visible;
        }
        else
        {
            BtnZoomBadge.Visibility = Visibility.Collapsed;
        }
    }

    // =========================================================================
    //  UI RENDERING: ACCENT, BOOKMARKS, GOOGLE 3x3, PROFILES, DRAWER
    // =========================================================================
    private void ApplyAccent(string accent)
    {
        var (c1, c2) = accent switch
        {
            "violet" => ("#B366FF", "#FF4FD8"),
            "emerald" => ("#00F5A0", "#00D9F5"),
            "amber" => ("#FFB020", "#FF5577"),
            _ => ("#00E5FF", "#7C5CFF")
        };
        accent = accent is "violet" or "emerald" or "amber" ? accent : "cyan";
        _store.Settings.Accent = accent;

        var col1 = (Color)ColorConverter.ConvertFromString(c1);
        var col2 = (Color)ColorConverter.ConvertFromString(c2);
        Resources["AccentBrush"] = new SolidColorBrush(col1);
        Resources["Accent2Brush"] = new SolidColorBrush(col2);
        Resources["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(36, col1.R, col1.G, col1.B));
        Resources["AccentGradient"] = new LinearGradientBrush(col1, col2, new Point(0, 0), new Point(1, 1));

        foreach (var child in AccentDotsPanel.Children.OfType<Button>())
        {
            child.Opacity = (child.Tag?.ToString() == accent) ? 1.0 : 0.52;
        }

        RenderTabs();
        RenderProfileUI();
        PushNewTabStateToAll();
    }

    private void RenderBookmarksBar()
    {
        BookmarksRow.Height = _store.Settings.ShowBookmarksBar ? new GridLength(32) : new GridLength(0);
        BookmarksBar.Visibility = _store.Settings.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        MenuBookmarksLabel.Text = _store.Settings.ShowBookmarksBar ? "Skrýt lištu záložek" : "Zobrazit lištu záložek";

        BookmarksPanel.Children.Clear();
        foreach (var bm in _store.Bookmarks)
        {
            var btn = new Button
            {
                Style = (Style)Resources["MenuRowBtn"],
                Padding = new Thickness(8, 3, 9, 3),
                Margin = new Thickness(0, 0, 3, 0),
                ToolTip = $"{bm.Title} — {bm.Url}"
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(0, 0, 6, 0),
                Fill = new SolidColorBrush(ParseColorSafe(bm.Color, "#00E5FF")),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = bm.Title,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(166, 179, 212))
            });
            btn.Content = sp;
            btn.Click += (_, _) => NavigateActiveTab(bm.Url);
            BookmarksPanel.Children.Add(btn);
        }
    }

    private void RenderGoogleApps(string filter)
    {
        var q = filter.Trim().ToLowerInvariant();
        AppsFilterHint.Visibility = string.IsNullOrEmpty(AppsFilterInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        GoogleAppsGrid.Children.Clear();

        foreach (var app in GoogleAppsCatalog.All.Where(a => string.IsNullOrEmpty(q) || a.Name.ToLowerInvariant().Contains(q)))
        {
            var appColor = ParseColorSafe(app.Color, "#4285F4");
            var btn = new Button
            {
                Style = (Style)Resources["MenuRowBtn"],
                Margin = new Thickness(3),
                Padding = new Thickness(6, 11, 6, 9),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                ToolTip = app.Name
            };

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var iconBox = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6)
            };
            iconBox.Child = BuildGoogleAppIcon(app.Id, app.Color, app.ShortIcon);
            stack.Children.Add(iconBox);
            stack.Children.Add(new TextBlock
            {
                Text = app.Name,
                FontSize = 11.2,
                Foreground = new SolidColorBrush(Color.FromRgb(185, 198, 228)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            btn.Content = stack;
            btn.Click += (_, _) =>
            {
                GoogleAppsPopup.IsOpen = false;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                    _ = CreateTabAsync(app.Url, true);
                else
                    NavigateActiveTab(app.Url);
            };
            GoogleAppsGrid.Children.Add(btn);
        }
    }

    private static UIElement BuildGoogleAppIcon(string id, string fallbackHex, string fallbackText)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        void AddPath(string data, string fillHex, string? strokeHex = null, double strokeThickness = 0)
        {
            var p = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = string.IsNullOrEmpty(fillHex) ? Brushes.Transparent : new SolidColorBrush(ParseColorSafe(fillHex, fallbackHex))
            };
            if (!string.IsNullOrEmpty(strokeHex) && strokeThickness > 0)
            {
                p.Stroke = new SolidColorBrush(ParseColorSafe(strokeHex, fallbackHex));
                p.StrokeThickness = strokeThickness;
                p.StrokeStartLineCap = PenLineCap.Round;
                p.StrokeEndLineCap = PenLineCap.Round;
                p.StrokeLineJoin = PenLineJoin.Round;
            }
            canvas.Children.Add(p);
        }

        switch (id)
        {
            case "search":
                AddPath("M21.8,12.2 C21.8,11.5 21.7,10.8 21.6,10.2 L12,10.2 L12,14.1 L17.5,14.1 C17.3,15.3 16.5,16.4 15.5,17.1 L15.5,19.6 L18.7,19.6 C20.6,17.9 21.8,15.3 21.8,12.2 Z", "#4285F4");
                AddPath("M12,22 C14.8,22 17.1,21.1 18.8,19.6 L15.6,17.1 C14.7,17.7 13.5,18.1 12,18.1 C9.2,18.1 6.9,16.2 6.1,13.7 L2.8,13.7 L2.8,16.3 C4.5,19.7 8,22 12,22 Z", "#34A853");
                AddPath("M6.1,13.7 C5.9,13.1 5.8,12.5 5.8,12 C5.8,11.5 5.9,10.8 6.1,10.3 L6.1,7.7 L2.8,7.7 C2.3,8.9 2,10.4 2,12 C2,13.6 2.3,15.1 2.8,16.3 L6.1,13.7 Z", "#FBBC05");
                AddPath("M12,5.9 C13.5,5.9 14.9,6.4 16,7.5 L19,4.5 C17.1,2.9 14.8,2 12,2 C8,2 4.5,4.3 2.8,7.7 L6.1,10.3 C6.9,7.8 9.2,5.9 12,5.9 Z", "#EA4335");
                break;

            case "gmail":
                AddPath("M3,7 L3,17.5 C3,18.3 3.7,19 4.5,19 L7,19 L7,11.2 L12,14.8 L17,11.2 L17,19 L19.5,19 C20.3,19 21,18.3 21,17.5 L21,7 L19.5,7 L12,12.4 L4.5,7 Z", "#EA4335");
                AddPath("M3,7 C3,5.9 3.9,5 5,5 L7,5 L7,11.2 L3,8.2 Z", "#C5221F");
                AddPath("M21,7 C21,5.9 20.1,5 19,5 L17,5 L17,11.2 L21,8.2 Z", "#FBBC05");
                AddPath("M3,8.2 L7,11.2 L7,19 L4.5,19 C3.7,19 3,18.3 3,17.5 Z", "#4285F4");
                AddPath("M21,8.2 L17,11.2 L17,19 L19.5,19 C20.3,19 21,18.3 21,17.5 Z", "#34A853");
                break;

            case "youtube":
                var ytRect = new Rectangle { Width = 21, Height = 15, RadiusX = 4.2, RadiusY = 4.2, Fill = new SolidColorBrush(ParseColorSafe("#FF0033", "#FF0033")) };
                Canvas.SetLeft(ytRect, 1.5); Canvas.SetTop(ytRect, 4.5);
                canvas.Children.Add(ytRect);
                AddPath("M9.8,8.8 L15.6,12 L9.8,15.2 Z", "#FFFFFF");
                break;

            case "drive":
                AddPath("M8.6,3.5 L15.4,3.5 L21.4,14 L14.6,14 Z", "#FBBC05");
                AddPath("M7.3,14.5 L3.8,20.5 L18.2,20.5 L21.7,14.5 Z", "#4285F4");
                AddPath("M8.6,3.5 L2.3,14.5 L5.8,20.5 L12.1,9.5 Z", "#34A853");
                break;

            case "maps":
                AddPath("M12,2.2 C8.1,2.2 5,5.3 5,9.2 C5,14.2 12,21.8 12,21.8 C12,21.8 19,14.2 19,9.2 C19,5.3 15.9,2.2 12,2.2 Z", "#34A853");
                AddPath("M12,2.2 C9.6,2.2 7.5,3.4 6.2,5.3 L12,11 L17.8,5.3 C16.5,3.4 14.4,2.2 12,2.2 Z", "#EA4335");
                AddPath("M5,9.2 C5,10.6 5.5,12.1 6.3,13.6 L12,11 L6.2,5.3 C5.4,6.4 5,7.8 5,9.2 Z", "#FBBC05");
                AddPath("M12,11 L17.8,5.3 C18.6,6.4 19,7.8 19,9.2 C19,10.6 18.5,12.1 17.7,13.6 Z", "#4285F4");
                var mapHole = new Ellipse { Width = 6.2, Height = 6.2, Fill = Brushes.White };
                Canvas.SetLeft(mapHole, 8.9); Canvas.SetTop(mapHole, 6.2);
                canvas.Children.Add(mapHole);
                break;

            case "gemini":
                var gmBrush = new LinearGradientBrush(
                    ParseColorSafe("#4E8BFF", "#4E8BFF"),
                    ParseColorSafe("#B16CFF", "#B16CFF"),
                    new Point(0, 0), new Point(1, 1));
                canvas.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M12,1.8 C12.7,7.2 16.8,11.3 22.2,12 C16.8,12.7 12.7,16.8 12,22.2 C11.3,16.8 7.2,12.7 1.8,12 C7.2,11.3 11.3,7.2 12,1.8 Z"),
                    Fill = gmBrush
                });
                break;

            case "calendar":
                var calOuter = new Rectangle { Width = 18, Height = 18, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(ParseColorSafe("#4285F4", "#4285F4")) };
                Canvas.SetLeft(calOuter, 3); Canvas.SetTop(calOuter, 3);
                canvas.Children.Add(calOuter);
                var calInner = new Rectangle { Width = 12, Height = 11.5, RadiusX = 1.2, RadiusY = 1.2, Fill = Brushes.White };
                Canvas.SetLeft(calInner, 6); Canvas.SetTop(calInner, 7.2);
                canvas.Children.Add(calInner);
                AddPath("M18,16.7 L18,18.7 L15,18.7 Z", "#34A853");
                var calTxt = new TextBlock { Text = "31", FontSize = 8.4, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(ParseColorSafe("#1967D2", "#1967D2")) };
                Canvas.SetLeft(calTxt, 7.6); Canvas.SetTop(calTxt, 7.3);
                canvas.Children.Add(calTxt);
                break;

            case "photos":
                AddPath("M12,12 L5.6,12 C3.6,12 2,10.4 2,8.4 C2,6.4 3.6,4.8 5.6,4.8 C9.2,4.8 12,7.8 12,12 Z", "#EA4335");
                AddPath("M12,12 L12,5.6 C12,3.6 13.6,2 15.6,2 C17.6,2 19.2,3.6 19.2,5.6 C19.2,9.2 16.2,12 12,12 Z", "#FBBC05");
                AddPath("M12,12 L18.4,12 C20.4,12 22,13.6 22,15.6 C22,17.6 20.4,19.2 18.4,19.2 C14.8,19.2 12,16.2 12,12 Z", "#34A853");
                AddPath("M12,12 L12,18.4 C12,20.4 10.4,22 8.4,22 C6.4,22 4.8,20.4 4.8,18.4 C4.8,14.8 7.8,12 12,12 Z", "#4285F4");
                break;

            case "translate":
                var tr1 = new Rectangle { Width = 12.5, Height = 12.5, RadiusX = 2.6, RadiusY = 2.6, Fill = new SolidColorBrush(ParseColorSafe("#4285F4", "#4285F4")) };
                Canvas.SetLeft(tr1, 2.5); Canvas.SetTop(tr1, 3);
                canvas.Children.Add(tr1);
                var tr2 = new Rectangle { Width = 12.5, Height = 12.5, RadiusX = 2.6, RadiusY = 2.6, Fill = new SolidColorBrush(ParseColorSafe("#E2E8F0", "#E2E8F0")) };
                Canvas.SetLeft(tr2, 9); Canvas.SetTop(tr2, 8.5);
                canvas.Children.Add(tr2);
                var tA = new TextBlock { Text = "A", FontSize = 8.4, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
                Canvas.SetLeft(tA, 5.7); Canvas.SetTop(tA, 3.6);
                canvas.Children.Add(tA);
                var tC = new TextBlock { Text = "文", FontSize = 8.2, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(ParseColorSafe("#1E293B", "#1E293B")) };
                Canvas.SetLeft(tC, 11.4); Canvas.SetTop(tC, 9.2);
                canvas.Children.Add(tC);
                break;

            case "docs":
                AddPath("M6.5,2.5 L14.5,2.5 L19,7 L19,19.8 C19,20.7 18.3,21.5 17.3,21.5 L6.5,21.5 C5.6,21.5 4.8,20.7 4.8,19.8 L4.8,4.2 C4.8,3.3 5.6,2.5 6.5,2.5 Z", "#4285F4");
                AddPath("M14.5,2.5 L14.5,7 L19,7 Z", "#A8C7FA");
                AddPath("M8,11.2 L16,11.2 M8,14.2 L16,14.2 M8,17.2 L13.2,17.2", "", "#FFFFFF", 1.7);
                break;

            case "sheets":
                AddPath("M6.5,2.5 L14.5,2.5 L19,7 L19,19.8 C19,20.7 18.3,21.5 17.3,21.5 L6.5,21.5 C5.6,21.5 4.8,20.7 4.8,19.8 L4.8,4.2 C4.8,3.3 5.6,2.5 6.5,2.5 Z", "#34A853");
                AddPath("M14.5,2.5 L14.5,7 L19,7 Z", "#A8DAB5");
                AddPath("M7.8,10.5 L16.2,10.5 L16.2,17.8 L7.8,17.8 Z M7.8,14.1 L16.2,14.1 M11.6,10.5 L11.6,17.8", "", "#FFFFFF", 1.3);
                break;

            case "slides":
                AddPath("M6.5,2.5 L14.5,2.5 L19,7 L19,19.8 C19,20.7 18.3,21.5 17.3,21.5 L6.5,21.5 C5.6,21.5 4.8,20.7 4.8,19.8 L4.8,4.2 C4.8,3.3 5.6,2.5 6.5,2.5 Z", "#FBBC05");
                AddPath("M14.5,2.5 L14.5,7 L19,7 Z", "#FDE293");
                var slRect = new Rectangle { Width = 8.4, Height = 5.6, RadiusX = 0.9, RadiusY = 0.9, Fill = Brushes.White };
                Canvas.SetLeft(slRect, 7.8); Canvas.SetTop(slRect, 11.2);
                canvas.Children.Add(slRect);
                break;

            case "meet":
                var mtBody = new Rectangle { Width = 12.2, Height = 11.2, RadiusX = 2.4, RadiusY = 2.4, Fill = new SolidColorBrush(ParseColorSafe("#00897B", "#00897B")) };
                Canvas.SetLeft(mtBody, 2.5); Canvas.SetTop(mtBody, 6.4);
                canvas.Children.Add(mtBody);
                AddPath("M14.7,9.8 L20.8,6 L20.8,18 L14.7,14.2 Z", "#34A853");
                AddPath("M2.5,8.8 C2.5,7.4 3.6,6.4 4.9,6.4 L10,6.4 L10,12 L2.5,12 Z", "#4285F4");
                AddPath("M10,6.4 L12.3,6.4 C13.6,6.4 14.7,7.4 14.7,8.8 L14.7,12 L10,12 Z", "#FBBC05");
                break;

            case "keep":
                AddPath("M6.5,2.5 L14.5,2.5 L19,7 L19,19.8 C19,20.7 18.3,21.5 17.3,21.5 L6.5,21.5 C5.6,21.5 4.8,20.7 4.8,19.8 L4.8,4.2 C4.8,3.3 5.6,2.5 6.5,2.5 Z", "#FBBC05");
                AddPath("M14.5,2.5 L14.5,7 L19,7 Z", "#FDE293");
                AddPath("M12,9.3 C10.3,9.3 8.9,10.7 8.9,12.4 C8.9,13.6 9.6,14.6 10.5,15.1 L10.5,16.5 L13.5,16.5 L13.5,15.1 C14.4,14.6 15.1,13.6 15.1,12.4 C15.1,10.7 13.7,9.3 12,9.3 Z", "#FFFFFF");
                AddPath("M10.6,18 L13.4,18", "", "#FFFFFF", 1.5);
                break;

            case "news":
                var nwBack = new Rectangle { Width = 17.6, Height = 15, RadiusX = 2.4, RadiusY = 2.4, Fill = new SolidColorBrush(ParseColorSafe("#4285F4", "#4285F4")) };
                Canvas.SetLeft(nwBack, 3.2); Canvas.SetTop(nwBack, 4.5);
                canvas.Children.Add(nwBack);
                var nwBadge = new Rectangle { Width = 5.4, Height = 5.2, RadiusX = 0.8, RadiusY = 0.8, Fill = new SolidColorBrush(ParseColorSafe("#FBBC05", "#FBBC05")) };
                Canvas.SetLeft(nwBadge, 5.8); Canvas.SetTop(nwBadge, 7.2);
                canvas.Children.Add(nwBadge);
                AddPath("M13,8.2 L18.2,8.2 M13,11.2 L18.2,11.2 M5.8,15.2 L18.2,15.2", "", "#FFFFFF", 1.6);
                break;

            default:
                return new TextBlock
                {
                    Text = fallbackText,
                    FontSize = fallbackText.Length > 1 ? 13 : 17,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(ParseColorSafe(fallbackHex, "#4285F4")),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
        }

        return new Viewbox
        {
            Width = 26,
            Height = 26,
            Stretch = Stretch.Uniform,
            Child = canvas
        };
    }

    private ImageBrush? CreateAvatarBrush(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(url, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            return new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
        }
        catch
        {
            return null;
        }
    }

    private void RenderProfileUI()
    {
        var active = ActiveProfile;
        var activeColor = ParseColorSafe(active.Color, "#00E5FF");
        var avatarBrush = CreateAvatarBrush(active.GoogleAvatarUrl);

        // Update avatar in toolbar button template
        BtnProfile.ApplyTemplate();
        if (BtnProfile.Template.FindName("ProfileInitial", BtnProfile) is TextBlock initTxt)
            initTxt.Text = active.Initial;
        if (BtnProfile.Template.FindName("ProfileRing", BtnProfile) is Border ring)
            ring.Background = new LinearGradientBrush(activeColor, (Color)ColorConverter.ConvertFromString("#7C5CFF"), new Point(0, 0), new Point(1, 1));
        if (BtnProfile.Template.FindName("ProfileAvatarImg", BtnProfile) is Ellipse topAv)
        {
            if (avatarBrush != null)
            {
                topAv.Fill = avatarBrush;
                topAv.Visibility = Visibility.Visible;
            }
            else
            {
                topAv.Visibility = Visibility.Collapsed;
            }
        }
        BtnProfile.ToolTip = active.IsGoogleSignedIn
            ? $"{active.DisplayName} ({active.GoogleEmail})"
            : $"{active.Name} — Klikněte pro přihlášení do Googlu";

        ProfileHeroAvatar.Background = new SolidColorBrush(activeColor);
        ProfileHeroInitial.Text = active.Initial;
        if (avatarBrush != null)
        {
            ProfileHeroAvatarImg.Fill = avatarBrush;
            ProfileHeroAvatarImg.Visibility = Visibility.Visible;
        }
        else
        {
            ProfileHeroAvatarImg.Visibility = Visibility.Collapsed;
        }
        ProfileHeroName.Text = active.DisplayName;
        ProfileHeroMeta.Text = !string.IsNullOrWhiteSpace(active.GoogleEmail)
            ? active.GoogleEmail
            : "WebView2 · Izolovaná relace";
        BtnGoogleSignInAction.Content = active.IsGoogleSignedIn ? "Přidat / přepnout Google" : "Přihlásit se do Googlu";

        ProfilesListPanel.Children.Clear();
        foreach (var p in _store.Profiles)
        {
            var isAct = p.Id == active.Id;
            var pCol = ParseColorSafe(p.Color, "#00E5FF");
            var pAvatarBrush = CreateAvatarBrush(p.GoogleAvatarUrl);
            var row = new Button
            {
                Style = (Style)Resources["MenuRowBtn"],
                Margin = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(8, 6, 8, 6),
                Background = isAct ? (Brush)Resources["AccentSoftBrush"] : Brushes.Transparent
            };

            var dock = new DockPanel();
            if (p.Id != "default" && _store.Profiles.Count > 1)
            {
                var delBtn = new Button
                {
                    Content = "✕",
                    Width = 22,
                    Height = 22,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(Color.FromRgb(140, 152, 180)),
                    FontSize = 10,
                    Cursor = Cursors.Hand,
                    ToolTip = "Smazat profil"
                };
                DockPanel.SetDock(delBtn, Dock.Right);
                delBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    DeleteProfile(p.Id);
                };
                dock.Children.Add(delBtn);
            }
            else if (isAct)
            {
                var badge = new TextBlock
                {
                    Text = "Aktivní",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)Resources["AccentBrush"],
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(badge, Dock.Right);
                dock.Children.Add(badge);
            }

            var avHost = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 9, 0) };
            var av = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(pCol)
            };
            av.Child = new TextBlock
            {
                Text = p.Initial,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(6, 9, 17)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            avHost.Children.Add(av);
            if (pAvatarBrush != null)
                avHost.Children.Add(new Ellipse { Width = 26, Height = 26, Fill = pAvatarBrush });
            DockPanel.SetDock(avHost, Dock.Left);
            dock.Children.Add(avHost);

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labelStack.Children.Add(new TextBlock
            {
                Text = p.DisplayName,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(238, 242, 255)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrWhiteSpace(p.GoogleEmail))
            {
                labelStack.Children.Add(new TextBlock
                {
                    Text = p.GoogleEmail,
                    FontSize = 10.3,
                    Foreground = new SolidColorBrush(Color.FromRgb(125, 140, 172)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            dock.Children.Add(labelStack);
            row.Content = dock;
            row.Click += async (_, _) => await SwitchProfileAsync(p.Id);
            ProfilesListPanel.Children.Add(row);
        }
    }

    private void RenderProfileSwatches()
    {
        ProfileSwatchesPanel.Children.Clear();
        foreach (var hex in ProfileColors)
        {
            var c = ParseColorSafe(hex, "#00E5FF");
            var selected = hex.Equals(_selectedProfileColor, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 7, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btn.Content = new Ellipse
            {
                Width = selected ? 20 : 18,
                Height = selected ? 20 : 18,
                Fill = new SolidColorBrush(c),
                Stroke = selected ? Brushes.White : Brushes.Transparent,
                StrokeThickness = 2
            };
            btn.Click += (_, _) =>
            {
                _selectedProfileColor = hex;
                RenderProfileSwatches();
            };
            ProfileSwatchesPanel.Children.Add(btn);
        }
    }

    private async Task SwitchProfileAsync(string profileId)
    {
        ProfilePopup.IsOpen = false;
        if (profileId == _store.ActiveProfileId) return;

        _store.ActiveProfileId = profileId;
        StorageService.Save(_store);
        RenderProfileUI();

        var existing = _tabs.FirstOrDefault(t => t.ProfileId == profileId);
        if (existing != null)
        {
            ActivateTab(existing.Id);
        }
        else
        {
            await CreateTabAsync(NewTabUrl, true);
        }
        ShowToast($"Profil přepnut: {ActiveProfile.Name}");
    }

    private void DeleteProfile(string profileId)
    {
        if (profileId == "default" || _store.Profiles.Count <= 1) return;
        _store.Profiles.RemoveAll(p => p.Id == profileId);
        if (_store.ActiveProfileId == profileId)
            _store.ActiveProfileId = _store.Profiles[0].Id;
        StorageService.Save(_store);

        foreach (var t in _tabs.Where(x => x.ProfileId == profileId).ToList())
            CloseTab(t.Id, true);

        RenderProfileUI();
        if (!_tabs.Any(x => x.ProfileId == _store.ActiveProfileId))
            _ = CreateTabAsync(NewTabUrl, true);
        else
            ActivateTab(_tabs.First(x => x.ProfileId == _store.ActiveProfileId).Id);

        ShowToast("Profil byl odstraněn");
    }

    // =========================================================================
    //  HISTORY / BOOKMARKS / DOWNLOADS DRAWER
    // =========================================================================
    private void OpenDrawer(string mode)
    {
        ClosePopups();
        if (_drawerMode == mode && SideDrawer.Visibility == Visibility.Visible)
        {
            CloseDrawer();
            return;
        }
        _drawerMode = mode;
        DrawerCol.Width = new GridLength(348);
        SideDrawer.Visibility = Visibility.Visible;
        DrawerSearch.Text = "";

        TabDrawerHistory.Background = mode == "history" ? (Brush)Resources["AccentSoftBrush"] : new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        TabDrawerBookmarks.Background = mode == "bookmarks" ? (Brush)Resources["AccentSoftBrush"] : new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        TabDrawerDownloads.Background = mode == "downloads" ? (Brush)Resources["AccentSoftBrush"] : new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

        BtnDrawerAction.Content = mode switch
        {
            "bookmarks" => "+ Přidat",
            "downloads" => "Vyčistit",
            _ => "Vymazat"
        };
        RenderDrawer();
    }

    private void CloseDrawer()
    {
        _drawerMode = null;
        DrawerCol.Width = new GridLength(0);
        SideDrawer.Visibility = Visibility.Collapsed;
    }

    private void RenderDrawer()
    {
        DrawerContent.Children.Clear();
        var q = DrawerSearch.Text.Trim().ToLowerInvariant();

        if (_drawerMode == "history")
        {
            var items = _store.History.Where(h => string.IsNullOrEmpty(q) || h.Title.ToLowerInvariant().Contains(q) || h.Url.ToLowerInvariant().Contains(q)).Take(100).ToList();
            if (items.Count == 0)
            {
                AddEmptyMessage("Žádná historie prohlížení.");
                return;
            }
            foreach (var h in items)
            {
                var time = DateTimeOffset.FromUnixTimeMilliseconds(h.VisitedAt).ToLocalTime().ToString("d. M. HH:mm");
                AddDrawerRow(h.Title, $"{GetHost(h.Url)} · {time}", "◷", () =>
                {
                    NavigateActiveTab(h.Url);
                    CloseDrawer();
                }, () =>
                {
                    _store.History.RemoveAll(x => x.Id == h.Id);
                    StorageService.Save(_store);
                    RenderDrawer();
                });
            }
        }
        else if (_drawerMode == "bookmarks")
        {
            var items = _store.Bookmarks.Where(b => string.IsNullOrEmpty(q) || b.Title.ToLowerInvariant().Contains(q) || b.Url.ToLowerInvariant().Contains(q)).ToList();
            if (items.Count == 0)
            {
                AddEmptyMessage("Žádné záložky. Klikněte na hvězdičku v adresním řádku.");
                return;
            }
            foreach (var b in items)
            {
                AddDrawerRow(b.Title, b.Url, "★", () =>
                {
                    NavigateActiveTab(b.Url);
                    CloseDrawer();
                }, () =>
                {
                    _store.Bookmarks.RemoveAll(x => x.Id == b.Id);
                    StorageService.Save(_store);
                    RenderBookmarksBar();
                    PushNewTabStateToAll();
                    RenderDrawer();
                    if (ActiveTab != null) UpdateToolbarForTab(ActiveTab);
                }, b.Color);
            }
        }
        else if (_drawerMode == "downloads")
        {
            var items = _downloads.Where(d => string.IsNullOrEmpty(q) || d.FileName.ToLowerInvariant().Contains(q)).ToList();
            if (items.Count == 0)
            {
                AddEmptyMessage("Zatím jste nic nestáhli.");
                return;
            }
            foreach (var d in items)
            {
                var meta = d.State == "progressing"
                    ? $"{FormatBytes(d.ReceivedBytes)} / {(d.TotalBytes > 0 ? FormatBytes(d.TotalBytes) : "?")}"
                    : d.State == "completed"
                        ? $"Dokončeno · {FormatBytes(d.TotalBytes > 0 ? d.TotalBytes : d.ReceivedBytes)}"
                        : "Přerušeno";
                AddDrawerRow(d.FileName, meta, d.State == "completed" ? "✓" : "↓", () =>
                {
                    if (d.State == "completed" && File.Exists(d.FilePath))
                        Process.Start(new ProcessStartInfo(d.FilePath) { UseShellExecute = true });
                }, () =>
                {
                    if (d.OperationRef is CoreWebView2DownloadOperation op && d.State == "progressing")
                        op.Cancel();
                    else if (d.OperationRef is CancellationTokenSource cts && d.State == "progressing")
                        cts.Cancel();
                    else
                        _downloads.Remove(d);
                    UpdateDownloadsBadge();
                    RenderDrawer();
                });
            }
        }
    }

    private void AddEmptyMessage(string msg)
    {
        DrawerContent.Children.Add(new TextBlock
        {
            Text = msg,
            Foreground = new SolidColorBrush(Color.FromRgb(101, 114, 147)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(16, 40, 16, 0),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        });
    }

    private void AddDrawerRow(string title, string meta, string icon, Action onOpen, Action onDelete, string? iconColorHex = null)
    {
        var row = new Button
        {
            Style = (Style)Resources["MenuRowBtn"],
            Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(9, 8, 8, 8),
            Background = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255))
        };
        var dock = new DockPanel();
        var del = new Button
        {
            Content = "✕",
            Width = 24,
            Height = 24,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Color.FromRgb(130, 144, 175)),
            Cursor = Cursors.Hand
        };
        DockPanel.SetDock(del, Dock.Right);
        del.Click += (_, ev) =>
        {
            ev.Handled = true;
            onDelete();
        };
        dock.Children.Add(del);

        var iconBorder = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            Margin = new Thickness(0, 0, 9, 0)
        };
        iconBorder.Child = new TextBlock
        {
            Text = icon,
            FontSize = 13,
            Foreground = iconColorHex != null ? new SolidColorBrush(ParseColorSafe(iconColorHex, "#00E5FF")) : (Brush)Resources["AccentBrush"],
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(iconBorder, Dock.Left);
        dock.Children.Add(iconBorder);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.4,
            Foreground = new SolidColorBrush(Color.FromRgb(238, 242, 255)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        info.Children.Add(new TextBlock
        {
            Text = meta,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(118, 132, 165)),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        dock.Children.Add(info);
        row.Content = dock;
        row.Click += (_, _) => onOpen();
        DrawerContent.Children.Add(row);
    }

    private void RecordHistory(BrowserTab tab)
    {
        if (string.IsNullOrWhiteSpace(tab.Url) || tab.Url == NewTabUrl || tab.Url == "about:blank") return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_store.History.Count > 0 && _store.History[0].Url == tab.Url && now - _store.History[0].VisitedAt < 10000)
        {
            if (!string.IsNullOrWhiteSpace(tab.Title))
                _store.History[0].Title = tab.Title;
        }
        else
        {
            _store.History.Insert(0, new HistoryItem
            {
                Title = string.IsNullOrWhiteSpace(tab.Title) ? tab.Url : tab.Title,
                Url = tab.Url,
                VisitedAt = now,
                ProfileId = tab.ProfileId
            });
            if (_store.History.Count > 500)
                _store.History.RemoveRange(500, _store.History.Count - 500);
        }
        StorageService.Save(_store);
        if (_drawerMode == "history") RenderDrawer();
    }

    private void UpdateDownloadsBadge()
    {
        DownloadsBadge.Visibility = _downloads.Any(d => d.State == "progressing")
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // =========================================================================
    //  OMNIBOX & NEW TAB LIVE GOOGLE AUTOCOMPLETE
    // =========================================================================
    private async Task<List<string>> FetchGoogleSuggestionsAsync(string query, CancellationToken ct)
    {
        var q = query.Trim();
        if (q.Length < 1) return new List<string>();
        if (_suggestCache.TryGetValue(q, out var cached)) return cached;

        try
        {
            var url = $"https://suggestqueries.google.com/complete/search?client=firefox&hl=cs&q={Uri.EscapeDataString(q)}";
            var json = await SuggestHttp.GetStringAsync(url, ct);
            using var doc = JsonDocument.Parse(json);
            var list = new List<string>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() >= 2)
            {
                foreach (var el in doc.RootElement[1].EnumerateArray())
                {
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s.Trim());
                    if (list.Count >= 8) break;
                }
            }
            if (_suggestCache.Count > 120) _suggestCache.Clear();
            _suggestCache[q] = list;
            return list;
        }
        catch
        {
            return new List<string>();
        }
    }

    private async Task HandleNewTabSuggestAsync(BrowserTab tab, string query)
    {
        var q = (query ?? "").Trim();
        var remote = string.IsNullOrEmpty(q)
            ? new List<string>()
            : await FetchGoogleSuggestionsAsync(q, CancellationToken.None);

        var items = new List<object>();
        if (!string.IsNullOrEmpty(q))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in remote.Take(6))
            {
                if (seen.Add(s))
                    items.Add(new { kind = "Google", title = s, value = s });
            }
            var ql = q.ToLowerInvariant();
            foreach (var bm in _store.Bookmarks.Where(b => b.Title.ToLowerInvariant().Contains(ql) || b.Url.ToLowerInvariant().Contains(ql)).Take(2))
            {
                if (seen.Add(bm.Url))
                    items.Add(new { kind = "Záložka", title = bm.Title, value = bm.Url });
            }
        }

        if (tab.View?.CoreWebView2 != null && tab.Url == NewTabUrl)
        {
            var payload = JsonSerializer.Serialize(new { type = "suggestions", query = q, items });
            tab.View.CoreWebView2.PostWebMessageAsJson(payload);
        }
    }

    private void RefreshSuggestions(List<string>? googleItems = null)
    {
        var q = OmniboxInput.Text.Trim();
        var ql = q.ToLowerInvariant();
        _suggestions.Clear();
        _suggestionIndex = -1;

        if (!string.IsNullOrEmpty(q))
        {
            var isUrl = q.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || q.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            _suggestions.Add(("Google", q, ParseInputToUrl(q), !isUrl));
        }

        if (googleItems != null)
        {
            foreach (var s in googleItems)
            {
                if (_suggestions.Any(x => x.IsSearch && x.Title.Equals(s, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _suggestions.Add(("Google", s, ParseInputToUrl(s), true));
                if (_suggestions.Count >= 7) break;
            }
        }

        foreach (var bm in _store.Bookmarks.Where(b => string.IsNullOrEmpty(ql) || b.Title.ToLowerInvariant().Contains(ql) || b.Url.ToLowerInvariant().Contains(ql)).Take(3))
        {
            if (_suggestions.All(s => s.Url != bm.Url))
                _suggestions.Add(("Záložka", bm.Title, bm.Url, false));
        }

        foreach (var h in _store.History.Where(h => (string.IsNullOrEmpty(ql) || h.Title.ToLowerInvariant().Contains(ql) || h.Url.ToLowerInvariant().Contains(ql)) && _suggestions.All(s => s.Url != h.Url)).Take(3))
        {
            _suggestions.Add(("Historie", h.Title, h.Url, false));
        }

        SuggestionsPanel.Children.Clear();
        if (_suggestions.Count == 0)
        {
            OmniboxPopup.IsOpen = false;
            return;
        }

        for (int i = 0; i < _suggestions.Count; i++)
        {
            var item = _suggestions[i];
            var btn = new Button
            {
                Style = (Style)Resources["MenuRowBtn"],
                Padding = new Thickness(10, 7, 10, 7),
                Tag = item.Url
            };
            var dock = new DockPanel();
            var kind = new TextBlock
            {
                Text = item.Kind.ToUpperInvariant(),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(101, 114, 147)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(kind, Dock.Right);
            dock.Children.Add(kind);

            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = item.Kind == "Záložka" ? "★" : item.Kind == "Historie" ? "◷" : "⌕",
                Foreground = (Brush)Resources["AccentBrush"],
                Margin = new Thickness(0, 0, 9, 0),
                FontSize = 13
            });
            sp.Children.Add(new TextBlock
            {
                Text = item.Title,
                Foreground = new SolidColorBrush(Color.FromRgb(238, 242, 255)),
                FontSize = 12.6,
                Margin = new Thickness(0, 0, 8, 0)
            });
            sp.Children.Add(new TextBlock
            {
                Text = item.IsSearch ? "Vyhledat na Googlu" : item.Url,
                Foreground = new SolidColorBrush(Color.FromRgb(101, 114, 147)),
                FontSize = 11.4,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dock.Children.Add(sp);
            btn.Content = dock;
            btn.PreviewMouseLeftButtonDown += (_, ev) =>
            {
                ev.Handled = true;
                OmniboxPopup.IsOpen = false;
                Keyboard.ClearFocus();
                NavigateActiveTab(item.Url);
            };
            SuggestionsPanel.Children.Add(btn);
        }

        OmniboxPopup.IsOpen = true;
    }

    private async Task ScheduleRemoteSuggestionsAsync(string rawQuery)
    {
        _suggestCts?.Cancel();
        _suggestCts = new CancellationTokenSource();
        var ct = _suggestCts.Token;
        var q = rawQuery.Trim();
        if (q.Length < 1 || q.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || q.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await Task.Delay(130, ct);
            var remote = await FetchGoogleSuggestionsAsync(q, ct);
            if (ct.IsCancellationRequested || !OmniboxInput.IsFocused) return;
            if (!OmniboxInput.Text.Trim().Equals(q, StringComparison.OrdinalIgnoreCase)) return;
            RefreshSuggestions(remote);
        }
        catch (TaskCanceledException)
        {
            // Typing continues
        }
    }

    // =========================================================================
    //  DIALOGS, TOAST, HELPERS
    // =========================================================================
    private void ShowAddBookmarkDialog()
    {
        var tab = ActiveTab;
        var win = new Window
        {
            Title = "Přidat záložku / zástupce",
            Width = 380,
            Height = 250,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = new SolidColorBrush(Color.FromRgb(11, 15, 27)),
            Foreground = Brushes.White
        };

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = "Název", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(154, 167, 199)), Margin = new Thickness(0, 0, 0, 4) });
        var titleBox = new TextBox
        {
            Text = tab != null && tab.Url != NewTabUrl ? tab.Title : "",
            Height = 32,
            Padding = new Thickness(8, 5, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(20, 27, 45)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 148, 175, 255))
        };
        root.Children.Add(titleBox);

        root.Children.Add(new TextBlock { Text = "URL adresa", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(154, 167, 199)), Margin = new Thickness(0, 12, 0, 4) });
        var urlBox = new TextBox
        {
            Text = tab != null && tab.Url != NewTabUrl ? tab.Url : "https://",
            Height = 32,
            Padding = new Thickness(8, 5, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(20, 27, 45)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 148, 175, 255))
        };
        root.Children.Add(urlBox);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Style = (Style)Resources["SecondaryBtn"], Content = "Zrušit", Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Style = (Style)Resources["PrimaryGlowBtn"], Content = "Uložit", IsDefault = true };
        cancel.Click += (_, _) => win.Close();
        save.Click += (_, _) =>
        {
            var url = ParseInputToUrl(urlBox.Text);
            var title = string.IsNullOrWhiteSpace(titleBox.Text) ? GetHost(url) : titleBox.Text.Trim();
            var existing = _store.Bookmarks.FirstOrDefault(b => b.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
            if (existing != null) existing.Title = title;
            else _store.Bookmarks.Add(new BookmarkItem { Title = title, Url = url, Color = ActiveProfile.Color });
            StorageService.Save(_store);
            RenderBookmarksBar();
            PushNewTabStateToAll();
            if (ActiveTab != null) UpdateToolbarForTab(ActiveTab);
            if (_drawerMode == "bookmarks") RenderDrawer();
            win.Close();
            ShowToast("Záložka uložena");
        };
        btns.Children.Add(cancel);
        btns.Children.Add(save);
        root.Children.Add(btns);
        win.Content = root;
        win.ShowDialog();
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastPopup.IsOpen = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _toastTimer.Tick += (_, _) =>
        {
            ToastPopup.IsOpen = false;
            _toastTimer.Stop();
        };
        _toastTimer.Start();
    }

    private void ClosePopups()
    {
        GoogleAppsPopup.IsOpen = false;
        ProfilePopup.IsOpen = false;
        MoreMenuPopup.IsOpen = false;
        OmniboxPopup.IsOpen = false;
    }

    private void SetFullscreen(bool fs)
    {
        if (fs)
        {
            TitleBar.Visibility = Visibility.Collapsed;
            Toolbar.Visibility = Visibility.Collapsed;
            BookmarksBar.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Maximized;
        }
        else
        {
            TitleBar.Visibility = Visibility.Visible;
            Toolbar.Visibility = Visibility.Visible;
            BookmarksBar.Visibility = _store.Settings.ShowBookmarksBar ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateMaximizeIcon()
    {
        var isMax = WindowState == WindowState.Maximized;
        RootBorder.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
        MaxIconHost.Children.Clear();
        var stroke = new SolidColorBrush(Color.FromRgb(154, 167, 199));
        if (isMax)
        {
            MaxIconHost.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M1,3 L8,3 L8,10 L1,10 Z M3,3 L3,1 L10,1 L10,8 L8,8"),
                Stroke = stroke,
                StrokeThickness = 1.15
            });
            BtnMax.ToolTip = "Obnovit okno";
        }
        else
        {
            MaxIconHost.Children.Add(new Rectangle
            {
                Width = 9.5,
                Height = 9.5,
                RadiusX = 1.4,
                RadiusY = 1.4,
                Stroke = stroke,
                StrokeThickness = 1.2
            });
            BtnMax.ToolTip = "Maximalizovat";
        }
    }

    private static string ParseInputToUrl(string raw)
    {
        var input = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(input) || input == NewTabUrl) return NewTabUrl;
        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return input;
        if (input.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || input.StartsWith("127.0.0.1"))
            return "http://" + input;
        if (!input.Contains(' ') && input.Contains('.') && !input.EndsWith('.'))
            return "https://" + input;
        return $"https://www.google.com/search?q={Uri.EscapeDataString(input)}";
    }

    private static string GetHost(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
    }

    private static Color ParseColorSafe(string hex, string fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return (Color)ColorConverter.ConvertFromString(fallback); }
    }

    private static string FormatBytes(ulong bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double size = bytes;
        int i = 0;
        while (size >= 1024 && i < units.Length - 1) { size /= 1024; i++; }
        return $"{size:0.#} {units[i]}";
    }

    // =========================================================================
    //  EVENT HANDLERS
    // =========================================================================
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e) => UpdateMaximizeIcon();
    private void Window_Deactivated(object? sender, EventArgs e) => ClosePopups();

    private void BtnMin_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void BtnMax_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private async void BtnNewTab_Click(object sender, RoutedEventArgs e) => await CreateTabAsync(NewTabUrl, true);
    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab?.View?.CoreWebView2?.CanGoBack == true) ActiveTab.View.CoreWebView2.GoBack();
    }
    private void BtnForward_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab?.View?.CoreWebView2?.CanGoForward == true) ActiveTab.View.CoreWebView2.GoForward();
    }
    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab?.View?.CoreWebView2 == null) return;
        if (tab.IsLoading) tab.View.CoreWebView2.Stop();
        else tab.View.CoreWebView2.Reload();
    }
    private void BtnHome_Click(object sender, RoutedEventArgs e) => NavigateActiveTab(NewTabUrl);

    private void OmniboxInput_GotFocus(object sender, RoutedEventArgs e)
    {
        OmniboxBorder.BorderBrush = (Brush)Resources["AccentBrush"];
        OmniboxInput.SelectAll();
        RefreshSuggestions();
    }

    private void OmniboxInput_LostFocus(object sender, RoutedEventArgs e)
    {
        OmniboxBorder.BorderBrush = (Brush)Resources["BorderSubtle"];
        OmniboxPopup.IsOpen = false;
        if (ActiveTab != null) UpdateToolbarForTab(ActiveTab);
    }

    private void OmniboxInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        OmniboxPlaceholder.Visibility = string.IsNullOrEmpty(OmniboxInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (!_suppressOmniboxChange && OmniboxInput.IsFocused)
        {
            _omniboxTypedText = OmniboxInput.Text;
            RefreshSuggestions();
            _ = ScheduleRemoteSuggestionsAsync(OmniboxInput.Text);
        }
    }

    private void OmniboxInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _suggestCts?.Cancel();
            var target = _suggestionIndex >= 0 && _suggestionIndex < _suggestions.Count
                ? _suggestions[_suggestionIndex].Url
                : OmniboxInput.Text;
            OmniboxPopup.IsOpen = false;
            Keyboard.ClearFocus();
            NavigateActiveTab(target);
        }
        else if (e.Key == Key.Escape)
        {
            _suggestCts?.Cancel();
            OmniboxPopup.IsOpen = false;
            Keyboard.ClearFocus();
            if (ActiveTab != null) UpdateToolbarForTab(ActiveTab);
        }
        else if (e.Key == Key.Down && _suggestions.Count > 0)
        {
            e.Handled = true;
            _suggestionIndex = (_suggestionIndex + 1) % _suggestions.Count;
            HighlightSuggestion();
        }
        else if (e.Key == Key.Up && _suggestions.Count > 0)
        {
            e.Handled = true;
            _suggestionIndex = (_suggestionIndex - 1 + _suggestions.Count) % _suggestions.Count;
            HighlightSuggestion();
        }
    }

    private void HighlightSuggestion()
    {
        for (int i = 0; i < SuggestionsPanel.Children.Count; i++)
        {
            if (SuggestionsPanel.Children[i] is Button b)
                b.Background = i == _suggestionIndex ? (Brush)Resources["AccentSoftBrush"] : Brushes.Transparent;
        }
        if (_suggestionIndex >= 0 && _suggestionIndex < _suggestions.Count)
        {
            var picked = _suggestions[_suggestionIndex];
            _suppressOmniboxChange = true;
            OmniboxInput.Text = picked.IsSearch ? picked.Title : picked.Url;
            OmniboxInput.CaretIndex = OmniboxInput.Text.Length;
            _suppressOmniboxChange = false;
        }
        else
        {
            _suppressOmniboxChange = true;
            OmniboxInput.Text = _omniboxTypedText;
            OmniboxInput.CaretIndex = OmniboxInput.Text.Length;
            _suppressOmniboxChange = false;
        }
    }

    private void BtnBookmarkStar_Click(object sender, RoutedEventArgs e)
    {
        var tab = ActiveTab;
        if (tab == null || tab.Url == NewTabUrl)
        {
            ShowAddBookmarkDialog();
            return;
        }
        var existing = _store.Bookmarks.FirstOrDefault(b => b.Url.Equals(tab.Url, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            _store.Bookmarks.Remove(existing);
            ShowToast("Odebráno ze záložek");
        }
        else
        {
            _store.Bookmarks.Add(new BookmarkItem { Title = tab.Title, Url = tab.Url, Color = ActiveProfile.Color });
            ShowToast("Přidáno do záložek");
        }
        StorageService.Save(_store);
        RenderBookmarksBar();
        PushNewTabStateToAll();
        UpdateToolbarForTab(tab);
        if (_drawerMode == "bookmarks") RenderDrawer();
    }

    private void BtnHistory_Click(object sender, RoutedEventArgs e) => OpenDrawer("history");
    private void BtnDownloads_Click(object sender, RoutedEventArgs e) => OpenDrawer("downloads");
    private void BtnCloseDrawer_Click(object sender, RoutedEventArgs e) => CloseDrawer();
    private void DrawerTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string mode) OpenDrawer(mode);
    }
    private void DrawerSearch_TextChanged(object sender, TextChangedEventArgs e) => RenderDrawer();
    private void BtnDrawerAction_Click(object sender, RoutedEventArgs e)
    {
        if (_drawerMode == "history")
        {
            _store.History.Clear();
            StorageService.Save(_store);
            RenderDrawer();
            ShowToast("Historie byla vymazána");
        }
        else if (_drawerMode == "bookmarks")
        {
            ShowAddBookmarkDialog();
        }
        else if (_drawerMode == "downloads")
        {
            _downloads.RemoveAll(d => d.State != "progressing");
            RenderDrawer();
        }
    }

    private void BtnGoogleApps_Click(object sender, RoutedEventArgs e)
    {
        var wasOpen = GoogleAppsPopup.IsOpen;
        ClosePopups();
        if (!wasOpen)
        {
            AppsFilterInput.Text = "";
            RenderGoogleApps("");
            GoogleAppsPopup.IsOpen = true;
            AppsFilterInput.Focus();
        }
    }

    private void AppsFilterInput_TextChanged(object sender, TextChangedEventArgs e) => RenderGoogleApps(AppsFilterInput.Text);

    private void BtnProfile_Click(object sender, RoutedEventArgs e)
    {
        var wasOpen = ProfilePopup.IsOpen;
        ClosePopups();
        if (!wasOpen)
        {
            NewProfileForm.Visibility = Visibility.Collapsed;
            RenderProfileUI();
            ProfilePopup.IsOpen = true;
        }
    }

    private void BtnMore_Click(object sender, RoutedEventArgs e)
    {
        var wasOpen = MoreMenuPopup.IsOpen;
        ClosePopups();
        MoreMenuPopup.IsOpen = !wasOpen;
    }

    private void OpenGoogleSignIn_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        NavigateActiveTab("https://accounts.google.com");
    }

    private void OpenGoogleAccount_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        NavigateActiveTab("https://myaccount.google.com");
    }

    private void OpenAllGoogleProducts_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        NavigateActiveTab("https://about.google/products/");
    }

    private void ToggleNewProfileForm_Click(object sender, RoutedEventArgs e)
    {
        NewProfileForm.Visibility = NewProfileForm.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (NewProfileForm.Visibility == Visibility.Visible)
        {
            NewProfileNameBox.Text = "";
            NewProfileNameBox.Focus();
        }
    }

    private void CancelNewProfile_Click(object sender, RoutedEventArgs e) => NewProfileForm.Visibility = Visibility.Collapsed;

    private async void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = NewProfileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        var profile = new ProfileInfo
        {
            Id = "p_" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            Color = _selectedProfileColor
        };
        _store.Profiles.Add(profile);
        _store.ActiveProfileId = profile.Id;
        StorageService.Save(_store);
        NewProfileForm.Visibility = Visibility.Collapsed;
        ProfilePopup.IsOpen = false;
        RenderProfileUI();
        await CreateTabAsync(NewTabUrl, true);
        ShowToast($"Vytvořen profil „{name}“");
    }

    private async void SyncGoogleProfile_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        var tab = ActiveTab;
        if (tab != null)
        {
            var found = await TrySyncGoogleAccountFromTabAsync(tab, true);
            if (found) return;
        }
        ShowToast("Otevírám účet Google pro načtení profilu…");
        NavigateActiveTab("https://myaccount.google.com");
    }

    private async void ClearProfileData_Click(object sender, RoutedEventArgs e)
    {
        ProfilePopup.IsOpen = false;
        var profile = ActiveProfile;
        profile.GoogleName = null;
        profile.GoogleEmail = null;
        profile.GoogleAvatarUrl = null;
        StorageService.Save(_store);
        RenderProfileUI();
        PushNewTabStateToAll();
        var tab = ActiveTab;
        if (tab?.View?.CoreWebView2 != null)
        {
            await tab.View.CoreWebView2.Profile.ClearBrowsingDataAsync();
            ShowToast("Cookies a cache tohoto profilu byly vymazány");
        }
    }

    private async void MenuNewTab_Click(object sender, RoutedEventArgs e) { ClosePopups(); await CreateTabAsync(NewTabUrl, true); }
    private void MenuNewWindow_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        var win = new MainWindow(_store.ActiveProfileId, NewTabUrl);
        win.Show();
        win.Activate();
    }
    private async void MenuOpenLocalVideo_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Vyberte video pro přehrání v Aether přehrávači",
            Filter = "Videa (*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.ogv)|*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.ogv|Všechny soubory (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            var fileUri = new Uri(dlg.FileName).AbsoluteUri;
            await CreateTabAsync(fileUri, true);
        }
    }
    private async void MenuTogglePiP_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        var tab = ActiveTab;
        if (tab?.View?.CoreWebView2 == null) return;
        const string pipScript = @"(async () => {
            try {
                if (document.pictureInPictureElement) {
                    await document.exitPictureInPicture();
                    return 'exit';
                }
                const vids = Array.from(document.querySelectorAll('video'))
                    .sort((a, b) => (b.clientWidth * b.clientHeight) - (a.clientWidth * a.clientHeight));
                const v = vids.find(x => !x.paused) || vids[0];
                if (!v) return 'none';
                await v.requestPictureInPicture();
                return 'ok';
            } catch { return 'err'; }
        })();";
        var res = await tab.View.CoreWebView2.ExecuteScriptAsync(pipScript);
        if (res != null && res.Contains("none"))
            ShowToast("Na této stránce nebylo nalezeno žádné video");
    }
    private void MenuToggleBookmarks_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        _store.Settings.ShowBookmarksBar = !_store.Settings.ShowBookmarksBar;
        StorageService.Save(_store);
        RenderBookmarksBar();
    }
    private void MenuBookmarks_Click(object sender, RoutedEventArgs e) => OpenDrawer("bookmarks");
    private void MenuHistory_Click(object sender, RoutedEventArgs e) => OpenDrawer("history");
    private void MenuDownloads_Click(object sender, RoutedEventArgs e) => OpenDrawer("downloads");

    private void BtnZoomIn_Click(object sender, RoutedEventArgs e) => AdjustZoom(0.1);
    private void BtnZoomOut_Click(object sender, RoutedEventArgs e) => AdjustZoom(-0.1);
    private void BtnZoomReset_Click(object sender, RoutedEventArgs e) => AdjustZoom(0, true);

    private void AdjustZoom(double delta, bool reset = false)
    {
        var tab = ActiveTab;
        if (tab?.View == null) return;
        tab.ZoomFactor = reset ? 1.0 : Math.Clamp(tab.ZoomFactor + delta, 0.5, 2.5);
        tab.View.ZoomFactor = tab.ZoomFactor;
        UpdateToolbarForTab(tab);
    }

    private void PickAccent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string accent)
        {
            ApplyAccent(accent);
            StorageService.Save(_store);
        }
    }

    private void MenuFullscreen_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        SetFullscreen(TitleBar.Visibility == Visibility.Visible);
    }

    private void MenuDevTools_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        ActiveTab?.View?.CoreWebView2?.OpenDevToolsWindow();
    }

    private void MenuAbout_Click(object sender, RoutedEventArgs e)
    {
        ClosePopups();
        var runtimeVer = CoreWebView2Environment.GetAvailableBrowserVersionString();
        MessageBox.Show(
            $"Aether Prohlížeč 1.6\n\n" +
            $"Systémové jádro WebView2 / Chromium: {runtimeVer}\n" +
            $"Aktivní profil: {ActiveProfile.Name}\n" +
            $"Uložená data: {StorageService.RootDir}",
            "O prohlížeči Aether",
            MessageBoxButton.OK,
            MessageBoxImage.Information
        );
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

        if (ctrl && !shift && e.Key == Key.T) { e.Handled = true; await CreateTabAsync(NewTabUrl, true); }
        else if (ctrl && !shift && e.Key == Key.N) { e.Handled = true; MenuNewWindow_Click(sender, e); }
        else if (ctrl && !shift && e.Key == Key.O) { e.Handled = true; MenuOpenLocalVideo_Click(sender, e); }
        else if (alt && e.Key == Key.P) { e.Handled = true; MenuTogglePiP_Click(sender, e); }
        else if (ctrl && shift && e.Key == Key.T && _closedTabUrls.Count > 0) { e.Handled = true; await CreateTabAsync(_closedTabUrls.Pop(), true); }
        else if (ctrl && e.Key == Key.W && _activeTabId != null) { e.Handled = true; CloseTab(_activeTabId); }
        else if (ctrl && e.Key == Key.L) { e.Handled = true; OmniboxInput.Focus(); OmniboxInput.SelectAll(); }
        else if ((ctrl && e.Key == Key.R) || e.Key == Key.F5) { e.Handled = true; ActiveTab?.View?.CoreWebView2?.Reload(); }
        else if (ctrl && e.Key == Key.D) { e.Handled = true; BtnBookmarkStar_Click(sender, e); }
        else if (ctrl && e.Key == Key.H) { e.Handled = true; OpenDrawer("history"); }
        else if (ctrl && e.Key == Key.J) { e.Handled = true; OpenDrawer("downloads"); }
        else if (ctrl && shift && e.Key == Key.B) { e.Handled = true; MenuToggleBookmarks_Click(sender, e); }
        else if (ctrl && shift && e.Key == Key.M) { e.Handled = true; await SwitchProfileAsync("next"); }
        else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add)) { e.Handled = true; AdjustZoom(0.1); }
        else if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract)) { e.Handled = true; AdjustZoom(-0.1); }
        else if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0)) { e.Handled = true; AdjustZoom(0, true); }
        else if (alt && e.Key == Key.Left) { e.Handled = true; BtnBack_Click(sender, e); }
        else if (alt && e.Key == Key.Right) { e.Handled = true; BtnForward_Click(sender, e); }
        else if (alt && e.Key == Key.Home) { e.Handled = true; NavigateActiveTab(NewTabUrl); }
        else if (e.Key == Key.F11) { e.Handled = true; SetFullscreen(TitleBar.Visibility == Visibility.Visible); }
        else if (e.Key == Key.F12) { e.Handled = true; ActiveTab?.View?.CoreWebView2?.OpenDevToolsWindow(); }
        else if (e.Key == Key.Escape) { ClosePopups(); }
    }
}
