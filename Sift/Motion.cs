using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Composition;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace Sift;

internal sealed partial class BrowserWindow
{
    readonly UISettings systemUi = new();
    bool MotionEnabled => !state.ReduceMotion && systemUi.AnimationsEnabled;
    CubicBezierEasingFunction? settle;
    CubicBezierEasingFunction Ease(Compositor compositor) =>
        settle ??= compositor.CreateCubicBezierEasingFunction(new Vector2(.20f, .75f), new Vector2(.24f, 1));

    // Keep page pixels and input targets steady. Only the small accent travels
    // between adjacent rows. Skip long sweeps and repeated keyboard events.
    long markerTime;
    void GlideMarker(Cell? previous, Cell current)
    {
        if (previous == null || previous == current || !MotionEnabled) return;
        long now = Environment.TickCount64;
        bool rapid = now - markerTime < 62;
        markerTime = now;
        // Inactive markers are already transparent. No compositor call is
        // needed for a marker that never started moving, even on a fast return.
        if (rapid || !previous.Host.IsLoaded || !current.Host.IsLoaded) return;
        var delta = previous.Host.TransformToVisual(current.Host).TransformPoint(default);
        float d = (float)(current.Top ? delta.X : delta.Y);
        float limit = current.Top ? 195 : 81;
        if (Math.Abs(d) > limit || previous.Small != current.Small)
            d = Math.Sign(d) * (current.Top ? 18 : 9);
        Reveal(current.Marker, current.Top ? d : 0, current.Top ? 0 : d, 155, 1);
    }
    void AnimateLayout()
    {
        if (state.TopTabs) Reveal(strip, 0, -8, 165, .60f);
        else Reveal(side, Folded ? 9 : -16, 0, 175, .64f);
    }
    void Fade(UIElement element) => Reveal(element, 0, 0, 120, .66f);
    void Reveal(UIElement element, float x, float y, int milliseconds, float from = .36f)
    {
        if (!MotionEnabled)
            return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var ease = Ease(compositor);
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
        slide.StopBehavior = AnimationStopBehavior.SetToFinalValue;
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
            scale.Duration = TimeSpan.FromMilliseconds(pressed ? 75 : 165);
            scale.InsertKeyFrame(1, pressed ? new Vector3(.97f, .97f, 1) : Vector3.One, Ease(visual.Compositor));
            visual.StartAnimation("Scale", scale);
        }
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => { if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed) Apply(true); }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Apply(false)), true);
        button.PointerCaptureLost += (_, _) => Apply(false);
        button.PointerCanceled += (_, _) => Apply(false);
        button.PointerExited += (_, _) => Apply(false);
    }
}
