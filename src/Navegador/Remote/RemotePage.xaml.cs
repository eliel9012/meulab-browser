using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Display;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Input;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media.Imaging;

namespace Navegador
{
    // A tab that lives on the server.
    class RemoteTab
    {
        public int Id;
        public string Url = "", Title = "";
        public bool Loading, CanBack, CanForward;
    }

    // The remote mode's screen: pictures of pages open on the user's own server, and the fingers and keys sent to it.
    sealed partial class RemotePage : Page
    {
        // Leaving the remote mode: the one who showed this page takes it away.
        public event Action Closed;

        RemoteClient client;
        readonly List<RemoteTab> tabs = new List<RemoteTab>();
        RemoteTab current;
        string wanted;               // address to open in the next new tab
        bool waitingNew, picking, closing, pairing;
        bool desktop = Prefs.Desktop;

        WriteableBitmap picture;
        byte[] pixels;
        int viewW, viewH;
        double zoom = 1, pinch = 1, scrollX, scrollY;
        bool pinching;
        Windows.Foundation.Point finger;
        StorageFile actionFile;      // the file the note opens when touched

        readonly DispatcherTimer scrollBeat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        readonly DispatcherTimer typeBeat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer sizeBeat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        readonly DispatcherTimer noteBeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        bool typedDirty, secret;
        string known = "";          // what the field had when it was opened: a change to it is the person's
        readonly SemaphoreSlim dialogs = new SemaphoreSlim(1, 1);   // 15063 throws on a second ContentDialog

        static string T(string pt, string en) { return Prefs.T(pt, en); }

        public RemotePage() : this(null) { }

        // url: a page to open on the server once connected, or null.
        public RemotePage(string url)
        {
            InitializeComponent();
            RequestedTheme = Prefs.Light ? ElementTheme.Light : ElementTheme.Dark;
            wanted = url;
            Texts();
            scrollBeat.Tick += (s, e) => FlushScroll();
            typeBeat.Tick += (s, e) => FlushTyped(false);
            sizeBeat.Tick += (s, e) => { sizeBeat.Stop(); SendSize(); };
            noteBeat.Tick += (s, e) => HideNote();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        void Texts()
        {
            Band.Text = T("Modo remoto: a página é aberta pelo seu próprio servidor", "Remote mode: the page is opened by your own server");
            SetupTitle.Text = T("parear com o servidor", "pair with your server");
            SetupHelp.Text = T("No computador do servidor, rode \"npm run pair\" na pasta browser-server. O código vale 5 minutos e uma única vez.",
                               "On the server's computer, run \"npm run pair\" in the browser-server folder. The code lasts 5 minutes and works once.");
            ServerBox.Header = T("Endereço do servidor", "Server address");
            ServerBox.PlaceholderText = "192.168.1.10:8640";
            CodeBox.Header = T("Código de pareamento", "Pairing code");
            CodeBox.PlaceholderText = "XXXXX-XXXXX";
            PairButton.Content = T("Parear e conectar", "Pair and connect");
            RetryButton.Content = T("Tentar de novo", "Try again");
            ForgetButton.Content = T("Esquecer este servidor", "Forget this server");
            AddressBox.PlaceholderText = T("Endereço no servidor", "Address on the server");
        }

        // ---- coming and going ----

        async void OnLoaded(object s, RoutedEventArgs e)
        {
            closing = false;
            Application.Current.Suspending += OnSuspending;
            Application.Current.Resuming += OnResuming;
            var pane = InputPane.GetForCurrentView();
            pane.Showing += Pane_Showing;
            pane.Hiding += Pane_Hiding;
            var saved = RemoteStore.Load();
            if (saved == null) { ShowSetup(""); return; }
            ShowStatus(T("Aguardando sua resposta", "Waiting for your answer"), false, true);
            if (!await Consent(saved.Address))
            {
                ShowStatus(T("Nada foi enviado ao servidor.", "Nothing was sent to the server."), true, true);
                return;
            }
            Connect(saved);
        }

        void OnUnloaded(object s, RoutedEventArgs e)
        {
            closing = true;
            Application.Current.Suspending -= OnSuspending;
            Application.Current.Resuming -= OnResuming;
            var pane = InputPane.GetForCurrentView();
            pane.Showing -= Pane_Showing;
            pane.Hiding -= Pane_Hiding;
            scrollBeat.Stop(); typeBeat.Stop(); sizeBeat.Stop(); noteBeat.Stop();
            Disconnect();
        }

        void OnSuspending(object s, SuspendingEventArgs e) { if (!picking) client?.Stop(); }

        async void OnResuming(object s, object e)
        {
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                if (client != null && client.State == RemoteState.Offline && !closing) client.Start();
            });
        }

        void Leave_Click(object s, RoutedEventArgs e) { Leave(); }

        void Leave()
        {
            closing = true;
            Disconnect();
            var h = Closed;
            if (h != null) h();
        }

