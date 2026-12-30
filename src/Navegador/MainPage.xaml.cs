using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using N = Navegador.Native;

namespace Navegador
{
    // A tab as the interface sees it. Id 0: the engine has no page for it yet (the start page, or a tab of the last
    // session that has not been looked at).
    class Tab
    {
        public int Id, Opener;
        public string Url = "", Title = "";
        public float Progress = 1;
        public long Hidden = -10000;                                     // when ads were last hidden, in ms since the start
        public bool Loading, CanBack, CanForward, Home = true, Leaving;   // Leaving: Back was pressed
        public bool Busy, Titled;                                        // Busy: the engine itself said it is loading
        public long Asked;                                               // when it said so
    }

    sealed partial class MainPage : Page
    {
        readonly EngineView view = new EngineView();
        readonly List<Tab> tabs = new List<Tab>();
        readonly Stack<string> closed = new Stack<string>();
        readonly EntryList history = new EntryList(1000), favorites = new EntryList(200), downloads = new EntryList(200);
        Tab current;
        int blankId;              // the empty page the engine starts with, taken by the first tab that needs one
        string starting;          // address the engine was started with
        bool ready, editing, fullscreen;
        DispatcherTimer beat;
        static string T(string pt, string en) { return Prefs.T(pt, en); }

        public MainPage(string url)
        {
            InitializeComponent();
            PageHost.Children.Add(view);
            RequestedTheme = Prefs.Light ? ElementTheme.Light : ElementTheme.Dark;
            Texts();
            current = new Tab(); tabs.Add(current);
            WireEngine();
            SystemNavigationManager.GetForCurrentView().BackRequested += (s, e) => { if (GoBack()) e.Handled = true; };
            Loaded += async (s, e) => await Begin(url);
        }

        void Texts()
        {
            HomeSearch.Content = Prefs.Private ? T("Sessão privada: pesquisar ou digitar", "Private session: search or enter") : T("Pesquisar ou digitar endereço", "Search or enter address");
            AddressBox.PlaceholderText = T("Pesquisar", "Search");
            FavTitle.Text = T("favoritos", "favourites"); TopTitle.Text = T("mais visitados", "most visited"); RecentTitle.Text = T("recentes", "recent");
            FindText.PlaceholderText = T("Buscar na página", "Find in page");
        }

        async Task Begin(string url)
        {
            Log.Write("app: tela pronta");
            await CleanPrivate();
            if (Prefs.Wipe) await WipeSites();
            await LoadLists();
            bool restored = Prefs.Continue && !Prefs.Private && await RestoreTabs();
            if (url != null) { if (restored) { current = new Tab(); tabs.Add(current); } Go(url); }
            Refresh(); FillHome();
            // The interface is on screen first; loading the engine takes the processor for a while.
            await Task.Delay(60);
            if (!Engine.Load(Dispatcher)) { Tell(T("O motor não pôde ser carregado: ", "The engine could not be loaded: ") + Engine.Failure); return; }
            var info = DisplayInformation.GetForCurrentView();
            view.Prepare(info.RawPixelsPerViewPixel);
            ReportScreen(info);
            info.OrientationChanged += (s, e) => ReportScreen(info);
            N.venetium_w10m_set_desktop_mode(Prefs.Desktop ? 1 : 0);
            starting = current.Home ? null : current.Url;
            view.FirstFrame += () => { FirstFrameMs = Since.ElapsedMilliseconds; Log.Write("app: primeiro quadro em " + FirstFrameMs + " ms"); };
            view.FirstFrame += () => Log.Write("app: primeiro quadro, memória " + Engine.LastMemory + " MB");
            bool started;
            try { started = Engine.Start(Math.Max(1, view.RoomWidth), Math.Max(1, view.RoomHeight), info.RawPixelsPerViewPixel, starting, ""); }
            catch (Exception e) { started = false; Engine.Fail(e); }
            if (!started)
            { foreach (var t in tabs) t.Loading = false; Refresh(); Tell(T("O motor não pôde ser iniciado: ", "The engine could not be started: ") + Engine.Failure); return; }
            view.Begin();
            int ticks = 0;
            beat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            beat.Tick += (s, e) =>
            {
                Engine.ReportMemory();
                if (ticks++ % 15 == 1) Log.Write("app: memória " + Engine.LastMemory + " de " + Engine.LastLimit + " MB, endereços livres " + Engine.LastFree + " MB, " + view.Fps.ToString("0") + " quadros/s, " + tabs.Count + " abas");
            };
            beat.Start();
            MemoryManager.AppMemoryUsageIncreased += (s, e) =>
            {
                var l = MemoryManager.AppMemoryUsageLevel;
                if (Engine.Running && l >= AppMemoryUsageLevel.High) N.venetium_w10m_memory_pressure(l == AppMemoryUsageLevel.High ? 1 : 2);
            };
            Clipboard.ContentChanged += (s, e) => SendClipboard();
            Window.Current.Activated += (s, e) => { if (e.WindowActivationState != CoreWindowActivationState.Deactivated) SendClipboard(); };
        }

