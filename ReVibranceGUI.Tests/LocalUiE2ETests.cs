using System.Diagnostics;
using System.IO;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using ReVibranceGUI.Models;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

/// <summary>
/// Interactive desktop UI & visual E2E tests.
/// Tagged with Category=LocalE2E so headless Session 0 CI runners exclude them via
/// `--filter "Category!=LocalE2E"`, while local developers can run them directly on Windows 11.
/// </summary>
[Trait("Category", "LocalE2E")]
public class LocalUiE2ETests
{
    private static string ResolveAppExecutablePath()
    {
        // Locate the built ReVibranceGUI.exe alongside the test assembly output
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, "ReVibranceGUI.exe");
        if (File.Exists(direct)) return direct;

        throw new FileNotFoundException($"Could not locate ReVibranceGUI.exe in {baseDir}. Build the solution first.");
    }

    private static FlaUI.Core.Application LaunchIsolatedApp(string tempAppData, string tempLocalAppData, string instanceId)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveAppExecutablePath(),
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        psi.Environment["APPDATA"] = tempAppData;
        psi.Environment["LOCALAPPDATA"] = tempLocalAppData;
        psi.Environment["REVIBRANCE_APPDATA_DIR"] = tempAppData;
        psi.Environment["REVIBRANCE_INSTANCE_ID"] = instanceId;

        return FlaUI.Core.Application.Launch(psi);
    }

    private static Window WaitForMainWindow(FlaUI.Core.Application app, UIA3Automation automation)
    {
        var window = FlaUI.Core.Tools.Retry.WhileNull(
            () => app.GetAllTopLevelWindows(automation).FirstOrDefault(w => w.Title == "ReVibranceGUI"),
            TimeSpan.FromSeconds(10)).Result;
        Assert.NotNull(window);
        return window!;
    }

    private static void SafeClose(FlaUI.Core.Application? app)
    {
        if (app == null) return;
        try
        {
            if (!app.HasExited)
            {
                app.Close();
                using var proc = Process.GetProcessById(app.ProcessId);
                if (!proc.WaitForExit(3000))
                {
                    app.Kill();
                    proc.WaitForExit(3000);
                }
            }
        }
        catch
        {
            try { app.Kill(); } catch { }
        }
        finally
        {
            app.Dispose();
        }
    }

    [Fact]
    public void LaunchAndThemeSwitch_PersistsSelectedThemeAcrossRestart()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ReVibrance_UIE2E_{Guid.NewGuid():N}");
        string appData = Path.Combine(tempRoot, "AppData");
        string localAppData = Path.Combine(tempRoot, "LocalAppData");
        Directory.CreateDirectory(appData);
        Directory.CreateDirectory(localAppData);

        string instanceId = $"ui{Guid.NewGuid():N}";
        FlaUI.Core.Application? app1 = null;
        FlaUI.Core.Application? app2 = null;

        try
        {
            app1 = LaunchIsolatedApp(appData, localAppData, instanceId);
            using (var automation = new UIA3Automation())
            {
                var window = WaitForMainWindow(app1, automation);
                Assert.Equal("ReVibranceGUI", window.Title);

                var lightBtn = FlaUI.Core.Tools.Retry.WhileNull(
                    () => window.FindFirstDescendant(cf => cf.ByAutomationId("ThemeLightBtn"))?.AsRadioButton(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(lightBtn);
                lightBtn!.Patterns.SelectionItem.Pattern.Select();

                // Allow debounced save (750ms) before closing
                Thread.Sleep(900);
            }

            SafeClose(app1);
            app1 = null;

            string settingsFile = Path.Combine(appData, "ReVibranceGUI", "settings.json");
            Assert.True(File.Exists(settingsFile), "settings.json was not persisted on exit");
            var saved = SettingsManager.Load(settingsFile);
            Assert.Equal("Light", saved.Theme);

            // Relaunch and confirm Light theme is restored
            app2 = LaunchIsolatedApp(appData, localAppData, instanceId);
            using (var automation = new UIA3Automation())
            {
                var window = WaitForMainWindow(app2, automation);

                var lightBtn = FlaUI.Core.Tools.Retry.WhileNull(
                    () => window.FindFirstDescendant(cf => cf.ByAutomationId("ThemeLightBtn"))?.AsRadioButton(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(lightBtn);
                Assert.True(lightBtn!.IsChecked);
                window.Close();
            }
        }
        finally
        {
            SafeClose(app1);
            SafeClose(app2);
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public void GameProfileCard_ExpandAdvancedAndRemove_PersistsToSettings()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ReVibrance_CardE2E_{Guid.NewGuid():N}");
        string appData = Path.Combine(tempRoot, "AppData");
        string localAppData = Path.Combine(tempRoot, "LocalAppData");
        Directory.CreateDirectory(appData);
        Directory.CreateDirectory(localAppData);

        string settingsFile = Path.Combine(appData, "ReVibranceGUI", "settings.json");
        var seed = new AppSettings { Theme = "Dark" };
        seed.GameProfiles.Add(new GameProfile
        {
            DisplayName = "[Steam] Counter-Strike 2 (cs2.exe)",
            ExeName = "cs2.exe",
            VibranceLevel = 85,
            TargetDisplay = "Primary"
        });
        SettingsManager.Save(seed, settingsFile);

        string instanceId = $"card{Guid.NewGuid():N}";
        FlaUI.Core.Application? app = null;

        try
        {
            app = LaunchIsolatedApp(appData, localAppData, instanceId);
            using (var automation = new UIA3Automation())
            {
                var window = WaitForMainWindow(app, automation);

                var listBox = FlaUI.Core.Tools.Retry.WhileNull(
                    () => window.FindFirstDescendant(cf => cf.ByAutomationId("ProcessListBox"))?.AsListBox(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(listBox);
                Assert.Single(listBox!.Items);

                var card = listBox.Items[0];
                var advToggle = FlaUI.Core.Tools.Retry.WhileNull(
                    () => card.FindFirstDescendant(cf =>
                        cf.ByAutomationId("AdvancedSettingsToggle")
                          .Or(cf.ByAutomationId("AdvToggle"))
                          .Or(cf.ByName("Advanced Settings")))?.AsToggleButton(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(advToggle);
                advToggle!.Patterns.Toggle.Pattern.Toggle();

                var resCheck = FlaUI.Core.Tools.Retry.WhileNull(
                    () => card.FindFirstDescendant(cf =>
                        cf.ByAutomationId("CustomResolutionCheckBox")
                          .Or(cf.ByAutomationId("ResCheck"))
                          .Or(cf.ByName("Custom Resolution")))?.AsCheckBox(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(resCheck);

                var removeBtn = FlaUI.Core.Tools.Retry.WhileNull(
                    () => card.FindFirstDescendant(cf =>
                        cf.ByAutomationId("RemoveGameButton")
                          .Or(cf.ByName("Remove Game")))?.AsButton(),
                    TimeSpan.FromSeconds(5)).Result;
                Assert.NotNull(removeBtn);
                removeBtn!.Invoke();

                Thread.Sleep(900);
            }

            SafeClose(app);
            app = null;

            var reloaded = SettingsManager.Load(settingsFile);
            Assert.Empty(reloaded.GameProfiles);
        }
        finally
        {
            SafeClose(app);
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public void VisualThemes_DarkAndLightDictionaries_LoadWithDistinctContrastingPalettes()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string darkPath = Path.Combine(repoRoot, "ReVibranceGUI", "Themes", "DarkTheme.xaml");
        string lightPath = Path.Combine(repoRoot, "ReVibranceGUI", "Themes", "LightTheme.xaml");

        Assert.True(File.Exists(darkPath), $"Missing {darkPath}");
        Assert.True(File.Exists(lightPath), $"Missing {lightPath}");

        var darkDict = (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Parse(File.ReadAllText(darkPath));
        var lightDict = (System.Windows.ResourceDictionary)System.Windows.Markup.XamlReader.Parse(File.ReadAllText(lightPath));

        var darkBg = Assert.IsType<System.Windows.Media.SolidColorBrush>(darkDict["WindowBackground"]).Color;
        var lightBg = Assert.IsType<System.Windows.Media.SolidColorBrush>(lightDict["WindowBackground"]).Color;

        double darkLum = (0.299 * darkBg.R) + (0.587 * darkBg.G) + (0.114 * darkBg.B);
        double lightLum = (0.299 * lightBg.R) + (0.587 * lightBg.G) + (0.114 * lightBg.B);

        Assert.True(lightLum > darkLum + 150.0, $"Expected Light WindowBackground ({lightLum:F1}) to strongly contrast Dark ({darkLum:F1})");
        Assert.True(darkDict.Contains("TextForeground") && lightDict.Contains("TextForeground"));
        Assert.True(darkDict.Contains("SectionBackground") && lightDict.Contains("SectionBackground"));
    }
}