        // The phone's Back key: true when it was used here. False: leave the remote mode.
        public bool GoBack()
        {
            if (InputBar.Visibility == Visibility.Visible) { HideInput(); return true; }
            if (current != null && current.CanBack && Online) { Send("back"); return true; }
            return false;
        }

        void Pane_Showing(InputPane pane, InputPaneVisibilityEventArgs e)
        {
            if (InputBar.Visibility != Visibility.Visible) return;
            double under = Toolbar.ActualHeight;
            InputBar.Margin = new Thickness(0, 0, 0, Math.Max(0, e.OccludedRect.Height - under));
            e.EnsuredFocusedElementInView = true;
        }

        void Pane_Hiding(InputPane pane, InputPaneVisibilityEventArgs e) { InputBar.Margin = new Thickness(0); }

        // ---- dialogs ----

        async Task<ContentDialogResult> Ask(ContentDialog d)
        {
            await dialogs.WaitAsync();
            try
            {
                if (closing) return ContentDialogResult.None;
                d.RequestedTheme = RequestedTheme;
                return await d.ShowAsync();
            }
            catch (Exception) { return ContentDialogResult.None; }
            finally { dialogs.Release(); }
        }

        static FrameworkElement Words(string text)
        {
            return new ScrollViewer { MaxHeight = 340, Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        }

        async Task<bool> Yes(string title, string text, string yes, string no)
        {
            var d = new ContentDialog { Title = title, Content = Words(text), PrimaryButtonText = yes, SecondaryButtonText = no };
            return await Ask(d) == ContentDialogResult.Primary;
        }

        // Nothing is sent to a server before an explicit yes for it.
        async Task<bool> Consent(ServerAddress a)
        {
            if (RemoteStore.Agreed(a)) return true;
            bool yes = await Yes(T("Enviar ao seu servidor?", "Send to your server?"),
                T("No modo remoto, o servidor " + a.Key + " abre as páginas por você. Vão para ele os endereços, o conteúdo das páginas, seus toques e TUDO o que você digitar, inclusive senhas, além dos arquivos que você escolher enviar. Cookies e logins ficam guardados nele. Quem controla o servidor pode ver tudo. Use só um servidor seu, em que você confia.",
                  "In remote mode the server " + a.Key + " opens pages for you. It receives addresses, page content, your taps and EVERYTHING you type, passwords included, and the files you choose to send. Cookies and sign-ins are kept on it. Whoever controls the server can see all of it. Only use a server of your own that you trust."),
                T("Sim, enviar", "Yes, send"), T("Não", "No"));
            if (yes) RemoteStore.Agree(a);
            return yes;
        }

        // ---- pairing ----

        void ShowSetup(string error)
        {
            Status.Visibility = Visibility.Collapsed;
            Setup.Visibility = Visibility.Visible;
            SetupError.Text = error;
            Enable(false);
        }

        async void Pair_Click(object s, RoutedEventArgs e)
        {
            if (pairing) return;
            var a = ServerAddress.Parse(ServerBox.Text);
            if (a == null) { SetupError.Text = T("Endereço inválido. Exemplo: 192.168.1.10:8640", "Invalid address. Example: 192.168.1.10:8640"); return; }
            string code = PairCode.Normalize(CodeBox.Text);
            if (code == null) { SetupError.Text = T("O código tem 10 letras e números.", "The code has 10 letters and digits."); return; }
            pairing = true; PairButton.IsEnabled = false;
            try
            {
                if (!await Consent(a)) { SetupError.Text = T("Nada foi enviado ao servidor.", "Nothing was sent to the server."); return; }
                SetupError.Text = T("Pareando…", "Pairing…");
                var server = await RemoteClient.Pair(a, code, "Lumia");
                CodeBox.Text = "";
                if (!closing) Connect(server);
            }
            catch (RemoteException x) { SetupError.Text = Explain(x.Why); Log.Write("remoto: pareamento, " + x.Why); }
            catch (Exception) { SetupError.Text = T("Não foi possível guardar o pareamento.", "The pairing could not be saved."); }
            finally { pairing = false; PairButton.IsEnabled = true; }
        }

        async void Forget_Click(object s, RoutedEventArgs e) { await Forget(); }

        async Task Forget()
        {
            if (!await Yes(T("Esquecer este servidor?", "Forget this server?"),
                T("A chave e o certificado guardados neste telefone serão apagados. Para revogar também no servidor, apague o aparelho no arquivo devices.json dele.",
                  "The key and certificate kept on this phone are deleted. To revoke it on the server too, remove the device from its devices.json file."),
                T("Esquecer", "Forget"), T("Cancelar", "Cancel"))) return;
            Disconnect();
            RemoteStore.Forget();
            ShowSetup("");
        }

        static string Explain(RemoteFail why)
        {
            switch (why)
            {
                case RemoteFail.Certificate: return T("O certificado do servidor não confere. Nada foi enviado com a sua chave. Se você trocou o servidor, esqueça este e pareie de novo.",
                                                      "The server's certificate does not match. Your key was not sent. If you changed the server, forget this one and pair again.");
                case RemoteFail.Unauthorized: return T("O servidor não aceita mais este telefone. Esqueça o servidor e pareie de novo.", "The server no longer accepts this phone. Forget the server and pair again.");
                case RemoteFail.PairRefused: return T("Código recusado ou vencido. Gere outro no servidor.", "Code refused or expired. Make a new one on the server.");
                case RemoteFail.Replaced: return T("Outra conexão assumiu a sessão.", "Another connection took over the session.");
                case RemoteFail.Server: return T("O servidor respondeu com erro.", "The server answered with an error.");
                default: return T("Não foi possível falar com o servidor.", "The server could not be reached.");
            }
        }

        // ---- the connection ----

        bool Online { get { return client != null && client.State == RemoteState.Online; } }

        void Connect(PairedServer server)
        {
            Disconnect();
            client = new RemoteClient(server);
            var mine = client;
            client.StateChanged += (s, why) => { if (mine == client) OnState(s, why); };
            client.Message += m => { if (mine == client) OnMessage(m); };
            client.Frame = data => mine == client ? Draw(data) : Task.CompletedTask;
            Band.Text = T("Modo remoto: a página é aberta pelo seu servidor ", "Remote mode: the page is opened by your server ") + server.Address.Key;
            Setup.Visibility = Visibility.Collapsed;
            client.Start();
        }

        void Disconnect()
        {
            var c = client;
            client = null;
            c?.Stop();
            tabs.Clear(); current = null; waitingNew = false;
            picture = null; pixels = null; Shot.Source = null;
            HideInput(); ShowPage();
            Band.Text = T("Modo remoto: a página é aberta pelo seu próprio servidor", "Remote mode: the page is opened by your own server");
        }

        void ShowStatus(string text, bool retry, bool forget)
        {
            Setup.Visibility = Visibility.Collapsed;
            Status.Visibility = Visibility.Visible;
            StatusText.Text = text;
            Ring.IsActive = !retry;
            Ring.Visibility = retry ? Visibility.Collapsed : Visibility.Visible;
            RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
            ForgetButton.Visibility = forget ? Visibility.Visible : Visibility.Collapsed;
            Enable(false);
        }

        void OnState(RemoteState state, RemoteFail why)
        {
            if (state == RemoteState.Online) { ShowStatus(T("Abrindo o navegador no servidor…", "Opening the browser on the server…"), false, true); return; }
            HideInput();
            waitingNew = false;
            if (state == RemoteState.Connecting) ShowStatus(T("Conectando…", "Connecting…"), false, true);
            else if (why != RemoteFail.None) ShowStatus(Explain(why), true, true);
        }

        async void Retry_Click(object s, RoutedEventArgs e)
        {
            if (client != null) { client.Start(); return; }
            var saved = RemoteStore.Load();
            if (saved == null) { ShowSetup(""); return; }
            if (await Consent(saved.Address)) Connect(saved);
        }

        void Enable(bool on)
        {
            AddressBox.IsEnabled = ReloadButton.IsEnabled = TabsButton.IsEnabled = on;
            BackButton.IsEnabled = on && current != null && current.CanBack;
            ForwardButton.IsEnabled = on && current != null && current.CanForward;
            if (!on) Progress.Visibility = Visibility.Collapsed;
        }

        void Send(string type, params object[] pairs)
        {
            if (!Online) return;
            var all = new List<object>(pairs);
            if (current != null) { all.Add("tab"); all.Add(current.Id); }
            client.Send(Json.Message(type, all.ToArray()));
        }

        void SendSize()
        {
            if (!Online || Area.ActualWidth < 1 || Area.ActualHeight < 1) return;
            viewW = Math.Max(200, Math.Min(1400, (int)Math.Round(Area.ActualWidth)));
            viewH = Math.Max(200, Math.Min(1400, (int)Math.Round(Area.ActualHeight)));
            double scale = Math.Max(1, Math.Min(3, DisplayInformation.GetForCurrentView().RawPixelsPerViewPixel));
            client.Send(Json.Message("size", "w", viewW, "h", viewH, "scale", scale, "desktop", desktop, "ads", true));
        }

        void Area_SizeChanged(object s, SizeChangedEventArgs e) { sizeBeat.Stop(); sizeBeat.Start(); }

        // ---- tabs ----

        RemoteTab Find(int id) { return tabs.Find(t => t.Id == id); }

        RemoteTab Add(int id)
        {
            var t = Find(id);
            if (t == null) { t = new RemoteTab { Id = id }; tabs.Add(t); }
            return t;
        }

        void NewTab()
        {
            if (!Online || waitingNew) return;
            waitingNew = true;
            client.Send(Json.Message("new"));
        }

        void Select(RemoteTab t)
        {
            current = t;
            zoom = 1;
            HideInput();
            Send("show");
            Refresh();
        }

        void CloseTab()
        {
            if (current != null) Send("close");
        }

        void Refresh()
        {
            TabCount.Text = tabs.Count.ToString();
            if (current != null && AddressBox.FocusState == FocusState.Unfocused) AddressBox.Text = current.Url == "about:blank" ? "" : current.Url;
            if (current == null) AddressBox.Text = "";
            Enable(Online && current != null);
            TabsButton.IsEnabled = Online;
            bool busy = Online && current != null && current.Loading;
            ReloadButton.Content = busy ? "\uE711" : "\uE72C";
            Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Progress.IsIndeterminate = busy;
        }

        // ---- what the server says ----

        void OnMessage(Dictionary<string, object> m)
        {
            string t = Json.Str(m, "t");
            int id = Json.Int(m, "tab");
            switch (t)
            {
                case "hello":
                {
                    int was = current == null ? 0 : current.Id;
                    var ids = Json.List(m, "tabs").OfType<double>().Select(x => (int)x).ToList();
                    tabs.RemoveAll(x => !ids.Contains(x.Id));
                    foreach (int i in ids) Add(i);
                    current = Find(was) ?? (tabs.Count > 0 ? tabs[tabs.Count - 1] : null);
                    SendSize();
                    if (current == null || wanted != null) { waitingNew = false; NewTab(); }
                    else { Status.Visibility = Visibility.Collapsed; Select(current); }
                    break;
                }
                case "tab":
                {
                    bool known = Find(id) != null;
                    var tab = Add(id);
                    // A window the page opened; our own new tab is announced by "opened".
                    if (!known && !waitingNew) Select(tab); else Refresh();
                    break;
                }
                case "opened":
                    waitingNew = false;
                    Status.Visibility = Visibility.Collapsed;
                    Select(Add(id));
                    if (wanted != null) { Go(wanted); wanted = null; }
                    else if (current.Url.Length == 0 || current.Url == "about:blank") AddressBox.Text = "";
                    break;
                case "closed":
                {
                    tabs.RemoveAll(x => x.Id == id);
                    if (current != null && current.Id == id)
                    {
                        current = null;
                        if (tabs.Count > 0) Select(tabs[tabs.Count - 1]);
                        else { picture = null; pixels = null; Shot.Source = null; NewTab(); }
                    }
                    Refresh();
                    break;
                }
                case "state":
                {
                    var tab = Find(id);
                    if (tab == null) break;
                    string url = Json.Str(m, "url");
                    if (tab == current && url != tab.Url) zoom = 1;
                    tab.Url = url; tab.Title = Json.Str(m, "title");
                    tab.Loading = Json.Bool(m, "loading"); tab.CanBack = Json.Bool(m, "back"); tab.CanForward = Json.Bool(m, "forward");
                    if (tab == current) Refresh();
                    break;
                }
                case "focus": if (current != null && id == current.Id) ShowInput(Json.Str(m, "kind"), Json.Str(m, "value"), Json.Str(m, "label")); break;
                case "blur": if (current != null && id == current.Id) HideInput(); break;
                case "select": if (current != null && id == current.Id) Choose(id, Json.Bool(m, "multiple"), Json.List(m, "options")); break;
                case "dialog": PageDialog(id, Json.Str(m, "kind"), Json.Str(m, "text"), Json.Str(m, "value")); break;
                case "file": PickFiles(id, Json.Bool(m, "multiple")); break;
                case "hold": if (current != null && id == current.Id) HoldMenu(Json.Str(m, "href"), Json.Str(m, "src"), Json.Str(m, "text")); break;
                case "found": if (!Json.Bool(m, "ok")) Tell(T("Nada encontrado", "Nothing found")); break;
                case "check": Tell(T("O site pede uma verificação humana. Se quiser continuar, toque você mesmo na caixa.", "The site asks for a human check. To continue, tap the box yourself.")); break;
                case "error":
                {
                    string what = Json.Str(m, "text");
                    Tell(T("A página falhou no servidor (", "The page failed on the server (") + what + T("). Toque em recarregar para tentar de novo.", "). Tap reload to try again."));
                    break;
                }
                case "download": Download(m); break;
                case "cleared": Tell(T("Dados apagados no servidor", "Data cleared on the server")); break;
            }
        }

        // ---- pictures ----

        async Task Draw(byte[] data)
        {
            var f = RemoteFrame.Parse(data);
            if (f == null) return;
            var mine = client;
            try
            {
                if (picture == null || picture.PixelWidth != f.W || picture.PixelHeight != f.H)
                {
                    picture = new WriteableBitmap(f.W, f.H);
                    pixels = new byte[f.W * f.H * 4];
                    for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                    Shot.Source = picture;
                }
                var bitmap = picture;
                var buffer = pixels;
                RemoteFrame.Shift(buffer, f.W, f.H, f.Dy);
                foreach (var r in f.Rects)
                {
                    using (var stream = new MemoryStream(data, r.Offset, r.Length).AsRandomAccessStream())
                    {
                        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream);
                        var got = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
                            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                        var piece = got.DetachPixelData();
                        if (piece.Length >= r.W * r.H * 4) RemoteFrame.Blit(buffer, f.W, piece, r);
                    }
                }
                if (bitmap == picture)
                {
                    buffer.CopyTo(0, bitmap.PixelBuffer, 0, buffer.Length);
                    bitmap.Invalidate();
                }
            }
            catch (Exception x) { Log.Write("remoto: quadro, " + x.GetType().Name); }
            // Answered even when drawing failed, or the server stops sending.
            if (mine != null && mine == client) Send("ack", "seq", f.Seq);
        }

