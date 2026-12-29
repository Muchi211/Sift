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
    readonly Grid stage = GridOf(), head = GridOf([Auto, Auto, Auto, Auto, Auto, Star(), Auto, Auto, Auto, Auto, Auto, Auto, Auto]);
    readonly Grid side = GridOf([Star(), Px(4)], [Auto, Star(), Auto]);
    readonly Thumb grip;
    readonly Border strip = new(), shade = new(), sheet = new(), toast = new();
    readonly Border drag = new() { Background = Clear };
    ProgressBar? progress;
    readonly Button copyLink, back, forward, refresh, location, shield, more, layoutToggle, downloadButton, bookmarkButton, homeButton, appearanceToggle, addonButton;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer redraw = new() { Interval = TimeSpan.FromMilliseconds(48) };
    readonly Dictionary<Guid, PageState> pages = [];
    // Only these frames can need hiding or highlighting, even with many open tabs.
    readonly List<PageState> onStage = new(4);
    readonly List<(BrowserTab Tab, int Index)> closed = [];
    readonly List<Thumb> dividers = [];
    readonly ScrollViewer tabsScroll = Scroller(new StackPanel());
    ScrollViewer? horizontalViewport;
    ScrollViewer acrossScroll => horizontalViewport ??= Scroller(new StackPanel(), true);
    readonly StackPanel tabColumn = Stack(2), tabRow = Stack(3, true);
    readonly Border spaceButton = new(), bottomTools = new();
    bool ready, quitting, compact, full, savingError, customBar;
    string? overlay;
    int overlayVersion;
    double lastWidth;
    FrameworkElement? tabFocus;
    Guid scrolledTo;
    bool Folded => state.Folded || compact;
    bool Quiet => state.Quiet;
    bool HiddenColumn => Quiet && !state.TopTabs && state.SidebarHidden;
    readonly Border seam = new() { Width = 1, HorizontalAlignment = H.Right, IsHitTestVisible = false };

    void SetQuiet(bool value)
    {
        if (state.Quiet == value || quitting) return;
        state.Quiet = value;
        state.SidebarHidden = false;
        CloseMenu();
        mainMenuView = null;
        tabStyle = null;
        Paint();
        RefreshBlanks();
        LayoutPages();
        if (overlay != null) PlaceOverlay();
        Save();
    }

    public BrowserWindow(Guid id, bool runFirstCheck, SessionStore sessionStore, Task<Session> loadingSession)
    {
        profileId = id;
        runChecks = App.Testing && runFirstCheck;
        store = sessionStore;
        state = loadingSession.GetAwaiter().GetResult();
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
        layout.Add(seam, 0, 0);
        seam.Background = Line;
        side.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
            seam.Visible(Quiet && side.Visibility == Visibility.Visible));
        head.Height = Quiet ? (state.CompactControls ? 34 : 42) : (state.CompactControls ? 40 : 46);
        head.Padding = new(7, 0, customBar ? 146 : 8, 0);
        head.BorderThickness = new(0);
        layoutToggle = head.Add(Tool("\uE700", "Toggle sidebar  Ctrl+S", ToggleLayout), 0);
        back = head.Add(Tool("\uE72B", "Back  Alt+Left", () => Travel(-1)), 1);
        forward = head.Add(Tool("\uE72A", "Forward  Alt+Right", () => Travel(1)), 2);
        refresh = head.Add(Tool("\uE72C", "Reload  Ctrl+R", Reload), 3);
        homeButton = head.Add(Tool("\uE80F", "Home  Alt+Home", GoHome), 4);
        var titleZone = head.Add(GridOf([Star(), Auto, Star()]), 5);
        titleZone.Add(drag, 0, 0, 3);
        var capsule = titleZone.Add(GridOf(), 1);
        location = capsule.Add(Clickable("", "Address  Ctrl+L", () => ShowAddress(), 31));
        copyLink = capsule.Add(Tool("\uE8C8", "Copy address  Ctrl+Shift+L", CopyAddress, 26, 12));
        copyLink.Height = 24;
        copyLink.Padding = new(0);
        copyLink.Margin = new(0, 0, 8, 0);
        copyLink.HorizontalAlignment = H.Right;
        copyLink.RightTapped += (_, e) => { e.Handled = true; AddressActions(); };
        SetupConfirmations();
        location.CornerRadius = new(10);
        location.BorderBrush = ShellEdge;
        location.BorderThickness = new(1);
        location.Margin = new(6, 0, 6, 0);
        location.HorizontalContentAlignment = H.Stretch;
        location.Padding = new(12, 0, 12, 0);
        location.RightTapped += (_, e) => { e.Handled = true; AddressActions(); };
        bookmarkButton = head.Add(Tool("\uE734", "Bookmark page  Ctrl+D", ToggleBookmark), 6);
        shield = head.Add(Tool("\uEA18", "Site protection", SiteMenu), 7);
        downloadButton = head.Add(Tool("\uE896", "Downloads  Ctrl+J", () => ShowPanel("Downloads")), 8);
        addonButton = head.Add(Tool("\uEA86", "Extensions  Ctrl+Shift+E", ToggleAddons), 9);
        appearanceToggle = head.Add(AppearanceButton(), 10);
        profileButton = head.Add(Tool("\uE77B", "Profiles", ShowProfiles), 11);
        more = head.Add(Tool("\uE712", "Menu  Alt+F", MainMenu), 12);
        layout.Add(side, 0, 2);
        side.Add(spaceButton);
        tabsScroll.Content = tabColumn;
        side.Add(tabsScroll, 0, 1);
        side.Add(bottomTools, 0, 2);
        grip = side.Add(new Thumb { Width = 4, Background = Clear, HorizontalAlignment = H.Stretch, VerticalAlignment = V.Stretch, MinHeight = 0, MinWidth = 0, Opacity = 0.01 }, 1);
        Grid.SetRowSpan(grip, 3);
        grip.DragDelta += (_, e) => { if (!Folded) { state.SideWidth = Math.Clamp(state.SideWidth + (state.Layout.SideRight ? -e.HorizontalChange : e.HorizontalChange), 160, 440); side.Width = state.SideWidth; } };
        grip.DragCompleted += (_, _) => { RenderTabs(); Dirty(); };
        layout.Add(strip, 0, 1, 2);
        strip.BorderThickness = new(0, 0, 0, 1);
        layout.Add(stage, 1, 2);
        root.Add(shade);
        shade.Visible(false);
        shade.PointerPressed += (_, e) => { e.Handled = true; Dismiss(); };
        AddLayer(sheet);
        sheet.Visible(false);
        SetupMenus();
        root.Add(toast);
        toast.Visible(false);
        toast.IsHitTestVisible = false;
        toast.HorizontalAlignment = H.Center;
        toast.VerticalAlignment = V.Bottom;
        toast.Margin = new(12, 12, 12, 28);
        toast.Padding = new(16, 10, 16, 10);
        toast.CornerRadius = new(10);
        toast.MaxWidth = 600;
        // Skip initial template work for controls that require a page.
        foreach (var control in new[] { back, forward, refresh, homeButton, copyLink, location,
            bookmarkButton, shield, downloadButton, appearanceToggle }) control.Visible(false);
        Content = root;
        EnableFileDrops();
        SetupToolbarInput();
        foreach (var control in head.Children.OfType<Button>().Append(copyLink)) PressFeedback(control);
        ConfigureToolbar(titleZone);
        head.RightTapped += (_, e) =>
        {
            if (e.Handled || ModalSheet) return;
            e.Handled = true;
            CustomizeLayout("Toolbar");
        };
        root.RequestedTheme = WindowTheme(state.Theme);
        root.ActualThemeChanged += (_, _) => { if (ready && !quitting) Paint(); };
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
            if (Math.Abs(lastWidth - e.NewSize.Width) >= 1)
            {
                int oldBand = ToolbarBand(lastWidth);
                bool oldPrivateLabel = location.Width > 180;
                lastWidth = e.NewSize.Width;
                ResizeBar();
                if (pages.Count != 0 && (oldBand != ToolbarBand(lastWidth) || oldPrivateLabel != (location.Width > 180)))
                    RenderBar();
            }
            if (overlay != null)
                PlaceOverlay();
            if (MenuOpen) PlaceMenu();
        };
        AppWindow.Closing += (_, e) =>
        {
            if (quitting || closeConfirmed || !HasDownloads || launchingSetup) return;
            e.Cancel = true;
            DispatcherQueue.TryEnqueue(() => { if (!quitting) WarnOnClose(null); });
        };
        Closed += (_, _) =>
        {
            quitting = true;
            DismissFind();
            ReleaseDownloads();
            StopUpdateDownload();
            copyTimer.Stop();
            completeTimer.Stop();
            ReleasePress();
            saveTimer.Stop();
            toastTimer.Stop();
            idle.Stop();
            redraw.Stop();
            DiscardReview();
            lifetime.Cancel();
            CloseExtensionView();
            Save();
            foreach (var p in pages.Values)
                p.Dispose();
            pages.Clear();
            onStage.Clear();
            closed.Clear();
            environment = null;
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
        if (Current.IsBlank && pages.GetValueOrDefault(Current.Id)?.Input is { } first)
        {
            // Don't select or replace text the user has already started entering.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!quitting && overlay == null && !MenuOpen && Current.IsBlank &&
                    pages.GetValueOrDefault(Current.Id)?.Input == first &&
                    first.FocusState == FocusState.Unfocused && first.Text.Length == 0)
                    first.Focus(FocusState.Programmatic);
            });
        }
        LaunchCache.Finish();
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, AttachAccelerators))
            AttachAccelerators();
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
            if (Environment.GetEnvironmentVariable("SIFT_TEST_STARTUP") is "base" or "cache")
            {
                await Task.Yield();
                root.UpdateLayout();
                var input = pages.GetValueOrDefault(Current.Id)?.Input;
                bool shown = input is { IsLoaded: true, ActualWidth: > 0, IsEnabled: true };
                App.TraceCheck($"STARTUP read-ahead {LaunchCache.ReadRequested} cache error {LaunchCache.CacheFailed}");
                App.TraceCheck($"TIMING ready {shown} {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms");
                Environment.ExitCode = shown ? 0 : 1;
                Close();
                return;
            }
            await Task.Delay(500);
            if (App.Current.QuickTest != null) await TestQuickStart();
            else await SelfTest();
        }
    }
    void Paint()
    {
        ConfigureToolbar();
        UpdatePalette();
        RefreshAppearance();
        root.Background = SideFill;
        head.Background = SideFill;
        head.BorderBrush = Line;
        side.Background = SideFill;
        side.BorderBrush = Line;
        ApplySidebarSide();
        seam.Visible(Quiet && side.Visibility == Visibility.Visible);
        menuSurface.CornerRadius = new(Quiet ? 10 : 14);
        location.CornerRadius = new(Quiet ? 12 : 10);
        location.BorderThickness = new(Quiet ? 0 : 1);
        location.Height = Quiet ? 28 : 31;
        location.HorizontalContentAlignment = Quiet ? H.Center : H.Stretch;
        foreach (var item in head.Children.OfType<Button>())
        {
            item.Width = Quiet ? 29 : 32;
            item.Height = Quiet ? 28 : 31;
            if (item.Content is FontIcon symbol) symbol.FontSize = Quiet ? 13 : 15;
        }
        strip.Background = SideFill;
        strip.BorderBrush = Line;
        stage.Background = SideFill;
        stage.BorderBrush = ShellEdge;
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
            bar.ButtonPressedBackgroundColor = Line.Color;
            bar.ButtonPressedForegroundColor = Ink.Color;
        }
        ResizeBar();
        RenderTabs();
        if (pages.Count != 0)
        {
            RenderBar();
            Highlight();
        }
    }
    // Width changes between breakpoints only need to resize the address field.
    static int ToolbarBand(double width) => width switch
    {
        < 355 => 0, < 365 => 1, < 425 => 2, < 480 => 3, < 520 => 4,
        < 555 => 5, < 565 => 6, < 600 => 7, < 635 => 8, < 720 => 9, _ => 10
    };
    void ResizeBar()
    {
        head.Height = Quiet ? (state.CompactControls ? 34 : 42) : (state.CompactControls ? 40 : 46);
        head.Padding = new(Quiet ? 9 : 7, 0, customBar ? Math.Max(144, AppWindow.TitleBar.RightInset / Math.Max(1, root.XamlRoot?.RasterizationScale ?? 1) + 5) : 8, 0);
        if (state.Layout.Toolbar != null) { FitToolbar(); return; }
        var available = root.ActualWidth - head.Padding.Left - head.Padding.Right;
        // Reserve the Windows caption buttons and a draggable gap. When
        // browsing, show the real origin without a second boxed text field.
        location.Width = Quiet
            ? Math.Clamp(available - (root.ActualWidth >= 635 ? 8 : root.ActualWidth >= 520 ? 6 : root.ActualWidth >= 425 ? 4 : 3) * 29 - 40, 66, 440)
            : Math.Clamp(available - 32 * (root.ActualWidth >= 720 ? 12 : root.ActualWidth >= 635 ? 10 : root.ActualWidth >= 555 ? 9 : root.ActualWidth >= 520 ? 6 : 5) - 82, 52, 514);
        UpdateCopyAction();
        addonButton.Visible(root.ActualWidth >= 555);
        appearanceToggle.Visible(!Quiet && root.ActualWidth >= 480);
        homeButton.Visible(!Quiet && root.ActualWidth >= 720 && (!Current.IsBlank || state.HomePage.Length != 0));
        QueueToolbarInput();
    }
    void SetToolbarIcon(Button b, string glyph, Brush? color = null)
    {
        if (b.Content is not FontIcon icon)
            return;
        if (icon.Glyph != glyph)
            icon.Glyph = glyph;
        icon.FontSize = Quiet ? 13 : 14;
        icon.Foreground = color ?? Muted;
    }
    void RenderBar()
    {
        if (!ready || quitting)
            return;
        var t = Current;
        var p = pages.GetValueOrDefault(t.Id);
        UpdateProfileButton();
        bool has = !t.IsBlank, loading = p?.Loading == true;
        bool textView = p?.TextMode == true;
        Name(layoutToggle, Quiet && !state.TopTabs ?
            (HiddenColumn ? "Show sidebar  Ctrl+S" : "Hide sidebar  Ctrl+S") : "Toggle sidebar  Ctrl+S");
        SetToolbarIcon(layoutToggle, state.TopTabs ? "\uE8A9" : Folded || HiddenColumn ? "\uE700" : "\uE8A0");
        SetToolbarIcon(more, "\uE712", Quiet ? Muted : Ink);
        SetToolbarIcon(addonButton, "\uEA86", Quiet ? Muted : Ink);
        RefreshDownloadButton();
        var (goBack, goForward) = has && p != null ? PageTravel(p) : (false, false);
        if (state.Layout.Toolbar == null)
        {
            back.Visible(has && !t.Local && root.ActualWidth >= 365);
            forward.Visible(has && !t.Local && root.ActualWidth >= 520);
            homeButton.Visible(!Quiet && root.ActualWidth >= 720 && (has || state.HomePage.Length != 0));
        }
        back.IsEnabled = goBack;
        forward.IsEnabled = goForward;
        back.Opacity = goBack ? 1 : .4;
        forward.Opacity = goForward ? 1 : .4;
        if (state.Layout.Toolbar == null)
        {
            refresh.Visible(has && root.ActualWidth >= 425);
            location.Visible(has && root.ActualWidth >= 355);
            UpdateCopyAction();
            shield.Visible(has && !textView && !t.Local && root.ActualWidth >= 600);
            bookmarkButton.Visible(!Quiet && has && !t.Local && root.ActualWidth >= 565);
        }
        else FitToolbar();
        if (full && exitFull.Child == null) SetupFullScreenExit();
        if (exitFull.Child != null) exitFull.Visible(full);
        if (loading && progress == null)
            progress = head.Add(new ProgressBar { Height = 2, VerticalAlignment = V.Bottom, IsHitTestVisible = false, Visibility = Visibility.Collapsed }, 0, 0, head.ColumnDefinitions.Count);
        if (progress != null && progress.IsIndeterminate != loading)
        {
            progress.IsIndeterminate = loading;
            progress.Visible(loading);
        }
        SetToolbarIcon(back, "\uE72B", Ink);
        SetToolbarIcon(forward, "\uE72A", Ink);
        SetToolbarIcon(homeButton, "\uE80F", Ink);
        if (has) RenderPageDetails(t, p, loading, textView);
    }
    // A blank window needs no WebView2 navigation state or site controls.
    static (bool Back, bool Forward) PageTravel(PageState p)
    {
        if (p.TextMode) return (p.Back.Count > 0, p.Forward.Count > 0);
        var core = p.Core;
        return (core?.CanGoBack == true, core?.CanGoForward == true);
    }
    void RenderPageDetails(BrowserTab t, PageState? p, bool loading, bool textView)
    {
        bool protect = !textView && p != null && Protects(p, p.SiteHost ?? "");
        SetToolbarIcon(refresh, loading && !t.Local ? "\uE711" : "\uE72C", Ink);
        Name(refresh, loading && !t.Local ? "Stop loading  Esc" : "Reload  Ctrl+R");
        SetToolbarIcon(shield, "\uEA18", protect ? Good : Muted);
        var marked = !t.Local && state.Bookmarks.Any(x => x.Url == t.Url);
        SetToolbarIcon(bookmarkButton, marked ? "\uE735" : "\uE734", marked ? Accent : Ink);
        Name(bookmarkButton, marked ? "Remove bookmark  Ctrl+D" : "Bookmark page  Ctrl+D");
        location.Background = Quiet ? Ground : Tile;
        bool insecure = t.Url.StartsWith("http:", StringComparison.OrdinalIgnoreCase);
        if (addressTitle == null || addressIcon == null || privateLabel == null)
        {
            var info = GridOf([Auto, Star(), Auto]);
            addressIcon = info.Add(Icon("", 13));
            addressTitle = info.Add(Text("", 13), 1);
            addressTitle.Margin = new(8, 0, 4, 0);
            privateLabel = info.Add(Text("Private", 11, Muted, true), 2);
            location.Content = info;
        }
        addressIcon.Glyph = t.Local ? FileGlyph(t.LocalPath!) : insecure ? "\uE7BA" : t.Private ? "\uE72E" : textView ? "\uE736" : "\uE774";
        addressIcon.Foreground = insecure ? Warning : Muted;
        string caption = t.Local ? "Local file  ·  " + t.Label : Navigation.Authority(t.Url);
        if (textView) caption = "Text view  ·  " + caption;
        if (insecure) caption = "HTTP  ·  " + caption;
        addressIcon.Visible(!Quiet || t.Local || insecure || t.Private || textView);
        addressTitle.FontSize = Quiet ? 12.5 : 13;
        addressTitle.Margin = Quiet ? new(5, 0, 5, 0) : new(8, 0, 4, 0);
        addressTitle.Text = caption;
        addressTitle.Foreground = Quiet && !insecure ? Muted : Ink;
        privateLabel.Visible(t.Private && location.Width > 180);
        privateLabel.Foreground = Muted;
        Name(location, t.Local ? "Local file  ·  " + t.Label : t.Url);
        Name(shield, $"Site protection · {p?.Blocked ?? 0} blocked");
    }
    FontIcon? addressIcon;
    TextBlock? addressTitle, privateLabel;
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
    // Icons, playback and sleep state are transient. Coalesce their paint
    // requests without scheduling a profile write or delaying a pending one.
    void RequestRedraw()
    {
        if (!quitting && !redraw.IsEnabled)
            redraw.Start();
    }
    void Changed()
    {
        RequestRedraw();
        Dirty();
    }
    void Rebuild()
    {
        DismissFind();
        Dismiss(false);
        RenderTabs();
        LayoutPages();
        Dirty();
    }
    void Select(BrowserTab tab)
    {
        var previous = Here.Active;
        Here.Select(tab, true);
        DismissFind();
        Dismiss(false);
        // A background favicon or progress refresh can keep its scheduled
        // redraw. RefreshSelection still checks the layout, order and split.
        if (!quitting && ready && Here.Active == tab.Id &&
            Here.Panes.Count == 0 && onStage.Count == 1 && onStage[0] is { Disposed: false } old &&
            old.Tab.Id == previous && previous != tab.Id && pages.TryGetValue(tab.Id, out var next) &&
            next.Tab == tab && !next.Disposed && RefreshSelection(old.Tab, tab))
        {
            old.LastHidden = DateTimeOffset.Now;
            old.Frame.Visible(false);
            onStage[0] = next;
            EnsureBlank(next);
            next.Frame.Visible(true);
            Wake(next);
            FocusPage(next);
            // Identical start tabs have the same toolbar and download scope.
            if (!old.Tab.IsBlank || !tab.IsBlank || old.Tab.Private != tab.Private ||
                old.Tab.Label != tab.Label || old.Loading != next.Loading)
                RenderBar();
        }
        else
        {
            RenderTabs();
            LayoutPages();
        }
        Dirty();
    }
    void NewTab(string url = "", bool? priv = null, bool focus = true)
    {
        if (url != "" && !Navigation.Web(url))
            return;
        Here.Add(url, priv ?? (state.PrivateByDefault || Current.Private), focus);
        if (focus)
        {
            Rebuild();
            if (url == "")
                ShowAddress();
        }
        else
            Changed();
    }
    void CloseTab(BrowserTab tab, bool confirmed = false)
    {
        if (quitting) return;
        var g = state.Spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (g == null)
            return;
        if (!confirmed && (pages.GetValueOrDefault(tab.Id)?.Downloads > 0 ||
            tab.Private && direct.Keys.Any(item => item.Private) && !state.All.Any(t => t != tab && t.Private)))
        {
            WarnOnClose(tab);
            return;
        }
        // Keep the profile and its sign-ins alive after closing the last page.
        // A second close on the empty start tab is an explicit window close.
        if (g.Tabs.Count == 1 && tab.IsBlank && !tab.Pinned && state.Spaces.Count == 1 &&
            tab.Private == state.PrivateByDefault && !HasDownloads && updateRequest == null && updateZip == null &&
            !verifyingUpdate && !launchingSetup && !App.Testing)
        {
            Close();
            return;
        }
        int gap = g == Here && !tab.Pinned ? g.Tabs.IndexOf(tab) : -1;
        RemovePage(g, tab);
        Rebuild();
        SettleGap(gap);
    }
    void RemovePage(Space g, BrowserTab tab)
    {
        if (!tab.Private && !tab.IsBlank && !tab.Local)
        {
            closed.Insert(0, (tab, g.Tabs.IndexOf(tab)));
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
    }
    void Undo()
    {
        if (closed.Count == 0)
        {
            Notify("No recently closed tabs");
            return;
        }
        RestoreTab(closed[0].Tab);
    }
    void RestoreTab(BrowserTab tab)
    {
        int match = closed.FindIndex(entry => entry.Tab == tab);
        if (match < 0 || tab.Private || tab.Local || !Navigation.Web(tab.Url)) return;
        var (t, index) = closed[match];
        closed.RemoveAt(match);
        int pinned = Here.Tabs.TakeWhile(tab => tab.Pinned).Count();
        int position = t.Pinned ? Math.Clamp(index, 0, pinned) : Math.Clamp(index, pinned, Here.Tabs.Count);
        Here.Tabs.Insert(position, t);
        Select(t);
    }
    void ToggleLayout()
    {
        if (Quiet && !state.TopTabs)
        {
            // Like Search's fold command, make the entire column available
            // to the page. Restore its previous width, pins and scroll position.
            state.SidebarHidden = !state.SidebarHidden;
            scrolledTo = Guid.Empty;
        }
        else if (state.TopTabs)
        {
            state.SidebarHidden = false;
            state.TopTabs = false;
            state.Folded = false;
        }
        else if (compact)
            state.TopTabs = true;
        else
            state.Folded = !state.Folded;
        Rebuild();
        AnimateLayout();
    }
    void ToggleBookmark()
    {
        if (Current.IsBlank || Current.Local)
            return;
        state.ToggleBookmark(Current);
        Notify(state.Bookmarks.Any(b => b.Url == Current.Url) ? "Bookmark added" : "Bookmark removed");
        if (state.ShowRecent) RefreshBlanks();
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
        AnimateLayout();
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
        stage.Margin = full || Quiet ? new(0) : new(state.TopTabs || state.Layout.SideRight ? 7 : 0, 0, state.TopTabs || !state.Layout.SideRight ? 7 : 0, 7);
        stage.BorderThickness = new(full || Quiet ? 0 : 1);
        stage.CornerRadius = new(full || Quiet ? 0 : 12);
        bool single = visible.Length == 1;
        if (!single || stage.ColumnDefinitions.Count != 1)
        {
            foreach (var divider in dividers)
                stage.Children.Remove(divider);
            dividers.Clear();
            stage.ColumnDefinitions.Clear();
            if (single) stage.ColumnDefinitions.Add(new() { Width = Star() });
        }
        foreach (var p in onStage)
        {
            if (!p.Disposed && !visible.Contains(p.Tab))
            {
                p.LastHidden = DateTimeOffset.Now;
                p.Frame.Visible(false);
                Grid.SetColumn(p.Frame, 0);
            }
        }
        onStage.Clear();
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
            if (!single) stage.ColumnDefinitions.Add(new() { Width = Star(Here.Widths.Count == visible.Length ? Here.Widths[i] : 1) });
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
            else EnsureBlank(page);
            onStage.Add(page);
            if (Grid.GetColumn(page.Frame) != 2 * i) Grid.SetColumn(page.Frame, 2 * i);
            page.Frame.Visible(true);
            if (page.Sleeping) Wake(page);
        }
        Highlight();
        if (pages.TryGetValue(Here.Active, out var active)) FocusPage(active);
        RenderBar();
    }
    void EnsureBlank(PageState page)
    {
        if (page.Tab.IsBlank && (page.Input == null || (state.ShowRecent && !page.Tab.Private && page.RecentChanged(state))))
            Blank(page);
    }
    void FocusPage(PageState active)
    {
        if (overlay != null) return;
        if (active.View != null && active.Article == null)
            active.View.Focus(FocusState.Programmatic);
        if (active.Tab.IsBlank)
            active.Input?.Focus(FocusState.Programmatic);
    }
    bool returnToCompact;
    void FlipTabPosition()
    {
        if (ModalSheet) return;
        if (!state.TopTabs) returnToCompact = state.Folded;
        ChooseLayout(state.TopTabs ? returnToCompact ? CompactLayout : state.Layout.SideRight ? RightLayout : LeftLayout : TopLayout);
        if (overlay != null) PlaceOverlay();
    }
    void StepPane(int direction)
    {
        if (overlay != null || Here.Panes.Count < 2) return;
        int i = Here.Panes.IndexOf(Current.Id);
        if (i < 0) return;
        var target = Here.Panes[(i + direction + Here.Panes.Count) % Here.Panes.Count];
        if (!pages.TryGetValue(target, out var page) || page.Disposed || !onStage.Contains(page)) return;
        FocusPane(page.Tab);
        RenderTabs();
        RenderBar();
        FocusPage(page);
        if (!page.Tab.IsBlank && (page.View == null || page.Article != null) &&
            FocusManager.FindFirstFocusableElement(page.Body) is Control first)
            first.Focus(FocusState.Programmatic);
    }
    void FocusPane(BrowserTab t)
    {
        if (quitting || Current == t || !Here.Panes.Contains(t.Id))
            return;
        DismissFind();
        Here.Select(t);
        Highlight();
        Changed();
    }
    void Highlight()
    {
        foreach (var p in onStage)
        {
            if (p.Disposed) continue;
            var thickness = Here.Panes.Contains(p.Tab.Id) ? 1 : 0;
            if (p.Frame.BorderThickness.Left != thickness) p.Frame.BorderThickness = new(thickness);
            if (thickness != 0) p.Frame.BorderBrush = Current == p.Tab ? Accent : Line;
        }
    }
}
