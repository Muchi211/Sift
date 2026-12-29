namespace Sift;

internal sealed partial class BrowserWindow
{
    Grid? toolbarTitle;
    string[]? toolbarOrder;
    Dictionary<string, Button>? extraTools;
    (string Id, Button Control)[]? fittedTools;

    Button? ToolbarExtra(string id) => toolbarOrder != null && toolbarOrder.Contains(id)
        ? extraTools?.GetValueOrDefault(id) : null;

    Button ToolbarButton(string id)
    {
        var existing = id switch
        {
            "sidebar" => layoutToggle,
            "back" => back,
            "forward" => forward,
            "reload" => refresh,
            "home" => homeButton,
            "bookmark" => bookmarkButton,
            "shield" => shield,
            "downloads" => downloadButton,
            "extensions" => addonButton,
            "theme" => appearanceToggle,
            "profiles" => profileButton,
            _ => null
        };
        if (existing != null) return existing;
        extraTools ??= [];
        if (!extraTools.TryGetValue(id, out var button))
        {
            button = LayoutAction(id);
            extraTools.Add(id, button);
            head.Add(button);
            PressFeedback(button);
            WatchToolbarInput(button);
        }
        return button;
    }

    // Keep the address, its copy action and the native drag surface attached.
    // A layout edit moves their shared star column, never the elements themselves.
    void ConfigureToolbar(Grid? title = null)
    {
        if (title != null) toolbarTitle = title;
        var requested = state.Layout.Toolbar;
        if (requested == null ? toolbarOrder == null : toolbarOrder?.SequenceEqual(requested) == true)
            return;

        toolbarOrder = requested?.ToArray();
        string[] order = toolbarOrder ??
            ["sidebar", "back", "forward", "reload", "home", "address", "bookmark",
             "shield", "downloads", "extensions", "theme", "profiles"];
        foreach (var button in head.Children.OfType<Button>())
            if (button != more) button.Visible(false);
        head.ColumnDefinitions.Clear();
        var actions = new List<(string Id, Button Control)>();
        for (int i = 0; i < order.Length; i++)
        {
            string id = order[i];
            bool address = id == "address";
            head.ColumnDefinitions.Add(new() { Width = address ? Star() : Auto });
            if (address)
            {
                Grid.SetColumn(toolbarTitle!, i);
                location.TabIndex = 2 * i;
                copyLink.TabIndex = 2 * i + 1;
            }
            else
            {
                var button = ToolbarButton(id);
                Grid.SetColumn(button, i);
                button.TabIndex = 2 * i;
                actions.Add((id, button));
            }
        }
        head.ColumnDefinitions.Add(new() { Width = Auto });
        Grid.SetColumn(more, order.Length);
        more.TabIndex = 2 * order.Length;
        if (progress != null) Grid.SetColumnSpan(progress, head.ColumnDefinitions.Count);
        if (requested == null) layoutToggle.Visible(true);
        // Rank for fitting only. The visible order and keyboard order remain
        // exactly as chosen, even when individual controls need to collapse.
        fittedTools = requested == null ? null : actions.OrderBy(x => x.Id switch
        {
            "sidebar" or "new" => 0,
            "back" or "reload" or "shield" => 1,
            _ => 2
        }).ToArray();
        QueueToolbarInput();
    }

    void FitToolbar()
    {
        if (fittedTools == null) return;
        var tab = Current;
        bool hasPage = !tab.IsBlank;
        bool web = hasPage && !tab.Local;
        bool textView = web && pages.GetValueOrDefault(tab.Id)?.TextMode == true;
        double unit = Quiet ? 29 : 32;
        // Leave room for Windows caption controls, the fixed menu, and a
        // draggable gap. The address takes precedence over optional shortcuts.
        double space = root.ActualWidth - head.Padding.Left - head.Padding.Right - unit;
        int slots = (int)Math.Floor((space - (hasPage ? 224 : 48)) / unit);
        foreach (var (id, button) in fittedTools)
        {
            bool show = slots > 0 && (id switch
            {
                "back" or "forward" or "bookmark" => web,
                "shield" => web && !textView,
                "reload" => hasPage,
                "home" => hasPage || state.HomePage.Length != 0,
                "history" or "bookmarks" => !tab.Private,
                _ => true
            });
            if (show)
            {
                slots--;
                space -= unit;
            }
            if (show != (button.Visibility == Visibility.Visible)) button.Visible(show);
        }
        location.Visible(hasPage && space >= 78);
        location.Width = Math.Clamp(space - 48, 52, Quiet ? 440 : 514);
        UpdateCopyAction();
        QueueToolbarInput();
    }
}
