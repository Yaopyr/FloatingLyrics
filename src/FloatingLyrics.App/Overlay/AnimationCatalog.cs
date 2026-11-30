using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Overlay;

public sealed class AnimationCatalog
{
    private const double BaseDurationMs = 420;
    private const double MinFlyDistance = 40;
    private const double MaxFlyDistance = 120;

    /// <summary>
    /// Applies one random pop animation from the enabled effects (elastic scale,
    /// rotation flip, fly-in, or plain fade) to a glyph element.
    /// </summary>
    public static void Pop(
        FrameworkElement element,
        double restingRotation,
        AnimationSettings settings,
        Random random,
        bool animate = true,
        double distanceScale = 1)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(random);

        var scale = new ScaleTransform(1, 1);
        var rotate = new RotateTransform(restingRotation);
        var translate = new TranslateTransform();
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { scale, rotate, translate } };

        if (!animate)
        {
            element.Opacity = 1;
            return;
        }

        var options = new List<int>(4);
        if (settings.Elastic)
        {
            options.Add(0);
        }

        if (settings.Rotate)
        {
            options.Add(1);
        }

        if (settings.FlyIn)
        {
            options.Add(2);
        }

        options.Add(3);

        var speed = Math.Clamp(settings.Speed, 0.3, 2.0);
        var duration = TimeSpan.FromMilliseconds(BaseDurationMs / speed);

        switch (options[random.Next(options.Count)])
        {
            case 0:
                element.Opacity = 0;
                scale.ScaleX = 0.3;
                scale.ScaleY = 0.3;
                var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
                scale.BeginAnimation(
                    ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.3, 1, duration) { EasingFunction = back });
                scale.BeginAnimation(
                    ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.3, 1, duration) { EasingFunction = back });
                Fade(element, duration);
                break;

            case 1:
                element.Opacity = 0;
                var direction = random.Next(2) == 0 ? -1 : 1;
                rotate.Angle = direction * 120;
                rotate.BeginAnimation(
                    RotateTransform.AngleProperty,
                    new DoubleAnimation(rotate.Angle, restingRotation, duration)
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    });
                Fade(element, duration);
                break;

            case 2:
                element.Opacity = 0;
                var angle = random.NextDouble() * Math.PI * 2;
                var distance = (MinFlyDistance + random.NextDouble() * (MaxFlyDistance - MinFlyDistance))
                    * distanceScale;
                translate.X = Math.Cos(angle) * distance;
                translate.Y = Math.Sin(angle) * distance;
                var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                translate.BeginAnimation(
                    TranslateTransform.XProperty,
                    new DoubleAnimation(translate.X, 0, duration) { EasingFunction = ease });
                translate.BeginAnimation(
                    TranslateTransform.YProperty,
                    new DoubleAnimation(translate.Y, 0, duration) { EasingFunction = ease });
                Fade(element, duration);
                break;

            default:
                element.Opacity = 0;
                Fade(element, duration);
                break;
        }
    }

    private static void Fade(FrameworkElement element, TimeSpan duration) =>
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, duration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
}
