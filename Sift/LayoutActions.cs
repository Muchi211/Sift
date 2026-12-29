namespace Sift;

internal sealed partial class BrowserWindow
{
    void ApplySidebarSide()
    {
        bool right = state.Layout.SideRight;
        int col = right ? 1 : 0;
        layout.ColumnDefinitions[col].Width = Auto;
        layout.ColumnDefinitions[1 - col].Width = Star();
        Grid.SetColumn(side, col);
        Grid.SetColumn(seam, col);
        Grid.SetColumn(stage, 1 - col);
        seam.HorizontalAlignment = right ? H.Left : H.Right;
        side.BorderThickness = !Quiet ? new(0) : right ? new(1, 0, 0, 0) : new(0, 0, 1, 0);
        side.ColumnDefinitions[col].Width = Star();
        side.ColumnDefinitions[1 - col].Width = Px(4);
        Grid.SetColumn(grip, 1 - col);
        Grid.SetColumn(spaceButton, col);
        Grid.SetColumn(tabsScroll, col);
        Grid.SetColumn(bottomTools, col);
    }

    void SetNewTabPosition(string value)
    {
        if (quitting || value == state.Layout.NewTab || value is not ("After" or "Before" or "Fixed")) return;
        state.Layout = state.Layout with { NewTab = value };
        tabStyle = null;
        RenderTabs();
        Dirty();
    }

    static (string Label, string Glyph) LayoutInfo(string id) => id switch
    {
        "new" => ("New tab", "\uE710"),
        "private" => ("Private tab", "\uE72E"),
        "search" => ("Find tabs", "\uE721"),
        "settings" => ("Settings", "\uE713"),
        "nomusic" => ("NoMusic", "\uE767"),
        "blur" => ("HaramBlur", "\uE890"),
        "full" => ("Full screen", "\uE740"),
        "passwords" => ("Passwords", "\uE8D7"),
        "profiles" => ("Profiles", "\uE77B"),
        "downloads" => ("Downloads", "\uE896"),
        "extensions" => ("Extensions", "\uEA86"),
        "theme" => ("Light / dark", "\uE708"),
        "bookmarks" => ("Bookmarks", "\uE734"),
        "history" => ("History", "\uE81C"),
        "open" => ("Open file", "\uE838"),
        "split" => ("Split view", "\uE8A9"),
        "spaces" => ("Spaces", "\uE8F1"),
        "layout" => ("Tab layout", "\uE90C"),
        "home" => ("Home", "\uE80F"),
        "sidebar" => ("Sidebar", "\uE8A0"),
        "back" => ("Back", "\uE72B"),
        "forward" => ("Forward", "\uE72A"),
        "reload" => ("Reload", "\uE72C"),
        "address" => ("Address", "\uE774"),
        "bookmark" => ("Save page", "\uE735"),
        "shield" => ("Protection", "\uEA18"),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    Button LayoutAction(string id)
    {
        var (label, glyph) = LayoutInfo(id);
        Button button = null!;
        button = Tool(glyph, label, () => RunLayoutAction(id, button));
        if (id == "new")
            button.RightTapped += (_, e) => { e.Handled = true; CustomizeLayout("Tabs"); };
        return button;
    }

    void RunLayoutAction(string id, Button source)
    {
        if (quitting || !source.IsLoaded || source.Visibility != Visibility.Visible || !source.IsEnabled || ModalSheet) return;
        switch (id)
        {
            case "new": NewTab(); break;
            case "nomusic": ShowNoMusic(); break;
            case "blur": ShowHaramBlur(); break;
            case "full": ToggleFull(); break;
            case "passwords": OpenPasswords(); break;
            case "private": NewTab("", true); break;
            case "profiles": ShowProfiles(); break;
            case "search": ShowAddress(true); break;
            case "settings": ShowPanel("Settings"); break;
            case "extensions": ToggleAddons(); break;
            case "spaces": SpaceMenu(source); break;
            case "layout": ShowLayouts(source); break;
            case "downloads": ShowDownloads(); break;
            case "open": ChooseFiles(); break;
            case "split": SplitMenu(); break;
            case "history": ShowPanel("History"); break;
            case "bookmarks": ShowPanel("Bookmarks"); break;
            case "home": GoHome(); break;
            case "theme": ToggleAppearance(); break;
        }
    }
}
