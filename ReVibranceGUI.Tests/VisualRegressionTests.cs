using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReVibranceGUI.Models;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

/// <summary>
/// Offscreen WPF visual regression tests that render MainWindow in Light, Dark, and UpdateBanner
/// states to PNG via RenderTargetBitmap and compare against committed golden baselines in
/// ReVibranceGUI.Tests/VisualBaselines/.
///
/// Set UPDATE_VISUAL_BASELINES=1 to regenerate baselines after intentional UI changes.
/// </summary>
[Trait("Category", "LocalE2E")]
[Trait("Category", "VisualRegression")]
public class VisualRegressionTests
{
    private const int RenderWidth = 520;
    private const int RenderHeight = 850;
    private const int ChannelTolerance = 12;
    private const double MaxAllowedDiffPercent = 1.0;

    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static string BaselinesDir =>
        Path.Combine(RepoRoot, "ReVibranceGUI.Tests", "VisualBaselines");

    private static string DiffsDir =>
        Path.Combine(RepoRoot, "TestResults", "VisualDiffs");

    [Fact]
    public void VisualRegression_DarkTheme_DefaultLayout_MatchesBaseline()
    {
        VerifyVisualSnapshot("MainWindow_Dark_Default.png", isDark: true, showUpdateBanner: false);
    }

    [Fact]
    public void VisualRegression_LightTheme_DefaultLayout_MatchesBaseline()
    {
        VerifyVisualSnapshot("MainWindow_Light_Default.png", isDark: false, showUpdateBanner: false);
    }

    [Fact]
    public void VisualRegression_DarkTheme_UpdateBannerVisible_MatchesBaseline()
    {
        VerifyVisualSnapshot("MainWindow_Dark_UpdateBanner.png", isDark: true, showUpdateBanner: true);
    }

    private static void VerifyVisualSnapshot(string baselineFileName, bool isDark, bool showUpdateBanner)
    {
        byte[] actualPng = RenderMainWindowPng(isDark, showUpdateBanner);
        Directory.CreateDirectory(BaselinesDir);
        string baselinePath = Path.Combine(BaselinesDir, baselineFileName);

        bool updateMode = string.Equals(
            Environment.GetEnvironmentVariable("UPDATE_VISUAL_BASELINES"),
            "1",
            StringComparison.OrdinalIgnoreCase);

        if (updateMode || !File.Exists(baselinePath))
        {
            if (!updateMode)
            {
                Assert.Fail($"Missing visual baseline '{baselinePath}'. Run with UPDATE_VISUAL_BASELINES=1 to generate baselines.");
            }

            File.WriteAllBytes(baselinePath, actualPng);
            return;
        }

        byte[] expectedPng = File.ReadAllBytes(baselinePath);
        var (diffPercent, actualWidth, actualHeight, expectedWidth, expectedHeight, diffPng) =
            ComparePngs(expectedPng, actualPng);

        Assert.Equal(expectedWidth, actualWidth);
        Assert.Equal(expectedHeight, actualHeight);

        if (diffPercent > MaxAllowedDiffPercent)
        {
            Directory.CreateDirectory(DiffsDir);
            string baseName = Path.GetFileNameWithoutExtension(baselineFileName);
            string actualOut = Path.Combine(DiffsDir, $"{baseName}.actual.png");
            string diffOut = Path.Combine(DiffsDir, $"{baseName}.diff.png");
            File.WriteAllBytes(actualOut, actualPng);
            File.WriteAllBytes(diffOut, diffPng);

            Assert.Fail(
                $"Visual regression detected for '{baselineFileName}': {diffPercent:F2}% of pixels differed " +
                $"(max allowed {MaxAllowedDiffPercent:F2}%). Actual and diff images saved to '{DiffsDir}'.");
        }
    }