        static void ReportScreen(DisplayInformation info)
        {
            int w = (int)info.ScreenWidthInRawPixels, h = (int)info.ScreenHeightInRawPixels;
            bool wide = info.CurrentOrientation == DisplayOrientations.Landscape || info.CurrentOrientation == DisplayOrientations.LandscapeFlipped;
            if (wide != w > h) { int x = w; w = h; h = x; }
            N.venetium_w10m_set_screen(w, h);
            N.venetium_w10m_set_dpi((int)info.RawDpiX);
        }

        async void SendClipboard()
        {
            try
            {
                var c = Clipboard.GetContent();
                if (Engine.Running && c.Contains(StandardDataFormats.Text)) N.venetium_w10m_clipboard_phone_text(Engine.Utf8(await c.GetTextAsync()));
            }
            catch (Exception) { }   // an app may read the clipboard only while in front
        }

        // ---- what the engine says ----

        void WireEngine()
        {
            Engine.TabOpened += (id, opener, selected) =>
            {
                if (tabs.Exists(t => t.Id == id)) return;
                if (!ready)
                {
                    // The page the engine was started with.
                    ready = true;
                    Log.Write("app: motor pronto");
                    Tab first = starting == null ? null : tabs.Find(t => t.Id == 0 && !t.Home && t.Url == starting);
                    if (first != null) first.Id = id; else blankId = id;
                    if (current != first && !current.Home && current.Id == 0) Open(current);
                    return;
                }
                var tab = new Tab { Id = id, Opener = opener, Home = false };
                int at = tabs.FindIndex(t => t.Id == opener);
                tabs.Insert(at < 0 ? tabs.Count : at + 1, tab);
                if (selected) { current = tab; CloseSheet(); }
                Refresh();
            };
            Engine.TabChanged += s =>
            {
                Tab t = tabs.Find(x => x.Id == s.Id);
                if (t == null) return;
                // Before a page starts, the engine reports the address asked for as not loading: that is not an arrival.
                bool arrived = !s.Loading && (t.Busy || (t.Loading && s.Title.Length > 0));
                if (s.Loading && !t.Busy) { t.Busy = true; t.Titled = false; t.Asked = Log.Now; }
                long took = Log.Now - t.Asked;
                bool blank = s.Url.Length == 0 || s.Url == "about:blank";
                t.Loading = s.Loading; t.CanBack = s.Back; t.CanForward = s.Forward; t.Progress = s.Progress;
                if (!blank) { t.Url = s.Url; t.Title = s.Title; if (!s.Loading) t.Leaving = false; }
                else if (t.Leaving && !s.Loading) { t.Leaving = false; t.Home = true; }   // back at the empty page a tab begins with
                if (arrived && !blank)
                {
                    history.Visit(t.Url, t.Title, Unix());
                    Log.Write("app: página carregada" + (t.Busy ? " em " + took + " ms" : "") + ", memória " + Engine.LastMemory + " MB");
                    // Once for each arrival: running the script must not count as another one.
                    if (Prefs.HideAds && Since.ElapsedMilliseconds - t.Hidden > 3000) { t.Hidden = Since.ElapsedMilliseconds; Run(t, PageTools.HideAds()); }
                    var _ = SaveLists();
                }
                if (t.Busy && !t.Titled && !blank && s.Title.Length > 0) { t.Titled = true; Log.Write("app: título da página em " + took + " ms"); }
                if (!s.Loading) t.Busy = false;
                if (t == current) Refresh();
            };
            Engine.TabClosed += id => { Tab t = tabs.Find(x => x.Id == id); if (t != null) Remove(t); };
            Engine.TabSelected += id =>
            {
                Tab t = tabs.Find(x => x.Id == id);
                if (t != null && t != current && !current.Home) { current = t; Refresh(); }
            };
            Engine.Fullscreen += on =>
            {
                fullscreen = on;
                Toolbar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                var v = ApplicationView.GetForCurrentView();
                if (on) v.TryEnterFullScreenMode(); else v.ExitFullScreenMode();
            };
            Engine.LaunchUri += async s => { Uri u; if (Uri.TryCreate(s, UriKind.Absolute, out u)) await Launcher.LaunchUriAsync(u); };
            Engine.ClipboardSet += s => { var d = new DataPackage(); d.SetText(s); Clipboard.SetContent(d); };
            Engine.Stopped += code => Tell(T("O motor parou. Feche e abra o navegador.", "The engine stopped. Close and reopen the browser."));
            Engine.Dialog += d => { asks.Enqueue(() => PageDialog(d)); NextAsk(); };
            Engine.Permission += (id, kind, origin) => { asks.Enqueue(() => AskPermission(id, kind, origin)); NextAsk(); };
            Engine.DeviceAccess += AskDevice;
            Engine.FileChooser += ChooseFile;
            Engine.DownloadStarted += name => Tell(T("Baixando ", "Downloading ") + name);
            Engine.DownloadDone += KeepDownload;
        }

