using System;
using System.Runtime.InteropServices;

namespace Navegador
{
    // At namespace level, and named one by one in Default.rd.xml: .NET Native then keeps what turns them into native calls.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void LogFn(IntPtr line);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void TabStateFn(int tab, IntPtr url, IntPtr title, float progress, int loading, int back, int forward, int secure);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Int3Fn(int a, int b, int c);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void IntFn(int a);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void StrFn(IntPtr s);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Str2Fn(IntPtr a, IntPtr b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DialogFn(int id, int kind, IntPtr message, IntPtr text);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void PermissionFn(int id, int kind, IntPtr origin);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void FileFn(int id, IntPtr accept, int multiple, int mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void StrIntFn(IntPtr s, int a);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Str3Fn(IntPtr a, IntPtr b, IntPtr c);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void MediaFn(int state, IntPtr title, IntPtr artist, IntPtr album, IntPtr artwork, int buttons);

    [StructLayout(LayoutKind.Sequential)]
    public struct EngineConfig
    {
        public IntPtr InstallDir, ProfileDir, CacheDir, TempDir;
        public int Width, Height;
        public double Scale;
        public int Jit;
        public IntPtr Switches, InitialUrl;
    }

    // Function pointers, in the order of venetium_w10m_events.
    [StructLayout(LayoutKind.Sequential)]
    public struct EngineEvents
    {
        public IntPtr TabState, TabOpened, TabClosed, TabSelected, Fullscreen, LaunchUri, DownloadDone,
            Dialog, Permission, FileChooser, ClipboardSet, ShellCommand, OpenPath, DownloadStarted,
            PinApp, DownloadsActive, MediaState, DeviceAccess;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryRegion
    {
        public IntPtr BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public UIntPtr RegionSize;
        public uint State, Protect, Type;
    }

    // The flat C interface of venetium_engine.dll (Venetium for Windows 10 Mobile, GPL-3.0):
    // see venetium_w10m_capi.h in github.com/Computershik73/venetium-w10m.
    static class Native
    {
        const string Dll = "venetium_engine.dll";
        const string Kernel = "kernelbase.dll";
        const CallingConvention C = CallingConvention.Cdecl;

        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_logger(IntPtr fn);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_quit();
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_app_state(int suspended);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_memory_pressure(int level);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_memory_status(int largestFree, int free, int app, int limit);
        [DllImport(Dll, CallingConvention = C)] public static extern int venetium_w10m_frame_copy(IntPtr dest, int capacity, ref int width, ref int height, ref ulong serial);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_resize(int width, int height);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_screen(int width, int height);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_dpi(int dpi);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_scale(double scale);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_panel(IntPtr panel);
        [DllImport(Dll, CallingConvention = C)] public static extern int venetium_w10m_presenting();
        [DllImport(Dll, CallingConvention = C)] public static extern ulong venetium_w10m_presented_frames();
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_keyboard_inset(int pixels);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_input_touch(int id, int state, int x, int y, long qpc);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_input_key(int vkey, int down, uint modifiers);
        [DllImport(Dll, CallingConvention = C, CharSet = CharSet.Unicode)] public static extern void venetium_w10m_input_text([MarshalAs(UnmanagedType.LPWStr)] string text, int length);
        [DllImport(Dll, CallingConvention = C)] public static extern uint venetium_w10m_text_input_state();
        [DllImport(Dll, CallingConvention = C)] public static extern int venetium_w10m_tab_create(byte[] url, int select);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_close(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_select(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_navigate(int tab, byte[] text);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_back(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_forward(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_reload(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_tab_stop(int tab);
        [DllImport(Dll, CallingConvention = C)] public static extern int venetium_w10m_back_button();
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_search_url(byte[] template);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_desktop_mode(int desktop);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_set_event_sink(ref EngineEvents sink);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_dialog_reply(int id, int accepted, byte[] text);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_permission_reply(int id, int granted);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_file_reply(int id, byte[] paths);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_clipboard_phone_text(byte[] text);
        [DllImport(Dll, CallingConvention = C)] public static extern void venetium_w10m_device_access_reply(int kind, int allowed);

        // For a library already loaded this only returns its handle. GetModuleHandle is not open to apps in this SDK:
        // the compiler leaves it out with a warning and the call throws on the phone.
        [DllImport("api-ms-win-core-libraryloader-l2-1-0.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadPackagedLibrary(string name, uint reserved);
        [DllImport(Kernel, CharSet = CharSet.Ansi, SetLastError = true, BestFitMapping = false)] public static extern IntPtr GetProcAddress(IntPtr module, [MarshalAs(UnmanagedType.LPStr)] string name);
        [DllImport(Kernel, SetLastError = true)] public static extern IntPtr CreateThread(IntPtr security, IntPtr stack, IntPtr start, IntPtr parameter, uint flags, IntPtr id);
        [DllImport(Kernel)] public static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport(Kernel)] public static extern int GetExitCodeThread(IntPtr handle, out int code);
        [DllImport(Kernel)] public static extern int CloseHandle(IntPtr handle);
        [DllImport(Kernel)] public static extern IntPtr VirtualQuery(IntPtr address, out MemoryRegion region, IntPtr length);

    }

    [ComImport, Guid("905a0fef-bc53-11df-8c49-001e4fc686da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBufferByteAccess
    {
        void Buffer(out IntPtr value);
    }
}