        // ---- fingers ----

        ViewMap Map()
        {
            return new ViewMap
            {
                AreaW = Area.ActualWidth, AreaH = Area.ActualHeight,
                FrameW = picture == null ? 0 : picture.PixelWidth, FrameH = picture == null ? 0 : picture.PixelHeight,
                ViewW = viewW, ViewH = viewH
            };
        }

        void Touch_Tapped(object s, TappedRoutedEventArgs e)
        {
            var p = e.GetPosition(Touch);
            double x, y;
            // Takes the focus from the address bar, so the keyboard goes down.
            if (AddressBox.FocusState != FocusState.Unfocused) MenuButton.Focus(FocusState.Programmatic);
            if (Map().Point(p.X, p.Y, out x, out y)) Send("tap", "x", x, "y", y);
        }

        void Touch_Holding(object s, HoldingRoutedEventArgs e) { if (e.HoldingState == HoldingState.Started) Hold(e.GetPosition(Touch)); }

        void Touch_RightTapped(object s, RightTappedRoutedEventArgs e)
        {
            if (e.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse) Hold(e.GetPosition(Touch));
        }

        void Hold(Windows.Foundation.Point p)
        {
            double x, y;
            finger = p;
            if (Map().Point(p.X, p.Y, out x, out y)) Send("hold", "x", x, "y", y);
        }

