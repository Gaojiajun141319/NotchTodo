using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NotchTodo.Motion
{
    // Only active while the notch is travelling. Never call DwmFlush on the UI
    // thread: a busy compositor, display switch or lock screen can block it.
    internal sealed class NotchPlayback
    {
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        readonly Dispatcher ui;
        readonly Action<double> apply;
        readonly Action deliver;
        readonly DispatcherTimer watchdog;
        readonly Stopwatch clock = new Stopwatch();
        volatile bool stopped;
        int pending;

        double from, to, duration, elapsed, last, interval;
        IEasingFunction ease;
        Action finished;
        bool fallback;

        public NotchPlayback(Dispatcher dispatcher, Action<double> setProgress)
        {
            ui = dispatcher;
            apply = setProgress;
            deliver = Deliver;
            watchdog = new DispatcherTimer(DispatcherPriority.Render, ui)
                { Interval = TimeSpan.FromMilliseconds(50) };
            watchdog.Tick += CheckPulse;
        }

        // Restart from the displayed position when the pointer changes direction.
        // Reuse the same worker; replace the old completion, never queue it.
        public void Start(double position, DoubleAnimation spring, Action done)
        {
            from = position;
            to = spring.To.Value;
            ease = spring.EasingFunction;
            duration = spring.Duration.TimeSpan.TotalSeconds;
            finished = done;
            elapsed = last = 0;
            interval = 1.0 / 60;
            bool start = !clock.IsRunning;
            clock.Restart();
            if (!start) return;
            watchdog.Start();
            if (!ThreadPool.QueueUserWorkItem(WaitForFrame)) UseFallback();
        }

        void WaitForFrame(object unused)
        {
            try
            {
                int immediate = 0;
                while (!stopped)
                {
                    long start = Stopwatch.GetTimestamp();
                    if (DwmFlush() != 0 || stopped) break;
                    // Some remote/virtual desktops report success without waiting.
                    // Limit such bursts without a spin loop or global timer changes.
                    if (Stopwatch.GetTimestamp() - start < Stopwatch.Frequency / 1000)
                    {
                        if (++immediate >= 4) break;
                        Thread.Sleep(2);
                    }
                    else immediate = 0;
                    if (!stopped && Interlocked.Exchange(ref pending, 1) == 0)
                        ui.BeginInvoke(DispatcherPriority.Render, deliver);
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (InvalidOperationException) { }
            if (!stopped && !ui.HasShutdownStarted)
                ui.BeginInvoke(DispatcherPriority.Render, new Action(UseFallback));
        }

        void Deliver()
        {
            Interlocked.Exchange(ref pending, 0);
            if (!stopped) Advance();
        }

        void CheckPulse(object sender, EventArgs e)
        {
            if (clock.IsRunning && clock.Elapsed.TotalSeconds - last >= .045) UseFallback();
        }

        void UseFallback()
        {
            if (fallback || stopped) return;
            stopped = fallback = true;
            watchdog.Stop();
            CompositionTarget.Rendering += Render;
        }

        void Render(object sender, EventArgs e) => Advance();

        void Advance()
        {
            if (!clock.IsRunning) return;
            double now = clock.Elapsed.TotalSeconds;
            double dt = now - last;
            last = now;
            // Smooth irregular wakeups. Catch up progressively after a missed
            // frame, with bounded debt so a resume never plays a backlog.
            if (dt > .001 && dt < .04) interval += (dt - interval) * .20;
            double next = elapsed + interval * .35 + dt * .65;
            next += (now - next) * .20;
            elapsed = Math.Max(elapsed, Math.Min(now, Math.Min(next, elapsed + Math.Max(.012, interval * 1.75))));
            if (now - elapsed > .08 || now >= duration) elapsed = now;
            if (elapsed < duration)
            {
                apply(Anim.Lerp(from, to, ease.Ease(elapsed / duration)));
                return;
            }
            var complete = finished;
            Stop();
            apply(to);
            complete?.Invoke();
        }

        public void Stop()
        {
            stopped = true;
            watchdog.Stop();
            clock.Stop();
            finished = null;
            if (fallback) CompositionTarget.Rendering -= Render;
            fallback = false;
        }
    }
}
