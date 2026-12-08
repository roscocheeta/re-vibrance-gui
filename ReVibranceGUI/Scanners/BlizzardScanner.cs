#pragma warning disable CS8600, CS8604, CS8603, CS8601
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using ReVibranceGUI.Services;

namespace ReVibranceGUI.Scanners
{
    public class BlizzardScanner : IGameScanner
    {
        private const string UninstallPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        private readonly IRegistryReader _registry;

        public BlizzardScanner() : this(WindowsRegistryReader.Instance) { }

        internal BlizzardScanner(IRegistryReader registry)
        {
            _registry = registry;
        }
        // Blizzard games map (Product Name -> Executable)
        private readonly Dictionary<string, string> _knownExecutables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "World of Warcraft", "Wow.exe" },
            { "World of Warcraft Classic", "WowClassic.exe" },
            { "Overwatch", "Overwatch.exe" },
            { "Diablo III", "Diablo III.exe" },
            { "Diablo IV", "Diablo IV.exe" },
            { "Diablo II: Resurrected", "D2R.exe" },
            { "Hearthstone", "Hearthstone.exe" },
            { "StarCraft II", "SC2_x64.exe" },
            { "StarCraft", "StarCraft.exe" },
            { "Heroes of the Storm", "Heroes of the Storm_x64.exe" },
            { "Call of Duty: Modern Warfare", "ModernWarfare.exe" },
            { "Call of Duty: Black Ops Cold War", "BlackOpsColdWar.exe" },
            { "Call of Duty: Vanguard", "Vanguard.exe" },
            { "Call of Duty: Modern Warfare II", "cod.exe" },
            { "Call of Duty: Modern Warfare III", "cod.exe" },
            { "Call of Duty: Warzone", "cod.exe" } // Usually shares cod.exe
        };

        public IEnumerable<GameInstall> Scan()
        {
            var games = new List<GameInstall>();

            try
            {
                // Blizzard registers games in Uninstall key
                foreach (string subkeyName in _registry.GetSubKeyNames(RegistryHive.LocalMachine, UninstallPath))
                {
                    string subPath = $@"{UninstallPath}\{subkeyName}";
                    string publisher = _registry.GetValue(RegistryHive.LocalMachine, subPath, "Publisher");
                    string displayName = _registry.GetValue(RegistryHive.LocalMachine, subPath, "DisplayName");
                    string installLoc = _registry.GetValue(RegistryHive.LocalMachine, subPath, "InstallLocation");

                    if (publisher != null && (publisher.Contains("Blizzard Entertainment") || publisher.Contains("Activision")))
                    {
                        // Filter out Battle.net app itself and entries missing DisplayName/InstallLocation
                        if (string.IsNullOrWhiteSpace(displayName) || displayName == "Battle.net" || string.IsNullOrEmpty(installLoc))
                            continue;

                        string exeName = "unknown.exe";

                        // Use lookup table
                        if (_knownExecutables.TryGetValue(displayName, out string knownExe))
                        {
                            exeName = knownExe;
                        }
                        else
                        {
                            // Fallback heuristic if unknown
                            exeName = FindExecutable(installLoc) ?? "unknown.exe";
                        }

                        games.Add(new GameInstall
                        {
                            Platform = "Battle.net",
                            Name = displayName,
                            InstallPath = installLoc,
                            ExeName = exeName
                        });
                    }
                }
            }
            catch { /* Ignore registry permission errors */ }

            return games;
        }

        private string FindExecutable(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    var files = Directory.GetFiles(path, "*.exe");
                    long largest = 0;
                    string best = null;
                    foreach (var f in files)
                    {
                        string name = Path.GetFileName(f).ToLower();
                        if (name.Contains("launcher") || name.Contains("crash") || name.Contains("error")) continue;

                        long size = new FileInfo(f).Length;
                        if (size > largest)
                        {
                            largest = size;
                            best = Path.GetFileName(f);
                        }
                    }
                    return best;
                }
            }
            catch { }
            return null;
        }
    }
}
