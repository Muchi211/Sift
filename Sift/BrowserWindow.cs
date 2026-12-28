using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;

namespace Sift;

internal sealed partial class BrowserWindow : Window
{
    readonly SessionStore store;
    readonly Guid profileId;
    readonly bool runChecks;
    ProfileBook Profiles => App.Current.Profiles;
    LocalProfile Profile => Profiles.ById(profileId);
    readonly Button profileButton;
    readonly Session state;
    Space Here => state.Here;
    new BrowserTab Current => Here.Current;
    readonly Grid root = GridOf(), layout = GridOf([Auto, Star()], [Auto, Auto, Star()]);
    readonly Grid stage = GridOf(), head = GridOf([Auto, Auto, Auto, Auto, Star(), Auto, Auto, Auto, Auto]);
    readonly Grid side = GridOf([Star(), Px(4)], [Auto, Star(), Auto]);
    readonly Border strip = new(), shade = new(), sheet = new(), toast = new();
    readonly Border drag = new() { Background = Clear };
    readonly ProgressBar progress = new() { Height = 2, IsIndeterminate = true, VerticalAlignment = V.Bottom, IsHitTestVisible = false };
    readonly Button back, forward, refresh, location, shield, more, layoutToggle, downloadButton;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer redraw = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly Dictionary<Guid, PageState> pages = [];
    readonly List<BrowserTab> closed = [];
    readonly List<Thumb> dividers = [];
    readonly ScrollViewer tabsScroll = Scroller(new StackPanel());
    readonly ScrollViewer acrossScroll = Scroller(new StackPanel(), true);
    readonly StackPanel tabColumn = Stack(2), tabRow = Stack(3, true);
    readonly Border spaceButton = new(), bottomTools = new();
    bool ready, quitting, compact, full, savingError, customBar;
    string? overlay;
    int overlayVersion;
    double lastWidth;
    FrameworkElement? tabFocus;
    Guid scrolledTo;
    bool Folded => state.Folded || compact;

