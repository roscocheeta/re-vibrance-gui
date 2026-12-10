# Testing & Verification Guide

ReVibranceGUI uses `xUnit` for its automated testing framework, paired with compile-time Roslyn analyzers and OS integration contract tests.

As a best practice, our test methods are named descriptively to act as self-documenting code. Browse the `ReVibranceGUI.Tests` project to inspect the exact test scenarios.

---

## 🧪 Test Architecture & Strategy

### 1. In-Memory Native Seams & Deterministic E2E (CI-Safe)
Instead of spinning up external drivers, physical GPU hardware, or external web servers, the CI test suite leverages internal seams (`InternalsVisibleTo`):
- **Vibrance Drivers & Display Modes:** Tested via in-memory `IVibranceProxy` / `IAmdAdapter` fakes and `IDisplayNativeApi` fakes.
- **Game Scanners:** Steam, Epic, GOG, and Blizzard scanners tested end-to-end against temporary filesystem manifests and in-memory `IRegistryReader` fixtures.
- **Auto-Updater:** Tested via in-memory `HttpMessageHandler` streams (validating fail-closed SHA256 checks, version parsing, and protected-directory refusal) plus a real sandboxed PowerShell dry-run E2E test of `apply-update.ps1`.
- **Profile Sharing:** Tested via `ProfileSharingTests.cs` covering portable JSON export (local `ExePath` stripping), atomic file round-trips, raw-array compatibility, schema/size DoS guards, field sanitization, and duplicate-safe merging.
- The full CI-safe suite (**126 tests**) executes in ~2 seconds with **0 external dependencies**.

### 2. Local Interactive UI & Visual Regression E2E (`[Trait("Category", "LocalE2E")]`)
WPF UI automation (`FlaUI.UIA3`) and offscreen visual regression tests live in `LocalUiE2ETests.cs` and `VisualRegressionTests.cs`, tagged with `[Trait("Category", "LocalE2E")]`:
- Excluded automatically in headless Session 0 CI via `--filter "Category!=LocalE2E"`.
- Run locally on Windows 10/11 against an isolated temp `REVIBRANCE_APPDATA_DIR` and unique `REVIBRANCE_INSTANCE_ID` so your real settings and running tray instance are never touched.
- **Visual Regression Snapshots (`[Trait("Category", "VisualRegression")]`):** Renders `MainWindow` offscreen via `RenderTargetBitmap` in Dark, Light, and UpdateBanner states and compares pixel-by-pixel against committed golden PNGs in `ReVibranceGUI.Tests/VisualBaselines/`. On mismatch, `.actual.png` and magenta-highlighted `.diff.png` artifacts are written to `TestResults/VisualDiffs/`. Run with `UPDATE_VISUAL_BASELINES=1` to refresh baselines after intentional UI changes.

### 2. OS Integration Contract Tests (`OsIntegrationContractTests.cs`)
To prevent silent integration failures at the Windows OS boundary, dedicated contract tests verify:
- **Windows Registry Transactions:** Verifies that user-mode HKCU registry operations succeed, read back correctly, and clean up safely.
- **Headless Runner Guards:** Guarantees that `DisplayManager` enumerations and current resolution queries fail gracefully without throwing unhandled exceptions in Session 0 headless CI environments.
- **Atomic File Persistence:** Tests that `SettingsManager` recovers gracefully from malformed/corrupted `settings.json` files and persists valid settings atomically via temporary swap files.
- **Process Path Normalization:** Tests that process names are cleanly extracted and normalized regardless of path slashes, case variations, or trailing extensions.

### 3. WPF MTA & Thread Safety
Running WPF tests across multi-threaded MTA xUnit runners can cause race conditions in Windows message pumps. To ensure 100% test reliability:
- `xunit.runner.json` enforces `"parallelizeTestCollections": false`.
- `ReVibranceGUI.Tests/AssemblyInfo.cs` configures `[assembly: CollectionBehavior(DisableTestParallelization = true)]`.

---

## 🔒 Compile-Time Security & Analyzers

Every build runs automated Roslyn analyzers to prevent security and binding regressions before code is ever committed:
- **WpfAnalyzers (`WPFxxxx`):** Catches XAML binding typos, invalid DataContext types, and UI memory leaks at compile time.
- **SecurityCodeScan (`SCSxxxx`):** Flags unsafe `Process.Start` calls, path traversal vulnerabilities, and insecure cryptographic usage.
- **.NET 10 `<NuGetAudit>`:** Evaluates direct and transitive dependencies against the GitHub Advisory Database during `dotnet build`.

---

## 🚀 Running Verification Commands

### 1. Execute CI-Safe Unit, Contract & Headless E2E Tests (with Coverage)
```bash
dotnet test ReVibranceGUI.sln --configuration Release --filter "Category!=LocalE2E" --collect:"XPlat Code Coverage" --settings coverlet.runsettings --verbosity normal
```

### 2. Execute Local Interactive UI & Visual Regression Tests (Windows Desktop)
```bash
# Run all LocalE2E tests (FlaUI UIA3 + Visual Regression)
dotnet test ReVibranceGUI.sln --configuration Release --filter "Category=LocalE2E" --verbosity normal

# Run only Visual Regression snapshot tests
dotnet test ReVibranceGUI.sln --configuration Release --filter "Category=VisualRegression" --verbosity normal
```

### 3. Audit Dependencies for Vulnerabilities
```bash
dotnet list package --vulnerable --include-transitive
```

### 4. Verify Code Formatting
```bash
dotnet format ReVibranceGUI.sln --verify-no-changes
```
