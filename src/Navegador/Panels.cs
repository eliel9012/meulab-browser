using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using N = Navegador.Native;

namespace Navegador
{
    // The start page, the menu, and the sheets over the page: tabs, favourites, history, downloads, settings.
    partial class MainPage
    {
        // ---- building blocks ----

        FrameworkElement Row(string title, string detail, Action tapped, Action remove)
        {
            var g = new Grid { MinHeight = 52 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!string.IsNullOrEmpty(detail)) text.Children.Add(new TextBlock { Text = detail, FontSize = 13, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button { Content = text, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(0, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (s, e) => tapped();
            g.Children.Add(b);
            if (remove != null)
            {
                var x = new Button { Content = "\uE711", Style = (Style)Resources["Bar"] };
                x.Click += (s, e) => remove();
                Grid.SetColumn(x, 1);
                g.Children.Add(x);
            }
            return g;
        }

        void OpenSheet(string title)
        {
            SheetTitle.Text = title;
            SheetBody.Children.Clear(); SheetButtons.Children.Clear();
            Sheet.Visibility = Visibility.Visible;
        }

        void CloseSheet() { Sheet.Visibility = Visibility.Collapsed; }

        void SheetButton(string text, Action a)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (s, e) => a();
            SheetButtons.Children.Add(b);
        }

        void Empty(string text) { SheetBody.Children.Add(new TextBlock { Text = text, Opacity = 0.6, TextWrapping = TextWrapping.Wrap }); }

        // ---- start page ----

        static readonly uint[] Colours = { 0xFF0078D7, 0xFF00A300, 0xFFB91D47, 0xFF603CBA, 0xFFDA532C, 0xFF008299, 0xFF7E3878, 0xFF2D5F8B };

        void FillHome()
        {
            FavTiles.Children.Clear(); TopList.Children.Clear(); RecentList.Children.Clear();
            foreach (var f in favorites.Items.Take(12)) FavTiles.Children.Add(Tile(f));
            var add = new Button { Content = "\uE710", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 26, Width = 96, Height = 96, BorderThickness = new Thickness(2), BorderBrush = (Brush)Application.Current.Resources["SystemControlForegroundBaseMediumLowBrush"], Background = new SolidColorBrush(Colors.Transparent), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            add.Click += async (s, e) => await EditFavorite(null);
            FavTiles.Children.Add(add);
            foreach (var e in history.Top(5)) TopList.Children.Add(Row(Address.Short(e.Url), e.Title, () => Go(e.Url), null));
            foreach (var e in history.Items.Take(5)) RecentList.Children.Add(Row(e.Title.Length > 0 ? e.Title : e.Url, Address.Short(e.Url), () => Go(e.Url), null));
            TopTitle.Visibility = RecentTitle.Visibility = history.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        FrameworkElement Tile(Entry f)
        {
            string name = f.Title.Length > 0 ? f.Title : Address.Short(f.Url), host = Address.Short(f.Url);
            int sum = 0; foreach (char c in host) sum = (sum * 31 + c) & 0xffff;
            uint k = Colours[sum % Colours.Length];
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = (host.Length > 0 ? host : name).Substring(0, 1).ToUpperInvariant(), FontSize = 40, FontWeight = FontWeights.Light, Foreground = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) });
            g.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = new SolidColorBrush(Colors.White), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(7, 0, 7, 5) });
            var b = new Button { Content = g, Width = 96, Height = 96, Padding = new Thickness(0), BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.FromArgb(255, (byte)(k >> 16), (byte)(k >> 8), (byte)k)) };
            b.Click += (s, e) => Go(f.Url);
            var m = new MenuFlyout();
            Item(m, T("Editar", "Edit"), async () => await EditFavorite(f));
            Item(m, T("Remover", "Remove"), async () => { favorites.Items.Remove(f); await SaveFavorites(); });
            b.Holding += (s, e) => { if (e.HoldingState == Windows.UI.Input.HoldingState.Started) m.ShowAt(b); };
            b.RightTapped += (s, e) => m.ShowAt(b);
            return b;
        }

