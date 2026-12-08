using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using ReVibranceGUI.AMD;
using ReVibranceGUI.Helpers;
using ReVibranceGUI.Models;
using ReVibranceGUI.Services;
using vibrance.GUI.AMD.vendor;
using Xunit;

namespace ReVibranceGUI.Tests;

public class ServiceAndHelperTests
{
    [Fact]
    public void Logger_SanitizesControlChars_FormatsExceptions_AndRotatesOver1MB()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ReVibrance_Log_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string logFile = Path.Combine(tempDir, "app.log");
        string rotatedFile = logFile + ".1";

        try
        {
            Logger.SetLogFile(logFile);
            Logger.Info("Hello\r\nInjected\tLine");
            Logger.Warn("Warning message");
            Logger.Error("Failure occurred", new InvalidOperationException("Boom"));

            string content = File.ReadAllText(logFile);
            Assert.Contains("HelloInjectedLine", content);
            Assert.DoesNotContain("\r\nInjected", content);
            Assert.Contains("[WARN] Warning message", content);
            Assert.Contains("[ERROR] Failure occurred", content);
            Assert.Contains("InvalidOperationException: Boom", content);

            // Seed > 1 MB to trigger rotation on next write
            File.WriteAllText(logFile, new string('A', (1024 * 1024) + 64));
            Logger.Info("Post-rotation entry");

            Assert.True(File.Exists(rotatedFile));
            string postRotate = File.ReadAllText(logFile);
            Assert.Contains("Post-rotation entry", postRotate);
            Assert.True(new FileInfo(logFile).Length < 1024);
        }
        finally
        {
            Logger.SetLogFile(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ReVibranceGUI", "logs", "app.log"));
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public void GameProfile_RaisesPropertyChangedForAllMutableProperties()
    {
        var profile = new GameProfile();
        var raised = new List<string?>();
        profile.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        profile.DisplayName = "CS2";
        profile.ExeName = "cs2.exe";
        profile.ExePath = @"C:\Games\cs2.exe";
        profile.VibranceLevel = 80;
        profile.TargetDisplay = "All";
        profile.ChangeResolution = true;
        profile.TargetResolution = "1280 x 960 @ 144 Hz";
        profile.IsRunning = true;

        Assert.Contains(nameof(GameProfile.VibranceLevel), raised);
        Assert.Contains(nameof(GameProfile.TargetDisplay), raised);
        Assert.Contains(nameof(GameProfile.ChangeResolution), raised);
        Assert.Contains(nameof(GameProfile.TargetResolution), raised);
        Assert.Contains(nameof(GameProfile.IsRunning), raised);
    }

    [Fact]
    public void IconHelper_HandlesNullMissingCorruptAndValidExecutable()
    {
        Assert.Null(IconHelper.GetIcon(null));
        Assert.Null(IconHelper.GetIcon(string.Empty));
        Assert.Null(IconHelper.GetIcon(@"C:\NonExistent\definitely_missing_12345.exe"));

        string corruptFile = Path.Combine(Path.GetTempPath(), $"corrupt_{Guid.NewGuid():N}.exe");
        try
        {
            File.WriteAllText(corruptFile, "not a PE binary");
            var fallbackIcon = IconHelper.GetIcon(corruptFile);
            if (fallbackIcon != null)
            {
                Assert.True(fallbackIcon.IsFrozen);
            }
        }
        finally
        {
            if (File.Exists(corruptFile)) File.Delete(corruptFile);
        }

        // Valid executable (dotnet / testhost) should return a frozen BitmapSource or null if iconless
        if (!string.IsNullOrEmpty(Environment.ProcessPath))
        {
            var icon = IconHelper.GetIcon(Environment.ProcessPath);
            if (icon != null)
            {
                Assert.True(icon.IsFrozen);
            }
        }
    }

    [Fact]
    public void GlobalHotkey_BuildModifierFlags_AlwaysIncludesModNoRepeat()
    {
        uint none = GlobalHotkey.BuildModifierFlags(ModifierKeys.None);
        Assert.Equal(GlobalHotkey.MOD_NOREPEAT, none);

        uint all = GlobalHotkey.BuildModifierFlags(
            ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Windows);
        Assert.Equal(GlobalHotkey.MOD_NOREPEAT | 1u | 2u | 4u | 8u, all);
    }

    [Fact]
    public void MainWindow_FormatReleaseNotesSnippet_FormatsAndTruncates()
    {
        Assert.Contains("newer version", MainWindow.FormatReleaseNotesSnippet(""));
        Assert.Equal(
            "What's Changed • Added auto-updater",
            MainWindow.FormatReleaseNotesSnippet("## What's Changed\n* Added auto-updater\n* Third line ignored"));

        string veryLong = new string('x', 200);
        string truncated = MainWindow.FormatReleaseNotesSnippet(veryLong);
        Assert.Equal(160, truncated.Length);
        Assert.EndsWith("...", truncated);
    }

    [Fact]
    public void StartupManager_EnableRepairAndDisable_WorksAgainstIsolatedRegistryKey()
    {
        string testKey = $@"Software\ReVibranceGUI_StartupTest_{Guid.NewGuid():N}";
        try
        {
            Assert.False(StartupManager.IsEnabled(testKey));
            Assert.Throws<InvalidOperationException>(() => StartupManager.Enable(testKey, null));

            StartupManager.Enable(testKey, @"C:\Old Path\ReVibranceGUI.dll");
            Assert.True(StartupManager.IsEnabled(testKey));

            StartupManager.RepairIfStale(testKey, @"C:\New Path\ReVibranceGUI.exe");
            using (var key = Registry.CurrentUser.OpenSubKey(testKey, writable: false))
            {
                Assert.Equal("\"C:\\New Path\\ReVibranceGUI.exe\" -startup", key?.GetValue("ReVibranceGUI"));
            }

            StartupManager.Disable(testKey);
            Assert.False(StartupManager.IsEnabled(testKey));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testKey, throwOnMissingSubKey: false);
        }
    }

    private sealed class FakeAmdAdapter : IAmdAdapter
    {
        public bool Available { get; set; } = true;
        public List<string> Names { get; set; } = new() { "AMD Radeon RX 7900 XTX" };
        public int? LastAllLevel { get; private set; }
        public (int Level, string Display)? LastDisplayCall { get; private set; }

        public bool IsAvailable() => Available;
        public void Init() { }
        public List<string> GetAdapterNames() => Names;
        public void SetSaturationOnAllDisplays(int saturation) => LastAllLevel = saturation;
        public void SetSaturationOnDisplay(int saturation, string displayName) => LastDisplayCall = (saturation, displayName);
        public void Dispose() { }
    }

    [Fact]
    public void ModernAmdVibranceProxy_TracksLastAppliedLevelAndRoutesDisplays()
    {
        var adapter = new FakeAmdAdapter();
        var displays = new[]
        {
            new DisplayDevice { DeviceName = @"\\.\DISPLAY1", DeviceString = "Monitor 1", IsPrimary = true },
            new DisplayDevice { DeviceName = @"\\.\DISPLAY2", DeviceString = "Monitor 2", IsPrimary = false }
        };

        var proxy = new ModernAmdVibranceProxy(adapter, () => displays);

        Assert.True(proxy.IsInitialized);
        Assert.False(proxy.SupportsHardwareRead);
        Assert.Equal("AMD Radeon RX 7900 XTX", proxy.GetGpuNames());
        Assert.Equal(50, proxy.GetCurrentVibranceLevel());

        proxy.SetVibranceLevel(75, "All");
        Assert.Equal(150, adapter.LastAllLevel);
        Assert.Equal(75, proxy.GetCurrentVibranceLevel());

        proxy.SetVibranceLevel(90, "Primary");
        Assert.Equal((180, @"\\.\DISPLAY1"), adapter.LastDisplayCall);
        Assert.Equal(90, proxy.GetCurrentVibranceLevel());
    }

    private sealed class FakeDisplayNativeApi : DisplayManager.IDisplayNativeApi
    {
        public List<DisplayManager.DISPLAY_DEVICE> Devices { get; } = new();
        public List<DisplayManager.DEVMODE> Modes { get; } = new();
        public DisplayManager.DEVMODE CurrentMode;
        public int TestResult { get; set; } = DisplayManager.DISP_CHANGE_SUCCESSFUL;
        public int ApplyResult { get; set; } = DisplayManager.DISP_CHANGE_SUCCESSFUL;
        public List<string?> ResetCalls { get; } = new();

        public bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DisplayManager.DISPLAY_DEVICE lpDisplayDevice, uint dwFlags)
        {
            if (iDevNum >= Devices.Count) return false;
            lpDisplayDevice = Devices[(int)iDevNum];
            return true;
        }

        public bool EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DisplayManager.DEVMODE lpDevMode)
        {
            if (iModeNum == DisplayManager.ENUM_CURRENT_SETTINGS)
            {
                lpDevMode = CurrentMode;
                return CurrentMode.dmPelsWidth > 0;
            }
            if (iModeNum < 0 || iModeNum >= Modes.Count) return false;
            lpDevMode = Modes[iModeNum];
            return true;
        }