        void Touch_Started(object s, ManipulationStartedRoutedEventArgs e)
        {
            pinch = 1; pinching = false; scrollX = scrollY = 0;
            finger = e.Position;
            scrollBeat.Start();
        }

        void Touch_Delta(object s, ManipulationDeltaRoutedEventArgs e)
        {
            pinch = e.Cumulative.Scale;
            if (Math.Abs(pinch - 1) > 0.08) pinching = true;
            if (pinching) return;
            var map = Map();
            // The page follows the finger, so the wheel turns the other way.
            scrollX -= map.DeltaX(e.Delta.Translation.X);
            scrollY -= map.DeltaY(e.Delta.Translation.Y);
        }

        void Touch_Completed(object s, ManipulationCompletedRoutedEventArgs e)
        {
            FlushScroll();
            scrollBeat.Stop();
            if (pinching) SetZoom(zoom * pinch);
        }

        void FlushScroll()
        {
            if (Math.Abs(scrollX) < 1 && Math.Abs(scrollY) < 1) return;
            double x, y;
            if (!Map().Point(finger.X, finger.Y, out x, out y)) { x = viewW / 2.0; y = viewH / 2.0; }
            Send("wheel", "x", x, "y", y, "dx", Math.Round(scrollX, 1), "dy", Math.Round(scrollY, 1));
            scrollX = scrollY = 0;
        }

