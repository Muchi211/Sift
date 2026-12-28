namespace Sift;

internal sealed partial class BrowserWindow
{
    // Keep the same controls alive while changing modes so the next click,
    // keyboard focus and scroll position stay in the settings panel.
    void AddMediaOptions(StackPanel body)
    {
        var paint = new List<Action>();
        var detectedHint = Prose("", 12);
        var allHint = Prose("", 12);
        var status = Prose("", 12, Accent);
        int[] radii = [12, 26, 48];
        var strength = Stack(7);
        void Refresh()
        {
            foreach (var update in paint) update();
            strength.Visible(state.MediaMask == 1 || (state.MediaMask == 0 && state.DetectedMediaMode == 1));
            detectedHint.Text = state.DetectedMediaMode switch
            {
                1 => "Sift blurs flagged images and videos, even on hover.",
                2 => "Cover flagged items in black, including pending items marked by Blurry Start. Media still loads and audio can play.",
                _ => "Use the extension’s own blur and hover settings."
            };
            allHint.Text = state.MediaMask switch
            {
                1 => "Blur common images, videos and canvases. Flagged items set to Block stay black.",
                2 => "Hide common images, videos and canvases. Media still loads.",
                3 => "Stop new image and media requests, including audio. Sift also blacks out common players. Some streams and backgrounds can get through.",
                _ => "Choose Block to stop new image and media requests even without HaramBlur."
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
            status.Text = applied ? "Reload to update embedded frames or recover blocked media."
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
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                var caption = Text(choices[i], 13, Ink, true);
                var button = row.Add(Clickable(caption, label + " " + choices[i], () =>
                {
                    if (selected() != index) Choose(() => select(index));
                }, 34, false), i);
                button.Padding = new(2, 0, 2, 0);
                paint.Add(() =>
                {
                    bool active = selected() == index;
                    caption.Foreground = active ? Brush(0xffffff) : Ink;
                    button.Background = active ? Brush(0x315fbe) : Clear;
                    button.Resources["ButtonBackgroundPointerOver"] = active ? Brush(0x2957b0) : Tile;
                    button.Resources["ButtonBackgroundPressed"] = active ? Brush(0x224992) : Wash;
                    button.IsEnabled = !blurBusy;
                    AutomationProperties.SetItemStatus(button, active ? "Selected" : "");
                });
            }
            return row;
        }
        body.Children.Add(Text("Detected items", 15, Ink, true));
        body.Children.Add(Prose(string.IsNullOrEmpty(state.HaramBlurId)
            ? "Install and enable HaramBlur below to use this setting in regular tabs."
            : "Applies when HaramBlur detects an image or video in a regular tab.", 12));
        body.Children.Add(Picker("Detected items", ["Original", "Blur", "Block"],
            () => state.DetectedMediaMode, mode => state.DetectedMediaMode = mode));
        body.Children.Add(detectedHint);
        body.Children.Add(Rule());
        body.Children.Add(Text("All media", 15, Ink, true));
        body.Children.Add(Prose("Built into Sift for both regular and private web tabs.", 12));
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