        async Task SaveFavorites() { await WriteText("favoritos.txt", favorites.Save()); FillHome(); }

        async Task EditFavorite(Entry f)
        {
            var name = new TextBox { Header = T("Nome", "Name"), Text = f == null ? "" : f.Title };
            var url = new TextBox { Header = T("Endereço", "Address"), Text = f == null ? "" : f.Url, IsSpellCheckEnabled = false, Margin = new Thickness(0, 12, 0, 0) };
            var folder = new TextBox { Header = T("Pasta (opcional)", "Folder (optional)"), Text = f == null ? favFolder : f.Extra, Margin = new Thickness(0, 12, 0, 0) };
            var p = new StackPanel(); p.Children.Add(name); p.Children.Add(url); p.Children.Add(folder);
            var d = new ContentDialog { Title = f == null ? T("novo favorito", "new favourite") : T("editar favorito", "edit favourite"), Content = p, PrimaryButtonText = T("Salvar", "Save"), SecondaryButtonText = T("Cancelar", "Cancel"), RequestedTheme = RequestedTheme };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            string full = Address.Resolve(url.Text, Prefs.Search);
            if (full == null) return;
            if (f == null) { f = new Entry { When = Unix() }; favorites.Items.Add(f); }
            f.Url = full; f.Title = name.Text.Trim(); f.Extra = folder.Text.Trim();
            await SaveFavorites();
        }

        // ---- menu ----

        static MenuFlyoutItem Item(MenuFlyout m, string text, Action a)
        {
            var i = new MenuFlyoutItem { Text = text };
            i.Click += (s, e) => a();
            m.Items.Add(i);
            return i;
        }

        void Menu_Click(object s, RoutedEventArgs e)
        {
            var m = new MenuFlyout();
            bool page = !current.Home && current.Id != 0;
            Item(m, T("Nova aba", "New tab"), NewTab);
            Item(m, Prefs.Private ? T("Sair da sessão privada", "Leave private session") : T("Sessão privada", "Private session"), SwitchPrivate);
            if (page)
            {
                var had = favorites.Find(current.Url);
                Item(m, had == null ? T("Adicionar aos favoritos", "Add to favourites") : T("Remover dos favoritos", "Remove from favourites"), async () =>
                {
                    if (had != null) favorites.Items.Remove(had);
                    else favorites.Items.Add(new Entry { Url = current.Url, Title = current.Title, When = Unix() });
                    await SaveFavorites();
                    Tell(had != null ? T("Removido dos favoritos", "Removed from favourites") : T("Adicionado aos favoritos", "Added to favourites"));
                });
                Item(m, T("Buscar na página", "Find in page"), () => { FindBar.Visibility = Visibility.Visible; FindText.Focus(FocusState.Programmatic); });
                Item(m, T("Modo leitura", "Reader mode"), () => Run(current, PageTools.Reader(!Prefs.Light, 100, !Prefs.Portuguese)));
                Item(m, T("Aliviar página pesada", "Lighten heavy page"), () => { Run(current, PageTools.Lighten()); Tell(T("Vídeos automáticos e animações parados", "Autoplay and animations stopped")); });
                Item(m, T("Sobre esta página", "About this page"), () => Run(current, PageTools.PageInfo(!Prefs.Portuguese)));
                Item(m, T("Compartilhar", "Share"), Share);
                Item(m, T("Copiar endereço", "Copy address"), () => { var d = new DataPackage(); d.SetText(current.Url); Clipboard.SetContent(d); Tell(T("Endereço copiado", "Address copied")); });
            }
            m.Items.Add(new MenuFlyoutSeparator());
            Item(m, T("Favoritos", "Favourites"), ShowFavorites);
            Item(m, T("Histórico", "History"), ShowHistory);
            Item(m, "Downloads", ShowDownloads);
            var desktop = new ToggleMenuFlyoutItem { Text = T("Versão para computador", "Desktop site"), IsChecked = Prefs.Desktop };
            desktop.Click += (a, b) =>
            {
                Prefs.Desktop = !Prefs.Desktop; Prefs.Save();
                if (!Engine.Running) return;
                N.venetium_w10m_set_desktop_mode(Prefs.Desktop ? 1 : 0);
                if (page) N.venetium_w10m_tab_reload(current.Id);
            };
            m.Items.Add(desktop);
            // Not from a private session: the server keeps cookies of its own.
            if (!Prefs.Private) Item(m, T("Modo remoto (seu servidor)", "Remote mode (your server)"), () => OpenRemote(page ? current.Url : null));
            Item(m, T("Ajustes", "Settings"), ShowSettings);
            m.ShowAt(MenuButton);
        }

