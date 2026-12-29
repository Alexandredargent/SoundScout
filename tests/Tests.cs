using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SoundScout
{
    internal static class Tests
    {
        private static int passed;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string file,int index,int width,int height,
            out IntPtr icon,out uint id,uint count,uint flags);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        private static void Icons()
        {
            string exe=Path.GetFullPath(@"bin\SoundScout.exe");
            if (!File.Exists(exe)) exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
            var sizes=new[]{16,20,24,28,32,40,48,64,96,128,256};
            var sheet=new DrawingVisual();
            using (var ctx=sheet.RenderOpen())
            {
                ctx.DrawRectangle(Theme.Dark,null,new Rect(0,0,718,290));
                ctx.DrawRectangle(Brushes.WhiteSmoke,null,new Rect(0,145,718,145));
                int x=13;
                foreach (int size in sizes)
                {
                    IntPtr handle;
                    uint id;
                    uint count=PrivateExtractIcons(exe,0,size,size,out handle,out id,1,0);
                    Verify(count==1 && handle!=IntPtr.Zero,"Windows icon "+size);
                    try
                    {
                        var img=Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                        Verify(img.PixelWidth==size && img.PixelHeight==size,"icon dimensions "+size);
                        if (size>128) continue;
                        ctx.DrawImage(img,new Rect(x,72-size/2,size,size));
                        ctx.DrawImage(img,new Rect(x,217-size/2,size,size));
                        x+=size+18;
                    }
                    finally { DestroyIcon(handle); }
                }
            }
            var bmp=new RenderTargetBitmap(718,290,96,96,PixelFormats.Pbgra32);
            bmp.Render(sheet);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var file=File.Create(@"bin\Icons.png")) png.Save(file);
        }
        private static void Verify(bool value, string name)
        {
            if (!value) throw new Exception("Test failed: " + name);
            passed++;
        }

        private sealed class TestVolume : IVolume
        {
            public int Value, Calls;
            public void SetVolume() { throw new Exception("Unexpected volume change"); }
            public void GetVolume() { throw new Exception("Unexpected volume read"); }
            public void SetMute(int mute, ref Guid context) { Value=mute; Calls++; }
            public void GetMute(out int value) { value=Value; }
        }
        private static void Readings()
        {
            var volume=new TestVolume();
            AudioEngine.ToggleVolume(volume);
            Verify(volume.Calls==1 && volume.Value==1,"mute isolated test session");
            AudioEngine.ToggleVolume(volume);
            Verify(volume.Calls==2 && volume.Value==0,"restore isolated test session");
            var s = new Signal();
            s.Sample(0,false,0);
            Verify(!s.Live && s.Connected && s.Last < 0, "starts quiet");
            s.Sample(.42f,false,300);
            var prior = s.Clone();
            s.Sample(0,false,1049);
            Verify(s.Live && s.Peak < .42f && s.Last == 300, "hold and falloff");
            s.Sample(0,false,1050);
            Verify(!s.Live && prior.Live && prior.Peak == .42f, "hold expiration and snapshot isolation");
            s.Sample(.75f,true,1200);
            Verify(s.Instant == 0 && s.Peak == 0 && !s.Live && s.Last == 300, "mute excludes peaks");
            s.Sample(float.NaN,false,1400);
            Verify(s.Instant == 0 && !s.Live, "invalid peak");
            s.Sample(12,false,1500);
            Verify(s.Instant == 1 && s.Live, "clamping");
            s.Stop(true);
            Verify(s.Failed && !s.Live && !s.Connected, "lost session");
            s.Sample(.1f,false,1800);
            Verify(!s.Failed && s.Connected, "recovery");
            Verify(Theme.Decibels(0) == "−∞" && Theme.Decibels(.1f) == "−20.0" &&
                Theme.Decibels(1) == "0.0" && Theme.Scale(1) == 1, "dB conversion");
            var h = new History();
            h.Add(100,.22f,"A");
            h.Add(249,.18f,"B");
            h.Add(500,.65f);
            Verify(h.At(0)==.65f && h.At(1)==0 && h.At(2)==.22f, "peak per time bucket");
            Verify(h.Source(2)=="A" && h.Source(1)==null,"loudest app per bucket");
            h.Add(59999,.52f);
            Verify(h.At(239)==.22f, "oldest bucket");
            h.Add(60000,.15f);
            Verify(h.At(240)==0 && h.At(1)==.52f && h.At(0)==.15f, "minute rolls over");
            h.Add(300000,0);
            Verify(Enumerable.Range(0,History.Length).All(i=>h.At(i)==0), "suspend gap");
            Verify(Enumerable.Range(1,History.Length-1).All(i=>h.Source(i)==null),"expire app names");
        }

        // Synthetic names, artwork and level data for repeatable UI snapshots.
        private static ImageSource Art(string fill, string path)
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Theme.Brush(fill),null,
                new RectangleGeometry(new Rect(0,0,32,32),10,10)));
            group.Children.Add(new GeometryDrawing(Brushes.White,null,Geometry.Parse(path)));
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
        private static Signal Source(string name, int pid, Output device, float peak, ImageSource image)
        {
            var s = new Signal { Key=pid.ToString(), Pid=pid, Name=name, ProcessName=name.Replace(" ",""),
                Device=device.Name, DeviceId=device.Id, Image=image };
            s.Sample(peak,false,60000);
            return s;
        }

        private static Snapshot Example()
        {
            var a = new Output { Id="a", Name="Studio Headphones" };
            var b = new Output { Id="b", Name="Desktop Speakers" };
            var browser = Source("Web Browser",4116,b,.023f,
                Art("#438CED","M 5,16 A11,11 0 1 1 27,16 A11,11 0 1 1 5,16 M 8,16 A8,8 0 1 1 24,16 A8,8 0 1 1 8,16 M22,10 L18,18 10,22 14,14 Z"));
            var player = Source("Music Player",5924,a,.39f,
                Art("#EB5377","M12 9 L24 6 V20 A4,3.5 0 1 1 22 17 V11 L14 13 V23 A4,3.5 0 1 1 12 20 Z"));
            var system = Source("System sounds",0,b,0,null);
            system.Last = 48000;
            var chat = Source("Voice Chat",2848,a,0,
                Art("#7F6DF6","M5 8 Q5 6 8 6 H24 Q27 6 27 9 V20 Q27 23 24 23 H15 L9 27 V23 H8 Q5 23 5 20 Z M10 13 H13 V16 H10 Z M15 13 H18 V16 H15 Z M20 13 H23 V16 H20 Z"));
            chat.Sample(.6f,true,60000);
            var edit = Source("Video Editor",7620,a,0,
                Art("#0E9989","M11 7 L25 16 L11 25 Z"));
            return new Snapshot { Time=60000, Outputs=new[]{a,b}, Signals=new[]{chat,browser,edit,player,system} };
        }
        private static void Layout(Watch w)
        {
            w.View.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate { w.View.UpdateLayout(); }));
        }
        private static void Capture(Watch w, string file)
        {
            Layout(w);
            var root = (FrameworkElement)w.View.Content;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),
                (int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var stream = File.Create(Path.Combine("bin",file+".png"))) png.Save(stream);
        }
        private static void Screens()
        {
            var w = new Watch();
            var v = w.View;
            v.ShowInTaskbar=false;
            v.ShowActivated=false;
            v.Opacity=0;
            v.WindowStartupLocation=WindowStartupLocation.Manual;
            v.Left=-12000;
            v.Top=-12000;
            v.Width=752;
            v.Height=760;
            v.Show();
            try
            {
                Layout(w);
                var rows=w.Get<StackPanel>("Rows");
                var search=w.Get<TextBox>("Search");
                var plot=(HistoryPlot)w.Get<Grid>("PlotContainer").Children[0];
                var snapshot=Example();
                var rng=new Random(13);
                for (int i=0;i<240;i++)
                {
                    double envelope=.48 + .22*Math.Sin(i*.28) + .13*Math.Cos(i*.084) + .16*(rng.NextDouble()-.5);
                    float value=(float)Math.Pow(10,4*(envelope-1));
                    if (i<12 || (i>58 && i<83) || (i>155 && i<170)) value=0;
                    plot.Update(i*250,value,i<120?"Web Browser":"Music Player");
                }
                w.ShowSnapshot(snapshot);
                Layout(w);
                w.ShowSnapshot(snapshot);
                Verify(rows.Children.Count==5 && w.Get<TextBlock>("Summary").Text=="2 sessions playing","full list");
                Verify(v.Icon!=null && w.Get<Image>("Mark").Source!=null,"icon");
                Capture(w,"Preview");
                Verify(w.Get<ScrollViewer>("Scrolling").ScrollableHeight<1,"default rows fit");
                w.Filter(1);
                Verify(rows.Children.Count==2,"playing");
                w.Filter(2);
                Verify(rows.Children.Count==3,"recent");
                w.Filter(3);
                Verify(rows.Children.Count==1,"muted");
                w.FilterOutput("b");
                Verify(rows.Children.Count==0,"combined filters");
                w.Filter(0);
                Verify(rows.Children.Count==2,"device");
                w.FilterOutput("");
                Verify(rows.Children.Count==5,"reset device");
                w.SetSearch(true);
                search.Text="webbrowser";
                Verify(rows.Children.Count==1,"process search");
                search.Text="5924";
                Verify(rows.Children.Count==1,"PID search");
                search.Text="HEADPHONES";
                Verify(rows.Children.Count==3,"output search");
                search.Text="absent";
                Verify(rows.Children.Count==0 && w.Get<StackPanel>("Empty").IsVisible,"empty search");
                Capture(w,"Search");
                w.SetSearch(false);
                w.SetCompact(true);
                Layout(w);
                w.ShowSnapshot(snapshot);
                Verify(rows.Children.Count==5 && !w.Get<Border>("Hero").IsVisible,"compact");
                Capture(w,"Compact");
                var scroll=w.Get<ScrollViewer>("Scrolling");
                scroll.ScrollToEnd();
                Layout(w);
                Verify(scroll.VerticalOffset>0,"scroll compact list");
                scroll.ScrollToTop();
                w.SetCompact(false);
                Layout(w);
                Verify(Math.Abs(v.Width-752)<1 && Math.Abs(v.Height-760)<1 && w.Get<Border>("Hero").IsVisible,"restore size");
                v.Width=v.MinWidth;
                v.Height=v.MinHeight;
                Layout(w);
                w.ShowSnapshot(snapshot);
                Capture(w,"Narrow");
                snapshot.Signals[1].Name="Voice and video communications for Windows";
                snapshot.Signals[1].Device="Desktop monitor with a long audio endpoint name (High Definition Audio Device)";
                snapshot.Signals[1].Key="long";
                w.ShowSnapshot(snapshot);
                Capture(w,"LongLabels");
                w.Filter(1);
                w.ShowSnapshot(new Snapshot { Time=120000, Outputs=snapshot.Outputs, Signals=new Signal[0] });
                Capture(w,"EmptySmall");
                w.Filter(0);
                v.Width=752;
                v.Height=760;
                w.ShowSnapshot(new Snapshot { Time=120010, Outputs=new Output[0], Signals=new Signal[0] });
                Verify(rows.Children.Count==0 && w.Get<TextBlock>("Summary").Text=="No playback device","device removed");
                Capture(w,"Empty");
                var ended=snapshot.Signals[4];
                ended.Stop(false);
                w.ShowSnapshot(new Snapshot { Time=107999, Outputs=snapshot.Outputs, Signals=new[]{ended} });
                Verify(rows.Children.Count==1, "retain a recent disconnected session");
                w.ShowSnapshot(new Snapshot { Time=108000, Outputs=snapshot.Outputs, Signals=new[]{ended} });
                Verify(rows.Children.Count==0, "expire a disconnected session");
            }
            finally { v.Close(); }
        }

        private static void LiveWindow()
        {
            // Exercise the same polling and dispatcher path as the portable app.
            // This window is invisible. Live sessions never enter the saved fixtures.
            var w=new Watch();
            w.View.ShowActivated=false;
            w.View.ShowInTaskbar=false;
            w.View.Opacity=0;
            w.View.WindowStartupLocation=WindowStartupLocation.Manual;
            w.View.Top=-12000;
            w.View.Left=-12000;
            w.View.Show();
            w.Start();
            try
            {
                var stage=0;
                var frame=new DispatcherFrame();
                var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(450) };
                timer.Tick+=delegate {
                    switch (++stage)
                    {
                        case 1: w.SetCompact(true); break;
                        case 2: w.SetSearch(true); break;
                        case 3: w.Get<TextBox>("Search").Text="testing-filter"; break;
                        case 4: w.SetSearch(false); w.SetCompact(false); break;
                        case 5: w.Get<Button>("Refresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                        case 6: w.Get<Button>("Recent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                        case 7: w.Filter(0); break;
                        case 9: timer.Stop(); frame.Continue=false; break;
                    }
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
                Verify(w.Get<TextBlock>("Summary").Text!="Finding playback sessions","live UI refresh");
                Verify(w.Get<TextBlock>("Status").Text.Contains("output"),"live footer");
                Verify(w.Get<Border>("Filters").IsVisible && w.Get<Border>("Hero").IsVisible,"full view after live switches");
            }
            finally { w.View.Close(); }
        }

        private static void Playback()
        {
            Snapshot last=null;
            using (var ready=new ManualResetEvent(false))
            using (var engine=new AudioEngine(delegate(Snapshot value) {
                last=value;
                if (value.Time>=2150) ready.Set();
            }))
            {
                engine.Start();
                engine.Refresh();
                Verify(ready.WaitOne(12000),"real playback scan");
            }
            Verify(last.Outputs.All(o=>!String.IsNullOrWhiteSpace(o.Name)),"device names");
            Verify(last.Signals.All(s=>s.Image==null || s.Image.IsFrozen),"thread-safe icons");
            Verify(last.Signals.Select(s=>s.Key).Distinct().Count()==last.Signals.Length,"session keys");
            Console.WriteLine("Read-only scan: {0} outputs, {1} sessions, {2} errors.",
                last.Outputs.Length,last.Signals.Length,last.Errors);
        }
        [STAThread]
        public static int Main()
        {
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                Readings();
                Icons();
                Screens();
                Playback();
                LiveWindow();
                app.Shutdown();
                Console.WriteLine("Passed {0} checks.",passed);
                return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
