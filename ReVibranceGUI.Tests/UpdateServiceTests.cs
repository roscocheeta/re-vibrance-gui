using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ReVibranceGUI.Services;
using Xunit;

namespace ReVibranceGUI.Tests;

public class UpdateServiceTests
{
    private const string SampleReleaseJson = """
    {
      "tag_name": "v1.0.8",
      "html_url": "https://github.com/roscocheeta/re-vibrance-gui/releases/tag/v1.0.8",
      "body": "## What's Changed\n* Added in-app auto-updater\n* Fixed DPI scaling",
      "assets": [
        {
          "name": "ReVibranceGUI-v1.0.8.zip",
          "browser_download_url": "https://github.com/roscocheeta/re-vibrance-gui/releases/download/v1.0.8/ReVibranceGUI-v1.0.8.zip",
          "size": 10485760
        },
        {
          "name": "ReVibranceGUI-v1.0.8.zip.sha256",
          "browser_download_url": "https://github.com/roscocheeta/re-vibrance-gui/releases/download/v1.0.8/ReVibranceGUI-v1.0.8.zip.sha256",
          "size": 95
        }
      ]
    }
    """;

    [Fact]
    public void ParseReleaseJson_ValidNewerRelease_ReturnsUpdateInfo()
    {
        var currentVersion = new Version(1, 0, 7);
        var update = UpdateService.ParseReleaseJson(SampleReleaseJson, currentVersion);

        Assert.NotNull(update);
        Assert.Equal(new Version(1, 0, 8), update.Version);
        Assert.Equal("v1.0.8", update.TagName);
        Assert.Equal("https://github.com/roscocheeta/re-vibrance-gui/releases/tag/v1.0.8", update.HtmlUrl);
        Assert.Equal("https://github.com/roscocheeta/re-vibrance-gui/releases/download/v1.0.8/ReVibranceGUI-v1.0.8.zip", update.ZipUrl);
        Assert.Equal("https://github.com/roscocheeta/re-vibrance-gui/releases/download/v1.0.8/ReVibranceGUI-v1.0.8.zip.sha256", update.Sha256Url);
        Assert.Equal(10485760, update.ZipSizeBytes);
        Assert.Contains("Added in-app auto-updater", update.ReleaseNotes);
    }

    [Theory]
    [InlineData("1.0.8")]
    [InlineData("1.0.9")]
    [InlineData("2.0.0")]
    public void ParseReleaseJson_CurrentOrNewerAlreadyInstalled_ReturnsNull(string currentVerStr)
    {
        var currentVersion = new Version(currentVerStr);
        var update = UpdateService.ParseReleaseJson(SampleReleaseJson, currentVersion);

        Assert.Null(update);
    }

    [Fact]
    public void ParseReleaseJson_ReleaseMissingZipAsset_ReturnsNull()
    {
        var jsonNoZip = """
        {
          "tag_name": "v1.0.9",
          "html_url": "https://github.com/roscocheeta/re-vibrance-gui/releases/tag/v1.0.9",
          "body": "Notes",
          "assets": [
            {
              "name": "checksums.txt",
              "browser_download_url": "https://github.com/.../checksums.txt",
              "size": 50
            }
          ]
        }
        """;

        var update = UpdateService.ParseReleaseJson(jsonNoZip, new Version(1, 0, 7));
        Assert.Null(update);
    }

    [Fact]
    public void ParseReleaseJson_InvalidJsonOrMissingTagName_ReturnsNull()
    {
        var jsonNoTag = """{ "body": "no tag" }""";
        var update = UpdateService.ParseReleaseJson(jsonNoTag, new Version(1, 0, 7));
        Assert.Null(update);
    }

