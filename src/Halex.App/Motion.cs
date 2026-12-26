using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Halex.App;

/// <summary>Short entrance and hover animations. All of them respect Windows' "Animation effects" setting.</summary>
internal static class Motion
{
    private static readonly IEasingFunction Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static CubicEase Frozen(CubicEase e) { e.Freeze(); return e; }
    private static bool On => SystemParameters.ClientAreaAnimation;

    private static DoubleAnimationUsingKeyFrames Track(double from, double to, int delay, int ms) => new()
    {
        FillBehavior = FillBehavior.Stop, // afterwards the element is back to its plain, untouched values
        KeyFrames = { new DiscreteDoubleKeyFrame(from, TimeSpan.Zero), new DiscreteDoubleKeyFrame(from, TimeSpan.FromMilliseconds(delay)), new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds(delay + ms), Out) },
    };

    /// <summary>Fade in while rising a little.</summary>
    public static void Enter(FrameworkElement e, int delay = 0, double rise = 10)
    {
        if (!On) return;
        var t = new TranslateTransform(); e.RenderTransform = t;
        e.BeginAnimation(UIElement.OpacityProperty, Track(0, 1, delay, 180)); t.BeginAnimation(TranslateTransform.YProperty, Track(rise, 0, delay, 240));
    }

    /// <summary>Enter one after another; everything past the first dozen arrives together.</summary>
    public static void EnterEach(IEnumerable<UIElement> items) { var i = 0; foreach (var e in items.OfType<FrameworkElement>()) Enter(e, Math.Min(i++, 12) * 30); }

    /// <summary>Grow into place (logo, selection bar).</summary>
    public static void Grow(FrameworkElement e, double from, bool heightOnly = false)
    {
        if (!On) return;
        var s = new ScaleTransform(); e.RenderTransformOrigin = new(0.5, 0.5); e.RenderTransform = s;
        s.BeginAnimation(ScaleTransform.ScaleYProperty, Track(from, 1, 0, 260)); if (!heightOnly) s.BeginAnimation(ScaleTransform.ScaleXProperty, Track(from, 1, 0, 260));
    }

    /// <summary>Move from wherever it is now to a new opacity and stay there; safe to reverse halfway.</summary>
    public static void Fade(UIElement e, double to)
    {
        if (On) e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(120)) { EasingFunction = Out });
        else e.Opacity = to;
    }
}
