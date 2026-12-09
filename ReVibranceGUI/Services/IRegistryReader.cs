using Microsoft.Win32;

namespace ReVibranceGUI.Services
{
    internal interface IRegistryReader
    {
        string? GetValue(RegistryHive hive, string subKeyPath, string valueName);
        string[] GetSubKeyNames(RegistryHive hive, string subKeyPath);
    }

    internal sealed class WindowsRegistryReader : IRegistryReader
    {
        public static readonly WindowsRegistryReader Instance = new();

        private static RegistryKey GetBaseKey(RegistryHive hive) => hive switch
        {
            RegistryHive.CurrentUser => Registry.CurrentUser,
            RegistryHive.LocalMachine => Registry.LocalMachine,
            _ => throw new ArgumentOutOfRangeException(nameof(hive))
        };

        public string? GetValue(RegistryHive hive, string subKeyPath, string valueName)
        {
            using var key = GetBaseKey(hive).OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName)?.ToString();
        }

        public string[] GetSubKeyNames(RegistryHive hive, string subKeyPath)
        {
            using var key = GetBaseKey(hive).OpenSubKey(subKeyPath, writable: false);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }
    }
}
