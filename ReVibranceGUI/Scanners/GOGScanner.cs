#pragma warning disable CS8600, CS8604, CS8603, CS8601
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;
using ReVibranceGUI.Services;

namespace ReVibranceGUI.Scanners
{
    public class GOGScanner : IGameScanner
    {
        private const string GogGamesPath = @"SOFTWARE\WOW6432Node\GOG.com\Games";
        private readonly IRegistryReader _registry;

        public GOGScanner() : this(WindowsRegistryReader.Instance) { }

        internal GOGScanner(IRegistryReader registry)
        {
            _registry = registry;
        }

        public IEnumerable<GameInstall> Scan()
        {
            var games = new List<GameInstall>();

            try
            {
                foreach (string subkeyName in _registry.GetSubKeyNames(RegistryHive.LocalMachine, GogGamesPath))
                {
                    string subPath = $@"{GogGamesPath}\{subkeyName}";
                    string gameName = _registry.GetValue(RegistryHive.LocalMachine, subPath, "GAMENAME");
                    string path = _registry.GetValue(RegistryHive.LocalMachine, subPath, "PATH");
                    string exeFile = _registry.GetValue(RegistryHive.LocalMachine, subPath, "EXEFILE");

                    if (!string.IsNullOrEmpty(gameName) && !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(exeFile))
                    {
                        string exeName = Path.GetFileName(exeFile);
                        games.Add(new GameInstall
                        {
                            Platform = "GOG",
                            Name = gameName,
                            InstallPath = path,
                            ExeName = exeName
                        });
                    }
                }
            }
            catch { /* Ignore registry permission errors */ }

            return games;
        }
    }
}
