namespace Sift;

internal sealed partial class BrowserWindow
{
    // Keep the same controls alive while changing modes so the next click,
    // keyboard focus and scroll position stay in the settings panel.
    void AddMediaOptions(StackPanel body)
    {
        var paint = new List<Action>();
        var detectedHint = Prose("", 12.5);
        var allHint = Prose("", 12.5);
        var status = Prose("", 12, Accent);
        int[] radii = [12, 26, 48];
        var strength = Stack(7);
        void Refresh()
        {
            foreach (var update in paint) update();
            strength.Visible(state.MediaMask == 1 || (state.MediaMask == 0 && state.DetectedMediaMode == 1));
            string need = string.IsNullOrEmpty(state.HaramBlurId) ? "Requires HaramBlur. " :
                blurAddon?.IsEnabled == false ? "Enable HaramBlur below. " : "";
            detectedHint.Text = need + (state.DetectedMediaMode switch
            {
                1 => "Keep flagged images and videos blurred, even on hover.",
                2 => "Cover flagged and pending items in black. Media still loads and audio can play.",
                _ => "Use the extension’s own blur and hover rules."
            });
            allHint.Text = state.MediaMask switch
            {
                1 => "Blur images, videos and canvases. Detected items set to Block stay black.",
                2 => "Hide images, videos and canvases. Media still loads and audio can play.",
                3 => "Stop new image, video and audio requests and black out players. Some streams and backgrounds can still load.",
                _ => "Choose Block to stop new media requests, including audio, without installing an extension."
            };
        }
        async void Choose(Action set)
        {
            if (quitting || blurBusy) return;
            set();
            Save();
            blurBusy = true;
            Refresh();
            status.Text = "Applying…";
            status.Visible(true);
            bool applied = await RefreshMasks();
            blurBusy = false;
            if (!quitting && overlay == "Add-ons") ShowAddons();
            if (quitting || overlay != "HaramBlur") return;
            if (!body.IsLoaded) { ShowHaramBlur(); return; }
            Refresh();
            status.Text = applied ? "Reload to update embedded content or restore blocked media."
                : "Some tabs could not update. Reopen those tabs.";
        }
        Grid Picker(string label, string[] choices, Func<int> selected, Action<int> select)
        {
            var row = GridOf(choices.Select(_ => Star()).ToArray());
            row.Padding = new(3);
            row.ColumnSpacing = 3;
            row.CornerRadius = new(10);
            row.Background = Wash;
            Name(row, label, false);
            var white = Brush(0xffffff);
            var selectedFill = Brush(0x315fbe);
            var over = Brush(0x2957b0);
            var pressed = Brush(0x224992);
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                var content = GridOf([Auto, Star()]);
                var mark = content.Add(Icon("\uE73E", 11, white));
                mark.Margin = new(0, 0, 5, 0);
                var caption = Text(choices[i], 13, Ink, true);
                content.Add(caption, 1);
                var button = row.Add(Clickable(content, label + " " + choices[i], () =>
                {
                    if (selected() != index) Choose(() => select(index));
                }, 33, false), i);
                button.Padding = new(2, 0, 2, 0);
                void MarkSelection() => mark.Visible(selected() == index && button.ActualWidth >= 82);
                button.SizeChanged += (_, _) => MarkSelection();
                paint.Add(() =>
                {
                    bool active = selected() == index;
                    MarkSelection();
                    caption.Foreground = active ? white : Ink;
                    button.Background = active ? selectedFill : Clear;
                    button.Resources["ButtonBackgroundPointerOver"] = active ? over : Tile;
                    button.Resources["ButtonBackgroundPressed"] = active ? pressed : Wash;
                    button.IsEnabled = !blurBusy;
                    AutomationProperties.SetItemStatus(button, active ? "Selected" : "");
                });
            }
            return row;
        }
        body.Children.Add(AddonHeading("Detected items", "Regular tabs only"));
        body.Children.Add(Picker("Detected items", ["Original", "Blur", "Block"],
            () => state.DetectedMediaMode, mode => state.DetectedMediaMode = mode));
        body.Children.Add(detectedHint);
        body.Children.Add(Rule());
        body.Children.Add(AddonHeading("All media", "Sift  ·  Regular and private"));
        body.Children.Add(Picker("All media", ["Off", "Blur", "Hide", "Block"],
            () => state.MediaMask, mode => state.MediaMask = mode));
        body.Children.Add(allHint);
        strength.Children.Add(Text("Blur strength", 13, Ink, true));
        strength.Children.Add(Picker("Blur strength", ["Light", "Medium", "Strong"],
            () => Array.IndexOf(radii, state.MediaBlurRadius), index => state.MediaBlurRadius = radii[index]));
        body.Children.Add(strength);
        status.Visible(false);
        body.Children.Add(status);
        Refresh();
    }
}
