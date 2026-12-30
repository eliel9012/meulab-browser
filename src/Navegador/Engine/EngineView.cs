using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using N = Navegador.Native;

namespace Navegador
{
    // The page: the engine draws into the panel (or hands over bitmaps where Direct3D fails), and touch and
    // keyboard go back to it. Follows EngineView.cpp of Venetium for Windows 10 Mobile (GPL-3.0).
    class EngineView : Grid
    {
        class Finger { public int X, Y; }

        readonly SwapChainPanel panel = new SwapChainPanel();
        readonly Image image = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        readonly Border input = new Border { Background = new SolidColorBrush(Colors.Transparent), ManipulationMode = ManipulationModes.None };
        readonly TextBox sink = new TextBox { Opacity = 0, AcceptsReturn = false, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, IsTabStop = false };
        readonly Dictionary<uint, Finger> fingers = new Dictionary<uint, Finger>();
        double scale = 1;
        int room_w, room_h, presenting = -1, sinkKind;
        uint lastSerial;
        bool typing, clearing, ticking;
        WriteableBitmap bitmap;
        ulong seen;
        ulong framesAt; long framesTime;

        public event Action FirstFrame;
        public double Fps { get; private set; }
        public int RoomWidth { get { return room_w; } }
        public int RoomHeight { get { return room_h; } }

        public EngineView()
        {
            Background = new SolidColorBrush(Colors.White);
            Children.Add(sink); Children.Add(panel); Children.Add(image); Children.Add(input);
            input.PointerPressed += (s, e) => { input.CapturePointer(e.Pointer); Touch(e, 0); e.Handled = true; };
            input.PointerMoved += (s, e) => { Touch(e, 1); e.Handled = true; };
            input.PointerReleased += (s, e) => { Touch(e, 2); input.ReleasePointerCapture(e.Pointer); e.Handled = true; };
            input.PointerCanceled += (s, e) => { Touch(e, 3); e.Handled = true; };
            input.PointerCaptureLost += (s, e) => Touch(e, 3);
            SizeChanged += (s, e) => PushSize();
            WireKeyboard();
        }

