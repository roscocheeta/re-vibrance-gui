using System.IO;
using ReVibranceGUI.Models;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

public class ProfileSharingTests
{
    [Fact]
    public void ExportToJson_OmitsLocalExePathAndPreservesPortableFields()
    {
        var profiles = new[]
        {
            new GameProfile
            {
                DisplayName = "[Steam] Counter-Strike 2 (cs2.exe)",
                ExeName = "cs2.exe",
                ExePath = @"C:\Users\SecretUser\Games\cs2.exe",
                VibranceLevel = 92,
                TargetDisplay = "Primary",
                ChangeResolution = true,
                TargetResolution = "1280 x 960 @ 144 Hz"
            }
        };

        string json = ProfileSharingService.ExportToJson(profiles);

        Assert.DoesNotContain("SecretUser", json);
        Assert.DoesNotContain("ExePath", json);
        Assert.Contains("\"SchemaVersion\": 1", json);
        Assert.Contains("\"ExeName\": \"cs2.exe\"", json);
        Assert.Contains("\"TargetResolution\": \"1280 x 960 @ 144 Hz\"", json);
    }

    [Fact]
    public void ExportToFile_AndImportFromFile_RoundTripsAtomically()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ReVibrance_Share_{Guid.NewGuid():N}");
        string filePath = Path.Combine(tempDir, "shared-profiles.json");

        try
        {
            var original = new[]
            {
                new GameProfile
                {
                    DisplayName = "CS2",
                    ExeName = "cs2.exe",
                    VibranceLevel = 95,
                    TargetDisplay = "Primary",
                    ChangeResolution = true,
                    TargetResolution = "1280 x 960 @ 240 Hz"
                },
                new GameProfile
                {
                    DisplayName = "Valorant",
                    ExeName = "VALORANT-Win64-Shipping.exe",
                    VibranceLevel = 80,
                    TargetDisplay = "All",
                    ChangeResolution = false,
                    TargetResolution = string.Empty
                }
            };

            ProfileSharingService.ExportToFile(original, filePath);
            Assert.True(File.Exists(filePath));
            Assert.False(File.Exists(filePath + ".tmp"));

            var (imported, dropped) = ProfileSharingService.ImportFromFile(filePath);

            Assert.Equal(0, dropped);
            Assert.Equal(2, imported.Count);
            Assert.Equal("cs2.exe", imported[0].ExeName);
            Assert.Equal(95, imported[0].VibranceLevel);
            Assert.True(imported[0].ChangeResolution);
            Assert.Equal("1280 x 960 @ 240 Hz", imported[0].TargetResolution);
            Assert.Equal(string.Empty, imported[0].ExePath);
            Assert.Equal("All", imported[1].TargetDisplay);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ImportFromJson_SupportsRawArrayFormatAndSanitizesUntrustedFields()
    {
        const string rawArrayJson = """
        [
          {
            "displayName": "Valid Game",
            "exeName": "\\\\evil-server\\share\\game.exe",
            "vibranceLevel": 250,
            "targetDisplay": "InvalidDisplay",
            "changeResolution": true,
            "targetResolution": "drop table;"
          },
          {
            "displayName": "Duplicate Case",
            "exeName": "GAME.EXE",
            "vibranceLevel": 60
          },
          {
            "displayName": "Missing Exe",
            "exeName": "   ",
            "vibranceLevel": 80
          }
        ]
        """;

        var (profiles, dropped) = ProfileSharingService.ImportFromJson(rawArrayJson);

        Assert.Equal(2, dropped);
        var valid = Assert.Single(profiles);
        Assert.Equal("game.exe", valid.ExeName);
        Assert.Equal(string.Empty, valid.ExePath);
        Assert.Equal(100, valid.VibranceLevel);
        Assert.Equal("Primary", valid.TargetDisplay);
        Assert.False(valid.ChangeResolution);
        Assert.Equal(string.Empty, valid.TargetResolution);
    }

    [Fact]
    public void ImportFromJson_UnsupportedFutureSchemaVersion_ThrowsInvalidDataException()
    {
        const string futureJson = """{ "SchemaVersion": 99, "Profiles": [] }""";
        Assert.Throws<InvalidDataException>(() => ProfileSharingService.ImportFromJson(futureJson));
    }

    [Fact]
    public void ImportFromFile_ExceedingSizeLimit_ThrowsInvalidDataException()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"ReVibrance_Huge_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllBytes(tempFile, new byte[ProfileSharingService.MaxImportBytes + 1]);
            Assert.Throws<InvalidDataException>(() => ProfileSharingService.ImportFromFile(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void MergeInto_SkipsCaseInsensitiveDuplicatesAndPreservesExisting()
    {
        var existing = new List<GameProfile>
        {
            new GameProfile { DisplayName = "My CS2", ExeName = "cs2.exe", VibranceLevel = 77 }
        };

        var incoming = new[]
        {
            new GameProfile { DisplayName = "Imported CS2", ExeName = "CS2.EXE", VibranceLevel = 100 },
            new GameProfile { DisplayName = "Apex", ExeName = "r5apex.exe", VibranceLevel = 88 }
        };

        var result = ProfileSharingService.MergeInto(existing, incoming, droppedInvalidCount: 1);

        Assert.Equal(1, result.AddedCount);
        Assert.Equal(1, result.SkippedDuplicateCount);
        Assert.Equal(1, result.DroppedInvalidCount);
        Assert.Equal(2, existing.Count);
        Assert.Equal(77, existing[0].VibranceLevel); // Existing profile untouched
        Assert.Equal("r5apex.exe", existing[1].ExeName);
    }
}