        void SetZoom(double value)
        {
            zoom = Math.Max(1, Math.Min(4, Math.Round(value, 2)));
            Send("zoom", "value", zoom);
        }

        // ---- the keyboard ----

        void ShowInput(string kind, string value, string label)
        {
            typeBeat.Stop(); typedDirty = false;
            secret = kind == "password";
            bool lines = kind == "area" || kind == "rich";
            Typed.Visibility = secret ? Visibility.Collapsed : Visibility.Visible;
            Secret.Visibility = secret ? Visibility.Visible : Visibility.Collapsed;
            known = secret ? "" : value.Replace("\r\n", "\n").Replace('\r', '\n');
            Secret.Password = "";
            Typed.AcceptsReturn = lines;
            Typed.IsSpellCheckEnabled = Typed.IsTextPredictionEnabled = lines || kind == "text" || kind == "search";
            var scope = new InputScope();
            scope.Names.Add(new InputScopeName(kind == "email" ? InputScopeNameValue.EmailSmtpAddress : kind == "url" ? InputScopeNameValue.Url :
                kind == "number" ? InputScopeNameValue.Number : kind == "tel" ? InputScopeNameValue.TelephoneNumber :
                kind == "search" ? InputScopeNameValue.Search : InputScopeNameValue.Default));
            Typed.InputScope = scope;
            Typed.PlaceholderText = label; Secret.PlaceholderText = label;
            Typed.Text = secret ? "" : value;
            Typed.SelectionStart = Typed.Text.Length;
            InputBar.Visibility = Visibility.Visible;
            if (secret) Secret.Focus(FocusState.Programmatic); else Typed.Focus(FocusState.Programmatic);
        }

