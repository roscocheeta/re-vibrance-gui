using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using ReVibranceGUI.Services;

namespace ReVibranceGUI
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        // R7: two instances would fight over the GPU vibrance setting.
        private const string MutexName = @"Local\ReVibranceGUI.SingleInstance";
        private Mutex? _instanceMutex;

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetDefaultDllDirectories(uint DirectoryFlags);

        private const uint LOAD_LIBRARY_SEARCH_APPLICATION_DIR = 0x00000200;
        private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

        protected override void OnStartup(StartupEventArgs e)
        {
            try
            {
                SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_SEARCH_APPLICATION_DIR);
            }
            catch (EntryPointNotFoundException)
            {
                // Fallback for older OS versions if necessary
            }

            base.OnStartup(e);

            string? testInstance = Environment.GetEnvironmentVariable("REVIBRANCE_INSTANCE_ID");
            string mutexName = !string.IsNullOrWhiteSpace(testInstance) && testInstance.All(char.IsLetterOrDigit)
                ? $"{MutexName}.{testInstance}"
                : MutexName;

            _instanceMutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
            if (!createdNew)
            {
                System.Windows.MessageBox.Show(
                    "ReVibranceGUI is already running.\nCheck the system tray.",
                    "ReVibranceGUI", MessageBoxButton.OK, MessageBoxImage.Information);
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, args) =>
            {
                Logger.Error("Unhandled UI exception", args.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                Logger.Error("Unhandled exception", args.ExceptionObject as Exception);
            };

            Logger.Info($"ReVibranceGUI {typeof(App).Assembly.GetName().Version} starting.");

            bool isStartup = e.Args.Contains("-startup");
            var mainWindow = new MainWindow(isStartup);

            // If it's a startup launch and we are supposed to minimize to tray, don't show the window at all.
            // ToggleMonitoring will be called inside MainWindow, which will handle the tray icon.
            var settings = SettingsManager.Load();
            if (!(isStartup && settings.MinimizeToTray))
            {
                mainWindow.Show();
            }
            else
            {
                // Ensure the HWND is created without displaying the window so OnSourceInitialized
                // runs and registers the global pause hotkey even on silent minimized startup.
                new System.Windows.Interop.WindowInteropHelper(mainWindow).EnsureHandle();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_instanceMutex != null)
            {
                _instanceMutex.ReleaseMutex();
                _instanceMutex.Dispose();
            }
            base.OnExit(e);
        }
    }
}
