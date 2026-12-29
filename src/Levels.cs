using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace SoundScout
{
    internal static class Theme
    {
        public static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static readonly Brush Mint = Brush("#56EAC5");
        public static readonly Brush Blue = Brush("#8FB7F8");
        public static readonly Brush Gray = Brush("#96A5B8");
        public static readonly Brush Amber = Brush("#FFB979");
        public static readonly Brush Faint = Brush("#303D4C");
        public static readonly Brush Dark = Brush("#14202C");

        public static double Scale(float peak)
        {
            if (peak < AudioEngine.Floor) return 0;
            return Math.Min(1, Math.Max(.02, 1 + Math.Log10(peak) / 4));
        }
        public static string Decibels(float level)
        {
            return level < AudioEngine.Floor ? "−∞" :
                (20 * Math.Log10(level)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace("-", "−");
        }
    }

    // A circular peak history with fixed wall-clock buckets. Empty intervals stay empty.
    internal sealed class History
    {
        internal const int Step = 250, Length = AudioEngine.HistoryMs / Step;
        private readonly float[] samples = new float[Length];
        private readonly string[] sources = new string[Length];
        private long slot = -1;
        public void Add(long time, float value, string source = "")
        {
            long next = time / Step;
            if (next < slot) return;
            if (next - slot >= Length)
            {
                Array.Clear(samples,0,Length);
                Array.Clear(sources,0,Length);
            }
            else for (long i = slot + 1; i <= next; i++)
            {
                samples[i % Length] = 0;
                sources[i % Length] = null;
            }
            slot = next;
            if (value >= samples[slot % Length])
            {
                samples[slot % Length] = value;
                sources[slot % Length] = source;
            }
        }
        public float At(int ago)
        {
            if (ago < 0 || ago >= Length || slot < ago) return 0;
            return samples[(slot - ago) % Length];
        }
        public string Source(int ago)
        {
            if (ago < 0 || ago >= Length || slot < ago) return null;
            return sources[(slot - ago) % Length];
        }
    }

    internal sealed class HistoryPlot : FrameworkElement
    {
        private readonly History data = new History();
        private static readonly Brush Quiet = Theme.Brush("#475F7186");
        private static readonly Pen GridLine = new Pen(Theme.Brush("#19ABCAE7"), 1);
        private static readonly LinearGradientBrush SignalBrush = WaveBrush();
        private double cursor = -1;
        private long slot = -1;
        private long lastSound = -History.Length-1;
        public event Action<int,float,string> Inspect;

        private static LinearGradientBrush WaveBrush()
        {
            var b = new LinearGradientBrush();
            b.StartPoint = new Point(0, 0);
            b.EndPoint = new Point(0, 1);
            b.GradientStops.Add(new GradientStop(Color.FromRgb(96, 251, 198), 0));
            b.GradientStops.Add(new GradientStop(Color.FromRgb(54, 222, 211), .51));
            b.GradientStops.Add(new GradientStop(Color.FromRgb(75, 141, 241), 1));
            b.Freeze();
            return b;
        }
        public void Update(long now, float value, string source)
        {
            long next = now / History.Step;
            bool redraw = (next != slot && slot-lastSound < History.Length) || value > data.At(0);
            slot = next;
            if (value >= AudioEngine.Floor) lastSound = slot;
            data.Add(now, value, source);
            if (IsVisible && redraw) InvalidateVisual();
        }

        public HistoryPlot()
        {
            Cursor = System.Windows.Input.Cursors.Cross;
            MouseMove += delegate(object sender, System.Windows.Input.MouseEventArgs e) {
                cursor = e.GetPosition(this).X;
                ReadCursor();
                InvalidateVisual();
            };
            MouseLeave += delegate { cursor = -1; ReadCursor(); InvalidateVisual(); };
        }

        private int LoudestBin(int index, int bars)
        {
            int best = index*History.Length/bars;
            for (int j=best+1; j<(index+1)*History.Length/bars; j++)
                if (data.At(j)>data.At(best)) best=j;
            return best;
        }
        public void ReadCursor()
        {
            if (Inspect==null) return;
            if (cursor<0 || !IsVisible || ActualWidth<10)
            {
                Inspect(-1,0,null);
                return;
            }
            int bars = Math.Min(History.Length, (int)(ActualWidth/4.5));
            int index = Math.Min(bars-1,Math.Max(0,(int)((ActualWidth-cursor)*bars/ActualWidth)));
            int age = LoudestBin(index,bars);
            Inspect(age,data.At(age),data.Source(age));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 10 || h < 8) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,w,h));
            for (int i = 0; i <= 4; i++)
            {
                double x = Math.Round((w-1) * i / 4) + .5;
                dc.DrawLine(GridLine, new Point(x, 0), new Point(x, h));
            }
            int bars = Math.Min(History.Length, (int)(w/4.5));
            double pitch = w / bars, bw = Math.Max(2, pitch * .59);
            for (int i=0; i<bars; i++)
            {
                float peak = data.At(LoudestBin(i,bars));
                double level = Theme.Scale(peak);
                double height = level == 0 ? 3 : 4 + level * (h - 6);
                double x = w - (i + .5) * pitch;
                dc.DrawRoundedRectangle(level > 0 ? (Brush)SignalBrush : Quiet, null,
                    new Rect(x-bw/2,(h-height)/2,bw,height), bw/2, bw/2);
            }
            if (cursor >= 0)
            {
                double x = Math.Min(w,cursor);
                dc.DrawLine(new Pen(Theme.Gray, 1),new Point(x,0),new Point(x,h));
                dc.DrawEllipse(Theme.Mint, null, new Point(x,h*.5), 3, 3);
            }
        }
    }

    internal sealed class LevelMeter : FrameworkElement
    {
        private static readonly Brush Idle = Theme.Brush("#303F50");
        private static readonly Brush Off = Theme.Brush("#433B38");
        private static readonly Brush Bright = Theme.Brush("#97F5CE");
        private static readonly Brush Teal = Theme.Brush("#2CCFC1");
        private int active;
        private bool muted;
        public void Set(float peak, bool isMuted)
        {
            int value = (int)Math.Ceiling(Theme.Scale(peak)*24);
            if (value == active && muted == isMuted) return;
            active = value;
            muted = isMuted;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 10) return;
            double pitch=ActualWidth/24;
            for (int i=0;i<24;i++)
            {
                Brush b = muted ? Off : i>=active ? Idle : i<8 ? Teal : i<19 ? Theme.Mint : Bright;
                dc.DrawRoundedRectangle(b, null, new Rect(i*pitch,0,Math.Max(1,pitch-1.6),ActualHeight),1.2,1.2);
            }
        }
    }
}
