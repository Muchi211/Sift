using Windows.Storage.Pickers;

namespace Sift;

internal sealed partial class BrowserWindow
{
    ChromeAddon? pendingReview;
    bool pickingAddon;
    string ImportProfile => Profiles.DirectoryFor(profileId);
    bool AddonOperation => addonBusy || workingOnExtension || blurBusy || musicBusy;
    void ToggleAddons()
    {
        if (overlay == "Add-ons") Dismiss();
        else ShowAddons();
    }
    static string ReportedState(CoreWebView2BrowserExtension? extension, string id, string fallback)
    {
        try
        {
            return extension == null ? id.Length > 0 ? "Check status" : fallback :
                extension.IsEnabled ? "Enabled" : "Disabled";
        }
        catch { return "Check status"; }
    }

    // All extension pages share one navigation bar and a scrolling body. Keep
    // details inline so opening them never dismisses the panel or steals focus.
    (Grid Panel, StackPanel Body, Button Close) AddonPanel(string title)
    {
        var panel = GridOf(null, [Auto, Star()]);
        var bar = panel.Add(GridOf([Auto, Star(), Auto]));
        bar.Padding = new(13, 14, 13, 8);
        bar.ColumnSpacing = 6;
        bar.Add(Tool("\uE72B", "Extensions", ShowAddons));
        var caption = bar.Add(Text(title, 20, Ink, true), 1);
        Name(caption, title);
        var close = bar.Add(Tool("\uE711", "Close", () => Dismiss()), 2);
        var body = Stack(8);
        body.Margin = new(20, 6, 20, 22);
        panel.Add(Scroller(body), 0, 1);
        return (panel, body, close);
    }
    Grid AddonHeading(string title, string status = "", Brush? color = null)
    {
        var row = GridOf([Star(), Auto]);
        row.ColumnSpacing = 8;
        row.Add(Text(title, 14.5, Ink, true));
        if (status.Length != 0)
            row.Add(Text(status, 12, color ?? Muted), 1).MaxWidth = 175;
        return row;
    }
    Grid AddonActions(params Button[] buttons)
    {
        var row = GridOf(buttons.Select(_ => Star()).ToArray(), buttons.Select(_ => Auto).ToArray());
        row.ColumnSpacing = 8;
        for (int i = 0; i < buttons.Length; i++)
        {
            buttons[i].Padding = new(7, 0, 7, 0);
            row.Add(buttons[i], i);
        }
        row.SizeChanged += (_, e) =>
        {
            bool vertical = e.NewSize.Width < 154 * buttons.Length;
            row.RowSpacing = vertical ? 6 : 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                Grid.SetColumn(buttons[i], vertical ? 0 : i);
                Grid.SetColumnSpan(buttons[i], vertical ? buttons.Length : 1);
                Grid.SetRow(buttons[i], vertical ? i : 0);
            }
        };
        return row;
    }
    StackPanel AddonDisclosure(string title, FrameworkElement content, bool expanded = false)
    {
        var section = Stack(4);
        var row = GridOf([Star(), Auto]);
        row.Add(Text(title, 13, Ink, true));
        var arrow = row.Add(Icon("", 11, Muted), 1);
        var detail = new Border { Padding = new(6, 3, 6, 6), Child = content };
        Button button = null!;
        void Update()
        {
            arrow.Glyph = expanded ? "\uE70E" : "\uE70D";
            detail.Visible(expanded);
            AutomationProperties.SetItemStatus(button, expanded ? "Expanded" : "Collapsed");
        }
        button = Clickable(row, title, () =>
        {
            expanded = !expanded;
            Update();
            if (!expanded) return;
            // Reveal the first few lines if the disclosure sits at the bottom.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (quitting || !expanded || !detail.IsLoaded) return;
                detail.UpdateLayout();
                detail.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = MotionEnabled,
                    TargetRect = new Windows.Foundation.Rect(0, 0, 1, Math.Min(100, detail.ActualHeight))
                });
            });
        }, 34, false);
        button.HorizontalContentAlignment = H.Stretch;
        button.Background = Tile;
        button.Padding = new(11, 0, 11, 0);
        section.Children.Add(button);
        section.Children.Add(detail);
        Update();
        return section;
    }
    Button AddonLink(string icon, Brush color, string name, string subtitle, string status, Action open)
    {
        var row = GridOf([Auto, Star(), Auto, Auto]);
        row.ColumnSpacing = 10;
        var mark = row.Add(new Border { Background = Tile, Width = 36, Height = 36, CornerRadius = new(10), Child = Icon(icon, 17, color) });
        var labels = row.Add(Stack(2), 1);
        labels.VerticalAlignment = V.Center;
        labels.Children.Add(Text(name, 14, Ink, true));
        labels.Children.Add(Text(subtitle, 12, Muted));
        var tone = status switch
        {
            "Enabled" or "On" or "Filtering" or "Always on" => Good,
            "Set up" or "Ready" => Accent,
            _ => Muted
        };
        row.Add(Text(status, 12, tone, true), 2).MaxWidth = 110;
        var arrow = row.Add(Icon("\uE76C", 11, Muted), 3);
        row.SizeChanged += (_, e) =>
        {
            mark.Visible(e.NewSize.Width >= 275);
            arrow.Visible(e.NewSize.Width >= 225);
        };
        var action = Clickable(row, name + "  " + status, open, 56);
        action.HorizontalContentAlignment = H.Stretch;
        action.Padding = new(4, 0, 7, 0);
        action.CornerRadius = new(10);
        ToolTipService.SetToolTip(action, name + "  ·  " + status + "\n" + subtitle);
        return action;
    }
    void ShowAddons()
    {
        if (quitting) return;
        var panel = GridOf(null, [Auto, Star()]);
        var bar = panel.Add(GridOf([Star(), Auto, Auto]));
        bar.Padding = new(20, 15, 13, 9);
        bar.Add(Text("Extensions", 21, Ink, true));
        var refreshStatus = bar.Add(Tool("\uE72C", "Refresh extension status", () => ObserveExtensions(null, true)), 1);
        refreshStatus.IsEnabled = !AddonOperation;
        var close = bar.Add(Tool("\uE711", "Close", () => Dismiss()), 2);
        var body = Stack(4);
        body.Margin = new(16, 0, 16, 22);
        panel.Add(Scroller(body), 0, 1);
        void Note(string value, Brush? color = null)
        {
            var note = Prose(value, 12.5, color);
            note.Margin = new(4, 2, 4, 7);
            body.Children.Add(note);
        }
        void Section(string value, string status = "")
        {
            var label = AddonHeading(value, status);
            label.Margin = new(4, 4, 4, 1);
            body.Children.Add(label);
        }
        Note(Current.Private ? "Extensions run in regular tabs. Sift’s media cover and local NoMusic filter also work in private tabs." :
            "Regular tabs  ·  " + Profile.Name);
        if (addonBusy) body.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 2 });
        if (addonMessage.Length != 0) Note(addonMessage, Accent);
        body.Children.Add(AddonLink("\uE890", Accent, "HaramBlur",
            state.MediaMask switch
            {
                1 => "Sift blurs all media",
                2 => "Sift hides all media",
                3 => "Sift blocks new media",
                _ => "Blur or block images and video"
            },
            ReportedState(blurAddon, state.HaramBlurId, "Set up"), ShowHaramBlur));
        body.Children.Add(AddonLink("\uEA18", Good, "uBlock Origin", "Filter ads and trackers",
            ReportedState(installed, state.ExtensionId, "Set up"), ShowExtensions));
        body.Children.Add(AddonLink("\uE767", Ink, "NoMusic", MusicSubtitle(), MusicSummary(), ShowNoMusic));
        if (state.ImportedExtensions.Count != 0 || otherAddons.Count != 0)
        {
            body.Children.Add(Rule());
            Section("In this profile");
            foreach (var id in state.ImportedExtensions.Keys.Union(otherAddons.Keys))
            {
                var ext = otherAddons.GetValueOrDefault(id);
                string label = "Saved extension";
                try { if (ext != null) label = Navigation.Clean(ext.Name, 70); } catch { }
                var row = AddonLink("\uEA86", Muted, label, id[..Math.Min(12, id.Length)] + "…",
                    ReportedState(ext, id, ""), () => _ = InspectAddon(id));
                row.IsEnabled = !AddonOperation;
                body.Children.Add(row);
            }
        }
        body.Children.Add(Rule());
        Section("Chrome extensions", "Manifest V3");
        Note("Choose a trusted ZIP or unpacked folder. Review its permissions before adding it to this profile.");
        var actions = AddonActions(LabelButton("Choose ZIP", () => PickAddon(false), true),
            LabelButton("Choose folder", () => PickAddon(true)));
        actions.Margin = new(4, 0, 4, 6);
        foreach (var button in actions.Children.OfType<Button>()) button.IsEnabled = !AddonOperation;
        body.Children.Add(actions);
        Note("WebView2 supports some Chrome features. Chrome Web Store installs are unavailable. Update extensions manually.");
        Pop("Add-ons", panel, close);
        CheckExistingAddons();
    }
    async void PickAddon(bool folder)
    {
        if (quitting || App.Testing || AddonOperation || pickingAddon || overlay != "Add-ons") return;
        pickingAddon = true;
        int version = overlayVersion;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        try
        {
            string? source;
            if (folder)
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                source = (await picker.PickSingleFolderAsync())?.Path;
            }
            else
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                picker.FileTypeFilter.Add(".zip");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                source = (await picker.PickSingleFileAsync())?.Path;
            }
            if (version == overlayVersion && !quitting && !string.IsNullOrWhiteSpace(source))
                await PrepareAddon(source);
        }
        catch { Notify("Windows could not open the extension picker."); }
        finally { pickingAddon = false; }
    }
    async Task PrepareAddon(string source)
    {
        if (quitting || AddonOperation || overlay != "Add-ons") return;
        addonBusy = true;
        addonMessage = "Checking the files…";
        ShowAddons();
        int version = overlayVersion;
        ChromeAddon? staged = null;
        try
        {
            var token = lifetime.Token;
            var directory = ImportProfile;
            staged = await Task.Run(() => ChromeAddon.Prepare(source, directory, token), token);
            if (version != overlayVersion || quitting) return;
            if (state.ImportedExtensions.Values.Any(key => key[33..] == staged.Fingerprint))
                throw new InvalidDataException("This copy is already in this profile.");
            addonMessage = "";
            addonBusy = false;
            ShowReview(staged);
            staged = null;
        }
        catch (Exception ex) { addonMessage = AddonError(ex); }
        finally
        {
            addonBusy = false;
            if (!quitting && overlay == "Add-ons") ShowAddons();
            else if (overlay != "Review extension") addonMessage = "";
            if (staged != null) await Task.Run(staged.Dispose);
        }
    }
    void DiscardReview()
    {
        var snapshot = pendingReview;
        pendingReview = null;
        if (snapshot != null) _ = Task.Run(snapshot.Dispose);
    }
    static string AddonError(Exception ex) => ex switch
    {
        InvalidDataException => Navigation.Clean(ex.Message, 260),
        IOException or UnauthorizedAccessException => "Sift couldn’t read or store these files. Check the folder and disk space.",
        OperationCanceledException => "The extension request was cancelled.",
        _ => $"WebView2 couldn’t complete the request (0x{ex.HResult:X8}). This extension may require Chrome features."
    };
    static string PermissionDescription(string permission) => permission switch
    {
        "<all_urls>" => "All supported sites  ·  <all_urls>",
        "activeTab" => "Temporarily access the current tab after a user action  ·  activeTab",
        "tabs" => "See tab addresses and titles  ·  tabs",
        "storage" => "Save extension settings and data  ·  storage",
        "bookmarks" => "Read and edit bookmarks  ·  bookmarks",
        "history" => "Read and edit browsing history  ·  history",
        "downloads" => "Manage downloads  ·  downloads",
        "clipboardRead" => "Read your clipboard  ·  clipboardRead",
        "clipboardWrite" => "Write to your clipboard  ·  clipboardWrite",
        "cookies" => "Access cookies on allowed sites  ·  cookies",
        "scripting" => "Run scripts on permitted pages  ·  scripting",
        "webRequest" => "Observe allowed network requests  ·  webRequest",
        "declarativeNetRequest" => "Apply network filtering rules  ·  declarativeNetRequest",
        _ => permission
    };

    void DescribeAddon(StackPanel body, ChromeAddon addon, bool review = false)
    {
        var identity = Stack(3);
        var name = Prose(addon.Name, 16, Ink);
        name.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        name.IsTextSelectionEnabled = true;
        identity.Children.Add(name);
        identity.Children.Add(Prose($"Version {addon.Version}  ·  Manifest V3  ·  {addon.FileCount:N0} files  ·  {LocalFiles.Size(addon.Bytes)}", 12));
        body.Children.Add(identity);
        if (review)
        {
            body.Children.Add(Prose("Sift hasn’t verified this publisher. Only add code you trust. It can read or change pages, see what you enter and share data with others.", 13, Warning));
            body.Children.Add(Prose("Saves a local copy for regular tabs in " + Profile.Name + ". Reload open sites after installation.", 12));
            body.Children.Add(Rule());
        }
        void ListAccess(string label, string[] values)
        {
            if (values.Length == 0) return;
            var group = Stack(3);
            group.Children.Add(Text(label, 13, Ink, true));
            var detail = Prose(string.Join("\n", values.Select(PermissionDescription)), 13);
            detail.IsTextSelectionEnabled = true;
            group.Children.Add(detail);
            body.Children.Add(group);
        }
        if (addon.HostPermissions.Concat(addon.ContentMatches).Any(site => site == "<all_urls>" ||
            site.StartsWith("*://*/", StringComparison.Ordinal) || site.StartsWith("https://*/", StringComparison.Ordinal) ||
            site.StartsWith("http://*/", StringComparison.Ordinal)))
            body.Children.Add(Prose("Requests access across websites. This may include signed-in pages.", 13, Warning));
        ListAccess("Permissions", addon.Permissions);
        ListAccess("Site access", addon.HostPermissions);
        ListAccess("Runs scripts on", addon.ContentMatches);
        ListAccess("Optional permissions", addon.OptionalPermissions);
        ListAccess("Optional site access", addon.OptionalHostPermissions);
        if (addon.Permissions.Length + addon.HostPermissions.Length + addon.ContentMatches.Length +
            addon.OptionalPermissions.Length + addon.OptionalHostPermissions.Length == 0)
            body.Children.Add(Prose("No permissions or site access declared.", 13));
    }
    void ShowReview(ChromeAddon addon)
    {
        var panel = GridOf(null, [Auto, Star(), Auto]);
        panel.Padding = new(22);
        panel.RowSpacing = 16;
        panel.Add(Text("Review extension", 20, Ink, true));
        var body = Stack(9);
        panel.Add(Scroller(body), 0, 1);
        // The consent view always shows every permission, including optional access.
        DescribeAddon(body, addon, true);
        var buttons = panel.Add(GridOf([Star(), Star()]), 0, 2);
        buttons.ColumnSpacing = 9;
        var cancel = buttons.Add(LabelButton("Cancel", ShowAddons));
        buttons.Add(LabelButton("Add extension", () => _ = InstallAddon(addon), true), 1);
        Pop("Review extension", panel, cancel);
        pendingReview = addon;
    }

    async Task InstallAddon(ChromeAddon addon)
    {
        if (overlay != "Review extension" || pendingReview != addon || quitting || AddonOperation) return;
        pendingReview = null; // Take ownership before the review sheet closes.
        addonBusy = true;
        addonMessage = "Registering the extension…";
        ShowAddons();
        try
        {
            var token = lifetime.Token;
            var core = await ExtensionCore();
            var profile = core.Profile;
            var list = await profile.GetBrowserExtensionsAsync();
            if (addon.FixedId.Length > 0 && (list.Any(x => x.Id == addon.FixedId) ||
                state.ImportedExtensions.ContainsKey(addon.FixedId) || addon.FixedId == state.NoMusicId ||
                addon.FixedId == state.ExtensionId || addon.FixedId == state.HaramBlurId))
                throw new InvalidDataException("This extension ID is already in this profile. Remove the existing copy first.");
            await Task.Run(addon.Verify, token);
            token.ThrowIfCancellationRequested();
            var result = await profile.AddBrowserExtensionAsync(addon.Folder);
            addon.Keep();
            state.ImportedExtensions[result.Id] = addon.FolderKey;
            otherAddons[result.Id] = result;
            Save();
            if (savingError)
            {
                // Avoid leaving a running, unmanageable copy when the record
                // cannot be written. Never remove files still used by WebView2.
                try
                {
                    await result.RemoveAsync();
                    otherAddons.Remove(result.Id);
                    state.ImportedExtensions.Remove(result.Id);
                    var directory = ImportProfile;
                    await Task.Run(() => ChromeAddon.Remove(directory, addon.FolderKey));
                    addonMessage = "Couldn’t save this profile. Installation was rolled back.";
                }
                catch { addonMessage = "Couldn’t save or fully undo this installation. Check the profile storage and refresh the list."; }
                return;
            }
            addonMessage = "Added. Reload open pages to apply changes.";
            RememberExtensions(await profile.GetBrowserExtensionsAsync());
            if (!otherAddons.TryGetValue(result.Id, out var confirmed) || !confirmed.IsEnabled)
                addonMessage = "Added, but WebView2 didn’t confirm it was enabled. Check its status below.";
        }
        catch (Exception ex) { addonMessage = AddonError(ex); }
        finally
        {
            await Task.Run(addon.Dispose);
            FinishAddonAction();
        }
    }
    void FinishAddonAction()
    {
        addonBusy = false;
        if (quitting) return;
        if (overlay == "Add-ons") ShowAddons();
        else if (addonMessage.Length > 0) Notify(addonMessage);
    }
    async Task InspectAddon(string id)
    {
        if (quitting || AddonOperation) return;
        addonMessage = "Checking extension…";
        addonBusy = true;
        ShowAddons();
        int version = overlayVersion;
        try
        {
            var core = await ExtensionCore();
            RememberExtensions(await core.Profile.GetBrowserExtensionsAsync());
            var item = otherAddons.GetValueOrDefault(id);
            ChromeAddon? snapshot = null;
            string? problem = null;
            if (state.ImportedExtensions.TryGetValue(id, out var key))
            {
                var directory = ImportProfile;
                try { snapshot = await Task.Run(() => ChromeAddon.Load(directory, key), lifetime.Token); }
                catch (InvalidDataException)
                {
                    problem = "The local copy failed verification. Remove it and review a fresh copy.";
                    if (item?.IsEnabled == true)
                    {
                        try { await item.EnableAsync(false); problem = "Disabled. " + problem; }
                        catch { problem = "Could not disable it automatically. " + problem; }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problem = "Could not verify these files. Check local storage or remove the extension.";
                }
            }
            else problem = "No saved permissions record. You can disable or remove this extension.";
            addonMessage = "";
            if (!quitting && overlayVersion == version)
                ShowAddonDetails(id, item, snapshot, problem);
        }
        catch (Exception ex) { addonMessage = AddonError(ex); }
        finally { FinishAddonAction(); }
    }
    void ShowAddonDetails(string id, CoreWebView2BrowserExtension? item, ChromeAddon? snapshot, string? problem)
    {
        string name = snapshot?.Name ?? Navigation.Clean(item?.Name ?? "Saved extension", 70);
        var (panel, body, close) = AddonPanel(name);
        bool enabled = item?.IsEnabled == true;
        string status = item == null ? "Missing from WebView2" : enabled ? "Enabled" : "Disabled";
        body.Children.Add(AddonHeading("Regular tabs", status, enabled ? Good : Muted));
        if (problem != null) body.Children.Add(Prose(problem, 13, Warning));
        Button ActionButton(string text, string action, bool primary = false) =>
            LabelButton(text, () => _ = ChangeAddon(id, action), primary);
        if (enabled && snapshot != null)
        {
            bool options = snapshot.OptionsPage.Length != 0, popup = snapshot.PopupPage.Length != 0;
            if (options && popup)
                body.Children.Add(AddonActions(ActionButton("Open options", "options", true), ActionButton("Open popup", "popup")));
            else if (options) body.Children.Add(ActionButton("Open options", "options", true));
            else if (popup) body.Children.Add(ActionButton("Open popup", "popup", true));
            else body.Children.Add(Prose("The developer didn’t include an options page or popup.", 12));
            if (popup)
                body.Children.Add(Prose("Popups open separately. Features that rely on Chrome’s active tab may be unavailable.", 12));
        }
        var remove = LabelButton("Remove…", () => ConfirmRemoval(id, name));
        if (enabled) body.Children.Add(AddonActions(ActionButton("Disable", "disable"), remove));
        else if (item != null && snapshot != null) body.Children.Add(AddonActions(ActionButton("Enable", "enable", true), remove));
        else body.Children.Add(remove);
        body.Children.Add(Rule());
        var details = Stack(10);
        if (snapshot != null) DescribeAddon(details, snapshot);
        var code = Prose("ID  ·  " + id, 12);
        code.IsTextSelectionEnabled = true;
        details.Children.Add(code);
        body.Children.Add(AddonDisclosure(snapshot == null ? "Extension details" : "Permissions and details", details));
        Pop("Extension details", panel, close);
    }
    void ConfirmRemoval(string id, string name)
    {
        var prompt = Stack(14);
        prompt.Padding = new(22);
        prompt.Children.Add(Text("Remove extension?", 19, Ink, true));
        prompt.Children.Add(Prose("Remove " + name + " from " + Profile.Name + " and delete Sift’s local copy? Your original files will stay where they are.", 14));
        var buttons = GridOf([Star(), Star()]);
        buttons.ColumnSpacing = 8;
        var cancel = buttons.Add(LabelButton("Cancel", () => _ = InspectAddon(id)));
        buttons.Add(LabelButton("Remove", () => _ = ChangeAddon(id, "remove"), true), 1);
        prompt.Children.Add(buttons);
        Pop("Remove extension", prompt, cancel);
    }
    async Task ChangeAddon(string id, string action)
    {
        if (quitting || AddonOperation || overlay != (action == "remove" ? "Remove extension" : "Extension details")) return;
        addonBusy = true;
        addonMessage = "Checking extension…";
        ShowAddons();
        int version = overlayVersion;
        try
        {
            var core = await ExtensionCore();
            RememberExtensions(await core.Profile.GetBrowserExtensionsAsync());
            var item = otherAddons.GetValueOrDefault(id);
            if (quitting) return;
            var directory = ImportProfile;
            if (action == "remove")
            {
                if (item != null) await item.RemoveAsync();
                otherAddons.Remove(id);
                addonMessage = "Extension removed. Reload open pages to apply changes.";
                if (state.ImportedExtensions.Remove(id, out var old))
                {
                    Save(true);
                    try { await Task.Run(() => ChromeAddon.Remove(directory, old)); }
                    catch { addonMessage = "Extension unregistered. The local copy could not be deleted."; }
                }
                return;
            }
            if (item == null) throw new InvalidDataException("WebView2 didn’t find this extension.");
            if (action == "disable")
            {
                await item.EnableAsync(false);
                addonMessage = "Disabled. Reload open pages to apply changes.";
                return;
            }
            if (!state.ImportedExtensions.TryGetValue(id, out var key)) throw new InvalidDataException("The extension record is missing.");
            using var addon = await Task.Run(() => ChromeAddon.Load(directory, key), lifetime.Token);
            if (quitting) return;
            if (action == "enable")
            {
                await item.EnableAsync(true);
                addonMessage = "Enabled. Reload open pages to apply changes.";
            }
            else if (action is "options" or "popup")
            {
                addonMessage = "";
                if (overlayVersion != version) return;
                bool popup = action == "popup";
                OpenExtensionPage(core, item, popup ? addon.PopupPage : addon.OptionsPage, popup, () => _ = InspectAddon(id));
            }
        }
        catch (Exception ex) { addonMessage = AddonError(ex); }
        finally { FinishAddonAction(); }
    }
}
