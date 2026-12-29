using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SoundScout
{
    internal sealed class Watch
    {
        public readonly Window View;
        private readonly HistoryPlot plot = new HistoryPlot();
        private readonly StackPanel rows;
        private readonly Dictionary<string,SessionRow> cards = new Dictionary<string,SessionRow>();
        private readonly TextBox search;
        private readonly TextBlock status, peak, summary;
        private readonly string[] filters = { "All", "Playing", "Recent", "Muted" };
        private readonly Button[] tabs = new Button[4];
        private readonly TextBlock[] counts = new TextBlock[4];
        private readonly Brush selected = Theme.Brush("#2A3A4E");
        private readonly Brush selectedText = Theme.Brush("#F2F9FF");
        private readonly Stopwatch time = Stopwatch.StartNew();
        private AudioEngine audio;
        private Snapshot current;
        private string output = "", toast;
        private long until;
        private int active;
        private bool compact, finding, pinned;
        private volatile bool closing;
        private double savedHeight, savedWidth;
        private ContextMenu openMenu;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int key, ref int value, int size);

        public T Get<T>(string name) where T : class { return (T)View.FindName(name); }
        public Style Style(string key) { return (Style)View.FindResource(key); }
        private Button Button(string name) { return Get<Button>(name); }
        private void SetGlyph(string key, string path, double size, Brush color)
        {
            Button(key).Content = Glyph.Make(path,size,color);
        }
        private void SetTitleBar()
        {
            try
            {
                IntPtr handle = new WindowInteropHelper(View).Handle;
                int dark = 1, corners = 2;
                DwmSetWindowAttribute(handle,20,ref dark,4);
                DwmSetWindowAttribute(handle,33,ref corners,4);
            }
            catch (DllNotFoundException) { }
        }
        public Watch()
        {
            var assembly = Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream("MainWindow.xaml"))
                View = (Window)XamlReader.Load(stream);
            using (var stream = assembly.GetManifestResourceStream("SoundScout.png"))
            {
                var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                image.Freeze();
                View.Icon = image;
                Get<Image>("Mark").Source = image;
            }
            // Leave room for complete rows, including on scaled laptop displays.
            double available = SystemParameters.WorkArea.Height - 24;
            View.Height = available >= 760 ? 760 : available >= 676 ? 676 : available >= 592 ? 592 : Math.Min(508,available);
            View.Width = Math.Min(752, SystemParameters.WorkArea.Width - 30);
            rows = Get<StackPanel>("Rows");
            search = Get<TextBox>("Search");
            peak = Get<TextBlock>("Peak");
            status = Get<TextBlock>("Status");
            summary = Get<TextBlock>("Summary");

            Get<Grid>("PlotContainer").Children.Add(plot);
            plot.Inspect += ShowPeak;
            Get<Grid>("OutputGlyph").Children.Add(Glyph.Make(Glyph.Headphones,17,Theme.Gray));
            Get<Grid>("FootGlyph").Children.Add(Glyph.Make(Glyph.Pulse,16,Theme.Mint));
            Get<Border>("EmptyMark").Child = Glyph.Make(Glyph.Lines,23,Theme.Gray);
            SetGlyph("Pin",Glyph.Pin,17,Theme.Gray);
            SetGlyph("Compact",Glyph.Mini,18,Theme.Gray);
            SetGlyph("Min",Glyph.Min,16,Theme.Gray);
            SetGlyph("Max",Glyph.Max,16,Theme.Gray);
            SetGlyph("CloseApp",Glyph.Close,17,Theme.Gray);
            SetGlyph("Find",Glyph.Search,18,Theme.Gray);
            SetGlyph("Refresh",Glyph.Refresh,17,Theme.Gray);
            Button("Pin").Click += delegate { SetPinned(!pinned); };
            Button("Compact").Click += delegate { SetCompact(!compact); };
            Button("Min").Click += delegate { View.WindowState = WindowState.Minimized; };
            Button("Max").Click += delegate {
                View.WindowState = View.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            Button("CloseApp").Click += delegate { View.Close(); };
            Button("CloseApp").MouseEnter += delegate { Button("CloseApp").Background = Theme.Brush("#BF4054"); };
            Button("CloseApp").MouseLeave += delegate { Button("CloseApp").Background = Brushes.Transparent; };
            Button("Refresh").Click += delegate { Refresh(); };
            Button("Reset").Click += delegate { output=""; SetSearch(false); Filter(0); };
            Button("Find").Click += delegate { SetSearch(!finding); };
            Button("OutputFilter").Click += delegate { DevicesMenu(); };
            View.SourceInitialized += delegate { SetTitleBar(); };
            View.StateChanged += delegate {
                bool full = View.WindowState == WindowState.Maximized;
                SetGlyph("Max",full ? Glyph.Restore : Glyph.Max,16,Theme.Gray);
                Button("Max").ToolTip = full ? "Restore" : "Maximize";
                // Keep native resize borders outside the content when maximized.
                Get<Border>("Frame").Padding = new Thickness(full ? 7 : 0);
            };
            View.Closed += delegate {
                closing = true;
                if (audio != null) audio.Dispose();
            };
            View.SizeChanged += delegate { Resize(); };
            View.PreviewKeyDown += KeyPressed;
            for (int i=0;i<tabs.Length;i++)
            {
                int index = i;
                tabs[i] = Button(filters[i]);
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                panel.Children.Add(new TextBlock { Text=filters[i], VerticalAlignment=VerticalAlignment.Center });
                counts[i] = new TextBlock { VerticalAlignment=VerticalAlignment.Center, FontSize=12,
                    FontWeight=FontWeights.Normal, Margin=new Thickness(6,0,0,0) };
                panel.Children.Add(counts[i]);
                tabs[i].Content = panel;
                AutomationProperties.SetName(tabs[i],filters[i]);
                tabs[i].Click += delegate { Filter(index); };
            }
            search.TextChanged += delegate {
                Get<TextBlock>("Hint").Visibility = String.IsNullOrEmpty(search.Text) ? Visibility.Visible : Visibility.Hidden;
                RenderList();
            };
            Filter(0);
            Resize();
        }

        public void Start()
        {
            if (audio!=null || closing) return;
            audio = new AudioEngine(delegate(Snapshot snapshot) {
                if (closing || View.Dispatcher.HasShutdownStarted) return;
                View.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate {
                    if (!closing) ShowSnapshot(snapshot);
                });
            });
            audio.Start();
        }
        private void Refresh()
        {
            if (audio != null) audio.Refresh();
            Notify("Refreshing playback devices…",1000);
        }
        public void Mute(string key)
        {
            if (audio != null) audio.Toggle(key);
        }

        private void KeyPressed(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5) { Refresh(); e.Handled = true; return; }
            if (e.Key == Key.Escape && finding) { SetSearch(false); e.Handled = true; return; }
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.F) SetSearch(true);
            else if (e.Key == Key.T) SetPinned(!pinned);
            else if (e.Key == Key.M) SetCompact(!compact);
            else if (e.Key >= Key.D1 && e.Key <= Key.D4)
            {
                SetSearch(false);
                Filter(e.Key-Key.D1);
            }
            else return;
            e.Handled = true;
        }

        private void Notify(string message, int ms)
        {
            toast = message;
            until = time.ElapsedMilliseconds + ms;
            status.Text = message;
            status.Foreground = Theme.Mint;
        }
        public void Copy(string value, string success)
        {
            try { Clipboard.SetText(value); Notify(success,1900); }
            catch (ExternalException) { Notify("Clipboard unavailable. Try again.",2500); }
        }

        public ContextMenu Menu(Button target)
        {
            if (openMenu != null) openMenu.IsOpen = false;
            var menu = new ContextMenu { Style = (Style)View.FindResource(typeof(ContextMenu)),
                PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 5 };
            openMenu = menu;
            menu.Closed += delegate { if (openMenu == menu) openMenu = null; };
            return menu;
        }

        public void Item(ContextMenu menu, string text, Action run, bool check)
        {
            var entry = new MenuItem { Header=text, Style=(Style)View.FindResource(typeof(MenuItem)),
                IsEnabled=run!=null, IsChecked=check };
            if (run != null) entry.Click += delegate { run(); };
            menu.Items.Add(entry);
        }
        private void DevicesMenu()
        {
            var menu = Menu(Button("OutputFilter"));
            Item(menu,"All outputs",delegate { FilterOutput(""); }, output=="");
            if (current != null) foreach (var o in current.Outputs)
            {
                var device = o;
                Item(menu,device.Name,delegate { FilterOutput(device.Id); },output==device.Id);
            }
            menu.IsOpen = true;
        }

        public void FilterOutput(string id)
        {
            output = id;
            RenderList();
        }
        public void Filter(int index)
        {
            active = index;
            for (int i=0;i<tabs.Length;i++)
            {
                tabs[i].Background = active == i ? selected : Brushes.Transparent;
                tabs[i].Foreground = active == i ? selectedText : Theme.Gray;
                counts[i].Foreground = active == i ? Theme.Mint : Theme.Gray;
            }
            RenderList();
        }
        public void SetSearch(bool show)
        {
            finding = show;
            Get<Border>("Filters").Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("FindBox").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            SetGlyph("Find",show ? Glyph.Close : Glyph.Search,18,Theme.Gray);
            Button("Find").ToolTip = show ? "Close search  ·  Esc" : "Find a session  ·  Ctrl+F";
            if (show)
            {
                search.Focus();
                search.SelectAll();
            }
            else search.Text = "";
            RenderList();
        }
        private void SetPinned(bool value)
        {
            pinned = value;
            View.Topmost = pinned;
            SetGlyph("Pin",Glyph.Pin,17,pinned ? Theme.Mint : Theme.Gray);
            Button("Pin").Background = pinned ? Theme.Brush("#173A3A") : Brushes.Transparent;
            Button("Pin").ToolTip = pinned ? "Stop keeping on top  ·  Ctrl+T" : "Keep on top  ·  Ctrl+T";
        }

        public void SetCompact(bool value)
        {
            if (compact == value) return;
            if (View.WindowState == WindowState.Maximized) View.WindowState=WindowState.Normal;
            compact=value;
            if (value) { savedWidth=View.Width; savedHeight=View.Height; }
            View.MinWidth = value ? 450 : 576;
            View.MinHeight = value ? 265 : 460;
            View.Height = value ? 416 : savedHeight;
            View.Width = value ? 486 : savedWidth;
            Get<Border>("Hero").Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            Get<Grid>("Controls").Margin = value ? new Thickness(12,1,12,10) : new Thickness(20,17,20,14);
            Get<ScrollViewer>("Scrolling").Margin = value ? new Thickness(12,0,5,7) : new Thickness(20,0,9,13);
            Button("Compact").ToolTip = value ? "Full view  ·  Ctrl+M" : "Compact view  ·  Ctrl+M";
            SetGlyph("Compact",value ? Glyph.Full : Glyph.Mini,18,value ? Theme.Mint : Theme.Gray);
            Resize();
            RenderList();
        }

        private void Resize()
        {
            double w = View.ActualWidth > 5 ? View.ActualWidth : View.Width;
            bool narrow = w < 665;
            Get<TextBlock>("OutputLabel").MaxWidth = w > 720 ? 144 : w >= 665 ? 112 : 83;
            Get<TextBlock>("OutputLabel").Visibility = compact || w < 595 ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("HistoryLabel").Visibility = compact || narrow ? Visibility.Collapsed : Visibility.Visible;
            Button("OutputFilter").Padding = compact ? new Thickness(7,0,7,0) : new Thickness(11,0,11,0);
            for (int i=0; i<tabs.Length; i++)
            {
                double pad = compact ? 7 : narrow ? 9 : 12;
                tabs[i].Padding = new Thickness(pad,0,pad,0);
                counts[i].Visibility = compact || narrow ? Visibility.Collapsed : Visibility.Visible;
            }
            foreach (var row in cards.Values) row.Layout(compact,w);
            Get<StackPanel>("Empty").MaxHeight = compact ? 95 : 200;
            Get<Border>("EmptyMark").Visibility = compact || View.ActualHeight < 515 ? Visibility.Collapsed : Visibility.Visible;
        }

        public void ShowSnapshot(Snapshot value)
        {
            current = value;
            float actual = 0;
            string source = "";
            foreach (var s in value.Signals)
            {
                if (s.Instant>actual) { actual=s.Instant; source=s.Name; }
            }
            plot.Update(value.Time,actual,source);
            if (View.WindowState == WindowState.Minimized) return;
            if (!String.IsNullOrEmpty(value.Notice)) Notify(value.Notice,3800);
            if (!compact) plot.ReadCursor();
            RenderList();
        }
        private void ShowPeak(int age, float max, string source)
        {
            if (current==null) return;
            string text;
            bool lit;
            if (age>=0)
            {
                lit = max >= AudioEngine.Floor;
                string details = source==null ? "No reading" : lit ? source : "Quiet";
                text = String.Format("{0:0.0}s ago   ·   {1}",age * History.Step / 1000.0,details);
            }
            else
            {
                int playing = 0;
                foreach (var s in current.Signals)
                    if (s.Live) { playing++; max=Math.Max(max,s.Peak); }
                lit = playing>0;
                text = current.Outputs.Length==0 ? "No playback device" :
                    playing==0 ? "No audio playing" : playing==1 ? "1 session playing" : playing+" sessions playing";
            }
            if (text != summary.Text)
            {
                summary.Text = text;
                var light = lit ? Theme.Mint : Theme.Gray;
                Get<Ellipse>("Light").Fill = light;
                Get<Ellipse>("Glow").Fill = light;
            }
            string level = Theme.Decibels(max);
            if (peak.Text != level) peak.Text = level;
            peak.Foreground = max >= AudioEngine.Floor ? Theme.Mint : Theme.Gray;
        }

        private static bool Includes(string a, string b)
        {
            return a != null && a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        private static int Rank(Signal s, long now)
        {
            return s.Live ? 0 : s.Connected && s.Muted ? 2 : now - s.Last < AudioEngine.HistoryMs ? 1 : 3;
        }
        private void RenderList()
        {
            if (current == null) return;
            long now = current.Time;
            var device = current.Outputs.FirstOrDefault(x => x.Id == output);
            if (device == null) output = "";
            string label = device == null ? "All outputs" : device.Name;
            var outputLabel = Get<TextBlock>("OutputLabel");
            if (outputLabel.Text != label)
            {
                outputLabel.Text = label;
                Button("OutputFilter").ToolTip = "Filter sessions  ·  " + label;
            }
            Button("OutputFilter").BorderBrush = device == null ? selected : Theme.Mint;
            var scope = current.Signals.Where(s => (output.Length==0 || s.DeviceId == output) &&
                (s.Connected || s.Failed || now - s.Last < AudioEngine.HistoryMs)).ToList();
            var totals = new [] { scope.Count, scope.Count(s => s.Live),
                scope.Count(s => now-s.Last < AudioEngine.HistoryMs), scope.Count(s => s.Muted && s.Connected) };
            for (int i=0;i<4;i++)
            {
                string number = totals[i].ToString();
                if (counts[i].Text != number) counts[i].Text = number;
            }
            string term = search.Text.Trim();
            var items = scope.Where(s => finding ?
                (Includes(s.Name,term) || Includes(s.Device,term) || Includes(s.ProcessName,term) || Includes(s.Pid.ToString(),term)) :
                active == 0 || (active == 1 && s.Live) || (active == 2 && now-s.Last < AudioEngine.HistoryMs) ||
                (active == 3 && s.Muted && s.Connected))
                .OrderBy(s=>Rank(s,now)).ThenByDescending(s=>Rank(s,now)==1 ? s.Last : 0)
                .ThenBy(s=>s.Name,StringComparer.OrdinalIgnoreCase).ThenBy(s=>s.Pid).ThenBy(s=>s.Key,StringComparer.Ordinal)
                .ToList();

            var available = new HashSet<string>(current.Signals.Select(x=>x.Key));
            foreach (var key in cards.Keys.Where(k=>!available.Contains(k)).ToList()) cards.Remove(key);
            var activeRows = new List<Border>(items.Count);
            foreach (var s in items)
            {
                SessionRow row;
                if (!cards.TryGetValue(s.Key, out row))
                {
                    cards.Add(s.Key,row=new SessionRow(this,s));
                    row.Layout(compact,View.ActualWidth > 0 ? View.ActualWidth : View.Width);
                }
                row.Update(s,now);
                double gap = activeRows.Count==items.Count-1 ? 0 : compact ? 5 : 8;
                if (row.Root.Margin.Bottom!=gap) row.Root.Margin=new Thickness(0,0,0,gap);
                activeRows.Add(row.Root);
            }
            // Keep existing controls when a signal changes. A pressed button stays
            // associated with its session, even if another process starts playing.
            if (Mouse.LeftButton != MouseButtonState.Pressed || !rows.IsMouseOver)
            {
                for (int i=rows.Children.Count-1;i>=0;i--)
                    if (!activeRows.Contains((Border)rows.Children[i])) rows.Children.RemoveAt(i);
                for (int i=0;i<activeRows.Count;i++)
                {
                    Border target = activeRows[i];
                    if (i<rows.Children.Count && rows.Children[i] == target) continue;
                    rows.Children.Remove(target);
                    rows.Children.Insert(i,target);
                }
            }

            var scroll = Get<ScrollViewer>("Scrolling");
            var right = compact || scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 7 : 11;
            if (rows.Margin.Right != right) rows.Margin = new Thickness(0,0,right,0);
            var empty = Get<StackPanel>("Empty");
            empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Count == 0)
            {
                var title = Get<TextBlock>("EmptyTitle");
                var hint = Get<TextBlock>("EmptyHint");
                bool reset = output.Length>0 || finding || active!=0;
                title.Text = finding ? "No matches" : active==3 ? "Nothing muted" :
                    active==2 ? "No recent sound" : active==1 ? "Nothing is playing" :
                    current.Outputs.Length==0 ? "No playback device found" : "Waiting for a sound source";
                hint.Text = finding ? "Try another name, process ID or output." :
                    reset ? "Show all sessions to see other sound sources." :
                    current.Outputs.Length==0 ? "Connect an output device. SoundScout will check again automatically." :
                    "Play audio in an app. Its session will appear here.";
                Button("Reset").Visibility = reset ? Visibility.Visible : Visibility.Collapsed;
            }
            int n = current.Outputs.Length;
            bool message = time.ElapsedMilliseconds < until;
            bool faults = current.Errors > 0;
            string body = String.Format("{0} {1}    ·    {2} {3}", items.Count,items.Count==1?"session":"sessions",
                n,n==1?"output":"outputs");
            if (compact) body = totals[1]+" playing    ·    "+body;
            if (faults) body += "    ·    Some unavailable";
            string line = message ? toast : body;
            if (status.Text != line) status.Text = line;
            status.Foreground = message ? Theme.Mint : faults ? Theme.Amber : Theme.Gray;
        }
    }
}