    private static byte[] RenderMainWindowPng(bool isDark, bool showUpdateBanner)
    {
        Exception? threadEx = null;
        byte[]? resultPng = null;

        var staThread = new Thread(() =>
        {
            string tempAppData = Path.Combine(Path.GetTempPath(), $"ReVibrance_VisReg_{Guid.NewGuid():N}");
            string? prevAppDataEnv = Environment.GetEnvironmentVariable("REVIBRANCE_APPDATA_DIR");
            try
            {
                Directory.CreateDirectory(tempAppData);
                Environment.SetEnvironmentVariable("REVIBRANCE_APPDATA_DIR", tempAppData);

                // Ensure pack:// resource URIs resolve against ReVibranceGUI assembly
                if (System.Windows.Application.Current == null)
                {
                    if (System.Windows.Application.ResourceAssembly == null)
                    {
                        System.Windows.Application.ResourceAssembly = typeof(MainWindow).Assembly;
                    }
                    _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }

                string themeFile = Path.Combine(
                    RepoRoot, "ReVibranceGUI", "Themes", isDark ? "DarkTheme.xaml" : "LightTheme.xaml");
                var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themeFile));

                System.Windows.Application.Current!.Resources.MergedDictionaries.Clear();
                System.Windows.Application.Current.Resources.MergedDictionaries.Add(themeDict);

                var window = new MainWindow(isStartup: false, new NoOpUpdateService())
                {
                    Width = RenderWidth,
                    Height = RenderHeight
                };

                // Seed deterministic UI state so snapshots are 100% reproducible across machines
                window.TargetProcesses.Clear();
                window.TargetProcesses.Add(new GameProfile
                {
                    DisplayName = "[Steam] Counter-Strike 2 (cs2.exe)",
                    ExeName = "cs2.exe",
                    VibranceLevel = 90,
                    TargetDisplay = "Primary",
                    IsRunning = true
                });
                window.TargetProcesses.Add(new GameProfile
                {
                    DisplayName = "[Manual] VALORANT-Win64-Shipping.exe",
                    ExeName = "VALORANT-Win64-Shipping.exe",
                    VibranceLevel = 80,
                    TargetDisplay = "All",
                    IsRunning = false
                });

                window.HardwareText.Text = "NVIDIA GeForce RTX 4080";
                window.VersionText.Text = "v1.0.9";
                window.WindowsVibranceSlider.Value = 50;
                window.WindowsVibranceValue.Text = "50%";
                window.RunOnStartupCheckBox.IsChecked = false;
                window.AutoStartMonitoringCheckBox.IsChecked = false;
                window.MinimizeToTrayCheckBox.IsChecked = true;
                window.EnablePauseHotkeyCheckBox.IsChecked = false;
                window.ThemeDarkBtn.IsChecked = isDark;
                window.ThemeLightBtn.IsChecked = !isDark;
                window.ThemeAutoBtn.IsChecked = false;

                if (showUpdateBanner)
                {
                    window.UpdateBannerTitle.Text = "🚀 Update Available: v1.1.0";
                    window.UpdateBannerNotes.Text = "Added profile sharing and visual regression UI tests.";
                    window.UpdateBanner.Visibility = Visibility.Visible;
                    window.UpdateTextBlock.Visibility = Visibility.Visible;
                }

                // Render window content container into a deterministic 520x850 visual
                // preserving Window's DataContext, Foreground, FontFamily, and FontSize.
                var hostBorder = new System.Windows.Controls.Border
                {
                    Width = RenderWidth,
                    Height = RenderHeight,
                    DataContext = window,
                    Background = (System.Windows.Media.Brush)themeDict["WindowBackground"]
                };
                System.Windows.Documents.TextElement.SetForeground(hostBorder, (System.Windows.Media.Brush)themeDict["TextForeground"]);
                System.Windows.Documents.TextElement.SetFontFamily(hostBorder, window.FontFamily);
                System.Windows.Documents.TextElement.SetFontSize(hostBorder, window.FontSize);

                var rootContent = (UIElement)window.Content;
                window.Content = null;
                hostBorder.Child = rootContent;

                hostBorder.Measure(new System.Windows.Size(RenderWidth, RenderHeight));
                hostBorder.Arrange(new Rect(0, 0, RenderWidth, RenderHeight));
                hostBorder.UpdateLayout();

                var rtb = new RenderTargetBitmap(RenderWidth, RenderHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(hostBorder);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                resultPng = ms.ToArray();

                window.Close();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                Environment.SetEnvironmentVariable("REVIBRANCE_APPDATA_DIR", prevAppDataEnv);
                if (Directory.Exists(tempAppData))
                {
                    try { Directory.Delete(tempAppData, recursive: true); } catch { }
                }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(20)), "Visual regression STA render thread timed out");

        Assert.Null(threadEx);
        Assert.NotNull(resultPng);
        return resultPng!;
    }

