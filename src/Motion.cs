using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Minzero;

/// Movement in the frame, in anime.js's manner: things arrive on its
/// easeOutExpo curve, lists come in staggered, and colours glide.
/// (anime.js itself runs in the pages the browser draws, like reading mode.)
public static class Motion
{
    /// anime.js's easeOutExpo: 1 − 2^(−10t).
    public sealed class OutExpo : EasingFunctionBase
    {
        protected override double EaseInCore(double t) => t >= 1 ? 1 : Math.Pow(2, 10 * (t - 1)); // mirrored by EaseOut
        protected override Freezable CreateInstanceCore() => new OutExpo();
    }

    public static readonly IEasingFunction Expo = Frozen(new OutExpo { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction Back = Frozen(new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut });

    static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

    static DoubleAnimation Anim(double from, double to, int ms, int delay, IEasingFunction ease) => new(from, to, TimeSpan.FromMilliseconds(ms))
    {
        BeginTime = TimeSpan.FromMilliseconds(delay),
        EasingFunction = ease,
        FillBehavior = FillBehavior.Stop,
    };

    /// Slides in from (dx, dy) and fades up, after `delay` ms.
    public static void In(UIElement el, double dx, double dy, int delay = 0, int ms = 520)
    {
        var tt = new TranslateTransform(dx, dy);
        el.RenderTransform = tt;
        el.Opacity = 0;
        var fade = Anim(0, 1, ms, delay, Expo);
        fade.Completed += (_, _) => el.Opacity = 1;
        el.BeginAnimation(UIElement.OpacityProperty, fade);
        if (dx != 0)
        {
            var x = Anim(dx, 0, ms, delay, Expo);
            x.Completed += (_, _) => tt.X = 0;
            tt.BeginAnimation(TranslateTransform.XProperty, x);
        }
        if (dy != 0)
        {
            var y = Anim(dy, 0, ms, delay, Expo);
            y.Completed += (_, _) => tt.Y = 0;
            tt.BeginAnimation(TranslateTransform.YProperty, y);
        }
        tt.X = 0; tt.Y = 0;
    }

    /// Grows from a little smaller, with a touch of overshoot: tiles, panels.
    public static void Pop(FrameworkElement el, int delay = 0, int ms = 420, double from = 0.92)
    {
        var st = new ScaleTransform(1, 1);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = st;
        el.Opacity = 0;
        var fade = Anim(0, 1, ms / 2, delay, Expo);
        fade.Completed += (_, _) => el.Opacity = 1;
        el.BeginAnimation(UIElement.OpacityProperty, fade);
        st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(from, 1, ms, delay, Back));
        st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(from, 1, ms, delay, Back));
    }

    /// A brush's colour glides to the new one instead of jumping.
    public static void Glide(SolidColorBrush brush, Color to, int ms = 450) =>
        brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Expo });

    /// Turns forever: the loading ring on a tab.
    public static void Spin(UIElement el)
    {
        var rt = new RotateTransform();
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = rt;
        rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}
