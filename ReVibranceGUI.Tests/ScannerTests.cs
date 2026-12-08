using System.IO;
using Microsoft.Win32;
using ReVibranceGUI.Models;
using ReVibranceGUI.Scanners;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

public class ScannerTests
{
    private sealed class FakeRegistryReader : IRegistryReader
    {
        private readonly Dictionary<(RegistryHive, string, string), string> _values = new();
        private readonly Dictionary<(RegistryHive, string), List<string>> _subKeys = new();

        public void SetValue(RegistryHive hive, string path, string name, string value)
        {
            _values[(hive, path.ToLowerInvariant(), name.ToLowerInvariant())] = value;
        }

        public void AddSubKey(RegistryHive hive, string parentPath, string subKeyName)
        {
            var key = (hive, parentPath.ToLowerInvariant());
            if (!_subKeys.TryGetValue(key, out var list))
            {
                list = new List<string>();
                _subKeys[key] = list;
            }
            if (!list.Contains(subKeyName)) list.Add(subKeyName);
        }

        public string? GetValue(RegistryHive hive, string subKeyPath, string valueName)
        {
            return _values.TryGetValue((hive, subKeyPath.ToLowerInvariant(), valueName.ToLowerInvariant()), out var val)
                ? val
                : null;
        }

        public string[] GetSubKeyNames(RegistryHive hive, string subKeyPath)
        {
            return _subKeys.TryGetValue((hive, subKeyPath.ToLowerInvariant()), out var list)
                ? list.ToArray()
                : Array.Empty<string>();
        }
    }

    [Fact]
    public void SteamScanner_MultiLibraryKnownSubfolderAndHeuristic_DiscoversGames()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ReVibrance_Steam_{Guid.NewGuid():N}");
        try
        {
            string mainSteam = Path.Combine(tempRoot, "Steam");
            string lib2 = Path.Combine(tempRoot, "SteamLibrary2");
            Directory.CreateDirectory(Path.Combine(mainSteam, "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64"));
            Directory.CreateDirectory(Path.Combine(lib2, "steamapps", "common", "IndieGame", "Binaries"));

            // libraryfolders.vdf pointing to second library
            string escapedLib2 = lib2.Replace("\\", "\\\\");
            File.WriteAllText(
                Path.Combine(mainSteam, "steamapps", "libraryfolders.vdf"),
                $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{mainSteam.Replace("\\", "\\\\")}\" }} \"1\" {{ \"path\" \"{escapedLib2}\" }} }}");

            // Known game (CS2) whose exe sits in nested subfolder game/bin/win64/cs2.exe
            string cs2Exe = Path.Combine(mainSteam, "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64", "cs2.exe");
            File.WriteAllBytes(cs2Exe, new byte[2048]);
            File.WriteAllText(
                Path.Combine(mainSteam, "steamapps", "appmanifest_730.acf"),
                "\"AppState\" { \"name\" \"Counter-Strike 2\" \"installdir\" \"Counter-Strike Global Offensive\" }");

            // Unknown game in second library: should skip CrashHandler.exe (larger) and pick IndieMain.exe
            string indieDir = Path.Combine(lib2, "steamapps", "common", "IndieGame", "Binaries");
            File.WriteAllBytes(Path.Combine(indieDir, "CrashHandler.exe"), new byte[9000]);
            File.WriteAllBytes(Path.Combine(indieDir, "small.exe"), new byte[100]);
            File.WriteAllBytes(Path.Combine(indieDir, "IndieMain.exe"), new byte[4096]);
            File.WriteAllText(
                Path.Combine(lib2, "steamapps", "appmanifest_999.acf"),
                "\"AppState\" { \"name\" \"Indie Game\" \"installdir\" \"IndieGame\" }");

            var reg = new FakeRegistryReader();
            reg.SetValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath", mainSteam.Replace('\\', '/'));

            var scanner = new SteamScanner(reg);
            var games = scanner.Scan().ToList();

            Assert.Equal(2, games.Count);

            var cs2 = Assert.Single(games, g => g.Name == "Counter-Strike 2");
            Assert.Equal("cs2.exe", cs2.ExeName);
            Assert.Equal(cs2Exe, cs2.ExePath);

            var indie = Assert.Single(games, g => g.Name == "Indie Game");
            Assert.Equal("IndieMain.exe", indie.ExeName);
            Assert.EndsWith("IndieMain.exe", indie.ExePath);

            // Chain into GameProfileFactory E2E
            var profile = GameProfileFactory.Create(
                GameProfileFactory.FormatScanLabel(cs2.Platform, cs2.Name, cs2.ExeName),
                cs2.ExeName,
                cs2.ExePath,
                loadIcon: false);
            Assert.Equal("[Steam] Counter-Strike 2 (cs2.exe)", profile.DisplayName);
            Assert.Equal("cs2.exe", profile.ExeName);
            Assert.Equal(cs2Exe, profile.ExePath);
            Assert.True(GameProfileFactory.ContainsExe(new[] { profile }, "CS2.EXE"));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void EpicScanner_ParsesValidApplications_AndSkipsNonApplications()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ReVibrance_Epic_{Guid.NewGuid():N}");
        try
        {
            string manifests = Path.Combine(tempRoot, "Manifests");
            Directory.CreateDirectory(manifests);

            File.WriteAllText(Path.Combine(manifests, "game.item"), """
            {
              "bIsApplication": true,
              "DisplayName": "Fortnite",
              "InstallLocation": "C:\\Games\\Fortnite",
              "LaunchExecutable": "FortniteGame/Binaries/Win64/FortniteClient-Win64-Shipping.exe"
            }
            """);

            File.WriteAllText(Path.Combine(manifests, "dlc.item"), """
            {
              "bIsApplication": false,
              "DisplayName": "Some DLC",
              "InstallLocation": "C:\\Games\\DLC",
              "LaunchExecutable": "dlc.exe"
            }
            """);

            File.WriteAllText(Path.Combine(manifests, "corrupt.item"), "{ broken json");

            var reg = new FakeRegistryReader();
            reg.SetValue(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher", "AppDataPath", tempRoot);

            var scanner = new EpicScanner(reg);
            var games = scanner.Scan().ToList();

            var game = Assert.Single(games);
            Assert.Equal("Epic", game.Platform);
            Assert.Equal("Fortnite", game.Name);
            Assert.Equal("FortniteClient-Win64-Shipping.exe", game.ExeName);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void BlizzardScanner_HandlesKnownGamesNullDisplayNameAndBattleNetSkip()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ReVibrance_Blizz_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempRoot);
            File.WriteAllBytes(Path.Combine(tempRoot, "CustomGame.exe"), new byte[2048]);
            File.WriteAllBytes(Path.Combine(tempRoot, "BlizzardError.exe"), new byte[9999]);

            const string uninstall = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
            var reg = new FakeRegistryReader();

            // Null DisplayName (previously threw ArgumentNullException and aborted loop!)
            reg.AddSubKey(RegistryHive.LocalMachine, uninstall, "NullNameEntry");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\NullNameEntry", "Publisher", "Blizzard Entertainment");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\NullNameEntry", "InstallLocation", tempRoot);

            // Battle.net launcher itself (must be skipped)
            reg.AddSubKey(RegistryHive.LocalMachine, uninstall, "BattleNet");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\BattleNet", "Publisher", "Blizzard Entertainment");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\BattleNet", "DisplayName", "Battle.net");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\BattleNet", "InstallLocation", tempRoot);

