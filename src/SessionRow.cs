using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SoundScout
{
    internal static class Glyph
    {
        public const string Sound = "M 3 9 L 7 9 12 5 12 19 7 15 3 15 Z M 16 8.5 Q 19 12 16 15.5 M 19 5.5 Q 24 12 19 18.5";
        public const string Silent = "M 2 9 L 6 9 11 5 11 19 6 15 2 15 Z M 16 9 L 22 15 M 22 9 L 16 15";
        public const string Pin = "M 14 3 L 21 10 M 15 4 L 10 8 Q 7 7 5 9 L 15 19 Q 17 17 16 14 L 20 9 M 10 14 L 3 21";
        public const string Mini = "M 5 3.5 L19 3.5 Q21 3.5 21 5.5 L21 18 Q21 20 19 20 L5 20 Q3 20 3 18 L3 5.5 Q3 3.5 5 3.5 Z M 11 11 L 18 11 18 17 11 17 Z";
        public const string Full = "M 4 10 L 4 4 10 4 M 14 4 L 20 4 20 10 M 4 14 L 4 20 10 20 M 20 14 L 20 20 14 20";
        public const string Min = "M 4 12 H 20";
        public const string Max = "M 5 5 L 19 5 19 19 5 19 Z";
        public const string Restore = "M 5 8 L 16 8 16 19 5 19 Z M 8 8 L 8 5 19 5 19 16 16 16";
        public const string Close = "M 5 5 L 19 19 M 19 5 L 5 19";
        public const string Search = "M 18 10.5 A 7.5 7.5 0 1 1 3 10.5 A 7.5 7.5 0 1 1 18 10.5 M 16 16 L 21 21";
        public const string Refresh = "M 20 10 A 8.3 8.3 0 1 0 19 16 M 20 4 L 20 10 14 10";
        public const string Headphones = "M 3 15 V 12 A 9 9 0 0 1 21 12 V 15 M 3 14 Q 3 12 5 12 H 8 V 20 H 5 Q 3 20 3 18 Z M 21 14 Q 21 12 19 12 H 16 V 20 H 19 Q 21 20 21 18 Z";
        public const string Lines = "M2 10 V14 M7 6 V18 M12 2 V22 M17 8 V16 M22 10 V14";
        public const string Pulse = "M1 12 H6 L10 3 14 21 18 12 H23";
        public const string Menu = "M4 12 H4.15 M12 12 H12.15 M20 12 H20.15";
        public static FrameworkElement Make(string data, double size, Brush color)
        {
            var canvas = new Canvas { Width = 24, Height = 24 };
            var path = new Path { Data = Geometry.Parse(data), Stroke = color,
                StrokeThickness = data == Menu ? 3.4 : 1.8, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            canvas.Children.Add(path);
            return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
        }
    }

    internal sealed class SessionRow
    {
        public readonly Border Root;
        private readonly Grid grid;
        private readonly Button title, mute, more;
        private readonly TextBlock name, device, state, pid;
        private readonly Border icon, badge;
        private readonly LevelMeter meter;
        private readonly Watch window;
        private readonly ColumnDefinition artColumn, meterColumn;
        private Signal signal;
        private int previous = -1;
        private bool small, condensed, started;
        private readonly static Brush Base = Theme.Brush("#151F2D"), Active = Theme.Brush("#142733"),
            Hover = Theme.Brush("#1B293B"), BorderLine = Theme.Brush("#243042"), ActiveLine = Theme.Brush("#275053"),
            Muted = Theme.Brush("#FBB577"), NormalText = Theme.Brush("#DAE4F0"),
            ButtonFill = Theme.Brush("#1E2B3C"), ButtonBorder = Theme.Brush("#344256");

        private static TextBlock Label(double size, Brush color)
        {
            return new TextBlock { Foreground = color, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
        }
        private void Place(UIElement item, int column) { Grid.SetColumn(item, column); grid.Children.Add(item); }

        public SessionRow(Watch owner, Signal source)
        {
            window = owner;
            signal = source;
            grid = new Grid();
            Root = new Border { Background = Base, CornerRadius = new CornerRadius(12),
                BorderBrush = BorderLine, BorderThickness = new Thickness(1), Child = grid, Margin = new Thickness(0,0,0,8) };
            Root.MouseEnter += delegate { Root.Background = Hover; };
            Root.MouseLeave += delegate { Root.Background = signal.Live ? Active : Base; };
            artColumn = new ColumnDefinition();
            grid.ColumnDefinitions.Add(artColumn);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
            meterColumn = new ColumnDefinition();
            grid.ColumnDefinitions.Add(meterColumn);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            icon = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(11), Background = Theme.Brush("#202F41"), ToolTip = source.Name };
            if (source.Image != null)
            {
                var image = new Image { Source = source.Image, Stretch = Stretch.Uniform, Margin = new Thickness(6) };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                icon.Child = image;
            }
            else if (source.Pid == 0) icon.Child = Glyph.Make(Glyph.Sound, 23, Theme.Blue);
            else
            {
                var initial = Label(18, Theme.Blue);
                initial.HorizontalAlignment = HorizontalAlignment.Center;
                initial.FontWeight = FontWeights.SemiBold;
                initial.Text = String.IsNullOrEmpty(source.Name) ? "?" : source.Name.Substring(0,1).ToUpperInvariant();
                icon.Child = initial;
            }
            Place(icon,0);
            var app = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,12,0) };
            app.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            app.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, LastChildFill = true };
            state = Label(11.5, Theme.Gray);
            state.FontWeight = FontWeights.SemiBold;
            badge = new Border { CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(7,2,7,2), Margin = new Thickness(9,0,0,0), Child = state };
            DockPanel.SetDock(badge, Dock.Right);
            top.Children.Add(badge);
            name = Label(15, Brushes.White);
            name.FontWeight = FontWeights.SemiBold;
            name.Text = source.Name;
            title = new Button { Content = name, Padding = new Thickness(0), Height = 25,
                HorizontalContentAlignment = HorizontalAlignment.Left, Style = owner.Style("Button") };
            AutomationProperties.SetName(title, source.Name);
            if (!String.IsNullOrEmpty(source.Path))
            {
                title.ToolTip = source.Path + "\nClick to copy file path";
                title.Click += delegate { window.Copy(signal.Path, "File path copied"); };
            }
            else { title.ToolTip = "Path unavailable for this session"; title.Cursor = Cursors.Arrow; title.Focusable = false; }
            top.Children.Add(title);
            app.Children.Add(top);
            var bottom = new DockPanel { Margin = new Thickness(1,2,0,0), HorizontalAlignment = HorizontalAlignment.Left };
            pid = Label(12, Theme.Gray);
            pid.Text = "   ·   PID " + source.Pid;
            DockPanel.SetDock(pid, Dock.Right);
            bottom.Children.Add(pid);
            device = Label(12, Theme.Gray);
            device.Text = source.Device;
            device.ToolTip = source.Device;
            bottom.Children.Add(device);
            Grid.SetRow(bottom,1);
            app.Children.Add(bottom);
            Place(app,1);

            meter = new LevelMeter { Height = 14, Margin = new Thickness(0,0,17,0),
                ToolTip = "Playback peak", VerticalAlignment = VerticalAlignment.Center };
            meter.ToolTipOpening += delegate { meter.ToolTip = Theme.Decibels(signal.Peak) + " dBFS"; };
            Place(meter,2);
            mute = new Button { Style = owner.Style("Button"), Width = 100, Padding = new Thickness(0) };
            mute.Click += delegate { window.Mute(signal.Key); };
            Place(mute,3);
            more = new Button { Style = owner.Style("IconButton"), Content = Glyph.Make(Glyph.Menu,18,Theme.Gray),
                ToolTip = "Session details", Margin = new Thickness(6,0,0,0), Width = 28 };
            AutomationProperties.SetName(more,"Details for " + source.Name);
            more.Click += delegate { ShowMenu(); };
            Root.MouseRightButtonUp += delegate { ShowMenu(); };
            Place(more,4);
        }

        private void ShowMenu()
        {
            var menu = window.Menu(more);
            window.Item(menu, signal.Name + "  ·  PID " + signal.Pid, null, false);
            window.Item(menu, signal.Device, null, false);
            window.Item(menu, "Copy file path", String.IsNullOrEmpty(signal.Path) ? null :
                (Action)delegate { window.Copy(signal.Path,"File path copied"); }, false);
            window.Item(menu, "Copy process ID", delegate { window.Copy(signal.Pid.ToString(),"Process ID copied"); }, false);
            window.Item(menu, "Copy output name", delegate { window.Copy(signal.Device,"Output name copied"); }, false);
            if (signal.Connected) window.Item(menu,"Show only this output",delegate {window.FilterOutput(signal.DeviceId);},false);
            menu.IsOpen = true;
        }

        public void Layout(bool compact, double width)
        {
            bool narrow = compact || width < 670;
            if (started && small == compact && condensed == narrow) return;
            started = true;
            small = compact;
            condensed = narrow;
            Root.Height = compact ? 59 : 76;
            Root.Padding = compact ? new Thickness(9,0,5,0) : new Thickness(15,0,9,0);
            Root.Margin = new Thickness(0,0,0, compact ? 5 : 8);
            artColumn.Width = new GridLength(compact ? 43 : 57);
            icon.Height = icon.Width = compact ? 34 : 43;
            name.FontSize = compact ? 13.5 : 15;
            pid.Visibility = compact || signal.Pid==0 ? Visibility.Collapsed : Visibility.Visible;
            meterColumn.Width = new GridLength(compact ? 73 : narrow ? 92 : 137);
            meter.Height = compact ? 10 : 14;
            mute.Width = narrow ? 38 : 98;
            previous = -1;
        }

        public void Update(Signal s, long now)
        {
            signal = s;
            if (device.Text != s.Device) { device.Text = s.Device; device.ToolTip = s.Device; }
            int style = s.Failed ? 5 : !s.Connected ? 4 : s.Muted ? 3 : s.Live ? 2 :
                now - s.Last < AudioEngine.HistoryMs ? 1 : 0;
            if (style == 1 || style == 4)
            {
                var age = Math.Max(1, (now - s.Last) / 1000);
                string text = (style == 4 ? "Ended " : "") + age + "s ago";
                if (state.Text != text) state.Text = text;
            }
            if (style != previous)
            {
                previous = style;
                Root.Background = Root.IsMouseOver ? Hover : s.Live ? Active : Base;
                Root.BorderBrush = s.Live ? ActiveLine : BorderLine;
                state.Foreground = s.Live ? Theme.Mint : style == 3 ? Muted : style == 1 ? Theme.Blue : Theme.Gray;
                badge.Background = style == 2 ? Theme.Brush("#193E40") :
                    style == 3 ? Theme.Brush("#39302C") : style == 1 ? Theme.Brush("#203451") : Theme.Brush("#202D3D");
                if (style == 5) state.Text = "Unavailable";
                if (style == 0) state.Text = "Quiet";
                if (style == 2) state.Text = "Playing";
                if (style == 3) state.Text = "Muted";
                Brush ink = s.Muted ? Muted : NormalText;
                var body = new StackPanel { Orientation = Orientation.Horizontal };
                body.Children.Add(Glyph.Make(s.Muted ? Glyph.Silent : Glyph.Sound, 17, ink));
                string verb = !s.Connected ? "Offline" : s.Muted ? "Unmute" : "Mute";
                if (!condensed)
                {
                    var action = Label(12.5, ink);
                    action.Margin = new Thickness(7,0,0,0);
                    action.Text = verb;
                    body.Children.Add(action);
                }
                mute.Content = body;
                mute.ToolTip = verb + " · " + s.Name;
                mute.IsEnabled = s.Connected;
                mute.Background = s.Muted ? Theme.Brush("#352C29") : ButtonFill;
                mute.BorderBrush = s.Muted ? Theme.Brush("#654733") : ButtonBorder;
                AutomationProperties.SetName(mute,verb + " " + s.Name);
            }
            meter.Set(s.Live ? s.Peak : 0, s.Connected && s.Muted);
        }
    }
}
