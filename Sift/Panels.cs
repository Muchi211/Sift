namespace Sift;

internal sealed partial class BrowserWindow
{
    void ShowPanel(string type)
    {
        if (type == "Downloads") { ShowDownloads(); return; }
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
        if (type == "Settings")
        {
            Settings(content);
            panel.Add(search, 0, 1);
            search.CornerRadius = new(8);
            search.PlaceholderText = "Search all settings";
            var topics = GridOf([Star(), Star(), Star(), Star()]);
            topics.Margin = new(18, 0, 18, 7);
            topics.ColumnSpacing = 3;
            panel.RowDefinitions.Insert(2, new RowDefinition { Height = Auto });
            Grid.SetRow(scroll, 3);
            panel.Add(topics, 0, 2);
            string[] names = ["General", "Tabs", "Privacy", "Tools"];
            int active = 0;
            // Searches span all categories. Keep labels, values and descriptions
            // together when filtering and restore the selected page on clearing.
            string TextFor(DependencyObject element)
            {
                if (element is TextBlock label) return label.Text;
                if (element is Panel group) return string.Join(" ", group.Children.Select(c => TextFor(c)));
                if (element is ContentControl control && control.Content is DependencyObject child)
                    return AutomationProperties.GetName(control) + " " + TextFor(child);
                return AutomationProperties.GetName(element);
            }
            var sections = new List<(List<UIElement> Items, string Label, int Page, Border? Divider)>();
            Border? divider = null;
            foreach (var item in content.Children)
            {
                if (item is Border rule) { divider = rule; continue; }
                if (item is TextBlock { FontSize: 14, TextWrapping: TextWrapping.NoWrap } heading)
                {
                    int page = heading.Text switch
                    {
                        "Tab layout" or "Tabs" => 1,
                        "Privacy" or "Site permissions" or "Content blocking" => 2,
                        "Downloads" or "Extensions and passwords" or "Sift for Windows" => 3,
                        _ => 0
                    };
                    sections.Add(([], "", page, divider));
                    divider = null;
                }
                var section = sections[^1];
                section.Items.Add(item);
                sections[^1] = (section.Items, section.Label + " " + TextFor(item), section.Page, section.Divider);
            }
            var empty = Prose("No matching settings");
            content.Children.Add(empty);
            void Filter()
            {
                var query = search.Text.Trim();
                bool all = query.Length > 0, found = false;
                foreach (var section in sections)
                {
                    bool match = all ? section.Label.Contains(query, StringComparison.OrdinalIgnoreCase) : section.Page == active;
                    section.Divider?.Visible(match && found);
                    foreach (var element in section.Items) element.Visible(match);
                    found |= match;
                }
                foreach (var chip in topics.Children.OfType<Button>())
                {
                    bool chosen = !all && Grid.GetColumn(chip) == active;
                    chip.Background = chosen ? ActiveTab : Clear;
                    ((TextBlock)chip.Content).Foreground = chosen ? Accent : Muted;
                    AutomationProperties.SetItemStatus(chip, chosen ? "Selected" : "");
                }
                empty.Visible(!found);
                scroll.ChangeView(null, 0, null, true);
            }
            for (int i = 0; i < names.Length; i++)
            {
                int n = i;
                var button = topics.Add(Clickable(Text(names[n], 13, Ink, true), names[n] + " settings", () =>
                {
                    active = n;
                    if (search.Text.Length > 0) search.Text = "";
                    Filter();
                }, 34, false), i);
                button.Padding = new(2, 0, 2, 0);
                button.Resources["ButtonBackgroundPointerOver"] = Wash;
            }
            search.TextChanged += (_, _) => Filter();
            Filter();
            Pop(type, panel, x);
            return;
        }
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
        void List()
        {
            content.Children.Clear();
            bool Match(string s) => s.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
            var collection = history ? state.History : state.Bookmarks;
            if (!history)
                content.Children.Add(RowLink("\uE710", "Add a bookmark", "", () => BookmarkEditor(null)));
            else if (!state.Remember)
                content.Children.Add(RowLink("\uE713", "History is off", "Settings", () => ShowPanel("Settings")));
            var links = collection.Where(l => Match(l.Title) || Match(l.Url)).ToList();
            if (links.Count == 0)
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
            if (history && collection.Count > 0)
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
    void Settings(StackPanel content)
    {
        void Group(string title)
        {
            if (content.Children.Count > 0)
                content.Children.Add(Rule());
            content.Children.Add(Text(title, 14, Ink, true));
        }
        void Pick(string label, string[] options, string selected, Action<string> set)
        {
            var button = ChoiceButton(label, options, selected, value => { set(value); Dirty(); });
            content.Children.Add(button);
        }
        void Switch(string name, bool value, Action<bool> update)
        {
            var row = GridOf([Star(), Auto]);
            var toggle = row.Add(new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 0, Width = 52 }, 1);
            Name(toggle, name, false);
            toggle.Toggled += (_, _) => { update(toggle.IsOn); Dirty(); };
            var button = row.Add(Clickable(Prose(name, 13, Ink), name, () => toggle.IsOn = !toggle.IsOn, double.NaN, false));
            button.HorizontalContentAlignment = H.Stretch;
            button.HorizontalAlignment = H.Stretch;
            button.MinHeight = 36;
            button.Padding = new(6, 2, 6, 2);
            button.IsTabStop = false;
            content.Children.Add(row);
        }
        Group("Appearance");
        content.Children.Add(AppearanceOptions());
        content.Children.Add(RowLink("\uE771", "Customize start page", state.StartColor, ShowStartOptions));
        Group("Browser");
        content.Children.Add(RowLink("\uE774", "Default browser", DefaultBrowserStatus(), OpenDefaultApps));
        Pick("Search engine", Navigation.Engines.Keys.ToArray(), state.Engine, v => { state.Engine = v; RefreshBlanks(); });
        content.Children.Add(RowLink("\uE80F", "Home page", state.HomePage.Length == 0 ? "New tab" : Navigation.Clean(Navigation.Authority(state.HomePage), 18), HomeEditor));
        content.Children.Add(RowLink("\uE77B", "Profiles", Navigation.Clean(Profile.Name, 12), ShowProfiles));
        content.Children.Add(RowLink("\uE895", "Check for updates", InstalledVersion.ToString(), OpenUpdates));
        content.Children.Add(RowLink("\uE774", "Connection check", "", ConnectionPanel));
        Group("Reading");
        Switch("Open new tabs in text view", state.TextFirst, v => { state.TextFirst = v; RefreshBlanks(); });
        content.Children.Add(Prose("Text view loads public text and links without scripts, sign-ins or video. Some sites need full pages.", 12));
        Group("Tab layout");
        Pick("Tab position", [LeftLayout, CompactLayout, TopLayout], ChosenLayout, ChooseLayout);
        Switch("Compact controls", state.CompactControls, SetCompactControls);
        Switch("Reduce animations", state.ReduceMotion, v => state.ReduceMotion = v);
        content.Children.Add(RowLink("\uE80F", "Start page and shortcuts", state.SimpleStart ? "Search only" : "Essentials", ShowStartOptions));
        Group("Tabs");
        if (!state.PrivateByDefault)
            Switch("Reopen regular tabs at startup", state.Restore, v =>
            {
                state.Restore = v;
                if (!v)
                    Save(true);
            });
        else
            content.Children.Add(Prose("Tab restore is off while new tabs are private by default.", 12));
        var delays = new Dictionary<string, int> { { "Never", 0 }, { "1 minute", 1 }, { "5 minutes", 5 }, { "15 minutes", 15 }, { "30 minutes", 30 }, { "1 hour", 60 } };
        Pick("Sleep idle tabs", delays.Keys.ToArray(), delays.First(kv => kv.Value == state.SleepMinutes).Key, v =>
        {
            state.SleepMinutes = delays[v];
            if (state.SleepMinutes == 0)
                foreach (var p in pages.Values)
                    Wake(p);
        });
        content.Children.Add(Prose("Pinned pages, active downloads and tabs playing audio stay awake.", 12));
        Group("Downloads");
        Switch("Ask where to save each download", state.AskDownloadFolder, v => state.AskDownloadFolder = v);
        content.Children.Add(RowLink("\uE896", "Downloads", "Ctrl+J", ShowDownloads));
        content.Children.Add(Prose("Downloads are listed for this session. Clearing the list leaves your files on disk.", 12));
        Group("Extensions and passwords");
        content.Children.Add(RowLink("\uEA86", "Manage extensions", "Ctrl+Shift+E", ShowAddons));
        content.Children.Add(RowLink("\uE767", "NoMusic", "Ctrl+Alt+F", ShowNoMusic));
        content.Children.Add(RowLink("\uE890", "HaramBlur", "Ctrl+Alt+B", ShowHaramBlur));
        content.Children.Add(RowLink("\uE72E", "iCloud Passwords", "Ctrl+Shift+P", OpenPasswords));
        content.Children.Add(Prose("Opens Apple’s Windows app for manual use. Sift cannot see or fill your iCloud passwords.", 12));
        Group("Privacy");
        Switch("New tabs private by default", state.PrivateByDefault, v =>
        {
            state.PrivateByDefault = v;
            if (v)
            {
                state.Restore = false;
                Save(true);
            }
            DispatcherQueue.TryEnqueue(() => { if (overlay == "Settings") ShowPanel("Settings"); });
            Notify(v ? "New tabs will be private. Existing tabs stay as they are." : "New tabs will use this profile's normal sign-ins.");
        });
        content.Children.Add(Prose("Regular tabs remember website sign-ins in this profile. Sites can expire their own sessions. Ctrl+Shift+N opens a private tab. Bookmarks, pins and downloads stay on this PC.", 12));
        content.Children.Add(RowLink("\uE74D", "Clear browsing data", "Ctrl+Shift+Del", DataPanel));
        Switch("Strict tracking prevention", state.StrictTracking, v =>
        {
            state.StrictTracking = v;
            foreach (var tab in pages.Values)
                if (tab.Core != null)
                    SetTracking(tab.Core);
        });
        Group("Site permissions");
        Switch("Block website permission requests", state.BlockPermissions, v => state.BlockPermissions = v);
        content.Children.Add(Prose("This blocks permission prompts for the camera, microphone, location and other devices. Turn it off to let WebView2 handle individual requests.", 12));
        Group("Content blocking");
        content.Children.Add(RowLink("\uEA18", "uBlock Origin", "Manage", ShowExtensions));
        Switch("Block ads and trackers", state.ShieldOn, v => { state.ShieldOn = v; RenderBar(); Notify("Reload open pages to apply all changes."); });
        Switch("YouTube ad controls", state.YouTubeProtection, v => { state.YouTubeProtection = v; Notify("Reload YouTube tabs to apply the change."); });
        content.Children.Add(Prose($"Sift checks {Shield.Size:N0} domains locally in regular and private tabs. On YouTube, it hides ad placements, mutes detected video ads and selects Skip when available. Some ads may still play.", 12));
        if (state.Exceptions.Count > 0)
            content.Children.Add(LabelButton($"Reset site exceptions ({state.Exceptions.Count})", () => { state.Exceptions.Clear(); Dirty(); RenderBar(); ShowPanel("Settings"); }));
        Switch("Remember browsing history", state.Remember, v => state.Remember = v);
        content.Children.Add(Prose("History and session restore control Sift’s list of pages. The WebView2 runtime can retain site data in regular tabs.", 12));
        content.Children.Add(RowLink("\uE81C", "Manage history", "Ctrl+H", () => ShowPanel("History")));
        content.Children.Add(RowLink("\uE734", "Manage bookmarks", "", () => ShowPanel("Bookmarks")));
        Group("Sift for Windows");
        content.Children.Add(RowLink("\uE765", "Keyboard shortcuts", "", () => ShowPanel("Shortcuts")));
        content.Children.Add(RowLink("\uE946", "Privacy and licenses", "", ShowNotices));
        content.Children.Add(Prose($"Preview {InstalledVersion}   ·   Independent Windows adaptation of Search by Office Commun. Built with WinUI 3 and Microsoft Edge WebView2.", 12));
        content.Children.Add(Prose("Sessions and preferences stay in your Windows profile. Sift has no analytics or cloud sync. The embedded browser and websites have their own data policies.", 12));
        if (pages.GetValueOrDefault(Current.Id)?.Core is { } c)
            content.Children.Add(Prose("WebView2 " + c.Environment.BrowserVersionString, 12));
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
        string[] files = ["Sift.txt","PdfPig.txt","Filter-sources.txt","NoMusic-ISC.txt","FastEnhancer-MIT.txt","RNNoise-BSD.txt","HaramBlur-AGPL.txt","HaGeZi-GPL.txt","LICENSE-Search.txt","HtmlAgilityPack.txt","WebView2-License.txt","WebView2-Notices.txt",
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