        static long Unix() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }

        // ---- tabs and navigation ----

        void Open(Tab t)
        {
            // Asked for before the engine is ready: the tab waits, and is opened when the engine says so.
            if (!ready) return;
            if (t.Id == 0 && blankId != 0) { t.Id = blankId; blankId = 0; N.venetium_w10m_tab_navigate(t.Id, Engine.Utf8(t.Url)); }
            else if (t.Id == 0) { t.Id = N.venetium_w10m_tab_create(Engine.Utf8(t.Url), 1); return; }
            else N.venetium_w10m_tab_navigate(t.Id, Engine.Utf8(t.Url));
            N.venetium_w10m_tab_select(t.Id);
        }

        void Go(string url)
        {
            if (url == null) return;
            current.Home = false; current.Url = url; current.Title = ""; current.Loading = true; current.Progress = 0;
            Open(current);
            CloseSheet(); Refresh();
        }

        public void OpenOutside(string url)
        {
            CloseRemote();
            if (!current.Home) { current = new Tab(); tabs.Add(current); }
            Go(Address.Resolve(url, Prefs.Search));
        }

        void Select(Tab t)
        {
            current = t;
            if (!t.Home) { if (t.Id == 0) Open(t); else if (ready) N.venetium_w10m_tab_select(t.Id); }
            CloseSheet(); Refresh();
        }

        void NewTab() { var t = new Tab(); tabs.Add(t); Select(t); }

        void Close(Tab t)
        {
            if (!t.Home && t.Url.Length > 0) closed.Push(t.Url);
            int id = t.Id;
            Remove(t);
            if (id != 0 && ready) N.venetium_w10m_tab_close(id);
        }

        void Remove(Tab t)
        {
            int i = tabs.IndexOf(t);
            if (i < 0) return;
            tabs.RemoveAt(i);
            if (tabs.Count == 0) tabs.Add(new Tab());
            if (t == current)
            {
                Tab next = (t.Opener != 0 ? tabs.Find(x => x.Id == t.Opener) : null) ?? tabs[Math.Min(i, tabs.Count - 1)];
                bool sheet = Sheet.Visibility == Visibility.Visible;
                Select(next);
                if (sheet) ShowTabs();
            }
            else { Refresh(); if (Sheet.Visibility == Visibility.Visible) ShowTabs(); }
        }

