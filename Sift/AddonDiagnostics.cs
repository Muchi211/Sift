namespace Sift;

internal sealed partial class BrowserWindow
{
    // Synthetic test files only. No store, live site, or installed profile is used.
    string AddonFixture()
    {
        if (!App.Testing) throw new InvalidOperationException();
        string source = Path.Combine(ImportProfile, "TestExtension");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "manifest.json"), """
            {
              "manifest_version": 3, "name": "Reading tools", "version": "1.0",
              "permissions": ["storage"], "optional_permissions": ["activeTab"],
              "host_permissions": ["https://example.invalid/*"],
              "content_scripts": [{"matches":["https://example.invalid/*"],"js":["marker.js"]}],
              "options_page": "settings.html", "action": {"default_popup":"panel.html"}
            }
            """);
        File.WriteAllText(Path.Combine(source, "marker.js"), "document.documentElement.dataset.readingTools = 'active';");
        File.WriteAllText(Path.Combine(source, "settings.html"), "<title>Reading preferences</title><h2>Text size</h2>");
        File.WriteAllText(Path.Combine(source, "panel.html"), "<title>Reading tools</title><button>Open</button>");
        return source;
    }
    async Task AddonTests(Action<string, bool> check)
    {
        string id = new('a', 32), key = Guid.NewGuid().ToString("N") + "." + new string('B', 64);
        check("Only pages in the selected extension can open in its settings view",
            DashboardUri(id, "chrome-extension://" + id + "/prefs.html") &&
            !DashboardUri(id, "chrome-extension://user@" + id + "/page") &&
            !DashboardUri(id, "chrome-extension://" + id + ".example.net/") &&
            !DashboardUri(id, "https://" + id + "/") && !DashboardUri(null, "about:blank"));
        var record = new Session { ImportedExtensions = new() { [id] = key, [new string('b', 32)] = "../bad", ["invalid"] = key } };
        record.Normalize();
        check("Profile rejects malformed extension IDs and paths", record.ImportedExtensions.Count == 1 &&
            record.ImportedExtensions.GetValueOrDefault(id) == key);
        ShowAddons();
        await Capture("addons");
        string source = AddonFixture();
        await PrepareAddon(source);
        var snapshot = pendingReview;
        check("Staging requires explicit consent and reads both extension pages", overlay == "Review extension" &&
            ModalSheet && snapshot is { OptionsPage: "settings.html", PopupPage: "panel.html" } &&
            snapshot.Permissions.Contains("storage") && state.ImportedExtensions.Count == 0);
        await Capture("addon-review");
        ShowAddons();
        if (snapshot != null)
        {
            await InstallAddon(snapshot); // Stale approval must be ignored.
            for (int i = 0; Directory.Exists(snapshot.Folder) && i < 80; i++) await Task.Delay(30);
        }
        check("Cancel discards the staged copy and rejects stale approval", overlay == "Add-ons" &&
            pendingReview == null && snapshot != null && !Directory.Exists(snapshot.Folder) &&
            File.Exists(Path.Combine(source, "manifest.json")) && state.ImportedExtensions.Count == 0);
        Dismiss();
    }

    async Task AddonRuntimeTests(Action<string, bool> check)
    {
        ShowAddons();
        await PrepareAddon(AddonFixture());
        if (pendingReview != null) await InstallAddon(pendingReview);
        string? id = state.ImportedExtensions.Keys.SingleOrDefault();
        check("WebView2 confirms a local MV3 test extension in the regular disposable profile",
            id != null && otherAddons.GetValueOrDefault(id)?.IsEnabled == true && store.Load().ImportedExtensions.ContainsKey(id));
        if (id == null) { App.TraceCheck("Extension registration " + addonMessage); Dismiss(); return; }
        Dismiss(false);
        await CheckAddonPages(check);
        foreach (var action in new[] { "options", "popup" })
        {
            await InspectAddon(id);
            await ChangeAddon(id, action);
            string expected = action == "options" ? "Reading preferences" : "Reading tools";
            for (int i = 0; i < 80 && overlay == "Extension options" &&
                    extensionView?.CoreWebView2?.DocumentTitle != expected; i++)
                await Task.Delay(75);
            check("Opens extension " + action, overlay == "Extension options" &&
                extensionView?.CoreWebView2?.DocumentTitle == expected);
            Dismiss(false);
        }
        foreach (var action in new[] { "disable", "enable" })
        {
            await InspectAddon(id);
            await ChangeAddon(id, action);
            check("Can " + action + " a tested extension", otherAddons.GetValueOrDefault(id)?.IsEnabled == (action == "enable"));
        }
        ConfirmRemoval(id, "Reading tools");
        await ChangeAddon(id, "remove");
        check("Unregister removes the local test extension", !otherAddons.ContainsKey(id) && !store.Load().ImportedExtensions.ContainsKey(id));
        Dismiss();
    }

    // Test regular-tab persistence and private isolation with a synthetic site.
    // Keep the HTML and extension entirely inside the disposable test profile.
    async Task CheckAddonPages(Action<string, bool> check)
    {
        var original = Current;
        const string url = "https://example.invalid/";
        foreach (var kind in new[] { "First", "Private", "Reopened" })
        {
            bool priv = kind == "Private";
            NewTab("", priv);
            var tab = Current;
            try
            {
                var p = pages[tab.Id];
                await InitializeWeb(p).WaitAsync(TimeSpan.FromSeconds(25));
                var core = p.Core!;
                using var fixture = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                using (var writer = new Windows.Storage.Streams.DataWriter(fixture))
                {
                    writer.WriteString("<!doctype html><title>Local page</title><p>Example</p>");
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                fixture.Seek(0);
                core.WebResourceRequested += (_, e) =>
                {
                    e.Response = e.Request.Uri == url
                        ? core.Environment.CreateWebResourceResponse(fixture, 200, "OK", "Content-Type: text/html\r\nCache-Control: no-store")
                        : core.Environment.CreateWebResourceResponse(null, 404, "Offline", "");
                };
                await Navigate(p, url, true);
                for (int i = 0; i < 120 && p.Loading; i++) await Task.Delay(50);
                check(kind + " local page rendered", core.DocumentTitle == "Local page" && core.Profile.IsInPrivateModeEnabled == priv);
                const string marker = "document.documentElement.dataset.readingTools === 'active'";
                for (int i = 0; !priv && i < 30 && await core.ExecuteScriptAsync(marker) != "true"; i++) await Task.Delay(100);
                if (priv) await Task.Delay(300);
                check(kind + " extension isolation", await core.ExecuteScriptAsync(marker) == (priv ? "false" : "true"));
                if (kind == "First")
                    await core.ExecuteScriptAsync("document.cookie = 'siftSample=yes; SameSite=Strict; Secure'; localStorage.sample = 'ok'");
                else check(kind + " cookie and storage isolation", await core.ExecuteScriptAsync(priv
                    ? "!document.cookie.includes('siftSample=') && !localStorage.sample"
                    : "document.cookie.includes('siftSample=yes') && localStorage.sample === 'ok'") == "true");
            }
            catch (Exception e) { App.TraceCheck("WebView2 test " + e); check(kind + " web page opened", false); }
            finally { tab.Url = ""; CloseTab(tab); }
        }
        Select(original);
    }
}