        void HideInput()
        {
            if (InputBar.Visibility != Visibility.Visible) return;
            typeBeat.Stop(); typedDirty = false;
            InputBar.Visibility = Visibility.Collapsed;
            InputBar.Margin = new Thickness(0);
            known = "";
            Typed.Text = ""; Secret.Password = "";
        }

        string Value() { return secret ? Secret.Password : Typed.Text.Replace("\r\n", "\n").Replace('\r', '\n'); }

        // The change events arrive later than the assignment that caused them, so they are judged by the content.
        void Changed()
        {
            if (InputBar.Visibility != Visibility.Visible || !typedDirty && Value() == known) return;
            typedDirty = true;
            typeBeat.Stop(); typeBeat.Start();
        }

        void Typed_TextChanged(object s, TextChangedEventArgs e) { if (!secret) Changed(); }

        void Secret_PasswordChanged(object s, RoutedEventArgs e) { if (secret) Changed(); }

        void FlushTyped(bool enter)
        {
            typeBeat.Stop();
            if (InputBar.Visibility != Visibility.Visible) return;
            if (enter)
            {
                // The protocol's Enter writes the field first. An untouched password arrives empty here and a long
                // text arrives cut, so writing either back would damage the page's field.
                if (!typedDirty && (secret || known.Length >= 4000)) { Tell(T("Digite no campo, ou toque no botão da própria página.", "Type in the field, or tap the page's own button.")); return; }
                Send("text", "value", Value(), "enter", true);
            }
            else if (typedDirty) Send("text", "value", Value());
            else return;
            known = Value();
            typedDirty = false;
        }

