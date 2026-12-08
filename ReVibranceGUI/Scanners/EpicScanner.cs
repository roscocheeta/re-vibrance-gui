#pragma warning disable CS8600, CS8604, CS8603, CS8601
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using ReVibranceGUI.Services;

namespace ReVibranceGUI.Scanners
{
    public class EpicScanner : IGameScanner
    {
        private readonly IRegistryReader _registry;
        private readonly string? _manifestPathOverride;

        public EpicScanner() : this(WindowsRegistryReader.Instance, null) { }

        internal EpicScanner(IRegistryReader registry, string? manifestPathOverride = null)
        {
            _registry = registry;
            _manifestPathOverride = manifestPathOverride;
        }
        public IEnumerable<GameInstall> Scan()
        {
            var games = new List<GameInstall>();
            string manifestPath = GetManifestPath();

            if (string.IsNullOrEmpty(manifestPath) || !Directory.Exists(manifestPath))
            {
                return games;
            }

            var itemFiles = Directory.GetFiles(manifestPath, "*.item");
            foreach (var file in itemFiles)
            {
                var game = ParseItemFile(file);
                if (game != null)
                {
                    games.Add(game);
                }
            }

            return games;
        }

        private string GetManifestPath()
        {
            if (!string.IsNullOrEmpty(_manifestPathOverride))
            {
                return _manifestPathOverride;
            }

            try
            {
                // Try 64-bit hive first
                string hklmPath = _registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher", "AppDataPath");
                if (!string.IsNullOrEmpty(hklmPath))
                {
                    return Path.Combine(hklmPath, "Manifests");
                }

                // Try Current User hive
                string hkcuPath = _registry.GetValue(RegistryHive.CurrentUser, @"Software\Epic Games\EpicGamesLauncher", "AppDataPath");
                if (!string.IsNullOrEmpty(hkcuPath))
                {
                    return Path.Combine(hkcuPath, "Data", "Manifests");
                }
            }
            catch { /* Ignore registry errors */ }

            // Fallback
            return @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
        }

        private GameInstall ParseItemFile(string filePath)
        {
            try
            {
                string json = File.ReadAllText(filePath);
                using (JsonDocument doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;

                    // Epic items are somewhat messy. We need to check if it's an actual game and not a redistributable/DLC.
                    if (root.TryGetProperty("bIsApplication", out var isApp) && isApp.GetBoolean() == true)
                    {
                        string displayName = root.TryGetProperty("DisplayName", out var nameProp) ? nameProp.GetString() : "Unknown Epic Game";
                        string installLoc = root.TryGetProperty("InstallLocation", out var locProp) ? locProp.GetString() : "";
                        string exeName = root.TryGetProperty("LaunchExecutable", out var exeProp) ? exeProp.GetString() : "";

                        if (!string.IsNullOrEmpty(installLoc))
                        {
                            // LaunchExecutable is sometimes a relative path like "ShooterGame/Binaries/Win64/VALORANT-Win64-Shipping.exe"
                            // We just want the executable name.
                            if (!string.IsNullOrEmpty(exeName))
                            {
                                exeName = Path.GetFileName(exeName);
                            }

                            return new GameInstall
                            {
                                Platform = "Epic",
                                Name = displayName,
                                InstallPath = installLoc,
                                ExeName = exeName
                            };
                        }
                    }
                }
            }
            catch { /* Ignore parse errors */ }

            return null;
        }
    }
}
