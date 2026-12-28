using Windows.ApplicationModel.DataTransfer;

namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly Border exitFull = new()
    {
        HorizontalAlignment = H.Center, VerticalAlignment = V.Top, Width = 112,
        Height = 7, CornerRadius = new(0, 0, 7, 7), Opacity = .7
    };

    void SetupFullScreenExit()
    {
        var exit = Tool("\uE73F", "Exit full screen  F11", LeaveFullScreen, 112);
        exitFull.Child = exit;
        exitFull.Background = Brush(0x232832, 235);
        exitFull.Visible(false);
        exitFull.PointerEntered += (_, _) => { exitFull.Height = 36; exitFull.Opacity = 1; };
        exitFull.PointerExited += (_, _) => { exitFull.Height = 7; exitFull.Opacity = .7; };
        exit.Content = Icon("\uE73F", 16, Brush(0xffffff));
        exitFull.Tapped += (_, e) => { e.Handled = true; if (full) LeaveFullScreen(); };
        root.Add(exitFull);
    }
    async void LeaveFullScreen()
    {
        if (!full) return;
        var core = pages.GetValueOrDefault(Current.Id)?.Core;
        try
        {
            if (core?.ContainsFullScreenElement == true)
                await core.ExecuteScriptAsync("if (document.fullscreenElement) document.exitFullscreen()");
        }
        catch { /* The page can disappear during the transition. */ }
        if (full && !quitting) ToggleFull();
    }
    bool closeConfirmed;
    void WarnOnClose(BrowserTab? tab)
    {
        var body = Stack(13);
        body.Padding = new(21);
        body.Children.Add(Text("Downloads in progress", 19, Ink, true));
        body.Children.Add(Prose(tab == null ? "Closing this window may cancel unfinished downloads in this profile." :
            "Closing this tab may interrupt a download. Keep it open until the download finishes.", 13, Ink));
        var stay = LabelButton("Keep downloading", () => Dismiss(), true);
        body.Children.Add(stay);
        body.Children.Add(LabelButton(tab == null ? "Close window anyway" : "Close tab anyway", () =>
        {
            Dismiss(false);
            if (tab != null) { CloseTab(tab, true); return; }
            closeConfirmed = true;
            Close();
        }));
        Pop("Close warning", Scroller(body), stay);
    }

    void ShowClearData() => DataPanel();
    void CopyAddress()
    {
        if (!Current.Local && Navigation.Web(Current.Url)) CopyText(Current.Url);
        else Notify("Open a website to copy its address.");
    }
    void AddressActions()
    {
        var m = new SiftMenu();
        m.Option("Edit address    Ctrl+L", () => ShowAddress(), "\uE70F");
        if (!Current.Local && Navigation.Web(Current.Url))
        {
            m.Option("Copy address    Ctrl+Shift+L", CopyAddress, "\uE8C8");
            m.Option("Open in a new tab", () => NewTab(Current.Url, Current.Private), "\uE710");
        }
        m.Option("Paste and go", PasteAddress, "\uE77F");
        OpenMenu(m, location, "Address");
    }
    async void PasteAddress()
    {
        var target = Current;
        try
        {
            var data = Clipboard.GetContent();
            if (data.Contains(StandardDataFormats.Text))
            {
                string text = await data.GetTextAsync();
                if (!quitting && Current == target) Go(text);
                return;
            }
        }
        catch { Notify("The clipboard is unavailable."); return; }
        Notify("Copy a web address or search phrase first.");
    }
    void GoHome()
    {
        if (Navigation.Web(state.HomePage))
        {
            Go(state.HomePage);
            return;
        }
        if (Current.IsBlank) ShowAddress();
        else NewTab("", Current.Private);
    }
    static bool CanBookmarkTab(BrowserTab t) => !t.Private && !t.Local && Navigation.Web(t.Url);
    void BookmarkTabs()
    {
        var existing = state.Bookmarks.Select(b => b.Url).ToHashSet(StringComparer.Ordinal);
        var add = Here.Tabs.Where(CanBookmarkTab).Where(t => existing.Add(t.Url))
            .Select(t => new Link(Navigation.Clean(t.Label), t.Url, DateTimeOffset.Now)).ToList();
        if (add.Count == 0) { Notify("No new regular pages to bookmark in this Space."); return; }
        state.Bookmarks.InsertRange(0, add);
        Dirty();
        RenderBar();
        if (state.ShowRecent) RefreshBlanks();
        Notify(add.Count == 1 ? "Added one bookmark" : $"Added {add.Count} bookmarks");
    }
    void BookmarkEditor(Link? editing) => EditLink(editing, false);
    void HomeEditor() => EditLink(null, true);
    void ShortcutEditor(Link? editing) => EditLink(editing, false, true);
    void EditLink(Link? editing, bool home, bool shortcut = false)
    {
        string kind = shortcut ? "shortcut" : "bookmark";
        var headline = home ? "Home page" : (editing == null ? "New " : "Edit ") + kind;
        var entries = shortcut ? state.Shortcuts : state.Bookmarks;
        var body = Stack(12);
        body.Padding = new(22);
        var top = GridOf([Star(), Auto]);
        top.Add(Text(headline, 19, Ink, true));
        void BackToPanel()
        {
            if (shortcut) ShowStartOptions();
            else ShowPanel(home ? "Settings" : "Bookmarks");
        }
        top.Add(Tool("\uE711", "Cancel", BackToPanel), 1);
        body.Children.Add(top);
        var url = new TextBox
        {
            Header = "Website address", PlaceholderText = "https://example.com", MaxLength = 32768,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false,
            Text = home ? state.HomePage : editing?.Url ?? (CanBookmarkTab(Current) ? Current.Url : "")
        };
        var title = new TextBox
        {
            Header = "Name", PlaceholderText = "Use website name", MaxLength = 160,
            Text = editing?.Title ?? (CanBookmarkTab(Current) ? Current.Label : "")
        };
        if (!home) body.Children.Add(title);
        else body.Children.Add(Prose("Alt+Home opens this page. Leave it blank to use the new tab screen.", 13));
        body.Children.Add(url);
        var status = Prose("", 12, Warning);
        status.Visible(false);
        body.Children.Add(status);
        void Commit()
        {
            var raw = url.Text.Trim();
            var dest = raw.Length == 0 ? "" : Navigation.Resolve(raw, state.Engine);
            if (!(home && raw.Length == 0) && (!Navigation.Web(dest) || (!Navigation.Web(raw) && !raw.StartsWith("//") &&
                dest!.StartsWith(Navigation.Engines[state.Engine], StringComparison.Ordinal))))
            {
                status.Text = "Enter a valid website address.";
                status.Visible(true);
                return;
            }
            if (home) { state.HomePage = dest!; RenderBar(); }
            else
            {
                if (entries.Any(b => b != editing && b.Url == dest) || (shortcut && editing == null && entries.Count >= 6))
                {
                    status.Text = shortcut ? "Choose a new address and leave space for it on the start page." : "That address is already bookmarked.";
                    status.Visible(true);
                    return;
                }
                var name = Navigation.Clean(title.Text);
                var entry = new Link(name.Length == 0 ? Navigation.Authority(dest) : name, dest!, editing?.When ?? DateTimeOffset.Now);
                int index = editing == null ? -1 : entries.IndexOf(editing);
                if (index < 0) entries.Insert(shortcut ? entries.Count : 0, entry);
                else entries[index] = entry;
                if (shortcut || state.ShowRecent) RefreshBlanks();
                RenderBar();
            }
            Save(true);
            BackToPanel();
        }
        var buttons = GridOf([Star(), Star()]);
        buttons.ColumnSpacing = 8;
        buttons.Add(LabelButton("Cancel", BackToPanel));
        buttons.Add(LabelButton("Save", Commit, true), 1);
        body.Children.Add(buttons);
        foreach (var field in new[] { url, title })
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Commit(); } };
        Pop("Edit link", Scroller(body), home || editing == null ? url : title);
    }
}
