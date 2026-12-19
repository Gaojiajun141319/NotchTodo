using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace NotchTodo.Motion
{
    /// <summary>
    /// Damped-spring easing (like SwiftUI's .spring(response:dampingFraction:)).
    /// Response = period of the undamped spring in seconds; Damping = damping ratio (1 = no overshoot).
    /// </summary>
    public sealed class SpringEase : EasingFunctionBase
    {
        public static readonly DependencyProperty ResponseProperty =
            DependencyProperty.Register(nameof(Response), typeof(double), typeof(SpringEase), new PropertyMetadata(0.45));
        public static readonly DependencyProperty DampingProperty =
            DependencyProperty.Register(nameof(Damping), typeof(double), typeof(SpringEase), new PropertyMetadata(0.82));
        public static readonly DependencyProperty SecondsProperty =
            DependencyProperty.Register(nameof(Seconds), typeof(double), typeof(SpringEase), new PropertyMetadata(0.6));

        public double Response { get => (double)GetValue(ResponseProperty); set => SetValue(ResponseProperty, value); }
        public double Damping { get => (double)GetValue(DampingProperty); set => SetValue(DampingProperty, value); }
        /// <summary>Real duration of the animation this ease is attached to.</summary>
        public double Seconds { get => (double)GetValue(SecondsProperty); set => SetValue(SecondsProperty, value); }

        public SpringEase() => EasingMode = EasingMode.EaseIn; // EaseIn = use EaseInCore as-is

        protected override double EaseInCore(double t)
        {
            if (t >= 1) return 1;
            if (t <= 0) return 0;
            double T = t * Seconds;
            double w0 = 2 * Math.PI / Response;
            double z = Damping;
            if (z < 1)
            {
                double wd = w0 * Math.Sqrt(1 - z * z);
                return 1 - Math.Exp(-z * w0 * T) * (Math.Cos(wd * T) + (z * w0 / wd) * Math.Sin(wd * T));
            }
            return 1 - Math.Exp(-w0 * T) * (1 + w0 * T);
        }

        /// <summary>Time for the spring to settle within 0.1%.</summary>
        public static double SettleTime(double response, double damping)
        {
            double w0 = 2 * Math.PI / response;
            double decay = Math.Max(0.1, Math.Min(damping, 1)) * w0;
            return Math.Min(2.0, Math.Log(1000) / decay);
        }

        protected override Freezable CreateInstanceCore() => new SpringEase();
    }

    /// <summary>CSS-style cubic-bezier(x1, y1, x2, y2) easing.</summary>
    public sealed class BezierEase : EasingFunctionBase
    {
        public static readonly DependencyProperty X1Property = DependencyProperty.Register(nameof(X1), typeof(double), typeof(BezierEase));
        public static readonly DependencyProperty Y1Property = DependencyProperty.Register(nameof(Y1), typeof(double), typeof(BezierEase));
        public static readonly DependencyProperty X2Property = DependencyProperty.Register(nameof(X2), typeof(double), typeof(BezierEase), new PropertyMetadata(1.0));
        public static readonly DependencyProperty Y2Property = DependencyProperty.Register(nameof(Y2), typeof(double), typeof(BezierEase), new PropertyMetadata(1.0));
        public double X1 { get => (double)GetValue(X1Property); set => SetValue(X1Property, value); }
        public double Y1 { get => (double)GetValue(Y1Property); set => SetValue(Y1Property, value); }
        public double X2 { get => (double)GetValue(X2Property); set => SetValue(X2Property, value); }
        public double Y2 { get => (double)GetValue(Y2Property); set => SetValue(Y2Property, value); }

        public BezierEase() => EasingMode = EasingMode.EaseIn;
        public BezierEase(double x1, double y1, double x2, double y2) : this()
        {
            X1 = x1; Y1 = y1; X2 = x2; Y2 = y2;
        }

        protected override double EaseInCore(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            double x1 = X1, x2 = X2, lo = 0, hi = 1, u = t;
            for (int i = 0; i < 24; i++)
            {
                u = (lo + hi) / 2;
                if (B(u, x1, x2) < t) lo = u; else hi = u;
            }
            return B(u, Y1, Y2);
        }

        static double B(double u, double a, double b) =>
            3 * a * u * (1 - u) * (1 - u) + 3 * b * u * u * (1 - u) + u * u * u;

        protected override Freezable CreateInstanceCore() => new BezierEase();
    }

    /// <summary>Small helpers so call sites read like a motion spec.</summary>
    public static class Anim
    {
        /// <summary>Global time scale. 0 = no motion (reduced motion).</summary>
        public static double Speed = 1;
        /// <summary>性能优先: no decorative motion at all (no glow, blur, shadow, bulge, waveform, flowing colours).</summary>
        public static bool Lean;
        /// <summary>效果优先: everything on, at full strength and frame rate.</summary>
        public static bool Rich;

        public static readonly IEasingFunction EaseOut = Frozen(new BezierEase(0.2, 0.8, 0.2, 1));
        public static readonly IEasingFunction EaseIn = Frozen(new BezierEase(0.4, 0, 1, 1));
        public static readonly IEasingFunction EaseInOut = Frozen(new BezierEase(0.45, 0, 0.25, 1));
        /// <summary>Slow-fast-slow, used for the history ring spin.</summary>
        public static readonly IEasingFunction SlowFastSlow = Frozen(new BezierEase(0.65, 0, 0.35, 1));

        static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

        static Duration Dur(double seconds) => new Duration(TimeSpan.FromSeconds(Math.Max(0, seconds * Speed)));

        public static DoubleAnimation Spring(double to, double response = 0.45, double damping = 0.82, double? from = null)
        {
            double settle = SpringEase.SettleTime(response, damping);
            var a = new DoubleAnimation
            {
                To = to,
                Duration = Dur(settle),
                EasingFunction = new SpringEase { Response = response, Damping = damping, Seconds = settle },
            };
            if (from.HasValue) a.From = from;
            return a;
        }

        public static DoubleAnimation Curve(double to, double seconds, IEasingFunction ease, double? from = null, double delay = 0)
        {
            var a = new DoubleAnimation { To = to, Duration = Dur(seconds), EasingFunction = ease };
            if (from.HasValue) a.From = from;
            if (delay > 0) a.BeginTime = TimeSpan.FromSeconds(delay * Speed);
            return a;
        }

        public static DoubleAnimation Then(this DoubleAnimation a, Action done)
        {
            if (done != null) a.Completed += (s, e) => done();
            return a;
        }

        /// <summary>Stops any animation on the property and sets a plain value.</summary>
        public static void Set(IAnimatable target, DependencyProperty dp, double value)
        {
            target.BeginAnimation(dp, null);
            ((DependencyObject)target).SetValue(dp, value);
        }

        public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;
        public static double SmoothStep(double e0, double e1, double x)
        {
            double t = Clamp01((x - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }
    }
}