    private static (double DiffPercent, int ActualW, int ActualH, int ExpectedW, int ExpectedH, byte[] DiffPng)
        ComparePngs(byte[] expectedPng, byte[] actualPng)
    {
        var expectedFrame = DecodeToPbgra32(expectedPng);
        var actualFrame = DecodeToPbgra32(actualPng);

        int ew = expectedFrame.PixelWidth, eh = expectedFrame.PixelHeight;
        int aw = actualFrame.PixelWidth, ah = actualFrame.PixelHeight;
        if (ew != aw || eh != ah)
        {
            return (100.0, aw, ah, ew, eh, actualPng);
        }

        int stride = ew * 4;
        byte[] expPixels = new byte[eh * stride];
        byte[] actPixels = new byte[ah * stride];
        byte[] diffPixels = new byte[eh * stride];
        expectedFrame.CopyPixels(expPixels, stride, 0);
        actualFrame.CopyPixels(actPixels, stride, 0);

        int diffCount = 0;
        int totalPixels = ew * eh;

        for (int i = 0; i < expPixels.Length; i += 4)
        {
            int db = Math.Abs(expPixels[i] - actPixels[i]);
            int dg = Math.Abs(expPixels[i + 1] - actPixels[i + 1]);
            int dr = Math.Abs(expPixels[i + 2] - actPixels[i + 2]);

            if (db > ChannelTolerance || dg > ChannelTolerance || dr > ChannelTolerance)
            {
                diffCount++;
                // Highlight differing pixel in bright magenta
                diffPixels[i] = 255;
                diffPixels[i + 1] = 0;
                diffPixels[i + 2] = 255;
                diffPixels[i + 3] = 255;
            }
            else
            {
                // Dimmed copy of actual pixel for context
                diffPixels[i] = (byte)(actPixels[i] / 3);
                diffPixels[i + 1] = (byte)(actPixels[i + 1] / 3);
                diffPixels[i + 2] = (byte)(actPixels[i + 2] / 3);
                diffPixels[i + 3] = 255;
            }
        }

        var diffBmp = BitmapSource.Create(ew, eh, 96, 96, PixelFormats.Pbgra32, null, diffPixels, stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(diffBmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);

        double diffPercent = (double)diffCount / totalPixels * 100.0;
        return (diffPercent, aw, ah, ew, eh, ms.ToArray());
    }

    private static FormatConvertedBitmap DecodeToPbgra32(byte[] pngBytes)
    {
        using var ms = new MemoryStream(pngBytes);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Pbgra32, null, 0);
    }

    private sealed class NoOpUpdateService : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync(Version currentVersion, CancellationToken ct = default)
            => Task.FromResult<UpdateInfo?>(null);

        public Task<string> DownloadAndPrepareUpdateAsync(UpdateInfo update, string? baseUpdatesDir = null, IProgress<UpdateProgress>? progress = null, CancellationToken ct = default)
            => Task.FromResult(string.Empty);

        public void ApplyUpdateAndRestart(string stagingDir, string? targetDir = null, string? exeName = null) { }
    }
}
