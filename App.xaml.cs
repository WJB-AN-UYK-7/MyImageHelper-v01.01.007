using System.Linq;
using System.Windows;

namespace MyImageHelper
{
    public partial class App : System.Windows.Application
    {
        // Called by App.xaml on startup. If the caller provided an initial folder path as the first
        // command-line argument, pass it into MainWindow's constructor; otherwise show default MainWindow.
        private void App_Startup(object sender, StartupEventArgs e)
        {
            string? initialFolder = null;
            if (e != null && e.Args != null && e.Args.Length > 0)
            {
                initialFolder = e.Args.FirstOrDefault();
            }

            MainWindow main;
            if (!string.IsNullOrWhiteSpace(initialFolder))
                main = new MainWindow(initialFolder);
            else
                main = new MainWindow();

            this.MainWindow = main;
            main.Show();
        }

        // Optional: make sure unhandled exceptions don't silently close the app.
        protected override void OnStartup(StartupEventArgs e)
        {
            this.DispatcherUnhandledException += App_DispatcherUnhandledException;
            base.OnStartup(e);
        }

        private void App_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            System.Diagnostics.Debug.WriteLine($"Unhandled exception: {e.Exception}");
            e.Handled = true;
        }
    }
}