            // Known game
            reg.AddSubKey(RegistryHive.LocalMachine, uninstall, "Overwatch");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\Overwatch", "Publisher", "Blizzard Entertainment");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\Overwatch", "DisplayName", "Overwatch");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\Overwatch", "InstallLocation", tempRoot);

            // Unknown Activision game using heuristic fallback
            reg.AddSubKey(RegistryHive.LocalMachine, uninstall, "CustomTitle");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\CustomTitle", "Publisher", "Activision");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\CustomTitle", "DisplayName", "Custom Title");
            reg.SetValue(RegistryHive.LocalMachine, $@"{uninstall}\CustomTitle", "InstallLocation", tempRoot);

            var scanner = new BlizzardScanner(reg);
            var games = scanner.Scan().ToList();

            Assert.Equal(2, games.Count);
            Assert.Contains(games, g => g.Name == "Overwatch" && g.ExeName == "Overwatch.exe");
            Assert.Contains(games, g => g.Name == "Custom Title" && g.ExeName == "CustomGame.exe");
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void GogScanner_ReadsValidEntriesAndSkipsIncomplete()
    {
        const string gog = @"SOFTWARE\WOW6432Node\GOG.com\Games";
        var reg = new FakeRegistryReader();

        reg.AddSubKey(RegistryHive.LocalMachine, gog, "1207658924");
        reg.SetValue(RegistryHive.LocalMachine, $@"{gog}\1207658924", "GAMENAME", "The Witcher 3");
        reg.SetValue(RegistryHive.LocalMachine, $@"{gog}\1207658924", "PATH", @"C:\GOG\Witcher3");
        reg.SetValue(RegistryHive.LocalMachine, $@"{gog}\1207658924", "EXEFILE", @"bin\x64\witcher3.exe");

        reg.AddSubKey(RegistryHive.LocalMachine, gog, "Incomplete");
        reg.SetValue(RegistryHive.LocalMachine, $@"{gog}\Incomplete", "GAMENAME", "MissingExe");

        var scanner = new GOGScanner(reg);
        var games = scanner.Scan().ToList();

        var game = Assert.Single(games);
        Assert.Equal("GOG", game.Platform);
        Assert.Equal("The Witcher 3", game.Name);
        Assert.Equal("witcher3.exe", game.ExeName);
    }

    [Theory]
    [InlineData("[Steam] Counter-Strike 2 (cs2.exe)", "cs2.exe")]
    [InlineData("Notepad (notepad.exe)", "notepad.exe")]
    [InlineData("plain.exe", "plain.exe")]
    public void GameProfileFactory_ExtractExeName_HandlesFormattedAndPlainLabels(string label, string expected)
    {
        Assert.Equal(expected, GameProfileFactory.ExtractExeName(label));
    }
}
