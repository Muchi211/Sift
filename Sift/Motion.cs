using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Composition;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace Sift;

internal sealed partial class BrowserWindow
{
    // Timings adapted from Search's Design.swift (Office Commun,
    // MIT, see LICENSE-Search.txt). Sample springs once, on the compositor.
    // No per-frame layout, page snapshots, input blockers or delayed clicks.
    readonly UISettings systemUi = new();
    string MotionPreference => state.ReduceMotion ? "Off" : state.QuickMotion ? "Quick" : "Smooth";
    void ChangeMotion(string choice)
    {
        state.ReduceMotion = choice == "Off";
        state.QuickMotion = choice == "Quick";
        if (state.ReduceMotion)
        {
            ReleasePress();
            StopSheetMotion();
        }
        else if (sheet.Child != null) RevealField(sheet.Child);
        Dirty();
    }
    bool MotionEnabled => !state.ReduceMotion && systemUi.AnimationsEnabled;
    const int QuickMs = 96, RepeatWindow = 110;
    const float Give = .97f;
    enum Curve { Quick, Settle, Glide, Fold }
    readonly Dictionary<(Curve Curve, Vector3 From, Vector3 To), Vector3KeyFrameAnimation> moves = [];
    readonly Dictionary<(float From, int Ms), ScalarKeyFrameAnimation> fades = [];
    CubicBezierEasingFunction? easeOut;
    CubicBezierEasingFunction Ease(Compositor compositor) =>
        easeOut ??= compositor.CreateCubicBezierEasingFunction(new Vector2(.16f, .72f), new Vector2(.27f, 1));
    long batteryRead = -10000, markerTime, rowTime, barTime;
    bool batterySaver;
    bool LightMotion
    {
        get
        {
            if (state.QuickMotion) return true;
            long now = Environment.TickCount64;
            if (now - batteryRead > 8000)
            {
                batteryRead = now;
                try
                {
                    batterySaver = Windows.System.Power.PowerManager.EnergySaverStatus ==
                        Windows.System.Power.EnergySaverStatus.On;
                }
                catch { batterySaver = false; }
            }
            return batterySaver;
        }
    }

    // The unit step response of a damped spring. Response is a period, not
    // the duration for which the UI is locked. The destination is live at t=0.
    static float SpringAt(double t, double period, double damping)
    {
        var w = 2 * Math.PI / period;
        var d = Math.Sqrt(1 - damping * damping);
        var a = w * d * t;
        return (float)(1 - Math.Exp(-damping * w * t) * (Math.Cos(a) + damping / d * Math.Sin(a)));
    }

