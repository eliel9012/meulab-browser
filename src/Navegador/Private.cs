using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Xml.Dom;
using Windows.Graphics.Display;
using Windows.Networking.Connectivity;
using Windows.Storage;
using Windows.System.Profile;
using Windows.UI.Notifications;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Navegador
{
    // The private session and the diagnostics sheet.
    // The engine has one profile for each run, so private tabs cannot live beside normal ones: the browser closes and opens
    // again over an empty profile in the temporary folder. That profile is deleted at the next start, whichever kind it is.
    partial class MainPage
    {
        public static readonly Stopwatch Since = new Stopwatch();
        static long FirstFrameMs;

        // Before the engine starts. What a private run left behind goes away here, also after a crash.
        static async Task CleanPrivate()
        {
            try
            {
                var old = await ApplicationData.Current.TemporaryFolder.TryGetItemAsync("privada") as StorageFolder;
                if (old != null) await old.DeleteAsync(StorageDeleteOption.PermanentDelete);
            }
            catch (Exception e)
            {
                Log.Write("app: sessão privada anterior não apagada, " + e.GetType().Name);
                // Never open a private session over the remains of another one.
                Prefs.Private = false;
            }
        }

        async void SwitchPrivate()
        {
            bool enter = !Prefs.Private;
            var d = new ContentDialog
            {
                Title = enter ? T("Sessão privada", "Private session") : T("Sair da sessão privada", "Leave private session"),
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = enter
                        ? T("O navegador fecha e abre de novo sem histórico, cookies nem contas. As abas de agora voltam depois.\n\nO que você baixar e os favoritos que criar ficam no telefone. Os sites, o provedor e a rede ainda podem ver a sua visita.",
                            "The browser closes and opens again with no history, cookies or accounts. The tabs of now come back later.\n\nDownloads and new favourites stay on the phone. Sites, your provider and the network can still see the visit.")
                        : T("O navegador fecha e apaga os dados desta sessão na próxima abertura.", "The browser closes, and deletes this session's data the next time it opens.")
                },
                PrimaryButtonText = T("Fechar e trocar", "Close and switch"), SecondaryButtonText = T("Cancelar", "Cancel"), RequestedTheme = RequestedTheme
            };
            if (await d.ShowAsync() != ContentDialogResult.Primary) return;
            await SaveLists();
            Prefs.PrivateNext(enter);
            // Build 15063 has no call to restart an app: a notice brings it back with one tap.
            try
            {
                var x = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText01);
                x.GetElementsByTagName("text")[0].AppendChild(x.CreateTextNode(enter ? T("Toque para abrir a sessão privada", "Tap to open the private session") : T("Toque para voltar à navegação normal", "Tap to go back to normal browsing")));
                ToastNotificationManager.CreateToastNotifier().AddToSchedule(new ScheduledToastNotification(x, DateTimeOffset.Now.AddSeconds(3)));
            }
            catch (Exception e) { Log.Write("app: aviso não agendado, " + e.GetType().Name); }
            Application.Current.Exit();
        }

        // ---- remote mode: a page over this one, on the user's own server ----

        RemotePage remote;
        void OpenRemote(string url)
        {
            if (remote != null) return;
            view.HideKeyboard();
            remote = new RemotePage(url);
            remote.Closed += CloseRemote;
            Grid.SetRowSpan(remote, 4);
            Root.Children.Add(remote);
        }
        void CloseRemote() { if (remote == null) return; Root.Children.Remove(remote); remote = null; }

        void ShowDiagnostics()
        {
            OpenSheet(T("diagnóstico", "diagnostics"));
            string report = Report();
            Empty(report);
            SheetButton(T("Copiar", "Copy"), () => { var p = new DataPackage(); p.SetText(report); Clipboard.SetContent(p); Tell(T("Copiado", "Copied")); });
            SheetButton(T("Atualizar", "Refresh"), ShowDiagnostics);
        }

        // Only what helps to find a fault. No address, name or identifier of the phone.
        string Report()
        {
            var v = Package.Current.Id.Version;
            ulong os; ulong.TryParse(AnalyticsInfo.VersionInfo.DeviceFamilyVersion, out os);
            var i = DisplayInformation.GetForCurrentView();
            string net = T("sem rede", "offline");
            try
            {
                var c = NetworkInformation.GetInternetConnectionProfile();
                if (c != null) net = c.IsWlanConnectionProfile ? "Wi-Fi" : c.IsWwanConnectionProfile ? T("dados móveis", "mobile data") : T("outra", "other");
            }
            catch (Exception) { }
            return "MeuLab Browser " + v.Major + "." + v.Minor + "." + v.Build + (Prefs.Private ? T(", sessão privada", ", private session") : "") + "\n" +
                "Venetium 150.7871.222.79\n" +
                "Windows " + (os >> 48) + "." + (os >> 32 & 0xffff) + "." + (os >> 16 & 0xffff) + "." + (os & 0xffff) + "\n" +
                T("Tela: ", "Screen: ") + i.ScreenWidthInRawPixels + " x " + i.ScreenHeightInRawPixels + ", " + i.RawPixelsPerViewPixel + "x\n" +
                T("Rede: ", "Network: ") + net + "\n" +
                T("Motor: ", "Engine: ") + (Engine.Running ? T("ligado", "running") : T("parado ", "stopped ") + Engine.Failure) + "\n" +
                T("Abertura até o primeiro quadro: ", "Start to first frame: ") + (FirstFrameMs == 0 ? "-" : FirstFrameMs + " ms") + "\n" +
                T("Memória do app: ", "App memory: ") + Engine.LastMemory + " / " + Engine.LastLimit + " MB\n" +
                T("Endereços livres: ", "Free address space: ") + Engine.LastFree + " MB\n" +
                T("Quadros por segundo agora: ", "Frames per second now: ") + view.Fps.ToString("0") + "\n" +
                T("Abas: ", "Tabs: ") + tabs.Count;
        }
    }
}