        bool sharing;
        void Share()
        {
            if (!sharing)
            {
                sharing = true;
                DataTransferManager.GetForCurrentView().DataRequested += (s, e) =>
                {
                    Uri u;
                    e.Request.Data.Properties.Title = current.Title.Length > 0 ? current.Title : current.Url;
                    if (Uri.TryCreate(current.Url, UriKind.Absolute, out u)) e.Request.Data.SetWebLink(u);
                    e.Request.Data.SetText(current.Url);
                };
            }
            DataTransferManager.ShowShareUI();
        }

        // ---- sheets ----

        void Tabs_Click(object s, RoutedEventArgs e) { if (Sheet.Visibility == Visibility.Visible) CloseSheet(); else ShowTabs(); }

        void ShowTabs()
        {
            OpenSheet(T("abas", "tabs"));
            foreach (var t in tabs.ToList())
            {
                string title = t.Home ? T("Página inicial", "Start page") : t.Title.Length > 0 ? t.Title : t.Url;
                var row = Row(title, t.Home ? null : Address.Short(t.Url), () => Select(t), () => Close(t));
                var card = new Border { Child = row, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 4, 0, 4), BorderThickness = new Thickness(4, 0, 0, 0),
                    Background = (Brush)Application.Current.Resources["SystemControlBackgroundChromeMediumBrush"],
                    BorderBrush = t == current ? (Brush)Application.Current.Resources["SystemControlHighlightAccentBrush"] : new SolidColorBrush(Colors.Transparent) };
                SheetBody.Children.Add(card);
            }
            SheetButton(T("Nova aba", "New tab"), NewTab);
            if (closed.Count > 0) SheetButton(T("Reabrir fechada", "Reopen closed"), () => { string u = closed.Pop(); var t = new Tab(); tabs.Add(t); current = t; Go(u); });
        }

        string favFolder = "";   // the folder on screen; empty: all of them
        void ShowFavorites() { ShowFavorites(""); }
        void ShowFavorites(string folder)
        {
            favFolder = folder;
            OpenSheet(folder.Length == 0 ? T("favoritos", "favourites") : folder);
            if (favorites.Items.Count == 0) Empty(T("Nenhum favorito ainda.", "No favourites yet."));
            if (folder.Length > 0) SheetBody.Children.Add(Row(T("Todos os favoritos", "All favourites"), "", () => ShowFavorites(""), null));
            else foreach (var g in favorites.Items.Where(f => f.Extra.Length > 0).GroupBy(f => f.Extra).OrderBy(g => g.Key).ToList())
                SheetBody.Children.Add(Row(g.Key, T("pasta, ", "folder, ") + g.Count(), () => ShowFavorites(g.Key), null));
            foreach (var f in favorites.Items.Where(x => x.Extra == folder).ToList())
            {
                var row = Row(f.Title.Length > 0 ? f.Title : f.Url, Address.Short(f.Url), () => Go(f.Url), async () => { favorites.Items.Remove(f); await SaveFavorites(); ShowFavorites(folder); });
                var m = new MenuFlyout();
                Item(m, T("Editar ou mudar de pasta", "Edit or change folder"), async () => { await EditFavorite(f); ShowFavorites(folder); });
                row.ContextFlyout = m;
                SheetBody.Children.Add(row);
            }
            SheetButton(T("Adicionar", "Add"), async () => { await EditFavorite(null); ShowFavorites(folder); });
        }

        void ShowHistory()
        {
            OpenSheet(T("histórico", "history"));
            if (history.Items.Count == 0) Empty(T("O histórico está vazio.", "History is empty."));
            string day = null;
            foreach (var h in history.Items.Take(200).ToList())
            {
                string d = DateTimeOffset.FromUnixTimeSeconds(h.When).ToLocalTime().ToString("d");
                if (d != day) { day = d; SheetBody.Children.Add(new TextBlock { Text = d, Opacity = 0.6, Margin = new Thickness(0, 10, 0, 2) }); }
                SheetBody.Children.Add(Row(h.Title.Length > 0 ? h.Title : h.Url, Address.Short(h.Url), () => Go(h.Url), async () => { history.Items.Remove(h); await SaveLists(); ShowHistory(); }));
            }
            if (history.Items.Count > 0) SheetButton(T("Limpar histórico", "Clear history"), async () => { history.Items.Clear(); await SaveLists(); FillHome(); ShowHistory(); });
        }

        // ---- downloads ----

        async void KeepDownload(string path, string mime)
        {
            string name = Path.GetFileName(path);
            try
            {
                var from = await StorageFile.GetFileFromPathAsync(path);
                StorageFile kept = null;
                if (Prefs.Folder.Length > 0)
                {
                    try { var dir = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(Prefs.Folder); kept = await from.CopyAsync(dir, name, NameCollisionOption.GenerateUniqueName); }
                    catch (Exception e) { Log.Write("app: pasta escolhida indisponível, " + e.GetType().Name); }
                }
                if (kept == null)
                {
                    kept = await DownloadsFolder.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
                    await from.CopyAndReplaceAsync(kept);
                }
                ulong size = (await kept.GetBasicPropertiesAsync()).Size;
                await from.DeleteAsync();
                string token = StorageApplicationPermissions.FutureAccessList.Add(kept);
                downloads.Items.Insert(0, new Entry { Url = token, Title = kept.Name, Extra = Size(size), When = Unix() });
                await WriteText("downloads.txt", downloads.Save());
                Log.Write("app: arquivo baixado e guardado, " + Size(size));
                Tell(T("Baixado: ", "Downloaded: ") + kept.Name + T(". Toque para abrir.", ". Tap to open."), async () => await Launcher.LaunchFileAsync(kept));
            }
            catch (Exception e)
            {
                Log.Write("app: arquivo baixado não pôde ser guardado, " + e.GetType().Name + " " + e.HResult.ToString("x"));
                Tell(T("O arquivo foi baixado, mas não pôde ser guardado na pasta.", "The file was downloaded but could not be saved to the folder."));
            }
        }

        static string Size(ulong n) { return n >= 1048576 ? (n / 1048576.0).ToString("0.0") + " MB" : (n / 1024.0).ToString("0") + " KB"; }

        void ShowDownloads()
        {
            OpenSheet("downloads");
            if (downloads.Items.Count == 0) Empty(T("Nada baixado ainda.", "Nothing downloaded yet."));
            foreach (var d in downloads.Items.ToList())
                SheetBody.Children.Add(Row(d.Title, d.Extra + "  " + DateTimeOffset.FromUnixTimeSeconds(d.When).ToLocalTime().ToString("g"), async () =>
                {
                    try { await Launcher.LaunchFileAsync(await StorageApplicationPermissions.FutureAccessList.GetFileAsync(d.Url)); }
                    catch (Exception) { Tell(T("O arquivo não está mais lá.", "The file is no longer there.")); }
                }, async () =>
                {
                    // Takes the line out of the list; the file stays where it is.
                    downloads.Items.Remove(d); StorageApplicationPermissions.FutureAccessList.Remove(d.Url);
                    await WriteText("downloads.txt", downloads.Save()); ShowDownloads();
                }));
            SheetButton(T("Pasta de destino", "Save folder"), PickFolder);
        }

        async void PickFolder()
        {
            var p = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            p.FileTypeFilter.Add("*");
            var dir = await p.PickSingleFolderAsync();
            if (dir == null) return;
            if (Prefs.Folder.Length > 0) StorageApplicationPermissions.FutureAccessList.Remove(Prefs.Folder);
            Prefs.Folder = StorageApplicationPermissions.FutureAccessList.Add(dir); Prefs.Save();
            Tell(T("Os downloads vão para ", "Downloads go to ") + dir.Name);
        }

        // ---- settings ----

        void Choice(string title, string[] names, int now, Action<int> set)
        {
            var c = new ComboBox { Header = title, ItemsSource = names, SelectedIndex = now, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 16) };
            c.SelectionChanged += (s, e) => { set(c.SelectedIndex); Prefs.Save(); };
            SheetBody.Children.Add(c);
        }

        void Wide(string text, Action a)
        {
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
            b.Click += (s, e) => a();
            SheetBody.Children.Add(b);
        }

        void ShowSettings()
        {
            OpenSheet(T("ajustes", "settings"));
            Choice(T("Buscador", "Search engine"), Address.EngineNames, Prefs.Search, i => Prefs.Search = i);
            Choice(T("Aparência", "Theme"), new[] { T("Escura", "Dark"), T("Clara", "Light") }, Prefs.Light ? 1 : 0, i => { Prefs.Light = i == 1; RequestedTheme = Prefs.Light ? ElementTheme.Light : ElementTheme.Dark; });
            Choice(T("Ao abrir", "On start"), new[] { T("Continuar de onde parei", "Continue where I left off"), T("Página inicial", "Start page") }, Prefs.Continue ? 0 : 1, i => Prefs.Continue = i == 0);
            Choice(T("Idioma", "Language"), new[] { T("O do telefone", "The phone's"), "Português", "English" }, Prefs.Language, i => { Prefs.Language = i; Prefs.Save(); Texts(); ShowSettings(); });
            Choice(T("Anúncios (só somem da tela, ainda são baixados)", "Ads (only hidden, still downloaded)"), new[] { T("Mostrar", "Show"), T("Ocultar", "Hide") }, Prefs.HideAds ? 1 : 0, i => { Prefs.HideAds = i == 1; });
            Wide(T("Pasta de downloads", "Downloads folder"), PickFolder);
            Wide(T("Apagar cookies e dados dos sites", "Delete cookies and site data"), () => { Prefs.Wipe = true; Prefs.Save(); Tell(T("Serão apagados quando o navegador abrir de novo.", "They are deleted when the browser opens again.")); });
            Wide(T("Diagnóstico", "Diagnostics"), ShowDiagnostics);
            Wide(T("Copiar registro para Imagens", "Copy log to Pictures"), async () => { await Log.ExportNow(); Tell(T("Copiado para Imagens, pasta MeuLab Browser", "Copied to Pictures, MeuLab Browser folder")); });
            var v = Package.Current.Id.Version;
            Empty("MeuLab Browser " + v.Major + "." + v.Minor + "." + v.Build + "\n" +
                T("Motor: ", "Engine: ") + "Venetium 150.7871.222.79 (Chromium)\n" +
                T("Memória: ", "Memory: ") + Engine.LastMemory + " / " + Engine.LastLimit + " MB\n\n" +
                T("Software livre, GPL-3.0. O motor é o Venetium para Windows 10 Mobile, de Computershik73. O registro não guarda endereços visitados.",
                  "Free software, GPL-3.0. The engine is Venetium for Windows 10 Mobile, by Computershik73. The log keeps no visited addresses."));
        }

        async Task WipeSites()
        {
            // Before the engine starts: afterwards its files are in use.
            foreach (var place in new[] { new { Dir = ApplicationData.Current.LocalFolder, Name = "perfil" }, new { Dir = ApplicationData.Current.LocalCacheFolder, Name = "Cache" } })
            {
                try { var f = await place.Dir.TryGetItemAsync(place.Name) as StorageFolder; if (f != null) await f.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                catch (Exception e) { Log.Write("app: dados dos sites não apagados, " + e.GetType().Name); return; }
            }
            Prefs.Wipe = false; Prefs.Save();
        }

        // ---- questions pages ask, one at a time ----

        readonly Queue<Func<Task>> asks = new Queue<Func<Task>>();
        bool asking;
        async void NextAsk()
        {
            if (asking) return;
            asking = true;
            while (asks.Count > 0) { try { await asks.Dequeue()(); } catch (Exception e) { Log.Write("app: pergunta falhou, " + e.GetType().Name); } }
            asking = false;
        }

        async Task PageDialog(DialogAsk a)
        {
            bool yes = a.Kind == 0; string text = a.Text;
            try
            {
                var p = new StackPanel();
                p.Children.Add(new TextBlock { Text = a.Kind == 3 && a.Message.Length == 0 ? T("Sair desta página? O que foi digitado pode se perder.", "Leave this page? What you typed may be lost.") : a.Message, TextWrapping = TextWrapping.Wrap });
                TextBox box = null;
                if (a.Kind == 2) { box = new TextBox { Text = a.Text, Margin = new Thickness(0, 12, 0, 0) }; p.Children.Add(box); }
                var d = new ContentDialog { Title = Address.Short(current.Url), Content = new ScrollViewer { Content = p }, PrimaryButtonText = "OK", RequestedTheme = RequestedTheme };
                if (a.Kind != 0) d.SecondaryButtonText = T("Cancelar", "Cancel");
                yes = await d.ShowAsync() == ContentDialogResult.Primary || a.Kind == 0;
                if (box != null) text = box.Text;
            }
            finally { N.venetium_w10m_dialog_reply(a.Id, yes ? 1 : 0, Engine.Utf8(text)); }
        }

        async Task AskPermission(int id, int kind, string origin)
        {
            bool yes = false;
            try
            {
                string what = kind == 1 ? T("a câmera", "the camera") : kind == 2 ? T("o microfone", "the microphone") : kind == 3 ? T("a sua localização", "your location") : T("notificações", "notifications");
                var d = new ContentDialog { Title = Address.Short(origin), Content = T("Este site quer usar ", "This site wants to use ") + what + ".", PrimaryButtonText = T("Permitir", "Allow"), SecondaryButtonText = T("Bloquear", "Block"), RequestedTheme = RequestedTheme };
                yes = await d.ShowAsync() == ContentDialogResult.Primary;
            }
            finally { N.venetium_w10m_permission_reply(id, yes ? 1 : 0); }
        }

        async void AskDevice(int kind)
        {
            bool yes = false;
            try
            {
                if (kind == 3) yes = await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync() == Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed;
                else
                    using (var m = new Windows.Media.Capture.MediaCapture())
                    {
                        await m.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings { StreamingCaptureMode = kind == 1 ? Windows.Media.Capture.StreamingCaptureMode.Video : Windows.Media.Capture.StreamingCaptureMode.Audio });
                        yes = true;
                    }
            }
            catch (Exception e) { Log.Write("app: aparelho negado, " + e.GetType().Name); }
            if (Engine.Running) N.venetium_w10m_device_access_reply(kind, yes ? 1 : 0);
        }

        async void ChooseFile(int id, string accept, bool multiple, int mode)
        {
            string path = "";
            try
            {
                if (mode == 0)
                {
                    var p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                    foreach (string a in accept.Split(',')) { string x = a.Trim(); if (x.Length > 1 && x[0] == '.') p.FileTypeFilter.Add(x); }
                    if (accept.Contains("image/")) foreach (string x in new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp" }) if (!p.FileTypeFilter.Contains(x)) p.FileTypeFilter.Add(x);
                    if (p.FileTypeFilter.Count == 0) p.FileTypeFilter.Add("*");
                    var files = multiple ? (await p.PickMultipleFilesAsync()).ToList() : new List<StorageFile> { await p.PickSingleFileAsync() };
                    var paths = new List<string>();
                    foreach (var f in files)
                        if (f != null) paths.Add((await f.CopyAsync(ApplicationData.Current.TemporaryFolder, f.Name, NameCollisionOption.GenerateUniqueName)).Path);   // the engine cannot read outside the app
                    path = string.Join("\n", paths);
                }
            }
            catch (Exception e) { Log.Write("app: escolha de arquivo falhou, " + e.GetType().Name); }
            finally { N.venetium_w10m_file_reply(id, Engine.Utf8(path)); }
        }
    }
}
