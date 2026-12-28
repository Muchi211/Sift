namespace Sift;

internal sealed partial class BrowserWindow
{
    internal void UpdateProfileButton()
    {
        if (!ready || quitting)
            return;
        var profile = Profile;
        var show = Profiles.Available.Skip(1).Any();
        profileButton.Visible(show);
        if (show && profileButton.Tag as LocalProfile != profile)
        {
            profileButton.Content = Avatar(profile, 20);
            profileButton.Tag = profile;
            Name(profileButton, "Profiles · " + profile.Name + "  Ctrl+Shift+M");
        }
        string caption = (Current.Private ? "Private tab" : Current.Label) + "  -  " + profile.Name + "  -  Sift";
        if (Title != caption)
            Title = caption;
    }
    FrameworkElement Avatar(LocalProfile profile, double size)
    {
        var initial = Text(Initial(profile.Name), size * .48, Brush(0xffffff), true);
        initial.HorizontalAlignment = H.Center;
        return new Border { Background = Brush(Tints[profile.Color]), Width = size, Height = size, CornerRadius = new(size / 2), Child = initial, VerticalAlignment = V.Center };
    }
    void ProfileAction(Action action)
    {
        try
        {
            action();
            App.Current.RefreshProfiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Notify(ex.Message);
        }
    }
    void ShowProfiles()
    {
        var panel = GridOf(null, [Auto, Star(), Auto]);
        var head = GridOf([Star(), Auto]);
        head.Padding = new(22, 14, 13, 7);
        head.Add(Text("Profiles", 20, Ink, true));
        var close = head.Add(Tool("\uE711", "Close profiles", () => Dismiss()), 1);
        panel.Add(head);
        var list = Stack(7);
        list.Margin = new(17, 7, 17, 14);
        list.Children.Add(Prose("Each profile opens in its own window with separate sign-ins, bookmarks, history and Spaces.", 13));
        list.Children.Add(Rule());
        foreach (var p in Profiles.Available)
        {
            bool here = p.Id == profileId;
            var line = GridOf([Star(), Auto]);
            var content = GridOf([Auto, Star()]);
            content.Add(Avatar(p, 34));
            var copy = content.Add(Stack(2), 1);
            copy.Margin = new(12, 0, 0, 0);
            copy.VerticalAlignment = V.Center;
            copy.Children.Add(Text(p.Name, 14, Ink, true));
            string hint = here ? "Current window" : App.Current.IsOpen(p.Id) ? "Switch to window" : "Open in new window";
            if (Profiles.Default.Id == p.Id)
                hint += "  ·  Startup";
            copy.Children.Add(Text(hint, 12, Muted));
            var open = line.Add(Clickable(content, p.Name + " · " + hint, () => ProfileAction(() =>
            {
                Dismiss(false);
                if (!here)
                    App.Current.OpenProfile(p.Id);
            }), 60));
            open.Padding = new(8, 0, 8, 0);
            open.HorizontalContentAlignment = H.Stretch;
            open.Background = here ? Tile : Clear;
            Button options = null!;
            options = line.Add(Tool("\uE712", "Manage " + p.Name, () =>
            {
                var menu = new MenuFlyout();
                menu.Option("Edit name and color", () => ProfileEditor(p), "\uE70F");
                if (Profiles.Default.Id != p.Id)
                    menu.Option("Open at startup", () => ProfileAction(() => { Profiles.MakeDefault(p.Id); ShowProfiles(); }));
                if (!App.Current.IsOpen(p.Id))
                    menu.Option("Archive profile", () => ProfileAction(() =>
                    {
                        Profiles.Archive(p.Id, true);
                        ShowProfiles();
                        Notify("Profile archived. All data has been kept.");
                    }));
                menu.ShowMenu(options);
            }), 1);
            list.Children.Add(line);
        }
        if (Profiles.Archived.Any())
        {
            list.Children.Add(Rule());
            list.Children.Add(Text("Archived profiles", 13, Ink, true));
            foreach (var p in Profiles.Archived)
                list.Children.Add(RowLink("\uE7A7", p.Name, "Restore", () => ProfileAction(() => { Profiles.Archive(p.Id, false); ShowProfiles(); })));
        }
        list.Children.Add(Rule());
        list.Children.Add(Prose("Anyone using this Windows account can open these profiles. Use separate Windows accounts for private access.", 12));
        panel.Add(Scroller(list), 0, 1);
        var add = panel.Add(LabelButton("Add profile", () => ProfileEditor(null), true), 0, 2);
        add.Margin = new(18, 8, 18, 18);
        add.Height = 39;
        Pop("Profiles", panel, close);
    }
    void ProfileEditor(LocalProfile? original)
    {
        var content = Stack(17);
        content.Padding = new(24);
        content.Children.Add(Text(original == null ? "Add profile" : "Edit profile", 20, Ink, true));
        var field = new TextBox { Text = original?.Name ?? "", PlaceholderText = "Profile name", MaxLength = 32 };
        Name(field, "Profile name", false);
        content.Children.Add(field);
        var row = Stack(8, true);
        int color = original?.Color ?? Profiles.Available.Count() % Tints.Length;
        void PaintChoices()
        {
            row.Children.Clear();
            for (int i = 0; i < Tints.Length; i++)
            {
                int candidate = i;
                var dot = new Border { Background = Brush(Tints[i]), Width = 25, Height = 25, CornerRadius = new(13) };
                if (color == i)
                    dot.Child = Icon("\uE73E", 12, Brush(0xffffff));
                var choice = Clickable(dot, new[] { "Blue", "Green", "Orange", "Purple", "Rose", "Grey" }[i], () => { color = candidate; PaintChoices(); }, 35);
                choice.Padding = new(4);
                row.Children.Add(choice);
            }
        }
        PaintChoices();
        content.Children.Add(row);
        if (original == null)
            content.Children.Add(Prose("A new profile starts with no saved logins. Sign in to your other account in its new window.", 13));
        void Commit()
        {
            ProfileAction(() =>
            {
                var saved = Profiles.Save(original?.Id, field.Text, color);
                if (original == null)
                {
                    Dismiss(false);
                    App.Current.OpenProfile(saved.Id);
                }
                else
                    ShowProfiles();
            });
        }
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Commit(); } };
        var actions = Stack(8, true);
        actions.HorizontalAlignment = H.Right;
        actions.Children.Add(LabelButton("Cancel", ShowProfiles));
        actions.Children.Add(LabelButton(original == null ? "Create and open" : "Save", Commit, true));
        content.Children.Add(actions);
        Pop("Profile editor", content, field);
    }
}
