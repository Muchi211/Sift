namespace Sift;

internal sealed partial class BrowserWindow
{
    bool testingConnection;

    void ConnectionPanel()
    {
        var panel = GridOf(null, [Auto, Star()]);
        var bar = GridOf([Star(), Auto]);
        bar.Padding = new(20, 14, 13, 8);
        bar.Add(Text("Connection check", 19, Ink, true));
        var exit = bar.Add(Tool("\uE711", "Close", () => Dismiss()), 1);
        panel.Add(bar);
        var body = Stack(12);
        body.Margin = new(20, 8, 20, 22);
        panel.Add(Scroller(body), 0, 1);
        body.Children.Add(Prose("Check the browser engine and text reader separately. Both tests contact www.iana.org over HTTPS. The browser check uses a temporary private tab. No report is uploaded."));
        body.Children.Add(Rule());
        var runtime = Prose("Waiting to check", 13);
        var browser = Prose("Waiting to check", 13);
        var text = Prose("Waiting to check", 13);
        foreach (var (key, result) in new[] { ("WebView2 Runtime", runtime), ("Page rendering and JavaScript", browser), ("Text view over HTTPS", text) })
        {
            body.Children.Add(Text(key, 14, Ink, true));
            body.Children.Add(result);
        }
        var button = LabelButton("Run checks", () => { }, true);
        var activity = new ProgressBar { Height = 2 };
        activity.Visible(false);
        body.Children.Add(activity);
        body.Children.Add(button);
        if (testingConnection)
        {
            button.IsEnabled = false;
            browser.Text = "An earlier check is still running. Reopen this panel in a moment.";
        }
        button.Click += async (_, _) =>
        {
            if (testingConnection)
                return;
            testingConnection = true;
            button.IsEnabled = false;
            activity.Visible(true);
            activity.IsIndeterminate = true;
            runtime.Text = browser.Text = text.Text = "Checking…";
            runtime.Foreground = browser.Foreground = text.Foreground = Muted;
            try
            {
                await TestConnection((i, pass, message) =>
                {
                    if (quitting)
                        return;
                    var line = i == 0 ? runtime : i == 1 ? browser : text;
                    line.Text = message;
                    line.Foreground = pass ? Good : Warning;
                });
            }
            finally
            {
                testingConnection = false;
                if (!quitting)
                {
                    button.IsEnabled = true;
                    activity.Visible(false);
                    activity.IsIndeterminate = false;
                }
            }
        };
        Pop("Connection", panel, exit);
    }

    async Task TestConnection(Action<int, bool, string> report)
    {
        const string address = "https://www.iana.org/help/example-domains";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(28));
        var reader = TestText();
        WebView2? view = null;
        bool runtime = false;
        try
        {
            var env = await Engine().WaitAsync(limit.Token);
            report(0, true, "Detected " + env.BrowserVersionString);
            runtime = true;
            var box = new WebView2 { Width = 10, Height = 10, IsHitTestVisible = false, IsTabStop = false, Opacity = 0 };
            view = box;
            root.Children.Insert(0, box);
            Exception? error = null;
            box.CoreWebView2Initialized += (_, e) => error = e.Exception;
            var options = Controller(env, true);
            options.ProfileName = "Check_" + Guid.NewGuid().ToString("N");
            await box.EnsureCoreWebView2Async(env, options).AsTask().WaitAsync(limit.Token);
            var c = box.CoreWebView2 ?? throw error ?? new InvalidOperationException("Could not open a page.");
            if (!c.Profile.IsInPrivateModeEnabled)
                throw new InvalidOperationException("Private mode unavailable.");
            c.Settings.IsWebMessageEnabled = false;
            c.Settings.AreHostObjectsAllowed = false;
            c.Settings.IsPasswordAutosaveEnabled = false;
            c.Settings.IsGeneralAutofillEnabled = false;
            c.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            c.NewWindowRequested += (_, e) => e.Handled = true;
            c.DownloadStarting += (_, e) => e.Cancel = true;
            c.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
            c.NavigationStarting += (_, e) => e.Cancel = !(Navigation.Host(e.Uri) == "www.iana.org" && e.Uri.StartsWith("https://", StringComparison.Ordinal));
            var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            c.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess ? e.HttpStatusCode : 0);
            c.Navigate(address);
            int status = await done.Task.WaitAsync(limit.Token);
            bool rendered = status == 200 && await c.ExecuteScriptAsync("document.body?.innerText.includes('Example Domains') === true") == "true";
            report(1, rendered, rendered ? "Passed. The browser rendered IANA and ran JavaScript." : $"Could not verify the page text. HTTP status {status}.");
        }
        catch (Exception ex)
        {
            string problem = ex is OperationCanceledException ? "The check timed out." : $"Could not start the browser check (0x{ex.HResult:X8}).";
            if (!runtime)
                report(0, false, problem);
            report(1, false, problem + " A successful text check only confirms the reader’s connection.");
        }
        finally
        {
            if (view != null && !quitting)
            {
                root.Children.Remove(view);
                try
                {
                    view.Close();
                }
                catch { }
            }
        }
        await reader;
        async Task TestText()
        {
            try
            {
                var article = await Article.Fetch(address, limit.Token);
                bool read = article.Title.Contains("Example Domains") && article.Items.Count > 0;
                report(2, read, read ? "Passed. Received IANA’s article over HTTPS." : "IANA responded with unexpected content.");
            }
            catch (Exception ex) { report(2, false, ex is OperationCanceledException ? "The check timed out." : "The reader could not open IANA."); }
        }
    }
}