        public int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DisplayManager.DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam)
        {
            if (dwflags == DisplayManager.CDS_TEST) return TestResult;
            if (ApplyResult == DisplayManager.DISP_CHANGE_SUCCESSFUL)
            {
                CurrentMode = lpDevMode;
            }
            return ApplyResult;
        }

        public int ChangeDisplaySettingsExReset(string? lpszDeviceName, IntPtr lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam)
        {
            ResetCalls.Add(lpszDeviceName);
            return DisplayManager.DISP_CHANGE_SUCCESSFUL;
        }
    }

    [Fact]
    public void DisplayManager_WithFakeNativeApi_EnumeratesSetsAndRestoresSafely()
    {
        var fake = new FakeDisplayNativeApi
        {
            CurrentMode = new DisplayManager.DEVMODE { dmPelsWidth = 1920, dmPelsHeight = 1080, dmDisplayFrequency = 144, dmBitsPerPel = 32 }
        };
        fake.Devices.Add(new DisplayManager.DISPLAY_DEVICE
        {
            DeviceName = @"\\.\DISPLAY1",
            DeviceString = "Primary Monitor",
            StateFlags = DisplayManager.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP | DisplayManager.DISPLAY_DEVICE_PRIMARY_DEVICE
        });
        fake.Modes.Add(new DisplayManager.DEVMODE { dmPelsWidth = 1280, dmPelsHeight = 960, dmDisplayFrequency = 144, dmBitsPerPel = 32 });
        fake.Modes.Add(new DisplayManager.DEVMODE { dmPelsWidth = 1920, dmPelsHeight = 1080, dmDisplayFrequency = 144, dmBitsPerPel = 32 });
        fake.Modes.Add(new DisplayManager.DEVMODE { dmPelsWidth = 1920, dmPelsHeight = 1080, dmDisplayFrequency = 144, dmBitsPerPel = 32 }); // dup

        try
        {
            DisplayManager.SetNativeApiForTests(fake);

            var displays = DisplayManager.GetDisplays();
            var d = Assert.Single(displays);
            Assert.Equal("Primary Monitor (Primary)", d.ToString());

            var supported = DisplayManager.GetSupportedResolutions();
            Assert.Equal(2, supported.Count);
            Assert.Equal(1920, supported[0].Width);

            var current = DisplayManager.GetCurrentResolution();
            Assert.NotNull(current);
            Assert.Equal(1920, current.Width);

            // Implausible resolution rejected
            Assert.False(DisplayManager.SetResolution(@"\\.\DISPLAY1", 10, 10, 60));

            // Already at target -> true, no reset tracked
            Assert.True(DisplayManager.SetResolution(@"\\.\DISPLAY1", 1920, 1080, 144));
            DisplayManager.RestoreAll();
            Assert.Empty(fake.ResetCalls);

            // CDS_TEST rejected -> false
            fake.TestResult = -2;
            Assert.False(DisplayManager.SetResolution(@"\\.\DISPLAY1", 1280, 960, 144));

            // Valid switch -> succeeds and RestoreAll restores only changed device
            fake.TestResult = DisplayManager.DISP_CHANGE_SUCCESSFUL;
            Assert.True(DisplayManager.SetResolution(@"\\.\DISPLAY1", 1280, 960, 144));
            DisplayManager.RestoreAll();
            Assert.Equal(new string?[] { @"\\.\DISPLAY1" }, fake.ResetCalls);

            // Subsequent RestoreAll is a no-op
            DisplayManager.RestoreAll();
            Assert.Single(fake.ResetCalls);
        }
        finally
        {
            DisplayManager.SetNativeApiForTests(null);
        }
    }
}