        bool GoBack()
        {
            if (remote != null) { if (!remote.GoBack()) CloseRemote(); return true; }
            if (view.HideKeyboard()) return true;
            if (Sheet.Visibility == Visibility.Visible) { CloseSheet(); return true; }
            if (FindBar.Visibility == Visibility.Visible) { FindBar.Visibility = Visibility.Collapsed; return true; }
            if (current.Home) return false;
            if (fullscreen || current.CanBack) { current.Leaving = !fullscreen; if (ready) N.venetium_w10m_back_button(); return true; }
            if (current.Opener != 0 && tabs.Exists(t => t.Id == current.Opener)) { Close(current); return true; }
            current.Home = true; Refresh(); FillHome();
            return true;
        }

        void Refresh()
        {
            bool home = current.Home;
            if (home != (Home.Visibility == Visibility.Visible)) { Home.Visibility = home ? Visibility.Visible : Visibility.Collapsed; if (home) FillHome(); }
            if (!editing) AddressBox.Text = home ? "" : Address.Short(current.Url);
            BackButton.IsEnabled = !home;
            ForwardButton.IsEnabled = !home && current.CanForward;
            ForwardButton.Visibility = ForwardButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            ReloadButton.Content = current.Loading && !home ? "\uE711" : "\uE72C";
            ReloadButton.IsEnabled = !home;
            Progress.Visibility = current.Loading && !home ? Visibility.Visible : Visibility.Collapsed;
            Progress.Value = Math.Max(0.05, current.Progress);
            TabCount.Text = tabs.Count.ToString();
        }

        void Back_Click(object s, RoutedEventArgs e) { GoBack(); }
        void Forward_Click(object s, RoutedEventArgs e) { if (current.Id != 0) N.venetium_w10m_tab_forward(current.Id); }
        void Reload_Click(object s, RoutedEventArgs e)
        {
            if (current.Id == 0) return;
            if (current.Loading) N.venetium_w10m_tab_stop(current.Id); else N.venetium_w10m_tab_reload(current.Id);
        }

        // ---- address field ----

        void HomeSearch_Click(object s, RoutedEventArgs e) { AddressBox.Focus(FocusState.Programmatic); }

        void Address_GotFocus(object s, RoutedEventArgs e)
        {
            editing = true;
            AddressBox.Text = current.Home ? "" : current.Url;
            AddressBox.SelectAll();
            TabsButton.Visibility = MenuButton.Visibility = ReloadButton.Visibility = BackButton.Visibility = Visibility.Collapsed;
        }

        void Address_LostFocus(object s, RoutedEventArgs e)
        {
            editing = false;
            TabsButton.Visibility = MenuButton.Visibility = ReloadButton.Visibility = BackButton.Visibility = Visibility.Visible;
            Suggest.Visibility = Visibility.Collapsed;
            Refresh();
        }

        void Address_KeyDown(object s, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            string url = Address.Resolve(AddressBox.Text, Prefs.Search);
            LeaveAddress();
            Go(url);
        }

        void LeaveAddress() { AddressBox.IsEnabled = false; AddressBox.IsEnabled = true; }   // drops the focus and the keyboard

