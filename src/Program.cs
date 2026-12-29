using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("SoundScout")]
[assembly: AssemblyDescription("Windows playback session monitor")]
[assembly: AssemblyCompany("Alexandredargent")]
[assembly: AssemblyProduct("SoundScout")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]
[assembly: ComVisible(false)]

namespace SoundScout
{
    internal static class Program
    {
        private static int Check()
        {
            Snapshot last = null;
            using (var received = new ManualResetEvent(false))
            using (var monitor = new AudioEngine(delegate(Snapshot snapshot) {
                last = snapshot;
                if (snapshot.Time >= 1250) received.Set();
            }))
            {
                monitor.Start();
                if (!received.WaitOne(12000)) { Console.WriteLine("No session response."); return 1; }
            }
            foreach (Signal s in last.Signals)
                Console.WriteLine("{0} {1} {2:0.0000}",s.Name,s.Pid,s.Instant);
            Console.WriteLine("outputs={0} sessions={1} playing={2} errors={3}",
                last.Outputs.Length,last.Signals.Length,last.Signals.Count(x=>x.Live),last.Errors);
            return last.Outputs.Length==0 && last.Errors>0 ? 1 : 0;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Contains("--check")) return Check();
            try
            {
                var app = new Application();
                var watch = new Watch();
                if (args.Contains("--compact")) watch.SetCompact(true);
                watch.View.Loaded += delegate { watch.Start(); };
                return app.Run(watch.View);
            }
            catch (Exception ex)
            {
                MessageBox.Show("SoundScout couldn't open.\n\n" + ex.GetBaseException().Message,
                    "SoundScout", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
