using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SoundScout
{
    // Core Audio interfaces, in vtable order. Only the methods used by SoundScout
    // are callable. Reserved slots preserve the positions of later methods.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDevices { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDevices { void List(int flow, int state, out IDeviceList items); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDeviceList { void Count(out int n); void Item(int i, out IDevice d); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDevice
    {
        void Activate(ref Guid iid, int context, IntPtr args, out IManager manager);
        void OpenPropertyStore(int mode, out IProperties properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey { public Guid fmt; public uint id; }
    [StructLayout(LayoutKind.Explicit, Size=24)]
    internal struct PropertyValue
    {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public IntPtr pointer;
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IProperties
    {
        void Count(); void At();
        void GetValue(ref PropertyKey key, out PropertyValue value);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IManager { void Control(); void Volume(); void List(out ISessions sessions); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISessions { void Count(out int n); void Item(int i, out ISession s); }
    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISession { void State(out int state); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IInfo
    {
        void State(); void Display(); void SetDisplay(); void Icon(); void SetIcon();
        void Group(); void SetGroup(); void Register(); void Unregister(); void Identifier();
        void Instance([MarshalAs(UnmanagedType.LPWStr)]out string key);
        void Pid(out int pid);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMeter { void Peak(out float value); }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IVolume
    {
        void SetVolume(); void GetVolume();
        void SetMute(int mute, ref Guid context);
        void GetMute(out int mute);
    }

    internal sealed class Output
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    internal sealed class Signal
    {
        public string Key, Name, ProcessName, Path, Device, DeviceId;
        public int Pid;
        public bool Muted, Connected, Live, Failed;
        public float Peak, Instant;
        public long Last = -100000;
        public ImageSource Image;

        public Signal Clone() { return (Signal)MemberwiseClone(); }

        public void Sample(float peak, bool muted, long now)
        {
            Connected = true;
            Failed = false;
            Muted = muted;
            Instant = muted || float.IsNaN(peak) ? 0 : Math.Max(0, Math.Min(1, peak));
            Peak = muted ? 0 : Math.Max(Instant, Peak * .76f);
            if (Instant >= AudioEngine.Floor) Last = now;
            Live = !Muted && now - Last < 750;
        }

        public void Stop(bool failed)
        {
            Peak = Instant = 0;
            Live = Connected = false;
            Failed = failed;
        }

        public static Signal FromProcess(string key, int pid)
        {
            var s = new Signal { Key = key, Pid = pid, ProcessName = "", Path = "",
                Name = pid == 0 ? "System sounds" : "Process " + pid };
            if (pid == 0) return s;
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    s.ProcessName = p.ProcessName;
                    s.Name = s.ProcessName;
                    s.Path = p.MainModule.FileName;
                }
                if (String.IsNullOrEmpty(s.Path) || s.Path.StartsWith(@"\\")) return s;
                var details = FileVersionInfo.GetVersionInfo(s.Path);
                string friendly = details.FileDescription;
                if (String.IsNullOrWhiteSpace(friendly) || friendly.Length > 56)
                    friendly = details.ProductName;
                if (!String.IsNullOrWhiteSpace(friendly) && friendly.Length <= 56 &&
                    !friendly.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    s.Name = friendly.Trim();
                using (var icon = Icon.ExtractAssociatedIcon(s.Path))
                {
                    if (icon != null)
                    {
                        var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle,
                            Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        bitmap.Freeze();
                        s.Image = bitmap;
                    }
                }
            }
            catch { /* Elevated and protected processes can deny metadata access. */ }
            return s;
        }
    }

    internal sealed class Snapshot
    {
        public long Time;
        public int Errors;
        public string Notice;
        public Signal[] Signals;
        public Output[] Outputs;
    }

    // All COM references, including mute operations, stay on the same MTA thread.
    // The UI sees copies of the latest readings and frozen application icons only.
    internal sealed class AudioEngine : IDisposable
    {
        internal const float Floor = .0001f;
        internal const int HistoryMs = 60000;
        private sealed class Entry
        {
            public Signal Data;
            public ISession Session;
            public bool Seen;
        }
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private readonly List<Output> outputs = new List<Output>();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly AutoResetEvent ready = new AutoResetEvent(false);
        private readonly Queue<string> requests = new Queue<string>();
        private volatile bool stopping;
        private bool refresh = true;
        private long next;
        private int errors;
        private Thread thread;
        private readonly Action<Snapshot> publish;

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
        private static void Drop(object obj)
        {
            if (obj != null) Marshal.ReleaseComObject(obj);
        }

        public AudioEngine(Action<Snapshot> publish) { this.publish = publish; }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "Playback sessions" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
        public void Refresh() { lock (requests) refresh = true; ready.Set(); }
        public void Toggle(string key)
        {
            lock (requests) requests.Enqueue(key);
            ready.Set();
        }
        public void Dispose()
        {
            stopping = true;
            ready.Set();
            if (thread == null || thread.Join(1500)) ready.Dispose();
        }

        private string FriendlyName(IDevice d, int index)
        {
            IProperties bag = null;
            var value = new PropertyValue();
            try
            {
                d.OpenPropertyStore(0, out bag);
                var key = new PropertyKey { fmt = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), id = 14 };
                bag.GetValue(ref key, out value);
                if (value.type == 31 && value.pointer != IntPtr.Zero)
                {
                    var name = Marshal.PtrToStringUni(value.pointer);
                    if (!String.IsNullOrWhiteSpace(name)) return name;
                }
            }
            catch { }
            finally { PropVariantClear(ref value); Drop(bag); }
            return "Output " + (index + 1);
        }

        private void ScanOutput(IDeviceList list, int index)
        {
            IDevice device = null;
            IManager manager = null;
            ISessions sessions = null;
            try
            {
                list.Item(index, out device);
                string endpoint;
                device.GetId(out endpoint);
                string name = FriendlyName(device, index);
                Guid id = typeof(IManager).GUID;
                device.Activate(ref id, 23, IntPtr.Zero, out manager);
                manager.List(out sessions);
                int count;
                sessions.Count(out count);
                outputs.Add(new Output { Id = endpoint, Name = name });
                for (int j = 0; j < count; j++)
                {
                    ISession session = null;
                    try
                    {
                        sessions.Item(j, out session);
                        int state, pid;
                        session.State(out state);
                        if (state == 2) continue;
                        string instance;
                        ((IInfo)session).Instance(out instance);
                        ((IInfo)session).Pid(out pid);
                        string key = endpoint + "|" + instance;
                        Entry entry;
                        if (!entries.TryGetValue(key, out entry))
                        {
                            entry = new Entry { Data = Signal.FromProcess(key, pid) };
                            entries.Add(key, entry);
                        }
                        Drop(entry.Session);
                        entry.Session = session;
                        session = null;
                        entry.Seen = true;
                        entry.Data.DeviceId = endpoint;
                        entry.Data.Device = name;
                    }
                    catch { errors++; }
                    finally { Drop(session); }
                }
            }
            catch { errors++; }
            finally { Drop(sessions); Drop(manager); Drop(device); }
        }

        private void Scan()
        {
            errors = 0;
            outputs.Clear();
            foreach (var e in entries.Values) e.Seen = false;
            IDevices devices = null;
            IDeviceList list = null;
            try
            {
                devices = (IDevices)new MMDevices();
                devices.List(0, 1, out list); // Render endpoints only, never capture devices.
                int count;
                list.Count(out count);
                for (int i = 0; i < count; i++) ScanOutput(list, i);
            }
            catch { errors++; }
            finally { Drop(list); Drop(devices); }
            foreach (var entry in entries.Values.ToArray())
            {
                if (entry.Seen) continue;
                Drop(entry.Session);
                entry.Session = null;
                entry.Data.Stop(false);
                if (clock.ElapsedMilliseconds - entry.Data.Last >= HistoryMs) entries.Remove(entry.Data.Key);
            }
        }

        internal static void ToggleVolume(IVolume volume)
        {
            int muted;
            volume.GetMute(out muted);
            Guid context = Guid.Empty;
            volume.SetMute(muted == 0 ? 1 : 0, ref context);
        }

        private string HandleCommands()
        {
            string notice = "";
            lock (requests)
            {
                if (refresh) { next = 0; refresh = false; }
                while (requests.Count > 0)
                {
                    Entry entry;
                    if (!entries.TryGetValue(requests.Dequeue(), out entry) || entry.Session == null)
                    {
                        notice = "That playback session has ended.";
                        continue;
                    }
                    try
                    {
                        ToggleVolume((IVolume)entry.Session);
                    }
                    catch { notice = "Windows couldn't change this session's mute setting."; }
                }
            }
            return notice;
        }

        private Snapshot Read()
        {
            string notice = HandleCommands();
            if (clock.ElapsedMilliseconds >= next)
            {
                Scan();
                next = clock.ElapsedMilliseconds + 1000;
            }
            long now = clock.ElapsedMilliseconds;
            int faults = errors;
            foreach (var entry in entries.Values)
            {
                if (entry.Session == null) continue;
                try
                {
                    int muted;
                    float peak;
                    ((IVolume)entry.Session).GetMute(out muted);
                    ((IMeter)entry.Session).Peak(out peak);
                    entry.Data.Sample(peak, muted != 0, now);
                }
                catch { entry.Data.Stop(true); faults++; }
            }
            return new Snapshot { Time = now, Errors = faults, Notice = notice,
                Outputs = outputs.ToArray(), Signals = entries.Values.Select(x => x.Data.Clone()).ToArray() };
        }
        private void Run()
        {
            try
            {
                while (!stopping)
                {
                    Snapshot snapshot = Read();
                    if (stopping) break;
                    publish(snapshot);
                    ready.WaitOne(75);
                }
            }
            finally { foreach (var e in entries.Values) Drop(e.Session); }
        }
    }
}
