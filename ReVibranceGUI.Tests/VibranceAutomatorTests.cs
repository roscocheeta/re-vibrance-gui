using ReVibranceGUI.Models;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

public class VibranceAutomatorTests
{
    [Fact]
    public void Tick_TransitionsAcrossGamesAndDesktop_AppliesOnlyOnChange()
    {
        var applied = new List<string?>();
        string? foreground = null;

        var profiles = new[]
        {
            new GameProfile { DisplayName = "CS2", ExeName = "cs2.exe", VibranceLevel = 90 },
            new GameProfile { DisplayName = "Valorant", ExeName = "VALORANT.exe", VibranceLevel = 80 }
        };

        var automator = new VibranceAutomator(
            profiles,
            p => applied.Add(p?.ExeName),
            () => foreground,
            TimeSpan.FromMilliseconds(10));

        // Null foreground is a no-op
        automator.Tick();
        Assert.Empty(applied);

        // Unmonitored desktop app is a no-op when nothing applied
        foreground = "explorer";
        automator.Tick();
        Assert.Empty(applied);

        // Focus CS2 -> applies once
        foreground = "cs2";
        automator.Tick();
        automator.Tick(); // repeated tick must be no-op
        Assert.Equal(new[] { "cs2.exe" }, applied);

        // Switch directly to Valorant -> applies Valorant
        foreground = "valorant";
        automator.Tick();
        Assert.Equal(new[] { "cs2.exe", "VALORANT.exe" }, applied);

        // Return to desktop -> reverts to null (desktop)
        foreground = "chrome";
        automator.Tick();
        automator.Tick(); // repeated desktop tick is no-op
        Assert.Equal(new string?[] { "cs2.exe", "VALORANT.exe", null }, applied);
    }

    [Fact]
    public void UpdateProfiles_UpdatesActiveGame_AndRevertsWhenRemoved()
    {
        var appliedLevels = new List<int?>();
        string? foreground = "cs2";

        var cs2 = new GameProfile { DisplayName = "CS2", ExeName = "cs2.exe", VibranceLevel = 85 };
        var automator = new VibranceAutomator(
            new[] { cs2 },
            p => appliedLevels.Add(p?.VibranceLevel),
            () => foreground,
            TimeSpan.FromMilliseconds(10));

        automator.Tick();
        Assert.Equal(new int?[] { 85 }, appliedLevels);

        // Update CS2 vibrance live -> reapplies immediately
        var cs2Updated = new GameProfile { DisplayName = "CS2", ExeName = "cs2.exe", VibranceLevel = 100 };
        automator.UpdateProfiles(new[] { cs2Updated });
        Assert.Equal(new int?[] { 85, 100 }, appliedLevels);

        // Remove CS2 while focused -> reverts to desktop (null)
        automator.UpdateProfiles(Array.Empty<GameProfile>());
        Assert.Equal(new int?[] { 85, 100, null }, appliedLevels);
    }

    [Fact]
    public void Tick_FailedApplyAndFailedRestore_RemainRetryable()
    {
        int attempt = 0;
        bool failNext = true;
        var applied = new List<string?>();
        string? foreground = "cs2";

        var profiles = new[] { new GameProfile { DisplayName = "CS2", ExeName = "cs2.exe", VibranceLevel = 95 } };
        var automator = new VibranceAutomator(
            profiles,
            p =>
            {
                attempt++;
                if (failNext) throw new InvalidOperationException("Simulated driver failure");
                applied.Add(p?.ExeName);
            },
            () => foreground,
            TimeSpan.FromMilliseconds(10));

        // First apply fails -> must NOT mark cs2 as applied
        automator.Tick();
        Assert.Equal(1, attempt);
        Assert.Empty(applied);

        // Second tick succeeds -> retries and applies cs2
        failNext = false;
        automator.Tick();
        Assert.Equal(2, attempt);
        Assert.Equal(new[] { "cs2.exe" }, applied);

        // Switch to desktop, fail restore -> must stay retryable
        foreground = "explorer";
        failNext = true;
        automator.Tick();
        Assert.Equal(3, attempt);
        Assert.Single(applied);

        // Next tick succeeds -> restores desktop
        failNext = false;
        automator.Tick();
        Assert.Equal(4, attempt);
        Assert.Equal(new string?[] { "cs2.exe", null }, applied);
    }

    [Fact]
    public async Task StartAndStop_AppliesProfileAndRevertsOnStop()
    {
        var appliedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<string?>();

        var profiles = new[] { new GameProfile { DisplayName = "CS2", ExeName = "cs2.exe", VibranceLevel = 90 } };
        var automator = new VibranceAutomator(
            profiles,
            p =>
            {
                events.Add(p?.ExeName);
                if (p != null) appliedSignal.TrySetResult(true);
            },
            () => "cs2",
            TimeSpan.FromMilliseconds(15));

        automator.Start();
        Assert.True(automator.IsRunning);

        var completed = await Task.WhenAny(appliedSignal.Task, Task.Delay(2000));
        Assert.Same(appliedSignal.Task, completed);

        automator.Stop();
        Assert.False(automator.IsRunning);
        Assert.Equal(new string?[] { "cs2.exe", null }, events);
    }
}