        public void Prepare(double rawPerView)
        {
            scale = rawPerView;
            IntPtr unknown = Marshal.GetIUnknownForObject(panel), inspectable;
            Guid id = new Guid("AF86E2E0-B12D-4c6a-9C5A-D7AA65101E90");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, ref id, out inspectable));
            N.venetium_w10m_set_panel(inspectable);   // the engine keeps the panel; so do we, for the whole run
            Marshal.Release(unknown);
            room_w = room_h = 0;
            PushSize();
        }

        public void Begin() { if (!ticking) { ticking = true; CompositionTarget.Rendering += Tick; } }
        public void Pause() { if (ticking) { ticking = false; CompositionTarget.Rendering -= Tick; } }

        void PushSize()
        {
            int w = (int)(ActualWidth * scale + 0.5), h = (int)(ActualHeight * scale + 0.5);
            if (w <= 0 || h <= 0 || (w == room_w && h == room_h)) return;
            room_w = w; room_h = h;
            if (Engine.Loaded) N.venetium_w10m_resize(w, h);
        }

        void Tick(object sender, object e)
        {
            if (!Engine.Running) return;
            uint text = N.venetium_w10m_text_input_state();
            if (TextChanged(text)) FollowText(text);
            int now = N.venetium_w10m_presenting();
            if (now != presenting)
            {
                presenting = now;
                Log.Write("app: quadros pelo caminho " + now);
                image.Visibility = now != 0 ? Visibility.Collapsed : Visibility.Visible;
                if (now != 0) { image.Source = null; bitmap = null; seen = 0; }
            }
            if (now != 0)
            {
                ulong n = N.venetium_w10m_presented_frames();
                if (n > 0) Shown();
                long t = Log.Now;
                if (t - framesTime >= 1000) { Fps = framesTime == 0 ? 0 : (n - framesAt) * 1000.0 / (t - framesTime); framesAt = n; framesTime = t; }
                return;
            }
            int w = bitmap == null ? 0 : bitmap.PixelWidth, h = bitmap == null ? 0 : bitmap.PixelHeight;
            IntPtr pixels = IntPtr.Zero;
            if (bitmap != null) ((IBufferByteAccess)(object)bitmap.PixelBuffer).Buffer(out pixels);
            int fw = w, fh = h;
            if (N.venetium_w10m_frame_copy(pixels, w * h * 4, ref fw, ref fh, ref seen) == 1) { bitmap.Invalidate(); Shown(); }
            else if (fw > 0 && fh > 0 && (fw != w || fh != h)) { bitmap = new WriteableBitmap(fw, fh); image.Source = bitmap; seen = 0; }
        }

        void Shown() { var f = FirstFrame; if (f != null) { FirstFrame = null; f(); } }

        void Touch(PointerRoutedEventArgs e, int state)
        {
            if (!Engine.Running || ActualWidth <= 0) return;
            var p = e.GetCurrentPoint(input);
            int x = Math.Max(0, Math.Min(room_w - 1, (int)(p.Position.X * room_w / ActualWidth)));
            int y = Math.Max(0, Math.Min(room_h - 1, (int)(p.Position.Y * room_h / ActualHeight)));
            uint id = p.PointerId;
            Finger f;
            bool known = fingers.TryGetValue(id, out f);
            if (state == 0) fingers[id] = new Finger { X = x, Y = y };
            else if (!known) return;
            else if (state == 1)
            {
                if (Math.Abs(x - f.X) + Math.Abs(y - f.Y) < 3) return;
                f.X = x; f.Y = y;
            }
            else fingers.Remove(id);
            N.venetium_w10m_input_touch((int)id, state, x, y, 0);
        }

        // ---- keyboard: an invisible text box takes what is typed and passes it on ----

        static uint Modifiers()
        {
            var w = CoreWindow.GetForCurrentThread();
            Func<VirtualKey, bool> down = k => (w.GetKeyState(k) & CoreVirtualKeyStates.Down) != 0;
            return (down(VirtualKey.Shift) ? 1u : 0) | (down(VirtualKey.Control) ? 2u : 0) | (down(VirtualKey.Menu) ? 4u : 0);
        }

        void WireKeyboard()
        {
            sink.LostFocus += (s, e) => { sink.IsTabStop = false; if (typing) { typing = false; N.venetium_w10m_set_keyboard_inset(0); } };
            sink.TextChanged += (s, e) =>
            {
                if (clearing || sink.Text.Length == 0) return;
                if (typing) N.venetium_w10m_input_text(sink.Text, sink.Text.Length);
                clearing = true; sink.Text = ""; clearing = false;
            };
            sink.Paste += (s, e) => e.Handled = true;
            sink.AddHandler(KeyDownEvent, new KeyEventHandler((s, e) =>
            {
                if (!typing) return;
                int c = (int)e.Key; uint m = Modifiers();
                bool shortcut = (m & 6) != 0 && ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'));
                if (!shortcut && c != 8 && c != 9 && c != 13 && c != 27 && c != 46 && !(c >= 33 && c <= 40)) return;
                N.venetium_w10m_input_key(c, 1, m); N.venetium_w10m_input_key(c, 0, m);
                e.Handled = true;
            }), true);
            var pane = InputPane.GetForCurrentView();
            pane.Showing += (s, e) => { if (FocusManager.GetFocusedElement() == sink) { e.EnsuredFocusedElementInView = true; Cover(e.OccludedRect); } };
            pane.Hiding += (s, e) => { if (Engine.Running) Cover(new Rect()); };
        }

        void Cover(Rect hidden)
        {
            if (!Engine.Loaded) return;
            double covered = 0;
            if (hidden.Height > 0)
                covered = Math.Max(0, TransformToVisual(null).TransformPoint(new Point()).Y + ActualHeight - hidden.Y);
            N.venetium_w10m_set_keyboard_inset((int)(covered * scale + 0.5));
        }

        bool TextChanged(uint state)
        {
            uint kind = state & 0x7f; bool wanted = kind != 0 && (state & 0x80) != 0;
            if (wanted && state >> 8 != lastSerial) return true;
            return typing && (!wanted || kind != sinkKind);
        }

        void FollowText(uint state)
        {
            int kind = (int)(state & 0x7f); bool wanted = kind != 0 && (state & 0x80) != 0;
            var pane = InputPane.GetForCurrentView();
            if (wanted && state >> 8 != lastSerial)
            {
                lastSerial = state >> 8; typing = true; Kind(kind);
                sink.IsTabStop = true;
                sink.Focus(FocusState.Programmatic);
                pane.TryShow();
                if (pane.OccludedRect.Height > 0) Cover(pane.OccludedRect);
            }
            else if (!wanted) { typing = false; pane.TryHide(); }
            else Kind(kind);
        }

        void Kind(int kind)
        {
            if (kind == sinkKind) return;
            sinkKind = kind;
            var v = kind == 2 ? InputScopeNameValue.Password : kind == 3 ? InputScopeNameValue.Search : kind == 4 ? InputScopeNameValue.EmailSmtpAddress
                : kind == 5 ? InputScopeNameValue.Number : kind == 6 ? InputScopeNameValue.TelephoneNumber : kind == 7 ? InputScopeNameValue.Url : InputScopeNameValue.Default;
            var scope = new InputScope();
            scope.Names.Add(new InputScopeName { NameValue = v });
            sink.InputScope = scope;
        }

        public bool HideKeyboard()
        {
            var pane = InputPane.GetForCurrentView();
            if (pane.OccludedRect.Height <= 0) return false;
            typing = false; pane.TryHide();
            return true;
        }
    }
}