    void VectorMotion(Visual visual, string property, Vector3 from, Vector3 to, Curve curve)
    {
        if (from == to) return;
        bool light = LightMotion;
        if (light) curve = Curve.Quick;
        if (!moves.TryGetValue((curve, from, to), out var move))
        {
            var compositor = visual.Compositor;
            move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0, from);
            if (curve == Curve.Quick)
            {
                move.InsertKeyFrame(1, to, Ease(compositor));
                move.Duration = TimeSpan.FromMilliseconds(QuickMs);
            }
            else
            {
                var (period, damping) = curve switch
                {
                    Curve.Fold => (.14, .86),
                    Curve.Glide => (.205, .84),
                    _ => (.18, .82)
                };
                var linear = compositor.CreateLinearEasingFunction();
                const int segments = 24;
                for (int i = 1; i < segments; i++)
                {
                    float part = (float)i / segments;
                    move.InsertKeyFrame(part, Vector3.Lerp(from, to, SpringAt(period * part, period, damping)), linear);
                }
                move.InsertKeyFrame(1, to, linear);
                move.Duration = TimeSpan.FromSeconds(period);
            }
            move.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            moves.Add((curve, from, to), move);
        }
        visual.StartAnimation(property, move);
    }

    void OpacityIn(UIElement element, float from = .72f, int ms = QuickMs)
    {
        if (!MotionEnabled) return;
        if (LightMotion) ms = Math.Min(ms, QuickMs);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!fades.TryGetValue((from, ms), out var animation))
        {
            animation = visual.Compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(0, from);
            animation.InsertKeyFrame(1, 1, Ease(visual.Compositor));
            animation.Duration = TimeSpan.FromMilliseconds(ms);
            animation.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            fades.Add((from, ms), animation);
        }
        visual.StartAnimation("Opacity", animation);
    }
    void Shift(UIElement element, int x, int y, Curve curve)
    {
        if (!MotionEnabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        VectorMotion(visual, "Translation", new Vector3(x, y, 0), Vector3.Zero, curve);
    }
    void Breathe(FrameworkElement element, float from, float to, Curve curve)
    {
        if (!MotionEnabled || element.ActualWidth <= 0 || element.ActualHeight <= 0) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        VectorMotion(visual, "Scale", new(from, from, 1), new(to, to, 1), curve);
    }

    static bool Rapid(ref long last)
    {
        long now = Environment.TickCount64;
        bool repeat = now - last < RepeatWindow;
        last = now;
        return repeat;
    }
    bool AnimateSelection(Cell? previous, Cell current)
    {
        if (Rapid(ref markerTime) || previous == null || previous == current || previous.Small != current.Small ||
            !current.Host.IsLoaded || !previous.Host.IsLoaded || !MotionEnabled) return false;
        var delta = previous.Host.TransformToVisual(current.Host).TransformPoint(default);
        float d = (float)(current.Top ? delta.X : delta.Y);
        if (d == 0 || Math.Abs(d) > (current.Top ? 195 : 48)) return false;
        int nudge = Math.Sign(d) * (current.Top ? 20 : 10);
        Shift(current.Marker, current.Top ? nudge : 0, current.Top ? 0 : nudge, Curve.Fold);
        return true;
    }
    long resultTime, gapTime;
    void SelectResult(FontIcon icon)
    {
        if (MotionEnabled && !LightMotion && !Rapid(ref resultTime)) Shift(icon, -3, 0, Curve.Fold);
    }
    // The list closes the gap immediately. Only the contents of adjacent
    // surviving rows settle, keeping both the select and close targets live.
    void SettleGap(int index)
    {
        if (index < 0 || index >= cells.Count || HiddenColumn || full || !MotionEnabled ||
            LightMotion || Rapid(ref gapTime)) return;
        for (int i = index; i < Math.Min(index + 3, cells.Count); i++)
        {
            var cell = cells[i];
            if (cell.Pinned || cell.Hit?.Content is not FrameworkElement { IsLoaded: true } content) continue;
            int distance = 7 - 2 * (i - index);
            Shift(content, cell.Top ? distance : 0, cell.Top ? 0 : distance, Curve.Fold);
        }
    }
    void TabArrived(UIElement element)
    {
        if (!MotionEnabled || Rapid(ref rowTime)) return;
        OpacityIn(element, .55f);
        Shift(element, state.TopTabs ? 6 : 0, state.TopTabs ? 0 : -5, Curve.Settle);
    }
    void AnimateLayout()
    {
        if (!MotionEnabled || Rapid(ref barTime)) return;
        if (HiddenColumn)
        {
            // Commit the new layout synchronously. Only the toggle moves,
            // so a live website never slides out from under a click.
            Shift(layoutToggle, state.Layout.SideRight ? -4 : 4, 0, Curve.Fold);
            return;
        }
        UIElement bar = state.TopTabs ? strip : side;
        OpacityIn(bar, .72f, 115);
        Shift(bar, state.TopTabs ? 0 : state.Layout.SideRight ? 14 : -14, state.TopTabs ? -7 : 0, Curve.Fold);
    }
    void RevealField(UIElement element)
    {
        if (!MotionEnabled) return;
        OpacityIn(element, .56f);
        Shift(element, 0, 5, Curve.Settle);
    }
    void RevealSheet(FrameworkElement body, string type)
    {
        if (!MotionEnabled) return;
        bool field = type is "Address" or "Tabs";
        bool dialog = field || type == "Settings" || ModalSheet;
        OpacityIn(body, .70f, 115);
        if (dialog)
        {
            // Leave the XAML container and its click targets at final size.
            // Start scale once the body is measured, only if still on screen.
            int ticket = overlayVersion;
            void Arrive()
            {
                if (quitting || !MotionEnabled || overlayVersion != ticket || sheet.Child != body) return;
                Breathe(body, field ? Give : .982f, 1, Curve.Settle);
            }
            if (body.IsLoaded) Arrive();
            else
            {
                void OnLoaded(object sender, RoutedEventArgs args)
                {
                    body.Loaded -= OnLoaded;
                    Arrive();
                }
                body.Loaded += OnLoaded;
            }
        }
        else Shift(body, 12, 0, Curve.Glide);
    }
    void StopSheetMotion()
    {
        if (sheet.Child is not FrameworkElement body) return;
        var visual = ElementCompositionPreview.GetElementVisual(body);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        // Only elements that have been shifted have the optional translation property.
        if (visual.Properties.TryGetVector3("Translation", out _) == CompositionGetValueStatus.Succeeded)
            visual.StopAnimation("Translation");
    }
    void RevealMenu(ScrollViewer scroll, bool restoring)
    {
        if (!MotionEnabled) return;
        OpacityIn(scroll, .65f);
        if (levels.Count > 1 || restoring) Shift(scroll, restoring ? -6 : 6, 0, Curve.Quick);
        else Shift(scroll, 0, -4, Curve.Quick);
    }
    void Fade(UIElement element)
    {
        OpacityIn(element, element == toast ? .48f : .78f, 150);
        if (element == toast) Shift(toast, 0, 7, Curve.Settle);
    }

    // Animate a nested glyph, never the clickable rectangle. Reversing a
    // hover picks up at the current compositor value rather than jumping.
    Vector3KeyFrameAnimation? lift, settle;
    void LiftOnHover(Button item, FrameworkElement glyph)
    {
        bool raised = false;
        item.PointerEntered += (_, _) => Lift(true);
        item.PointerExited += (_, _) => Lift(false);
        item.Unloaded += (_, _) => Lift(false);
        void Lift(bool up)
        {
            if (raised == up) return;
            if (up && (!MotionEnabled || LightMotion)) return;
            raised = up;
            ElementCompositionPreview.SetIsTranslationEnabled(glyph, true);
            var visual = ElementCompositionPreview.GetElementVisual(glyph);
            if (!MotionEnabled || LightMotion || !glyph.IsLoaded)
            {
                visual.StopAnimation("Translation");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                return;
            }
            ref var effect = ref (up ? ref lift : ref settle);
            if (effect == null)
            {
                effect = visual.Compositor.CreateVector3KeyFrameAnimation();
                effect.InsertExpressionKeyFrame(0, "this.StartingValue");
                effect.InsertKeyFrame(1, new Vector3(0, up ? -2 : 0, 0), Ease(visual.Compositor));
                effect.Duration = TimeSpan.FromMilliseconds(up ? 110 : 130);
                effect.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            }
            visual.StartAnimation("Translation", effect);
        }
    }

    // Let the Button retain capture, keyboard state and its whole hit area.
    // A short tap still has a complete release spring, even on a 60 Hz panel.
    void PressFeedback(Button button)
    {
        button.Resources["ButtonBackgroundPressed"] = Line;
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(PressedVisual), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(ReleasedVisual), true);
        button.PointerCanceled += ReleasedVisual;
        button.PointerCaptureLost += ReleasedVisual;
    }
    FrameworkElement? pressing;
    void PressedVisual(object sender, PointerRoutedEventArgs args)
    {
        if (!MotionEnabled || sender is not Button { IsEnabled: true, Content: FrameworkElement target } ||
            !args.GetCurrentPoint(target).Properties.IsLeftButtonPressed) return;
        ReleasePress();
        pressing = target;
        Breathe(target, 1, target is FontIcon ? .88f : Give, Curve.Quick);
    }
    void ReleasedVisual(object sender, PointerRoutedEventArgs args)
    {
        if (sender is Button b && ReferenceEquals(b.Content, pressing)) ReleasePress();
    }
    void ReleasePress()
    {
        if (pressing is not { } target) return;
        pressing = null;
        if (MotionEnabled && target.IsLoaded) Breathe(target, target is FontIcon ? .88f : Give, 1, Curve.Settle);
        else
        {
            var visual = ElementCompositionPreview.GetElementVisual(target);
            visual.StopAnimation("Scale");
            visual.Scale = Vector3.One;
        }
    }
}

