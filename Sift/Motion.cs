using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Search's light motion uses 140 ms turns, 160 ms settles, and a 3% press.
    // Use the compositor so frames don't force another layout of the tab list.
    readonly UISettings systemUi = new();
    bool MotionEnabled => !state.ReduceMotion && systemUi.AnimationsEnabled;
    void Fade(UIElement element) => Reveal(element, 0, 0, 200);
    void Reveal(UIElement element, float x, float y, int milliseconds, float from = .36f)
    {
        if (!MotionEnabled)
            return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(.18f, .7f), new Vector2(.27f, 1));
        if (from < 1)
        {
            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(0, from);
            opacity.InsertKeyFrame(1, 1, ease);
            opacity.Duration = TimeSpan.FromMilliseconds(milliseconds);
            visual.StartAnimation("Opacity", opacity);
        }
        if (x == 0 && y == 0)
            return;
        // Preserve the Z offset of native shadows.
        var end = element.Translation;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, end + new Vector3(x, y, 0));
        slide.InsertKeyFrame(1, end, ease);
        slide.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Translation", slide);
    }
    void PressFeedback(Button button)
    {
        bool down = false;
        void Apply(bool pressed)
        {
            if (down == pressed || (!MotionEnabled && pressed))
                return;
            down = pressed;
            var visual = ElementCompositionPreview.GetElementVisual(button);
            visual.CenterPoint = new Vector3((float)button.ActualWidth * .5f, (float)button.ActualHeight * .5f, 0);
            var scale = visual.Compositor.CreateVector3KeyFrameAnimation();
            scale.Duration = TimeSpan.FromMilliseconds(pressed ? 70 : 140);
            scale.InsertKeyFrame(1, pressed ? new Vector3(.97f, .97f, 1) : Vector3.One);
            visual.StartAnimation("Scale", scale);
        }
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => { if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) Apply(true); }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Apply(false)), true);
        button.PointerCaptureLost += (_, _) => Apply(false);
        button.PointerCanceled += (_, _) => Apply(false);
        button.PointerExited += (_, _) => Apply(false);
    }
}