    [Theory]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  ReVibranceGUI-v1.0.8.zip", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("   e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855\r\n", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    public void ExtractSha256Hash_ValidFormats_ExtractsNormalizedHash(string input, string expected)
    {
        var result = UpdateService.ExtractSha256Hash(input);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a sha256 hash")]
    [InlineData("1234567890abcdef")] // too short (16 chars)
    public void ExtractSha256Hash_InvalidInputs_ReturnsNull(string input)
    {
        var result = UpdateService.ExtractSha256Hash(input);
        Assert.Null(result);
    }

    [Fact]
    public void VerifyChecksum_MatchesPayload_ReturnsTrue()
    {
        byte[] payload = Encoding.UTF8.GetBytes("ReVibranceGUI-AutoUpdate-Payload-Test-String");
        byte[] hash = SHA256.HashData(payload);
        string sha256File = $"{Convert.ToHexString(hash)}  package.zip";

        bool verified = UpdateService.VerifyChecksum(payload, sha256File);
        Assert.True(verified);
    }

    [Fact]
    public void VerifyChecksum_Mismatch_ReturnsFalse()
    {
        byte[] payload = Encoding.UTF8.GetBytes("ReVibranceGUI-AutoUpdate-Payload-Test-String");
        byte[] wrongPayload = Encoding.UTF8.GetBytes("Tampered-Payload");
        byte[] hash = SHA256.HashData(wrongPayload);
        string sha256File = $"{Convert.ToHexString(hash)}  package.zip";

        bool verified = UpdateService.VerifyChecksum(payload, sha256File);
        Assert.False(verified);
    }

    [Fact]
    public void BuildUpdateScript_ContainsSafeEscapingAndExpectedSteps()
    {
        int pid = 9876;
        string staging = @"C:\Users\Ross Cheetah\AppData\Local\ReVibranceGUI\updates\staging";
        string target = @"C:\Program Files\ReVibranceGUI App";
        string exe = "ReVibranceGUI.exe";

        string script = UpdateService.BuildUpdateScript(pid, staging, target, exe);

        Assert.Contains("$parentPid = 9876", script);
        Assert.Contains("$stagingDir = 'C:\\Users\\Ross Cheetah\\AppData\\Local\\ReVibranceGUI\\updates\\staging'", script);
        Assert.Contains("$targetDir = 'C:\\Program Files\\ReVibranceGUI App'", script);
        Assert.Contains("$exePath = 'C:\\Program Files\\ReVibranceGUI App\\ReVibranceGUI.exe'", script);
        Assert.Contains("WaitForExit", script);
        Assert.Contains("Copy-Item", script);
        Assert.Contains("Start-Process -FilePath $exePath -WorkingDirectory $targetDir", script);
        Assert.Contains("Remove-Item", script);
    }

    [Fact]
    public void IsDirectoryWritable_TempDirectory_ReturnsTrue()
    {
        string tempDir = Path.GetTempPath();
        bool writable = UpdateService.IsDirectoryWritable(tempDir);
        Assert.True(writable);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WithMockHttp_FindsNewVersion()
    {
        var mockHandler = new MockHttpMessageHandler(req =>
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SampleReleaseJson, Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(mockHandler);
        using var service = new UpdateService(httpClient);

        var update = await service.CheckForUpdateAsync(new Version(1, 0, 0));

        Assert.NotNull(update);
        Assert.Equal(new Version(1, 0, 8), update.Version);
    }

    [Fact]
    public async Task DownloadAndPrepareUpdateAsync_DownloadsExtractsAndVerifiesSha256()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            // 1. Create a mock zip containing a dummy ReVibranceGUI.exe
            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = archive.CreateEntry("ReVibranceGUI.exe");
                    using var es = entry.Open();
                    byte[] dummyExeContent = Encoding.UTF8.GetBytes("MOCK_EXE_BINARY_DATA");
                    es.Write(dummyExeContent, 0, dummyExeContent.Length);
                }
                zipBytes = ms.ToArray();
            }

            // 2. Compute SHA256 of the mock zip
            byte[] hashBytes = SHA256.HashData(zipBytes);
            string sha256Content = $"{Convert.ToHexString(hashBytes)}  ReVibranceGUI-v1.0.8.zip";

            // 3. Mock HTTP client to serve zip and sha256
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                if (req.RequestUri != null && req.RequestUri.AbsoluteUri.EndsWith(".sha256"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(sha256Content, Encoding.UTF8, "text/plain")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            });

            using var httpClient = new HttpClient(mockHandler);
            using var service = new UpdateService(httpClient);

            var updateInfo = new UpdateInfo
            {
                Version = new Version(1, 0, 8),
                TagName = "v1.0.8",
                HtmlUrl = "https://github.com/...",
                ReleaseNotes = "Test Notes",
                ZipUrl = "https://github.com/.../ReVibranceGUI-v1.0.8.zip",
                Sha256Url = "https://github.com/.../ReVibranceGUI-v1.0.8.zip.sha256",
                ZipSizeBytes = zipBytes.Length
            };

            var progressReports = new List<UpdateProgress>();
            var progress = new Progress<UpdateProgress>(p => progressReports.Add(p));

            string stagingDir = await service.DownloadAndPrepareUpdateAsync(
                updateInfo,
                baseUpdatesDir: tempBase,
                progress: progress);

            Assert.True(Directory.Exists(stagingDir));
            string extractedExe = Path.Combine(stagingDir, "ReVibranceGUI.exe");
            Assert.True(File.Exists(extractedExe));
            Assert.Equal("MOCK_EXE_BINARY_DATA", File.ReadAllText(extractedExe));
        }
        finally
        {
            if (Directory.Exists(tempBase))
            {
                try { Directory.Delete(tempBase, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public async Task DownloadAndPrepareUpdateAsync_ChecksumMismatch_ThrowsInvalidDataException()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            byte[] zipBytes = Encoding.UTF8.GetBytes("MOCK_ZIP_BYTES");
            string wrongSha256 = "0000000000000000000000000000000000000000000000000000000000000000  file.zip";

            var mockHandler = new MockHttpMessageHandler(req =>
            {
                if (req.RequestUri != null && req.RequestUri.AbsoluteUri.EndsWith(".sha256"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(wrongSha256, Encoding.UTF8, "text/plain")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes)
                };
            });

            using var httpClient = new HttpClient(mockHandler);
            using var service = new UpdateService(httpClient);

            var updateInfo = new UpdateInfo
            {
                Version = new Version(1, 0, 8),
                TagName = "v1.0.8",
                HtmlUrl = "https://github.com/...",
                ReleaseNotes = "Test Notes",
                ZipUrl = "https://github.com/.../ReVibranceGUI-v1.0.8.zip",
                Sha256Url = "https://github.com/.../ReVibranceGUI-v1.0.8.zip.sha256",
                ZipSizeBytes = zipBytes.Length
            };

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                service.DownloadAndPrepareUpdateAsync(updateInfo, baseUpdatesDir: tempBase));
        }
        finally
        {
            if (Directory.Exists(tempBase))
            {
                try { Directory.Delete(tempBase, recursive: true); } catch { }
            }
        }
    }

    [Theory]
    [InlineData(null, HttpStatusCode.OK, "valid")]
    [InlineData("https://github.com/.../file.sha256", HttpStatusCode.NotFound, "")]
    [InlineData("https://github.com/.../file.sha256", HttpStatusCode.OK, "not-a-valid-hash")]
    public async Task DownloadAndPrepareUpdateAsync_MissingOrUnusableChecksum_FailsClosed(
        string? sha256Url, HttpStatusCode shaStatus, string shaBody)
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_FailClosed_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        try
        {
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                if (req.RequestUri != null && req.RequestUri.AbsoluteUri.EndsWith(".sha256"))
                {
                    return new HttpResponseMessage(shaStatus)
                    {
                        Content = new StringContent(shaBody, Encoding.UTF8, "text/plain")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes("ZIP"))
                };
            });

