using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.UI.Core;
using N = Navegador.Native;

namespace Navegador
{
    class TabState { public int Id; public string Url, Title; public float Progress; public bool Loading, Back, Forward, Secure; }
    class DialogAsk { public int Id, Kind; public string Message, Text; }

    // Loads the engine, runs it on a thread of its own, and brings its events to the interface's thread.
    static class Engine
    {
        static CoreDispatcher ui;
        static readonly List<Delegate> keep = new List<Delegate>();   // the engine calls these for the whole run
        static EngineEvents sink;

        public static bool Loaded { get; private set; }
        public static bool Running { get; private set; }
        public static string Failure { get; private set; }

        public static event Action<TabState> TabChanged;
        public static event Action<int, int, bool> TabOpened;
        public static event Action<int> TabClosed, TabSelected, Stopped;
        public static event Action<bool> Fullscreen;
        public static event Action<string> LaunchUri, ClipboardSet, DownloadStarted;
        public static event Action<string, string> DownloadDone;
        public static event Action<DialogAsk> Dialog;
        public static event Action<int, int, string> Permission;
        public static event Action<int, string, bool, int> FileChooser;
        public static event Action<int> DeviceAccess;

        public static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes((s ?? "") + "\0"); }

        static string Str(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int n = 0;
            while (n < 4194304 && Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n];
            Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b, 0, n);
        }

        static void Post(Action a)
        {
            var _ = ui.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                try { a(); } catch (Exception e) { Log.Write("app: " + e.GetType().Name + " " + e.Message); }
            });
        }

        static IntPtr Fn<T>(T d) where T : class
        {
            keep.Add((Delegate)(object)d);
            return Marshal.GetFunctionPointerForDelegate(d);
        }

        public static bool Load(CoreDispatcher dispatcher)
        {
            ui = dispatcher;
            long t = Log.Now;
            try
            {
                N.venetium_w10m_set_logger(Fn<LogFn>(p => Log.Write(Str(p))));
                sink = new EngineEvents
                {
                    TabState = Fn<TabStateFn>((tab, url, title, progress, loading, back, forward, secure) =>
                    {
                        var s = new TabState { Id = tab, Url = Str(url), Title = Str(title), Progress = progress, Loading = loading != 0, Back = back != 0, Forward = forward != 0, Secure = secure != 0 };
                        Post(() => TabChanged?.Invoke(s));
                    }),
                    TabOpened = Fn<Int3Fn>((tab, opener, selected) => Post(() => TabOpened?.Invoke(tab, opener, selected != 0))),
                    TabClosed = Fn<IntFn>(tab => Post(() => TabClosed?.Invoke(tab))),
                    TabSelected = Fn<IntFn>(tab => Post(() => TabSelected?.Invoke(tab))),
                    Fullscreen = Fn<IntFn>(on => Post(() => Fullscreen?.Invoke(on != 0))),
                    LaunchUri = Fn<StrFn>(p => { string s = Str(p); Post(() => LaunchUri?.Invoke(s)); }),
                    DownloadDone = Fn<Str2Fn>((p, m) => { string a = Str(p), b = Str(m); Post(() => DownloadDone?.Invoke(a, b)); }),
                    Dialog = Fn<DialogFn>((id, kind, message, text) =>
                    {
                        var d = new DialogAsk { Id = id, Kind = kind, Message = Str(message), Text = Str(text) };
                        Post(() => Dialog?.Invoke(d));
                    }),
                    Permission = Fn<PermissionFn>((id, kind, origin) => { string o = Str(origin); Post(() => Permission?.Invoke(id, kind, o)); }),
                    FileChooser = Fn<FileFn>((id, accept, multiple, mode) => { string a = Str(accept); Post(() => FileChooser?.Invoke(id, a, multiple != 0, mode)); }),
                    ClipboardSet = Fn<StrFn>(p => { string s = Str(p); Post(() => ClipboardSet?.Invoke(s)); }),
                    ShellCommand = Fn<IntFn>(c => { }),
                    OpenPath = Fn<StrIntFn>((p, f) => { }),
                    DownloadStarted = Fn<StrFn>(p => { string s = Str(p); Post(() => DownloadStarted?.Invoke(s)); }),
                    PinApp = Fn<Str3Fn>((a, b, c) => { }),
                    DownloadsActive = Fn<IntFn>(n => { }),
                    MediaState = Fn<MediaFn>((a, b, c, d, e, f) => { }),
                    DeviceAccess = Fn<IntFn>(k => Post(() => DeviceAccess?.Invoke(k))),
                };
                N.venetium_w10m_set_event_sink(ref sink);
                N.venetium_w10m_set_search_url(Utf8(Script.Template));
                Loaded = true;
                Log.Write("app: motor carregado em " + (Log.Now - t) + " ms");
            }
            catch (Exception e)
            {
                Failure = e.GetType().Name + ": " + e.Message;
                Log.Write("app: motor não carregou, " + Failure);
            }
            return Loaded;
        }

        static IntPtr Bytes(string s)
        {
            byte[] b = Utf8(s);
            IntPtr p = Marshal.AllocHGlobal(b.Length);
            Marshal.Copy(b, 0, p, b.Length);
            return p;
        }

        public static string ProfileDir { get { return ApplicationData.Current.LocalFolder.Path + "\\perfil"; } }
        // A private run has a profile of its own, deleted at the next start (Private.cs).
        static string Place(string kept, string name) { return Prefs.Private ? ApplicationData.Current.TemporaryFolder.Path + "\\privada\\" + name : kept; }

        public static void Fail(Exception e) { Failure = e.GetType().Name + ": " + e.Message; Log.Write("app: motor não iniciou, " + Failure); }

        public static bool Start(int width, int height, double scale, string firstUrl, string switches)
        {
            if (!Loaded || Running) return Running;
            var data = ApplicationData.Current;
            System.IO.Directory.CreateDirectory(Place(ProfileDir, "perfil"));
            // Never freed: the engine reads it for as long as it runs.
            var c = new EngineConfig
            {
                InstallDir = Marshal.StringToHGlobalUni(Package.Current.InstalledLocation.Path),
                ProfileDir = Marshal.StringToHGlobalUni(Place(ProfileDir, "perfil")),
                CacheDir = Marshal.StringToHGlobalUni(Place(data.LocalCacheFolder.Path + "\\Cache", "Cache")),
                TempDir = Marshal.StringToHGlobalUni(data.TemporaryFolder.Path),
                Width = width, Height = height, Scale = scale, Jit = 1,
                Switches = Bytes("--vw-ui=shell " + switches), InitialUrl = Bytes(firstUrl ?? "")
            };
            IntPtr config = Marshal.AllocHGlobal(Marshal.SizeOf<EngineConfig>());
            Marshal.StructureToPtr(c, config, false);
            IntPtr run = N.GetProcAddress(N.LoadPackagedLibrary("venetium_engine.dll", 0), "venetium_w10m_run");
            if (run == IntPtr.Zero) { Failure = "venetium_w10m_run"; Log.Write("app: entrada do motor não achada"); return false; }
            // A plain Windows thread that starts in the engine itself: a .NET thread would already have chosen its
            // COM apartment, and the engine sets its own. 8 MB of stack, reserved and not committed (0x10000).
            IntPtr thread = N.CreateThread(IntPtr.Zero, (IntPtr)(8 * 1024 * 1024), run, config, 0x10000, IntPtr.Zero);
            if (thread == IntPtr.Zero) { Failure = "CreateThread"; Log.Write("app: thread do motor não criada"); return false; }
            Running = true;
            Log.Write("app: motor iniciado, " + width + "x" + height + " escala " + scale);
            Task.Factory.StartNew(() =>
            {
                N.WaitForSingleObject(thread, 0xFFFFFFFF);
                int code; N.GetExitCodeThread(thread, out code); N.CloseHandle(thread);
                Running = false;
                Log.Write("app: o motor terminou, " + code);
                Post(() => Stopped?.Invoke(code));
            }, TaskCreationOptions.LongRunning);
            return true;
        }

        // Free address space and memory use, in MB: the engine trims itself by these numbers.
        public static void ReportMemory()
        {
            if (!Running) return;
            long at = 0x10000, free = 0, largest = 0;
            MemoryRegion m;
            var size = (IntPtr)Marshal.SizeOf<MemoryRegion>();
            while (at < 0x80000000L && N.VirtualQuery(new IntPtr((int)at), out m, size) != IntPtr.Zero)
            {
                long n = (long)m.RegionSize.ToUInt64();
                if (m.State == 0x10000) { free += n; if (n > largest) largest = n; }
                long next = (uint)m.BaseAddress.ToInt32() + n;
                if (next <= at) break;
                at = next;
            }
            int app = (int)(Windows.System.MemoryManager.AppMemoryUsage >> 20), limit = (int)(Windows.System.MemoryManager.AppMemoryUsageLimit >> 20);
            N.venetium_w10m_memory_status((int)(largest >> 20), (int)(free >> 20), app, limit);
            LastMemory = app; LastLimit = limit; LastFree = (int)(free >> 20);
        }
        public static int LastMemory, LastLimit, LastFree;
    }
}
