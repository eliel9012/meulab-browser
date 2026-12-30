using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;

namespace Navegador
{
    sealed partial class App : Application
    {
        public App()
        {
            MainPage.Since.Start();
            Prefs.Load();
            var _ = Log.Open();
            RequestedTheme = ApplicationTheme.Dark;
            InitializeComponent();
            UnhandledException += (s, e) => { e.Handled = true; Log.Write("app: falha " + e.Exception.GetType().Name + " " + e.Message); };
            Suspending += async (s, e) =>
            {
                var wait = e.SuspendingOperation.GetDeferral();
                var page = Window.Current.Content as MainPage;
                if (page != null) await page.OnSuspend();
                await Log.ExportNow();   // so this run can be read over USB without opening the browser again
                wait.Complete();
            };
            Resuming += (s, e) => (Window.Current.Content as MainPage)?.OnResume();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e) { if (!e.PrelaunchActivated) Show(null); }

        protected override void OnActivated(IActivatedEventArgs e)
        {
            var p = e as ProtocolActivatedEventArgs;
            string url = p == null || p.Uri == null ? null : p.Uri.AbsoluteUri;
            Show(url != null && (url.StartsWith("http://") || url.StartsWith("https://")) ? url : null);
        }

        void Show(string url)
        {
            var page = Window.Current.Content as MainPage;
            if (page == null) Window.Current.Content = new MainPage(url);
            else if (url != null) page.OpenOutside(url);
            Window.Current.Activate();
        }
    }
}
