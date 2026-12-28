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

    // A held shortcut should show the final selection immediately. Only a
    // decorative, non-interactive accent moves, and only between nearby rows.
    const int RepeatWindow = 125;
    long markerTime, fadeTime;
    ScalarKeyFrameAnimation? fadeIn;
    bool AnimateSelection(Cell? previous, Cell current)
    {
        long now = Environment.TickCount64;
        bool rapid = now - markerTime < RepeatWindow;
        markerTime = now;
        if (rapid || previous == null || previous == current || previous.Small != current.Small ||
            !current.Host.IsLoaded || !previous.Host.IsLoaded || !MotionEnabled) return false;
        var delta = previous.Host.TransformToVisual(current.Host).TransformPoint(default);
        float d = (float)(current.Top ? delta.X : delta.Y);
        if (d == 0 || Math.Abs(d) > (current.Top ? 195 : 48)) return false;
        float nudge = Math.Sign(d) * (current.Top ? 6 : 4);
        var visual = ElementCompositionPreview.GetElementVisual(current.Marker);
        ElementCompositionPreview.SetIsTranslationEnabled(current.Marker, true);
        var slide = visual.Compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, current.Top ? new Vector3(nudge, 0, 0) : new Vector3(0, nudge, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, Ease(visual.Compositor));
        slide.StopBehavior = AnimationStopBehavior.SetToFinalValue;
        slide.Duration = TimeSpan.FromMilliseconds(72);
        visual.StartAnimation("Translation", slide);
        return true;
    }
    void AnimateLayout() => Fade(state.TopTabs ? strip : side);
    void Fade(UIElement element)
    {
        long now = Environment.TickCount64;
        bool rapid = now - fadeTime < RepeatWindow;
        fadeTime = now;
        if (rapid || !MotionEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (fadeIn == null)
        {
            fadeIn = visual.Compositor.CreateScalarKeyFrameAnimation();
            fadeIn.InsertKeyFrame(0, .90f);
            fadeIn.InsertKeyFrame(1, 1, Ease(visual.Compositor));
            fadeIn.Duration = TimeSpan.FromMilliseconds(64);
            fadeIn.StopBehavior = AnimationStopBehavior.SetToFinalValue;
        }
        visual.StartAnimation("Opacity", fadeIn);
    }

    // The native pressed state tracks pointer capture, keyboard and touch.
    // Keep the target and label at their final size from the first frame.
    void PressFeedback(Button button) => button.Resources["ButtonBackgroundPressed"] = Line;
}