    public BrowserWindow(Guid id, bool runFirstCheck)
    {
        profileId = id;
        runChecks = App.Testing && runFirstCheck;
        store = Profiles.StoreFor(profileId);
        state = store.Load();
        state.Normalize();
        if (App.Testing)
        {
            state.PrivateByDefault = false;
            state.Remember = true;
            state.Restore = true;
        }
        state.PrepareBlankTabs();
        if (state.PrivateByDefault)
        {
            foreach (var space in state.Spaces)
                if (!space.Current.IsBlank)
                    space.Add("", true);
        }
        Title = "Sift";
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var w = Math.Min(state.WindowWidth, area.Width);
        var h = Math.Min(state.WindowHeight, area.Height);
        int offset = id == Guid.Empty ? 0 : 26;
        AppWindow.MoveAndResize(new RectInt32(area.X + Math.Min((area.Width - w) / 2 + offset, area.Width - w), area.Y + Math.Min((area.Height - h) / 2 + offset, area.Height - h), w, h));
        var ico = Path.Combine(AppContext.BaseDirectory, "Sift.ico");
        if (File.Exists(ico))
            AppWindow.SetIcon(ico);
        customBar = AppWindowTitleBar.IsCustomizationSupported();
        if (customBar)
            ExtendsContentIntoTitleBar = true;
        root.Add(layout);
        layout.Add(head, 0, 0, 2);
        head.Height = 35;
        head.Padding = new(7, 0, customBar ? 146 : 8, 0);
        head.BorderThickness = new(0);
        layoutToggle = head.Add(Tool("\uE700", "Toggle sidebar  Ctrl+S", ToggleLayout), 0);
        back = head.Add(Tool("\uE72B", "Back  Alt+Left", () => Travel(-1)), 1);
        forward = head.Add(Tool("\uE72A", "Forward  Alt+Right", () => Travel(1)), 2);
        refresh = head.Add(Tool("\uE72C", "Reload  Ctrl+R", Reload), 3);
        var titleZone = head.Add(GridOf([Star(), Auto, Star()]), 4);
        titleZone.Add(drag);
        location = titleZone.Add(Clickable("", "Address  Ctrl+L", () => ShowAddress(), 30), 1);
        location.MaxWidth = 460;
        location.Margin = new(13, 0, 13, 0);
        location.MinWidth = 95;
        location.HorizontalAlignment = H.Center;
        location.HorizontalContentAlignment = H.Stretch;
        location.Padding = new(14, 0, 14, 0);
        shield = head.Add(Tool("\uEA18", "Site protection", SiteMenu), 5);
        downloadButton = head.Add(Tool("\uE896", "Downloads  Ctrl+J", () => ShowPanel("Downloads")), 6);
        profileButton = head.Add(Tool("\uE77B", "Profiles", ShowProfiles), 7);
        more = head.Add(Tool("\uE712", "More options", MainMenu), 8);
        head.Add(progress, 0, 0, 9);
        layout.Add(side, 0, 2);
        side.Add(spaceButton);
        tabsScroll.Content = tabColumn;
        side.Add(tabsScroll, 0, 1);
        side.Add(bottomTools, 0, 2);
        var grip = side.Add(new Thumb { Width = 4, Background = Clear, HorizontalAlignment = H.Stretch, VerticalAlignment = V.Stretch, MinHeight = 0, MinWidth = 0, Opacity = 0.01 }, 1);
        Grid.SetRowSpan(grip, 3);
        grip.DragDelta += (_, e) => { if (!Folded) { state.SideWidth = Math.Clamp(state.SideWidth + e.HorizontalChange, 170, 360); side.Width = state.SideWidth; } };
        grip.DragCompleted += (_, _) => { RenderTabs(); Dirty(); };
        layout.Add(strip, 0, 1, 2);
        strip.BorderThickness = new(0, 0, 0, 1);
        layout.Add(stage, 1, 2);
        root.Add(shade);
        shade.Visible(false);
        shade.PointerPressed += (_, e) => { e.Handled = true; Dismiss(); };
        root.Add(sheet);
        sheet.Visible(false);
        root.Add(toast);
        toast.Visible(false);
        toast.IsHitTestVisible = false;
        toast.HorizontalAlignment = H.Center;
        toast.VerticalAlignment = V.Bottom;
        toast.Margin = new(12, 12, 12, 28);
        toast.Padding = new(16, 10, 16, 10);
        toast.CornerRadius = new(10);
        toast.MaxWidth = 600;
        Content = root;
        EnableFileDrops();
        if (customBar)
            SetTitleBar(drag);
        root.RequestedTheme = state.Theme switch
        {
            "Dark" => ElementTheme.Dark,
            "Light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        root.ActualThemeChanged += (_, _) => { if (ready) Paint(); };
        root.Loaded += RootLoaded;
        root.SizeChanged += (_, e) =>
        {
            if (!ready)
                return;
            if (e.NewSize.Width < 820 != compact)
            {
                compact = e.NewSize.Width < 820;
                RenderTabs();
                LayoutPages();
            }
            if (Math.Abs(lastWidth - e.NewSize.Width) > 25)
            {
                lastWidth = e.NewSize.Width;
                ResizeBar();
            }
            if (overlay != null)
                PlaceOverlay();
        };
        Closed += (_, _) =>
        {
            quitting = true;
            ReleaseDownloads();
            StopUpdateDownload();
            saveTimer.Stop();
            toastTimer.Stop();
            idle.Stop();
            redraw.Stop();
            lifetime.Cancel();
            CloseExtensionView();
            Save();
            foreach (var p in pages.Values)
                p.Dispose();
            pages.Clear();
        };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); toast.Visible(false); };
        idle.Tick += (_, _) => SleepIdle();
        redraw.Tick += (_, _) => { redraw.Stop(); RenderTabs(); RenderBar(); };
        Shortcuts();
    }
    async void RootLoaded(object sender, RoutedEventArgs args)
    {
        if (ready)
            return;
        ready = true;
        compact = root.ActualWidth < 820;
        Paint();
        LayoutPages();
        idle.Start();
        if (state.ShieldOn)
            _ = Task.Run(() => Shield.Size);
        if (Current.IsBlank)
            DispatcherQueue.TryEnqueue(() => { if (Current.IsBlank && overlay == null) ShowAddress(); });
        if (state.ChangedToRegular)
        {
            Notify("Regular tabs now keep site sign-ins. Ctrl+Shift+N opens a private tab.");
            Dirty();
        }
        if (store.Recovered)
            Notify("The previous session was damaged. Sift recovered the last readable copy.");
        if (runChecks)
        {
            App.TraceCheck($"TIMING process to first layout {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms");
            await Task.Delay(500);
            await SelfTest();
        }
    }
    void Paint()
    {
        Night = root.ActualTheme == ElementTheme.Dark;
        root.Background = Ground;
        head.Background = Ground;
        head.BorderBrush = Line;
        side.Background = Ground;
        side.BorderBrush = Line;
        side.BorderThickness = new(0, 0, 1, 0);
        strip.Background = Ground;
        strip.BorderBrush = Line;
        stage.Background = Line;
        shade.Background = Brush(0, Night ? (byte)102 : (byte)44);
        if (customBar)
        {
            var bar = AppWindow.TitleBar;
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            bar.ButtonForegroundColor = Ink.Color;
            bar.ButtonInactiveForegroundColor = Muted.Color;
            bar.ButtonHoverBackgroundColor = Wash.Color;
            bar.ButtonHoverForegroundColor = Ink.Color;
        }
        foreach (var p in pages.Values)
        {
            p.Body.Background = Ground;
            if (p.Tab.Local)
                p.File?.Repaint?.Invoke();
            else if (p.Tab.IsBlank)
                Blank(p);
            else if (p.Article != null)
                ShowArticle(p);
            else if (p.Failure != null)
                ShowProblem(p, p.Failure);
            else
                ApplyTheme(p);
        }
        ResizeBar();
        RenderTabs();
        if (pages.Count != 0)
        {
            RenderBar();
            Highlight();
        }
    }
    void ResizeBar()
    {
        head.Padding = new(7, 0, customBar ? Math.Max(144, AppWindow.TitleBar.RightInset / Math.Max(1, root.XamlRoot?.RasterizationScale ?? 1) + 5) : 8, 0);
        location.MaxWidth = Math.Clamp(root.ActualWidth - 457, 100, 465);
    }
    void RenderBar()
    {
        if (!ready || quitting)
            return;
        var t = Current;
        var p = pages.GetValueOrDefault(t.Id);
        var core = p?.Core;
        UpdateProfileButton();
        bool has = !t.IsBlank, loading = p?.Loading == true;
        bool textView = p?.TextMode == true;
        string host = Navigation.Host(t.Url);
        bool protect = p != null && Protects(p, host) && !textView;
        void Set(Button b, string glyph, Brush? color = null)
        {
            if (b.Content is not FontIcon icon)
                return;
            if (icon.Glyph != glyph)
                icon.Glyph = glyph;
            icon.FontSize = 14;
            icon.Foreground = color ?? Muted;
        }
        Set(layoutToggle, state.TopTabs ? "\uE8A9" : Folded ? "\uE700" : "\uE8A0");
        Set(more, "\uE712", Ink);
        RefreshDownloadButton();
        bool goBack = textView ? p!.Back.Count > 0 : core?.CanGoBack == true;
        bool goForward = textView ? p!.Forward.Count > 0 : core?.CanGoForward == true;
        back.Visible(has && goBack);
        forward.Visible(has && goForward);
        refresh.Visible(has);
        location.Visible(has);
        shield.Visible(has && !textView && !t.Local);
        progress.IsIndeterminate = loading;
        progress.Visible(loading);
        if (!has)
        {
            location.Content = null;
            Name(location, "Address  Ctrl+L");
            return;
        }
        Set(back, "\uE72B");
        Set(forward, "\uE72A");
        Set(refresh, loading && !t.Local ? "\uE711" : "\uE72C");
        Name(refresh, loading && !t.Local ? "Stop loading  Esc" : "Reload  Ctrl+R");
        Set(shield, "\uEA18", protect ? Good : Muted);
        location.Background = Clear;
        var info = GridOf([Auto, Star(), Auto]);
        bool insecure = t.Url.StartsWith("http:", StringComparison.OrdinalIgnoreCase);
        info.Add(Icon(t.Local ? FileGlyph(t.LocalPath!) : insecure ? "\uE7BA" : t.Private ? "\uE72E" : textView ? "\uE736" : "\uE774", 12, insecure ? Warning : Muted));
        string caption = t.Local ? "Local file  ·  " + t.Label : Navigation.Authority(t.Url);
        if (textView)
            caption = "Text view  ·  " + caption;
        if (insecure)
            caption = "HTTP  ·  " + caption;
        var captionText = info.Add(Text(caption, 12.5, Ink), 1);
        captionText.Margin = new(7, 0, 7, 0);
        if (t.Private)
            info.Add(Text("Private", 11, Muted), 2);
        location.Content = info;
        Name(location, t.Local ? "Local file  ·  " + t.Label : t.Url);
        Name(shield, $"Site protection · {p?.Blocked ?? 0} blocked");
    }
    void Notify(string message)
    {
        if (quitting)
            return;
        toastTimer.Stop();
        toast.Background = Ink;
        toast.Child = Prose(message, 13, Ground);
        toast.Visible(true);
        Fade(toast);
        toastTimer.Start();
    }
    void Dirty()
    {
        if (quitting)
            return;
        saveTimer.Stop();
        saveTimer.Start();
    }
    void Save(bool forget = false)
    {
        try
        {
            if (!App.Testing && AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Restored)
            {
                var size = AppWindow.Size;
                if (size.Width >= 700 && size.Height >= 480)
                {
                    state.WindowWidth = size.Width;
                    state.WindowHeight = size.Height;
                }
            }
            store.Save(state, forget);
            savingError = false;
        }
        catch (Exception e) { if (!savingError) Notify("Could not save this session. Check your local storage."); savingError = true; App.TraceCheck("Save failure " + e); }
    }
    void Changed()
    {
        if (!quitting && !redraw.IsEnabled)
            redraw.Start();
        Dirty();
    }
    void Rebuild()
    {
        Dismiss(false);
        RenderTabs();
        LayoutPages();
        Dirty();
    }
    void Select(BrowserTab tab)
    {
        Here.Select(tab, true);
        Rebuild();
    }
    void NewTab(string url = "", bool? priv = null, bool focus = true)
    {
        if (url != "" && !Navigation.Web(url))
            return;
        Here.Add(url, priv ?? state.PrivateByDefault, focus);
        if (focus)
        {
            Rebuild();
            if (url == "")
                ShowAddress();
        }
        else
            Changed();
    }
    void CloseTab(BrowserTab tab)
    {
        var g = state.Spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (g == null)
            return;
        if (!tab.Private && !tab.IsBlank && !tab.Local)
        {
            closed.Insert(0, tab);
            if (closed.Count > 25)
                closed.RemoveAt(25);
        }
        var lastPrivate = tab.Private && !state.All.Any(t => t != tab && t.Private);
        g.Remove(tab, state.PrivateByDefault);
        if (pages.Remove(tab.Id, out var page))
        {
            stage.Children.Remove(page.Frame);
            page.Dispose();
        }
        if (lastPrivate) ForgetPrivateDownloads();
        Rebuild();
    }
    void Undo()
    {
        if (closed.Count == 0)
        {
            Notify("No recently closed tabs");
            return;
        }
        var t = closed[0];
        closed.RemoveAt(0);
        Here.Tabs.Insert(t.Pinned ? 0 : Here.Tabs.Count, t);
        Select(t);
    }
    void ToggleLayout()
    {
        if (state.TopTabs)
        {
            state.TopTabs = false;
            state.Folded = false;
        }
        else if (compact)
            state.TopTabs = true;
        else
            state.Folded = !state.Folded;
        Rebuild();
        if (state.TopTabs)
            Reveal(strip, 0, -6, 140);
        else
        {
            Reveal(side, Folded ? 8 : -12, 0, 140, .65f);
            Reveal(stage, Folded ? 12 : -12, 0, 140, 1);
        }
    }
    void ToggleBookmark()
    {
        if (Current.IsBlank || Current.Local)
            return;
        state.ToggleBookmark(Current);
        Notify(state.Bookmarks.Any(b => b.Url == Current.Url) ? "Bookmark added" : "Bookmark removed");
        RenderBar();
        Dirty();
    }
    void SwitchSpace(Space s)
    {
        if (!state.Spaces.Contains(s))
            return;
        state.Index = state.Spaces.IndexOf(s);
        scrolledTo = Guid.Empty;
        Rebuild();
        Reveal(stage, 0, 0, 150, .65f);
    }
    void AddPane(BrowserTab? tab = null)
    {
        if (Here.Panes.Count >= 4)
        {
            Notify("A split can display up to four pages.");
            return;
        }
        bool add = tab == null;
        tab ??= Here.Add("", Current.Private || state.PrivateByDefault, false);
        if (!Here.Split(tab))
            return;
        Rebuild();
        if (add)
            ShowAddress();
    }
    void LayoutPages()
    {
        var visible = Here.Visible.ToArray();
        foreach (var divider in dividers)
            stage.Children.Remove(divider);
        dividers.Clear();
        stage.ColumnDefinitions.Clear();
        foreach (var (id, p) in pages)
        {
            if (!visible.Contains(p.Tab))
            {
                if (p.Frame.Visibility != Visibility.Visible)
                    continue;
                p.LastHidden = DateTimeOffset.Now;
                p.Frame.Visible(false);
                Grid.SetColumn(p.Frame, 0);
            }
        }
        for (int i = 0; i < visible.Length; i++)
        {
            if (i > 0)
            {
                int left = (i - 1) * 2;
                stage.ColumnDefinitions.Add(new()
                {
                    Width = Px(5)
                });
                var thumb = stage.Add(new Thumb { Background = Line, Width = 5, MinHeight = 0, MinWidth = 0, Opacity = 0.2, VerticalAlignment = V.Stretch }, left + 1);
                thumb.DragDelta += (_, e) =>
                {
                    var a = stage.ColumnDefinitions[left];
                    var b = stage.ColumnDefinitions[left + 2];
                    var total = a.ActualWidth + b.ActualWidth;
                    if (total <= 260)
                        return;
                    if (Here.Widths.Count != visible.Length)
                        Here.Widths = stage.ColumnDefinitions.Where((_, n) => n % 2 == 0).Select(c => c.ActualWidth).ToList();
                    double n = Math.Clamp(a.ActualWidth + e.HorizontalChange, 130, total - 130);
                    var both = Here.Widths[left / 2] + Here.Widths[left / 2 + 1];
                    Here.Widths[left / 2] = both * n / total;
                    Here.Widths[left / 2 + 1] = both * (total - n) / total;
                    for (int j = 0; j < visible.Length; j++)
                        stage.ColumnDefinitions[j * 2].Width = Star(Here.Widths[j]);
                };
                thumb.DragCompleted += (_, _) => Dirty();
                dividers.Add(thumb);
            }
            stage.ColumnDefinitions.Add(new()
            {
                Width = Star(Here.Widths.Count == visible.Length ? Here.Widths[i] : 1)
            });
            var t = visible[i];
            if (!pages.TryGetValue(t.Id, out var page))
            {
                page = new PageState(t, Ground);
                pages.Add(t.Id, page);
                stage.Add(page.Frame, i * 2);
                page.Body.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
                {
                    if (e.GetCurrentPoint(null).Properties.IsXButton1Pressed)
                    {
                        Travel(-1);
                        e.Handled = true;
                    }
                    else if (e.GetCurrentPoint(null).Properties.IsXButton2Pressed)
                    {
                        Travel(1);
                        e.Handled = true;
                    }
                    else
                        FocusPane(t);
                }), true);
                if (t.Local)
                    _ = LoadFile(page);
                else if (t.IsBlank)
                    Blank(page);
                else
                    _ = Navigate(page, t.Url);
            }
            else if (t.IsBlank && (page.Input == null || (state.ShowRecent && !t.Private)))
                Blank(page);
            Grid.SetColumn(page.Frame, 2 * i);
            bool justOpened = page.Frame.Visibility != Visibility.Visible;
            page.Frame.Visible(true);
            if (justOpened && t == Current)
                Reveal(page.Frame, 0, 0, 140, .87f);
            Wake(page);
        }
        Highlight();
        if (overlay == null && pages.TryGetValue(Current.Id, out var active))
        {
            if (active.View != null && active.Article == null)
                active.View.Focus(FocusState.Programmatic);
            if (active.Tab.IsBlank)
                active.Input?.Focus(FocusState.Programmatic);
        }
        RenderBar();
    }
    void FocusPane(BrowserTab t)
    {
        if (quitting || Current == t || !Here.Panes.Contains(t.Id))
            return;
        Here.Select(t);
        Highlight();
        Changed();
    }
    void Highlight()
    {
        foreach (var p in pages.Values)
        {
            if (p.Frame.Visibility != Visibility.Visible)
                continue;
            p.Frame.BorderThickness = new(Here.Panes.Contains(p.Tab.Id) ? 1 : 0);
            p.Frame.BorderBrush = Current == p.Tab ? Accent : Line;
        }
    }
}