        void Typed_KeyDown(object s, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || Typed.AcceptsReturn && !secret) return;
            e.Handled = true;
            FlushTyped(true);
        }

        void Enter_Click(object s, RoutedEventArgs e) { FlushTyped(true); }

        void InputDone_Click(object s, RoutedEventArgs e)
        {
            if (typedDirty) FlushTyped(false);
            HideInput();
        }

        // ---- the bar ----

        void Go(string url)
        {
            if (current != null) Send("go", "url", url);
            else { wanted = url; NewTab(); }
        }

        void Address_GotFocus(object s, RoutedEventArgs e) { HideInput(); AddressBox.SelectAll(); }

        void Address_KeyDown(object s, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            string url = Address.Resolve(AddressBox.Text, Prefs.Search);
            if (url == null) return;
            MenuButton.Focus(FocusState.Programmatic);
            Go(url);
        }

        void Back_Click(object s, RoutedEventArgs e) { Send("back"); }
        void Forward_Click(object s, RoutedEventArgs e) { Send("forward"); }
        void Reload_Click(object s, RoutedEventArgs e) { Send(current != null && current.Loading ? "stop" : "reload"); }

        static MenuFlyoutItem Item(MenuFlyout m, string text, Action a)
        {
            var i = new MenuFlyoutItem { Text = text };
            i.Click += (s, e) => a();
            m.Items.Add(i);
            return i;
        }

        void Tabs_Click(object s, RoutedEventArgs e)
        {
            var m = new MenuFlyout();
            int n = 0;
            foreach (var t in tabs)
            {
                var tab = t;
                n++;
                string name = tab.Title.Length > 0 ? tab.Title : tab.Url.Length > 0 && tab.Url != "about:blank" ? Address.Short(tab.Url) : T("aba ", "tab ") + n;
                if (name.Length > 40) name = name.Substring(0, 40) + "…";
                Item(m, (tab == current ? "• " : "") + name, () => { if (tabs.Contains(tab)) Select(tab); });
            }
            m.Items.Add(new MenuFlyoutSeparator());
            Item(m, T("Nova aba", "New tab"), NewTab);
            if (current != null) Item(m, T("Fechar esta aba", "Close this tab"), CloseTab);
            m.ShowAt(TabsButton);
        }

        void Menu_Click(object s, RoutedEventArgs e)
        {
            var m = new MenuFlyout();
            if (Online && current != null)
            {
                Item(m, T("Buscar na página", "Find in page"), FindInPage);
                Item(m, T("Ampliar", "Zoom in"), () => SetZoom(zoom + 0.5));
                Item(m, T("Reduzir", "Zoom out"), () => SetZoom(zoom - 0.5));
                var d = new ToggleMenuFlyoutItem { Text = T("Versão para computador", "Desktop site"), IsChecked = desktop };
                d.Click += (a, b) => { desktop = !desktop; SendSize(); Send("reload"); };
                m.Items.Add(d);
                Item(m, T("Copiar endereço", "Copy address"), () => Copy(current == null ? "" : current.Url));
                Item(m, T("Apagar cookies e cache no servidor", "Clear cookies and cache on the server"), ClearServer);
                m.Items.Add(new MenuFlyoutSeparator());
            }
            if (client != null || RemoteStore.Load() != null) Item(m, T("Esquecer este servidor", "Forget this server"), async () => await Forget());
            Item(m, T("Sair do modo remoto", "Leave remote mode"), Leave);
            m.ShowAt(MenuButton);
        }

        async void ClearServer()
        {
            if (await Yes(T("Apagar no servidor?", "Clear on the server?"), T("Os cookies (você sairá das contas) e o cache do servidor serão apagados.", "The server's cookies (you will be signed out) and cache are deleted."),
                    T("Apagar", "Clear"), T("Cancelar", "Cancel")) && Online)
                client.Send(Json.Message("clear", "cookies", true, "cache", true));
        }

        async void FindInPage()
        {
            var box = new TextBox { PlaceholderText = T("Buscar na página", "Find in page") };
            var d = new ContentDialog { Title = T("buscar", "find"), Content = box, PrimaryButtonText = T("Próximo", "Next"), SecondaryButtonText = T("Anterior", "Previous") };
            var r = await Ask(d);
            if (r != ContentDialogResult.None && box.Text.Length > 0) Send("find", "q", box.Text, "back", r == ContentDialogResult.Secondary);
        }

        void Copy(string text)
        {
            var data = new DataPackage();
            data.SetText(text);
            Clipboard.SetContent(data);
            Tell(T("Copiado", "Copied"));
        }

        static bool IsWeb(string url) { return url.StartsWith("http://") || url.StartsWith("https://"); }

        void OpenInNewTab(string url)
        {
            wanted = url;
            NewTab();
        }

        void HoldMenu(string href, string src, string text)
        {
            var m = new MenuFlyout();
            if (IsWeb(href))
            {
                Item(m, T("Abrir em nova aba", "Open in new tab"), () => OpenInNewTab(href));
                Item(m, T("Copiar link", "Copy link"), () => Copy(href));
            }
            if (IsWeb(src))
            {
                Item(m, T("Abrir imagem em nova aba", "Open image in new tab"), () => OpenInNewTab(src));
                Item(m, T("Copiar endereço da imagem", "Copy image address"), () => Copy(src));
            }
            if (text.Length > 0) Item(m, T("Copiar texto", "Copy text"), () => Copy(text));
            if (m.Items.Count > 0) m.ShowAt(Touch, finger);
        }

        // ---- the note ----

        void Tell(string text, StorageFile open = null)
        {
            actionFile = open;
            NoteText.Text = text;
            Note.Visibility = Visibility.Visible;
            noteBeat.Stop(); noteBeat.Start();
        }

        void HideNote()
        {
            noteBeat.Stop();
            Note.Visibility = Visibility.Collapsed;
            actionFile = null;
        }

        async void Note_Tapped(object s, TappedRoutedEventArgs e)
        {
            var f = actionFile;
            HideNote();
            if (f == null) return;
            try { await Launcher.LaunchFileAsync(f); }
            catch (Exception) { Tell(T("Não foi possível abrir o arquivo.", "The file could not be opened.")); }
        }

        void ShowPage() { Status.Visibility = Visibility.Collapsed; Setup.Visibility = Visibility.Collapsed; Enable(false); }

        // ---- what the page asks ----

        void Reply(int tab, string type, params object[] pairs)
        {
            if (!Online) return;
            var all = new List<object>(pairs) { "tab", tab };
            client.Send(Json.Message(type, all.ToArray()));
        }

        async void PageDialog(int tab, string kind, string text, string value)
        {
            var panel = new StackPanel();
            panel.Children.Add(Words(kind == "beforeunload" ? T("Sair desta página? Alterações podem ser perdidas.", "Leave this page? Changes may be lost.") : text));
            TextBox box = null;
            if (kind == "prompt") { box = new TextBox { Text = value, Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(box); }
            var d = new ContentDialog { Title = T("A página diz", "The page says"), Content = panel, PrimaryButtonText = kind == "beforeunload" ? T("Sair", "Leave") : "OK" };
            if (kind != "alert") d.SecondaryButtonText = T("Cancelar", "Cancel");
            var r = await Ask(d);
            Reply(tab, "dialog", "ok", r == ContentDialogResult.Primary || kind == "alert", "value", box == null ? "" : box.Text);
        }

        async void Choose(int tab, bool multiple, List<object> options)
        {
            var panel = new StackPanel();
            var boxes = new List<CheckBox>();
            var d = new ContentDialog { Title = T("escolher", "choose"), PrimaryButtonText = "OK", SecondaryButtonText = T("Cancelar", "Cancel") };
            bool setting = false;
            foreach (var o in options)
            {
                var x = o as Dictionary<string, object>;
                if (x == null) continue;
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = Json.Str(x, "text"), TextWrapping = TextWrapping.Wrap },
                    IsChecked = Json.Bool(x, "on"), IsEnabled = !Json.Bool(x, "off")
                };
                // A list of one choice: ticking one clears the others.
                box.Checked += (a, b) =>
                {
                    if (multiple || setting) return;
                    setting = true;
                    foreach (var other in boxes) if (other != box) other.IsChecked = false;
                    setting = false;
                };
                boxes.Add(box);
                panel.Children.Add(box);
            }
            d.Content = new ScrollViewer { Content = panel, MaxHeight = 400 };
            if (await Ask(d) != ContentDialogResult.Primary) return;
            var on = new List<object>();
            for (int i = 0; i < boxes.Count; i++) if (boxes[i].IsChecked == true) on.Add(i);
            Reply(tab, "choose", "on", on);
        }

        // ---- files ----

        readonly Dictionary<string, string> sources = new Dictionary<string, string>();

        async void Download(Dictionary<string, object> m)
        {
            string id = Json.Str(m, "id"), state = Json.Str(m, "state"), name = Json.Str(m, "name");
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (name.Length == 0) name = "arquivo";
            if (state == "start") { sources[id] = Json.Str(m, "from"); Tell(T("O servidor está baixando ", "The server is downloading ") + name); return; }
            if (state == "failed") { Tell(T("O download falhou: ", "The download failed: ") + name); return; }
            if (state != "ready" || id.Length == 0 || client == null) return;
            var mine = client;
            string from;
            sources.TryGetValue(id, out from);
            sources.Remove(id);
            object size;
            double bytes = m.TryGetValue("size", out size) && size is double ? (double)size : 0;
            bool keep = await Yes(T("Salvar o arquivo?", "Save the file?"),
                name + "\n" + (bytes / 1048576.0).ToString("0.0") + " MB" + (string.IsNullOrEmpty(from) ? "" : "\n" + T("de ", "from ") + from),
                T("Salvar", "Save"), T("Não", "No"));
            if (closing) return;
            if (!keep)
            {
                try { await mine.DeleteFile(id); }
                catch (Exception) { }     // the server drops it with the session
                return;
            }
            StorageFile file = null;
            try
            {
                if (Prefs.Folder.Length > 0)
                {
                    try
                    {
                        var dir = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(Prefs.Folder);
                        file = await dir.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
                    }
                    catch (Exception) { file = null; }     // the folder is gone
                }
                if (file == null) file = await DownloadsFolder.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
                Tell(T("Salvando ", "Saving ") + name);
                using (var to = await file.OpenStreamForWriteAsync())
                    await mine.Download(id, to);
            }
            catch (Exception x)
            {
                Log.Write("remoto: download, " + x.GetType().Name);
                if (file != null)
                {
                    try { await file.DeleteAsync(); }
                    catch (Exception) { }
                }
                Tell(T("Não foi possível salvar o arquivo.", "The file could not be saved."));
                return;
            }
            Tell(T("Salvo. Toque para abrir: ", "Saved. Tap to open: ") + file.Name, file);
            try { await mine.DeleteFile(id); }
            catch (Exception) { }
        }

        async void PickFiles(int tab, bool multiple)
        {
            if (picking) return;
            var ids = new List<object>();
            var mine = client;
            picking = true;
            try
            {
                var p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                p.FileTypeFilter.Add("*");
                var files = new List<StorageFile>();
                if (multiple) files.AddRange(await p.PickMultipleFilesAsync());
                else
                {
                    var one = await p.PickSingleFileAsync();
                    if (one != null) files.Add(one);
                }
                foreach (var f in files)
                {
                    if (mine == null || mine != client) return;
                    Tell(T("Enviando ", "Sending ") + f.Name);
                    using (var from = await f.OpenStreamForReadAsync())
                    {
                        if (from.Length > 100 << 20) { Tell(T("Arquivo maior que 100 MB: ", "File over 100 MB: ") + f.Name); continue; }
                        ids.Add(await mine.Upload(f.Name, from));
                    }
                }
                if (ids.Count > 0) Tell(T("Arquivo enviado", "File sent"));
            }
            catch (Exception x)
            {
                Log.Write("remoto: envio, " + x.GetType().Name);
                Tell(T("Não foi possível enviar o arquivo.", "The file could not be sent."));
            }
            finally { picking = false; }
            // The connection may have been remade while the picker was open.
            for (int i = 0; i < 100 && mine != null && mine == client && !Online; i++) await Task.Delay(200);
            if (mine == client) Reply(tab, "files", "ids", ids);
        }
    }
}
