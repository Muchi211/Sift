namespace Sift;

internal sealed partial class BrowserWindow
{
    void ShowPanel(string type)
    {
        if (type == "Downloads") { ShowDownloads(); return; }
        if (type == "Settings") { ShowSettings(); return; }
        var panel = GridOf(null, [Auto, Auto, Star()]);
        var top = GridOf([Star(), Auto]);
        top.Padding = new(20, 14, 13, 10);
        top.Add(Text(type, 20, Ink, true));
        var x = top.Add(Tool("\uE711", "Close panel", () => Dismiss()), 1);
        panel.Add(top);
        var content = Stack(10);
        content.Margin = new(20, 6, 18, 20);
        var search = new TextBox { PlaceholderText = "Search " + type.ToLowerInvariant(), Margin = new(18, 3, 18, 10), IsSpellCheckEnabled = false, MaxLength = 255 };
        Name(search, "Search " + type, false);
        var scroll = panel.Add(Scroller(content), 0, 2);
        if (type == "Shortcuts")
        {
            panel.Add(search, 0, 1);
            foreach (var action in keys)
            {
                var line = GridOf([Star(), Auto]);
                line.Add(Text(action.Action, 13));
                line.Add(Text(action.Keys, 12, Muted, true), 1);
                line.Tag = action.Action + " " + action.Keys;
                content.Children.Add(line);
            }
            search.TextChanged += (_, _) =>
            {
                foreach (var line in content.Children.OfType<Grid>())
                    line.Visible(((string)line.Tag).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
                scroll.ChangeView(null, 0, null, true);
            };
            Pop(type, panel, x);
            return;
        }
        panel.Add(search, 0, 1);
        bool history = type == "History";
        int take = 50;
        bool allClosed = false;
        void List()
        {
            content.Children.Clear();
            bool Match(string s) => s.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
            var collection = history ? state.History : state.Bookmarks;
            // The undo list is intentionally in memory only. Never disclose
            // regular-session titles on the private start page.
            bool showingClosed = false;
            if (history && !Current.Private && closed.Count != 0)
            {
                var recent = closed.Select(e => e.Tab).Where(t => CanBookmarkTab(t) &&
                    (Match(t.Label) || Match(t.Url))).ToArray();
                if (recent.Length > 0)
                {
                    showingClosed = true;
                    var heading = GridOf([Star(), Auto]);
                    heading.Add(Text("Recently closed", 14, Ink, true));
                    heading.Add(Text("This window", 11.5, Muted), 1);
                    content.Children.Add(heading);
                    foreach (var tab in recent.Take(allClosed ? recent.Length : 3))
                    {
                        var row = GridOf([Star(), Auto]);
                        var details = Stack(2);
                        details.Children.Add(Text(tab.Label, 13, Ink, true));
                        details.Children.Add(Text(Navigation.Authority(tab.Url), 11.5, Muted));
                        var open = row.Add(Clickable(details, "Restore " + tab.Label, () => RestoreTab(tab), 44));
                        open.HorizontalContentAlignment = H.Stretch;
                        row.Add(Tool("\uE711", "Forget " + tab.Label, () =>
                        {
                            closed.RemoveAll(t => t.Tab == tab);
                            List();
                        }, 28, 11), 1);
                        content.Children.Add(row);
                    }
                    if (recent.Length > 3)
                        content.Children.Add(RowLink(allClosed ? "\uE70E" : "\uE70D", allClosed ? "Show fewer" :
                            $"Show all {recent.Length} closed tabs", "", () => { allClosed = !allClosed; List(); }));
                    content.Children.Add(Rule());
                }
            }
            if (!history)
                content.Children.Add(RowLink("\uE710", "Add a bookmark", "", () => BookmarkEditor(null)));
            else if (!state.Remember)
                content.Children.Add(RowLink("\uE713", "History is off", "Settings", () => ShowSettings(PreferencesPage.Browsing)));
            var links = collection.Where(l => Match(l.Title) || Match(l.Url)).ToList();
            if (links.Count == 0 && !showingClosed)
                content.Children.Add(Prose(search.Text != "" ? "No matches" : history ?
                state.Remember ? "Pages from regular tabs will appear here." : "History is off in this profile. Private tabs are never added." : "Press Ctrl+D on a page to bookmark it."));
            foreach (var l in links.Take(take))
            {
                var row = GridOf([Star(), Auto, Auto]);
                var body = GridOf([Px(24), Star()]);
                body.Add(Monogram(l.Title, 21));
                var desc = body.Add(Stack(2), 1);
                desc.Margin = new(9, 0, 1, 0);
                desc.VerticalAlignment = V.Center;
                desc.Children.Add(Text(l.Title, 13));
                desc.Children.Add(Text(Navigation.Authority(l.Url) + (history ? "   ·   " + l.When.LocalDateTime.ToString("dd MMM, HH:mm") : ""), 11.5, Muted));
                var open = row.Add(Clickable(body, l.Url, () => Go(l.Url), 45));
                open.Padding = new(4, 1, 4, 1);
                open.HorizontalContentAlignment = H.Stretch;
                open.RightTapped += (_, e) =>
                {
                    e.Handled = true;
                    var m = new SiftMenu();
                    m.Option("Open in new tab", () => NewTab(l.Url, Current.Private));
                    m.Option("Open in private tab", () => NewTab(l.Url, true), "\uE72E");
                    if (!history) m.Option("Edit bookmark", () => BookmarkEditor(l), "\uE70F");
                    m.Option("Copy address", () => CopyText(l.Url));
                    OpenMenu(m, open, "Link options");
                };
                if (!history) row.Add(Tool("\uE70F", "Edit " + l.Title, () => BookmarkEditor(l), 28, 13), 1);
                row.Add(Tool("\uE711", "Remove " + l.Title, () => { collection.Remove(l); Save(true); List(); RefreshBlanks(); RenderBar(); }, 26, 11), 2);
                content.Children.Add(row);
            }
            if (links.Count > take)
                content.Children.Add(LabelButton("Show more", () => { take += 50; List(); }));
            if (history && (collection.Count > 0 || showingClosed))
            {
                content.Children.Add(Rule());
                var clear = LabelButton("Clear history…", () => { });
                clear.Click += (_, _) =>
                {
                    SiftMenu m = new();
                    m.Option("Clear Sift history and closed tabs", () => { collection.Clear(); closed.Clear(); Save(true); List(); RefreshBlanks(); });
                    OpenMenu(m, clear, "Confirm");
                };
                content.Children.Add(clear);
            }
        }
        search.TextChanged += (_, _) => { take = 50; List(); scroll.ChangeView(null, 0, null, true); };
        List();
        Pop(type, panel, search);
    }
    void RefreshBlanks()
    {
        foreach (var p in pages.Values.Where(p => p.Tab.IsBlank))
            Blank(p);
    }
    Button ChoiceButton(string label, string[] options, string selected, Action<string> changed)
    {
        var row = GridOf([Star(), Auto, Auto]);
        row.Add(Text(label, 13, Ink));
        var current = row.Add(Text(selected, 13, Muted), 1);
        current.MaxWidth = 178;
        row.Add(Icon("\uE70D", 11, Muted), 2).Margin = new(10, 0, 2, 0);
        Button choice = null!;
        choice = Clickable(row, label, () =>
        {
            var menu = new SiftMenu();
            foreach (var item in options)
                menu.Option(item, () =>
                {
                    if (current.Text == item) return;
                    current.Text = item;
                    AutomationProperties.SetItemStatus(choice, item);
                    changed(item);
                }, current.Text == item ? "\uE73E" : null);
            OpenMenu(menu, choice, label);
        }, 36, false);
        choice.HorizontalContentAlignment = H.Stretch;
        choice.Background = Tile;
        AutomationProperties.SetItemStatus(choice, selected);
        return choice;
    }
    // Port of Search's Settings.swift card. A rail and a single scroll surface
    // share one row index, so search results always contain the live controls.
    enum PreferencesPage { General, Tabs, Browsing, Privacy, Extensions, About }
    sealed record SettingsRow(FrameworkElement Control, Border? Divider, TextBlock? Note, string Words);
    sealed record SettingsSection(int Page, string Keywords, StackPanel Body, List<SettingsRow> Rows);

    void ShowSettings(PreferencesPage initial = PreferencesPage.General, string initialQuery = "")
    {
        (string Name, string Icon)[] pagesList =
        [
            ("General", "\uE713"), ("Tabs", "\uE8A9"), ("Browsing", "\uE774"),
            ("Privacy", "\uE72E"), ("Extensions", "\uEA86"), ("About", "\uE946")
        ];
        var panel = GridOf([Px(196), Star()], [Px(48), Auto, Star()]);
        panel.VerticalAlignment = V.Stretch;
        var rail = panel.Add(new Border { Background = Tile, BorderBrush = Line, BorderThickness = new(0, 0, 1, 0) });
        Grid.SetRowSpan(rail, 3);
        var title = panel.Add(Text("Settings", 13, Ink, true));
        title.Margin = new(18, 7, 0, 0);
        var search = panel.Add(new TextBox
        {
            PlaceholderText = "Find a setting", Text = initialQuery,
            MinHeight = 28, Height = 30, FontSize = 12.5, Padding = new(9, 3, 5, 3),
            CornerRadius = new(8), Background = Ground, BorderBrush = Line,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, MaxLength = 255
        }, 0, 1);
        Name(search, "Find a setting", false);
        var links = Stack(2);
        links.Margin = new(8, 0, 8, 12);
        panel.Add(Scroller(links), 0, 2);
        var header = panel.Add(GridOf([Auto, Star(), Auto]), 1);
        header.Margin = new(24, 6, 12, 0);
        header.ColumnSpacing = 10;
        var mark = header.Add(Icon(pagesList[(int)initial].Icon, 15));
        var caption = header.Add(Text("", 17, Ink, true), 1);
        header.Add(Tool("\uE711", "Close panel", () => Dismiss()), 2);
        var content = Stack(20);
        content.Margin = new(24, 8, 24, 24);
        var scroll = panel.Add(Scroller(content), 1, 1);
        Grid.SetRowSpan(scroll, 2);

        var sections = new List<SettingsSection>();
        StackPanel card = null!;
        void Group(PreferencesPage page, string heading)
        {
            var section = Stack(7);
            section.Children.Add(Text(heading, 13, Ink, true));
            card = Stack();
            card.Background = Ground;
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            card.CornerRadius = new(10);
            section.Children.Add(card);
            sections.Add(new((int)page, pagesList[(int)page].Name + " " + heading, section, []));
            content.Children.Add(section);
        }
        void Add(FrameworkElement control, string words, string? note = null)
        {
            Border? rule = null;
            if (card.Children.Count != 0)
            {
                rule = Rule();
                rule.Margin = new(0);
                card.Children.Add(rule);
            }
            control.Margin = control is TextBlock ? new(14, 10, 14, 10) : new(6, 2, 6, 2);
            card.Children.Add(control);
            TextBlock? detail = null;
            if (note != null)
            {
                detail = Prose(note, 12);
                detail.Margin = new(14, 0, 14, 10);
                card.Children.Add(detail);
            }
            var section = sections[^1];
            section.Rows.Add(new(control, rule, detail, $"{section.Keywords} {words} {note}"));
        }
        void Link(string glyph, string name, string hint, Action jump, string? note = null)
        {
            var button = RowLink(glyph, name, hint, jump);
            if (button.Content is Grid line && line.Children.LastOrDefault() is TextBlock extra && Grid.GetColumn(extra) == 2)
                extra.MaxWidth = 135;
            Add(button, name + " " + hint, note);
        }
        void Pick(string label, string[] options, string selected, Action<string> set, string? note = null)
        {
            var button = ChoiceButton(label, options, selected, value => { set(value); Dirty(); });
            button.Background = Clear;
            Add(button, label + " " + string.Join(' ', options), note);
        }
        void Switch(string name, bool value, Action<bool> update, string? note = null)
        {
            var row = GridOf([Star(), Auto]);
            var toggle = row.Add(new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 0, Width = 52 }, 1);
            Name(toggle, name, false);
            toggle.Toggled += (_, _) => { update(toggle.IsOn); Dirty(); };
            var button = row.Add(Clickable(Prose(name, 13, Ink), name, () => toggle.IsOn = !toggle.IsOn, double.NaN, false));
            button.HorizontalContentAlignment = H.Stretch;
            button.MinHeight = 34;
            button.Padding = new(8, 2, 6, 2);
            button.IsTabStop = false;
            Add(row, name, note);
        }
        Group(PreferencesPage.General, "Appearance");
        Add(AppearanceOptions(), "Color theme Light Dark System Windows");
        Pick("Animations", ["Smooth", "Quick", "Off"], MotionPreference, ChangeMotion,
            "Windows animation settings take priority. Battery saver uses Quick.");
        Switch("Show full toolbar", !Quiet, v => SetQuiet(!v));
        Link("\uE90C", "Customize layout", "Drag and drop", () => CustomizeLayout("Toolbar"));
        Link("\uE771", "Customize start page", EffectiveStartColor, ShowStartOptions);
        Group(PreferencesPage.General, "Browser");
        Switch("Quick Start", App.Current.QuickStartEnabled, value =>
        {
            if (!App.Current.ChangeQuickStart(value))
            {
                ShowPanel("Settings");
                Notify("Could not save Quick Start. Check storage permissions.");
            }
        }, "For all profiles. Close all windows to end browsing and keep Sift ready in the Windows tray for 10 minutes. Right-click the tray icon to exit sooner.");
        Link("\uE774", "Default browser", DefaultBrowserStatus(), OpenDefaultApps);
        Pick("Search engine", Navigation.Engines.Keys.ToArray(), state.Engine, v => { state.Engine = v; RefreshBlanks(); });
        Link("\uE80F", "Home page", state.HomePage.Length == 0 ? "New tab" : Navigation.Clean(Navigation.Authority(state.HomePage), 18), HomeEditor);
        Link("\uE77B", "Profiles", Navigation.Clean(Profile.Name, 12), ShowProfiles);
        Link("\uE895", "Check for updates", InstalledVersion.ToString(), OpenUpdates);
        Link("\uE774", "Connection check", "", ConnectionPanel);

        Group(PreferencesPage.Tabs, "Tab layout");
        Pick("Tab position", [LeftLayout, RightLayout, CompactLayout, TopLayout], ChosenLayout, ChooseLayout);
        Link("\uE90C", "Arrange buttons", "New tab and sidebar", () => CustomizeLayout("Tabs"));
        Switch("Compact controls", state.CompactControls, SetCompactControls);
        Link("\uE80F", "Start page and shortcuts", state.SimpleStart ? "Search only" : "Essentials", ShowStartOptions);
        Group(PreferencesPage.Tabs, "Startup and memory");
        if (!state.PrivateByDefault)
            Switch("Reopen regular tabs at startup", state.Restore, v =>
            {
                state.Restore = v;
                if (!v) Save(true);
            });
        else
            Add(Prose("Tab restore is off while new tabs are private by default.", 12), "Tab restore private default");
        var delays = new Dictionary<string, int> { { "Never", 0 }, { "1 minute", 1 }, { "5 minutes", 5 }, { "15 minutes", 15 }, { "30 minutes", 30 }, { "1 hour", 60 } };
        Pick("Sleep idle tabs", delays.Keys.ToArray(), delays.First(kv => kv.Value == state.SleepMinutes).Key, v =>
        {
            state.SleepMinutes = delays[v];
            if (state.SleepMinutes == 0)
                foreach (var p in pages.Values)
                    Wake(p);
        }, "Pinned pages, active downloads and tabs playing audio stay awake.");

        Group(PreferencesPage.Browsing, "Reading");
        Switch("Open new tabs in text view", state.TextFirst, v => { state.TextFirst = v; RefreshBlanks(); },
            "Text view loads public text and links without scripts, sign-ins or video.");
        Group(PreferencesPage.Browsing, "Downloads");
        Switch("Ask where to save each download", state.AskDownloadFolder, v => state.AskDownloadFolder = v);
        Link("\uE896", "Downloads", "Ctrl+J", ShowDownloads,
            "Clearing the list for this session leaves your files on disk.");
        Group(PreferencesPage.Browsing, "History and bookmarks");
        Switch("Remember browsing history", state.Remember, v => state.Remember = v,
            "Sift keeps a list of regular pages when enabled. WebView2 can still retain site data in regular tabs.");
        Link("\uE81C", "Manage history", "Ctrl+H", () => ShowPanel("History"));
        Link("\uE734", "Manage bookmarks", "", () => ShowPanel("Bookmarks"));

        Group(PreferencesPage.Privacy, "Browsing data");
        Switch("New tabs private by default", state.PrivateByDefault, v =>
        {
            state.PrivateByDefault = v;
            if (v) { state.Restore = false; Save(true); }
            DispatcherQueue.TryEnqueue(() =>
            {
                if (sheet.Child == panel) ShowSettings(PreferencesPage.Privacy, search.Text);
            });
            Notify(v ? "New tabs will be private. Existing tabs stay as they are." : "New tabs will use this profile's normal sign-ins.");
        }, "Regular tabs remember site sign-ins. Ctrl+Shift+N opens a private tab. Bookmarks, pins and downloaded files stay on this PC.");
        Link("\uE74D", "Clear browsing data", "Ctrl+Shift+Del", DataPanel);
        Switch("Strict tracking prevention", state.StrictTracking, v =>
        {
            state.StrictTracking = v;
            foreach (var tab in pages.Values)
                if (tab.Core != null)
                    SetTracking(tab.Core);
        });
        Group(PreferencesPage.Privacy, "Site permissions");
        Switch("Block website permission requests", state.BlockPermissions, v => state.BlockPermissions = v,
            "Block prompts for camera, microphone, location and other devices. Turn off to let WebView2 handle each request.");
        Group(PreferencesPage.Privacy, "Content blocking");
        Switch("Block ads and trackers", state.ShieldOn, v => { state.ShieldOn = v; RenderBar(); Notify("Reload open pages to apply all changes."); },
            "Check domains locally in both regular and private tabs.");
        Switch("YouTube ad controls", state.YouTubeProtection, v => { state.YouTubeProtection = v; Notify("Reload YouTube tabs to apply the change."); },
            "Hide ad placements, mute detected video ads and select Skip when available. Some ads may still play.");
        if (state.Exceptions.Count > 0)
            Add(LabelButton($"Reset site exceptions ({state.Exceptions.Count})", () =>
            {
                state.Exceptions.Clear();
                Dirty();
                RenderBar();
                ShowSettings(PreferencesPage.Privacy, search.Text);
            }), "Reset site exceptions");

        Group(PreferencesPage.Extensions, "Extensions");
        Link("\uEA86", "Manage extensions", "Ctrl+Shift+E", ShowAddons);
        Link("\uEA18", "uBlock Origin", "Manage", ShowExtensions);
        Link("\uE767", "NoMusic", "Ctrl+Alt+F", ShowNoMusic);
        Link("\uE890", "HaramBlur", "Ctrl+Alt+B", ShowHaramBlur);
        Group(PreferencesPage.Extensions, "Passwords");
        Link("\uE72E", "iCloud Passwords", "Ctrl+Shift+P", OpenPasswords,
            "Opens Apple’s Windows app for manual use. Sift cannot read or fill your iCloud passwords.");

        Group(PreferencesPage.About, "Sift for Windows");
        Link("\uE765", "Keyboard shortcuts", "", () => ShowPanel("Shortcuts"));
        Link("\uE946", "Privacy and licenses", "", ShowNotices,
            $"Preview {InstalledVersion} · Independent Windows adaptation of Search by Office Commun. Built with WinUI 3 and Microsoft Edge WebView2.");
        var engine = pages.GetValueOrDefault(Current.Id)?.Core?.Environment.BrowserVersionString;
        Add(Prose("Sessions and preferences stay in your Windows profile. Sift has no analytics or cloud sync. The embedded browser and websites have their own data policies.", 12),
            "Data policies analytics cloud sync sessions", engine != null ? "WebView2 " + engine : null);

        var empty = Prose("No matching settings.");
        content.Children.Add(empty);
        var choices = new List<(Button Button, FontIcon Mark, TextBlock Name, TextBlock Count)>();
        int active = (int)initial;
        bool compactRail = false;
        void Filter()
        {
            string query = search.Text.Trim();
            bool finding = query.Length > 0;
            var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int[] counts = new int[pagesList.Length];
            foreach (var section in sections)
            {
                bool found = false;
                foreach (var row in section.Rows)
                {
                    bool show = finding ? terms.All(term => row.Words.Contains(term, StringComparison.OrdinalIgnoreCase)) : active == section.Page;
                    row.Divider?.Visible(show && found);
                    row.Control.Visible(show);
                    row.Note?.Visible(show);
                    if (!show) continue;
                    counts[section.Page]++;
                    found = true;
                }
                section.Body.Visible(found);
            }
            empty.Visible(counts.Sum() == 0);
            mark.Glyph = finding ? "\uE721" : pagesList[active].Icon;
            caption.Text = finding ? "Results for “" + query + "”" : pagesList[active].Name;
            for (int i = 0; i < choices.Count; i++)
            {
                var c = choices[i];
                bool on = !finding && i == active;
                c.Button.Background = on ? Ground : Clear;
                c.Button.BorderBrush = on ? Line : Clear;
                c.Name.Foreground = c.Mark.Foreground = on ? Ink : Muted;
                c.Count.Text = finding && counts[i] > 0 ? counts[i].ToString() : "";
                c.Count.Visible(!compactRail && c.Count.Text.Length > 0);
                AutomationProperties.SetItemStatus(c.Button, on ? "Selected" : c.Count.Text);
            }
            scroll.ChangeView(null, 0, null, true);
        }
        for (int i = 0; i < pagesList.Length; i++)
        {
            int n = i;
            if (n == (int)PreferencesPage.Privacy || n == (int)PreferencesPage.About)
                links.Children.Add(Rule());
            var line = GridOf([Px(16), Star(), Auto]);
            line.ColumnSpacing = 9;
            var glyph = line.Add(Icon(pagesList[n].Icon, 12, Muted));
            var name = line.Add(Text(pagesList[n].Name, 13), 1);
            var count = line.Add(Text("", 11, Muted), 2);
            var choose = Clickable(line, pagesList[n].Name + " settings", () =>
            {
                active = n;
                if (search.Text.Length > 0) search.Text = "";
                else Filter();
            }, 30);
            choose.HorizontalContentAlignment = H.Stretch;
            choose.Padding = new(10, 0, 10, 0);
            choose.CornerRadius = new(8);
            choose.BorderThickness = new(1);
            choices.Add((choose, glyph, name, count));
            links.Children.Add(choose);
        }
        // Retain the same controls and focus when a window is too narrow for the rail.
        void ResizeRail(bool small)
        {
            compactRail = small;
            panel.ColumnDefinitions[0].Width = Px(small ? 56 : 196);
            title.Visible(!small);
            rail.Margin = new(0, small ? 48 : 0, 0, 0);
            Grid.SetRow(search, small ? 0 : 1);
            Grid.SetColumnSpan(search, small ? 2 : 1);
            search.Margin = small ? new(12, 5, 54, 4) : new(9, 0, 9, 12);
            mark.Visible(!small);
            caption.Visible(!small);
            header.HorizontalAlignment = small ? H.Right : H.Stretch;
            content.Margin = small ? new(10, 6, 10, 16) : new(24, 8, 24, 24);
            foreach (var c in choices)
            {
                c.Name.Visible(!small);
                c.Count.Visible(!small && c.Count.Text.Length > 0);
                ((Grid)c.Button.Content).ColumnSpacing = small ? 0 : 9;
            }
        }
        panel.SizeChanged += (_, e) =>
        {
            if (compactRail != (e.NewSize.Width < 590)) ResizeRail(e.NewSize.Width < 590);
        };
        search.TextChanged += (_, _) => Filter();
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && search.Text.Length > 0 && !MenuOpen)
            {
                search.Text = "";
                e.Handled = true;
            }
            if (e.Key == Key.F && KeyboardModifiers() == VirtualKeyModifiers.Control)
            {
                search.Focus(FocusState.Programmatic);
                search.SelectAll();
                e.Handled = true;
            }
        };
        ResizeRail(root.ActualWidth < 618);
        Filter();
        Pop("Settings", panel, search);
    }

    bool clearing;
    void DataPanel()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 13, 8);
        title.Add(Text("Clear browsing data", 19, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        var body = Stack(12);
        body.Margin = new(20, 8, 20, 20);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Prose("Only the " + Profile.Name + " profile is affected. Bookmarks, pins, downloaded files and other profiles stay as they are.", 13, Ink));
        body.Children.Add(Rule());
        body.Children.Add(Text("Sift activity", 14, Ink, true));
        body.Children.Add(Prose("Clear the history list and recently closed tabs. Turn off tab restore and replace its backup. Open tabs stay open.", 13));
        var activity = LabelButton("Clear Sift activity", () => { });
        activity.Click += (_, _) =>
        {
            SiftMenu confirm = new();
            confirm.Option("Clear activity in " + Profile.Name, () =>
            {
                ClearActivity();
                if (!savingError)
                    Notify("Sift activity cleared for " + Profile.Name + ".");
            });
            OpenMenu(confirm, activity, "Confirm");
        };
        body.Children.Add(activity);
        body.Children.Add(Rule());
        body.Children.Add(Text("Regular browsing data", 14, Ink, true));
        body.Children.Add(Prose("Clear WebView2 cookies, site storage, cache and browsing and download history. This signs you out of websites. Open sites may save new data.", 13));
        var clear = LabelButton("Clear website data", () => { });
        var status = Prose(clearing ? "A request is in progress." : "", 13);
        clear.Click += (_, _) =>
        {
            SiftMenu confirm = new();
            confirm.Option("Clear website data and sign out", async () =>
            {
                if (clearing || quitting)
                    return;
                clear.IsEnabled = false;
                clearing = true;
                status.Foreground = Muted;
                status.Text = "Clearing regular browsing data.";
                try
                {
                    var core = pages.Values.FirstOrDefault(p => !p.Tab.Private && p.Core != null)?.Core ?? await ExtensionCore();
                    if (core.Profile.IsInPrivateModeEnabled || !string.Equals(core.Profile.ProfileName, "Profile_" + profileId.ToString("N"), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Wrong WebView2 profile.");
                    await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite |
                        CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.BrowsingHistory |
                        CoreWebView2BrowsingDataKinds.DownloadHistory);
                    if (quitting)
                        return;
                    ClearFinished(false);
                    status.Foreground = Good;
                    status.Text = "WebView2 cleared this profile's website data.";
                }
                catch (Exception error)
                {
                    if (quitting)
                        return;
                    status.Foreground = Warning;
                    status.Text = $"WebView2 could not confirm clearing this profile (0x{error.HResult:X8}).";
                }
                finally
                {
                    clearing = false;
                    if (!quitting)
                    {
                        clear.IsEnabled = true;
                        Notify(status.Text);
                    }
                }
            });
            OpenMenu(confirm, clear, "Confirm");
        };
        body.Children.Add(clear);
        body.Children.Add(status);
        body.Children.Add(Rule());
        body.Children.Add(Prose("To end a private session, close all private tabs in this profile.", 12));
        Pop("Data", panel, close);
    }
    void ClearActivity()
    {
        state.ClearActivity();
        ClearFinished(false);
        closed.Clear();
        Save(true);
        RefreshBlanks();
        RenderBar();
    }
    void ShowNotices()
    {
        var panel = GridOf(null, [Auto, Auto, Star()]);
        var title = GridOf([Star(), Auto]);
        title.Padding = new(20, 14, 13, 8);
        title.Add(Text("Privacy and licenses", 19, Ink, true));
        var close = title.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(title);
        string[] files = ["Sift.txt","QrCodeGenerator.txt","Readability.txt","PdfPig.txt","Filter-sources.txt","NoMusic-ISC.txt","FastEnhancer-MIT.txt","RNNoise-BSD.txt","HaramBlur-AGPL.txt","HaGeZi-GPL.txt","LICENSE-Search.txt","HtmlAgilityPack.txt","WebView2-License.txt","WebView2-Notices.txt",
            "WinAppSDK-License.txt","WinAppSDK-Notices.txt","WinUI-Notices.txt","NET-License.txt","NET-Notices.txt"];
        var content = Prose("", 13, Ink);
        content.Margin = new(20, 4, 20, 22);
        content.IsTextSelectionEnabled = true;
        var scroll = panel.Add(Scroller(content), 0, 2);
        void ReadNotice(string file)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Notices", file);
                content.Text = File.ReadAllText(path);
                scroll.ChangeView(null, 0, null, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                content.Text = "This notice could not be opened. Check the Notices folder next to Sift.exe.";
            }
        }
        var picker = panel.Add(ChoiceButton("Notice", files, files[0], ReadNotice), 0, 1);
        picker.Margin = new(20, 5, 17, 12);
        ReadNotice(files[0]);
        Pop("Notices", panel, close);
    }
}
