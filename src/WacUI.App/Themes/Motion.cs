using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WacUI.Themes;

/// <summary>
/// The short opening animations of WacUI: drop-downs and menus fade in while sliding a few
/// pixels from the bar, windows fade in (and the settings window grows slightly), like macOS.
/// Skipped when Windows animations are turned off (Accessibility > Visual effects).
/// </summary>
public static class Motion
{
    public static readonly Duration PopupDuration = new(TimeSpan.FromMilliseconds(170));
    public static readonly Duration WindowDuration = new(TimeSpan.FromMilliseconds(220));

    /// <summary>Distance of the slide, in DIP.</summary>
    public const double Slide = 8;

    private static readonly IEasingFunction Ease = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    private static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>
    /// Plays the opening motion each time <paramref name="popup"/> opens, sliding from
    /// <paramref name="fromY"/> (negative: from above, for drop-downs under the bar).
    /// Replaces the system popup fade.
    /// </summary>
    public static void Attach(Popup popup, double fromY = -Slide)
    {
        popup.PopupAnimation = PopupAnimation.None;
        popup.Opened += (_, _) => Appear(popup.Child, fromY);
    }

    /// <summary>Fades <paramref name="element"/> in while it slides vertically from <paramref name="fromY"/> to its place.</summary>
    public static void Appear(UIElement element, double fromY)
    {
        if (!Enabled)
        {
            return;
        }

        var translate = Ensure<TranslateTransform>(element);
        element.BeginAnimation(UIElement.OpacityProperty, Animation(0, 1, PopupDuration));
        translate.BeginAnimation(TranslateTransform.YProperty, Animation(fromY, 0, PopupDuration));
    }

    /// <summary>Fades <paramref name="element"/> in (a whole layered window: <see cref="UIElement.Opacity"/> costs nothing to animate).</summary>
    public static void FadeIn(UIElement element)
    {
        if (Enabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, Animation(0, 1, WindowDuration));
        }
    }

    /// <summary>Fades <paramref name="element"/> in while it grows from 97 % to its size, from its centre.</summary>
    public static void Grow(UIElement element)
    {
        if (!Enabled)
        {
            return;
        }

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = Ensure<ScaleTransform>(element);
        element.BeginAnimation(UIElement.OpacityProperty, Animation(0, 1, WindowDuration));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Animation(0.97, 1, WindowDuration));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Animation(0.97, 1, WindowDuration));
    }

    private static DoubleAnimation Animation(double from, double to, Duration duration)
    {
        var animation = new DoubleAnimation(from, to, duration) { EasingFunction = Ease };
        animation.Freeze();
        return animation;
    }

    private static T Ensure<T>(UIElement element) where T : Transform, new()
    {
        if (element.RenderTransform is T existing && !existing.IsFrozen)
        {
            return existing;
        }

        var transform = new T();
        element.RenderTransform = transform;
        return transform;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