        void Address_TextChanged(object s, TextChangedEventArgs e)
        {
            SuggestList.Children.Clear();
            string typed = AddressBox.Text;
            if (editing && typed.Length > 1 && typed != current.Url)
            {
                var found = favorites.Match(typed, 3);
                foreach (var h in history.Match(typed, 5)) if (found.Count < 5 && !found.Exists(x => x.Url == h.Url)) found.Add(h);
                foreach (var f in found) SuggestList.Children.Add(Row(f.Title.Length > 0 ? f.Title : f.Url, Address.Short(f.Url), () => { LeaveAddress(); Go(f.Url); }, null));
            }
            Suggest.Visibility = SuggestList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- find in page ----

        // Runs a script in the page, the way find in page does.
        static void Run(Tab t, string script) { if (t.Id != 0 && !t.Home) N.venetium_w10m_tab_navigate(t.Id, Engine.Utf8(script)); }
        void Find(bool back) { if (current.Id != 0 && FindText.Text.Length > 0) N.venetium_w10m_tab_navigate(current.Id, Engine.Utf8(Script.Find(FindText.Text, back))); }
        void FindNext_Click(object s, RoutedEventArgs e) { Find(false); }
        void FindBack_Click(object s, RoutedEventArgs e) { Find(true); }
        void FindClose_Click(object s, RoutedEventArgs e) { FindBar.Visibility = Visibility.Collapsed; }
        void FindText_KeyDown(object s, KeyRoutedEventArgs e) { if (e.Key == VirtualKey.Enter) { e.Handled = true; Find(false); } }

        // ---- kept between runs ----

        async Task LoadLists()
        {
            favorites.Load(await ReadText("favoritos.txt")); 
            if (Prefs.Private) return;
            history.Load(await ReadText("historico.txt")); downloads.Load(await ReadText("downloads.txt"));
        }

        static async Task<string> ReadText(string name)
        {
            try
            {
                var f = await ApplicationData.Current.LocalFolder.TryGetItemAsync(name) as StorageFile;
                return f == null ? "" : await FileIO.ReadTextAsync(f);
            }
            catch (Exception e) { Log.Write("app: leitura de lista falhou, " + e.GetType().Name); return ""; }
        }

        static async Task WriteText(string name, string text)
        {
            try
            {
                // Written aside and then swapped in, so that a cut-off write never loses the old list.
                var f = await ApplicationData.Current.LocalFolder.CreateFileAsync(name + ".novo", CreationCollisionOption.GenerateUniqueName);
                await FileIO.WriteTextAsync(f, text);
                await f.RenameAsync(name, NameCollisionOption.ReplaceExisting);
            }
            catch (Exception e) { Log.Write("app: gravação de lista falhou, " + e.GetType().Name); }
        }

        async Task SaveLists()
        {
            if (Prefs.Private) return;
            await WriteText("historico.txt", history.Save());
            await WriteText("abas.txt", SessionText());
        }

        string SessionText()
        {
            var l = new EntryList(100);
            foreach (var t in tabs) if (!t.Home && t.Url.Length > 0) l.Items.Add(new Entry { Url = t.Url, Title = t.Title, Extra = t == current ? "1" : "" });
            return l.Save();
        }

        async Task<bool> RestoreTabs()
        {
            var l = new EntryList(100);
            l.Load(await ReadText("abas.txt"));
            if (l.Items.Count == 0) return false;
            tabs.Clear();
            foreach (var e in l.Items) tabs.Add(new Tab { Url = e.Url, Title = e.Title, Home = false });
            int i = l.Items.FindIndex(e => e.Extra == "1");
            if (i >= 0) current = tabs[i];
            else { current = new Tab(); tabs.Add(current); }
            return true;
        }

        public async Task OnSuspend()
        {
            if (Engine.Running) N.venetium_w10m_app_state(1);
            view.Pause();
            await SaveLists();
        }

        public void OnResume()
        {
            if (Engine.Running) { N.venetium_w10m_app_state(0); view.Begin(); }
        }

        // ---- small notices ----

        Action noteAction; DispatcherTimer noteTimer;
        void Tell(string text, Action tapped = null)
        {
            NoteText.Text = text; noteAction = tapped; Note.Visibility = Visibility.Visible;
            if (noteTimer == null) { noteTimer = new DispatcherTimer(); noteTimer.Tick += (s, e) => { noteTimer.Stop(); Note.Visibility = Visibility.Collapsed; }; }
            noteTimer.Stop(); noteTimer.Interval = TimeSpan.FromSeconds(tapped == null ? 4 : 8); noteTimer.Start();
        }
        void Note_Tapped(object s, TappedRoutedEventArgs e) { Note.Visibility = Visibility.Collapsed; noteAction?.Invoke(); }
    }
}