            using var httpClient = new HttpClient(mockHandler);
            using var service = new UpdateService(httpClient);

            var updateInfo = new UpdateInfo
            {
                Version = new Version(1, 0, 9),
                TagName = "v1.0.9",
                HtmlUrl = "https://github.com/...",
                ReleaseNotes = "Notes",
                ZipUrl = "https://github.com/.../ReVibranceGUI-v1.0.9.zip",
                Sha256Url = sha256Url,
                ZipSizeBytes = 3
            };

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                service.DownloadAndPrepareUpdateAsync(updateInfo, baseUpdatesDir: tempBase));
        }
        finally
        {
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void BuildUpdateScript_EscapesAsciiAndTypographicSingleQuotes()
    {
        string target = @"C:\Users\Bob’s ‘Games’\App's";
        string script = UpdateService.BuildUpdateScript(1234, @"C:\Temp\Stag'ing", target, "ReVibranceGUI.exe");

        Assert.Contains("Bob\u2019\u2019s \u2018\u2018Games\u2019\u2019\\App''s", script);
        Assert.Contains("Stag''ing", script);
    }

    [Fact]
    public void ApplyUpdateAndRestart_WritableDirectory_SpawnsHiddenPowershellAndExitsZero()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_Apply_{Guid.NewGuid():N}");
        string staging = Path.Combine(tempBase, "staging");
        string target = Path.Combine(tempBase, "target");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(target);

        try
        {
            System.Diagnostics.ProcessStartInfo? capturedPsi = null;
            int? capturedExitCode = null;

            using var service = new UpdateService(
                httpClient: null,
                startProcess: psi => { capturedPsi = psi; return null; },
                exitProcess: code => capturedExitCode = code);

            service.ApplyUpdateAndRestart(staging, target, "ReVibranceGUI.exe");

            Assert.NotNull(capturedPsi);
            Assert.False(capturedPsi!.UseShellExecute);
            Assert.True(capturedPsi.CreateNoWindow);
            Assert.NotEqual("runas", capturedPsi.Verb);
            Assert.Contains("apply-update.ps1", capturedPsi.Arguments);
            Assert.Equal(0, capturedExitCode);
            Assert.True(File.Exists(Path.Combine(tempBase, "apply-update.ps1")));
        }
        finally
        {
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void ApplyUpdateAndRestart_UnwritableTargetDirectory_ThrowsUnauthorizedAccessException()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_Unwritable_{Guid.NewGuid():N}");
        string staging = Path.Combine(tempBase, "staging");
        Directory.CreateDirectory(staging);

        try
        {
            using var service = new UpdateService(
                httpClient: null,
                startProcess: _ => throw new InvalidOperationException("Must not spawn process"),
                exitProcess: _ => throw new InvalidOperationException("Must not exit"));

            string missingTarget = Path.Combine(tempBase, "nonexistent_protected_dir");
            Assert.Throws<UnauthorizedAccessException>(() =>
                service.ApplyUpdateAndRestart(staging, missingTarget, "ReVibranceGUI.exe"));
        }
        finally
        {
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, recursive: true);
        }
    }

    [Fact]
    public void BuildUpdateScript_SandboxedPowershellExecution_OverwritesRestartsAndCleansUp()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ReVibrance_PsE2E_{Guid.NewGuid():N}");
        string staging = Path.Combine(tempBase, "staging");
        string target = Path.Combine(tempBase, "target with spaces");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(target);

        try
        {
            // Seed old target file and new staged files (including harmless MockApp.cmd that writes restarted.marker)
            File.WriteAllText(Path.Combine(target, "payload.txt"), "old-version");
            File.WriteAllText(Path.Combine(staging, "payload.txt"), "new-version-1.0.9");
            File.WriteAllText(
                Path.Combine(staging, "MockApp.cmd"),
                "@echo off\r\necho restarted > \"%~dp0restarted.marker\"\r\n");

            // Start a short-lived dummy parent process that exits cleanly in 250ms
            using var dummyParent = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Command \"Start-Sleep -Milliseconds 250\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.NotNull(dummyParent);

            string scriptPath = Path.Combine(tempBase, "apply-update.ps1");
            string scriptContent = UpdateService.BuildUpdateScript(dummyParent!.Id, staging, target, "MockApp.cmd");
            File.WriteAllText(scriptPath, scriptContent, Encoding.UTF8);

            using var updater = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.NotNull(updater);
            Assert.True(updater!.WaitForExit(15000), "Updater script did not finish within 15s");
            Assert.Equal(0, updater.ExitCode);

            // Wait briefly for MockApp.cmd to flush restarted.marker
            string markerPath = Path.Combine(target, "restarted.marker");
            for (int i = 0; i < 20 && !File.Exists(markerPath); i++)
            {
                Thread.Sleep(100);
            }

            Assert.Equal("new-version-1.0.9", File.ReadAllText(Path.Combine(target, "payload.txt")));
            Assert.True(File.Exists(markerPath), "MockApp.cmd was not relaunched by updater script");
            Assert.False(Directory.Exists(staging), "Staging directory should be cleaned up");
            Assert.False(File.Exists(scriptPath), "Updater script should self-clean");
        }
        finally
        {
            if (Directory.Exists(tempBase))
            {
                try { Directory.Delete(tempBase, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public void ParseReleaseJson_DualFlavorAssets_SelectsMatchingZipAndChecksum()
    {
        const string dualJson = """
        {
          "tag_name": "v1.2.0",
          "html_url": "https://github.com/roscocheeta/re-vibrance-gui/releases/tag/v1.2.0",
          "body": "Dual packages",
          "assets": [
            {
              "name": "ReVibranceGUI-v1.2.0.zip",
              "browser_download_url": "https://example.com/ReVibranceGUI-v1.2.0.zip",
              "size": 2000000
            },
            {
              "name": "ReVibranceGUI-v1.2.0.zip.sha256",
              "browser_download_url": "https://example.com/ReVibranceGUI-v1.2.0.zip.sha256",
              "size": 95
            },
            {
              "name": "ReVibranceGUI-v1.2.0-win-x64-standalone.zip",
              "browser_download_url": "https://example.com/ReVibranceGUI-v1.2.0-win-x64-standalone.zip",
              "size": 65000000
            },
            {
              "name": "ReVibranceGUI-v1.2.0-win-x64-standalone.zip.sha256",
              "browser_download_url": "https://example.com/ReVibranceGUI-v1.2.0-win-x64-standalone.zip.sha256",
              "size": 115
            }
          ]
        }
        """;

        var fxDep = UpdateService.ParseReleaseJson(dualJson, new Version(1, 1, 0), preferSelfContained: false);
        Assert.NotNull(fxDep);
        Assert.Equal("https://example.com/ReVibranceGUI-v1.2.0.zip", fxDep.ZipUrl);
        Assert.Equal("https://example.com/ReVibranceGUI-v1.2.0.zip.sha256", fxDep.Sha256Url);

        var standalone = UpdateService.ParseReleaseJson(dualJson, new Version(1, 1, 0), preferSelfContained: true);
        Assert.NotNull(standalone);
        Assert.Equal("https://example.com/ReVibranceGUI-v1.2.0-win-x64-standalone.zip", standalone.ZipUrl);
        Assert.Equal("https://example.com/ReVibranceGUI-v1.2.0-win-x64-standalone.zip.sha256", standalone.Sha256Url);
    }

    [Theory]
    [InlineData(@"C:\Users\Ross\AppData\Local\Microsoft\WinGet\Packages\roscocheeta.ReVibranceGUI_Microsoft.Winget.Source_8wekyb3d8bbwe\", true)]
    [InlineData(@"C:\Program Files\WinGet\Packages\roscocheeta.ReVibranceGUI_Microsoft.Winget.Source_8wekyb3d8bbwe\", true)]
    [InlineData(@"c:/users/ross/appdata/local/microsoft/winget/packages/roscocheeta.revibrancegui/", true)]
    [InlineData(@"C:\Tools\ReVibranceGUI\", false)]
    [InlineData(@"C:\Program Files\ReVibranceGUI\", false)]
    [InlineData("", false)]
    public void IsWinGetInstall_DetectsWinGetManagedPaths(string baseDir, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsWinGetInstall(baseDir));
    }

    private class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }
}
