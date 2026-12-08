using Microsoft.Win32;

namespace ReVibranceGUI.Services
{
    /// <summary>
    /// Manages the HKCU Run key entry for "Run on Startup".
    /// </summary>
    public static class StartupManager
    {
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ReVibranceGUI";

        /// <summary>
        /// Builds the Run-key command. Fixes C3 (.NET 8 Assembly.Location returns the .dll,
        /// which Windows cannot launch) and S1 (unquoted paths with spaces, CWE-428).
        /// </summary>
        public static string BuildCommand(string exePath) => $"\"{exePath}\" -startup";

        private static string? CurrentExePath => Environment.ProcessPath;

        public static bool IsEnabled() => IsEnabled(RunKeyPath);

        internal static bool IsEnabled(string runKeyPath)
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
            return key?.GetValue(ValueName) != null;
        }

        public static void Enable() => Enable(RunKeyPath, CurrentExePath);

        internal static void Enable(string runKeyPath, string? exe)
        {
            if (string.IsNullOrEmpty(exe)) throw new InvalidOperationException("Unable to determine executable path.");

            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(runKeyPath);
            key.SetValue(ValueName, BuildCommand(exe));
            Logger.Info($"Startup entry set: {BuildCommand(exe)}");
        }

        public static void Disable() => Disable(RunKeyPath);

        internal static void Disable(string runKeyPath)
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            Logger.Info("Startup entry removed.");
        }

        /// <summary>
        /// If an entry exists but points somewhere stale (e.g. the old broken .dll path,
        /// or the app was moved), rewrite it to the current exe.
        /// </summary>
        public static void RepairIfStale() => RepairIfStale(RunKeyPath, CurrentExePath);

        internal static void RepairIfStale(string runKeyPath, string? exe)
        {
            try
            {
                if (string.IsNullOrEmpty(exe)) return;

                using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
                if (key?.GetValue(ValueName) is string existing && existing != BuildCommand(exe))
                {
                    key.SetValue(ValueName, BuildCommand(exe));
                    Logger.Info($"Repaired stale startup entry '{existing}' -> '{BuildCommand(exe)}'");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not repair startup entry", ex);
            }
        }
    }
}
