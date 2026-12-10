# Changelog

All notable changes to **ReVibranceGUI** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

### Added
- **WinGet Distribution Support:** Submitted `roscocheeta.ReVibranceGUI` (`revibrancegui` moniker) to `microsoft/winget-pkgs` using the self-contained `win-x64` standalone package, and added an optional `winget-publish` GitHub Actions job (`vedantmgoyal9/winget-releaser@v2`, enabled when `WINGET_PAT` is configured) to automate future version bumps.
- **WinGet-Aware Update Banner:** `UpdateService.IsWinGetInstall()` detects user-scope and machine-scope `\WinGet\Packages\` installations and switches the in-app update button to `Copy 'winget upgrade revibrancegui'` so WinGet's local package database stays in sync.

---

## [2.0.0] - 2026-12-10

### Changed
- **Upgraded to .NET 10 (`net10.0-windows`):** Migrated `ReVibranceGUI` and `ReVibranceGUI.Tests` from `.NET 8` to `.NET 10` LTS, updated NuGet lockfiles, CI build/test runners, and CodeQL analysis (`codeql-action@v4`).
- **Dual Release Packaging (Framework-Dependent & Self-Contained):** Releases now publish both `ReVibranceGUI-vX.Y.Z.zip` (lightweight, requires .NET 10 Desktop Runtime) and `ReVibranceGUI-vX.Y.Z-win-x64-standalone.zip` (self-contained with zero runtime prerequisites), each with its own `.sha256` checksum.
- **Flavor-Aware Auto-Updater:** `UpdateService` now detects whether the running installation is self-contained (`coreclr.dll` present) or framework-dependent and automatically selects the matching `.zip` and `.sha256` release assets.

---

## [1.1.0] - 2026-12-09

### Added
- **Portable Profile Sharing:** Added `ProfileSharingService` and a minimal `⋯` overflow menu beside `+ Add Game` to export and import game profiles as portable `.json` bundles (automatically stripping local `ExePath` values for privacy, enforcing 2 MB / 500-profile bounds, sanitizing fields, and skipping duplicates on merge).
- **Visual Regression UI Tests:** Added `VisualRegressionTests.cs` with committed golden PNG baselines (`ReVibranceGUI.Tests/VisualBaselines/`) verifying Dark mode, Light mode, and Update Banner layouts via `RenderTargetBitmap` with pixel-diff reporting.

### Fixed
- Applied `Padding` to `ContentPresenter` in `AccentButton` and `SecondaryButton` styles so button labels no longer hug container edges.
- Embedded `Assets/app_icon.ico` as a WPF `Resource` (in addition to copying to output) with component-qualified pack URIs in `MainWindow.xaml` so offscreen visual tests and referenced hosts always resolve the app icon cleanly.

---

## [1.0.9] - 2026-12-09

### Added
- Added `.NET 10 Support` and `WinGet Package Support` to the project roadmap.
- Added [SECURITY.md](SECURITY.md) security policy and vulnerability disclosure guidelines.
- Added [CHANGELOG.md](CHANGELOG.md) following Keep a Changelog format.
- Expanded deterministic unit & headless E2E test suite to 113 CI-safe tests covering `VibranceAutomator`, all 4 game scanners, `DisplayManager`, `StartupManager`, `Logger`, `IconHelper`, `GlobalHotkey`, `ModernAmdVibranceProxy`, and sandboxed PowerShell updater dry-run E2E.
- Added `[Trait("Category", "LocalE2E")]` interactive UI (`FlaUI.UIA3`) and theme verification tests in `LocalUiE2ETests.cs`.
- Hardened CI pipeline (`.github/workflows/ci.yml`) with strict `dotnet format` enforcement, Cobertura code coverage reporting (`coverlet.runsettings`), minimum coverage threshold gate, TRX test artifacts, tag version injection, and release artifact smoke checks.

### Fixed
- **Saved Custom Resolutions:** Fixed `SettingsManager.Sanitize` rejecting spaced `DisplayResolution.ToString()` values (`1920 x 1080 @ 144 Hz`) on restart.
- **AMD Vibrance Sync:** Prevented the 3-second hardware sync timer from resetting the UI slider to `50%` on AMD-only systems where ADL does not expose a saturation getter.
- **Global Pause Hotkey:** Added `MOD_NOREPEAT` to `RegisterHotKey`, ensured the window handle is created on minimized `-startup` so hotkeys register immediately, and checked `EnablePauseHotkeyCheckBox` before registering on startup.
- **Hardware Sync Race & Automator Retries:** Guarded against stale background hardware reads overwriting newer slider changes, moved `VibranceAutomator.Tick` map reads inside `_sync`, and kept failed profile applications/restores retryable.
- **Corrupted Settings Backup:** Backed up unreadable `settings.json` files to `settings.json.bad` before falling back to defaults.
- **Game Scanners:** Fixed `BlizzardScanner` null `DisplayName` handling and `SteamScanner` recursive path lookup for known subfolder executables (such as `cs2.exe`).

### Security
- **Fail-Closed Update Verification:** `UpdateService` now rejects updates when a `.sha256` checksum asset is missing, unreachable, or unparseable instead of skipping verification.
- **Eliminated Elevated Staging Script Execution:** Disallowed UAC self-elevation (`runas`) when installed in write-protected directories so updater scripts in user-writable `%LOCALAPPDATA%` are never executed with administrator privileges.
- **PowerShell Quote Escaping:** Escaped Unicode typographic single quotes (`U+2018`–`U+201B`) in addition to ASCII apostrophes in generated updater scripts.

---

## [1.0.8] - 2026-10-25

### Added
- **Native In-App Auto-Updater:** Automatically checks GitHub Releases on startup, displays a collapsible update banner with release notes snippet and live download progress bar, verifies package SHA256 integrity against `.sha256` release assets, and applies updates via a detached PowerShell helper script (elevating via UAC only when installed in a write-protected directory).
- Added 20 unit tests in `UpdateServiceTests.cs` using in-memory `HttpMessageHandler` seams (expanding the test suite to 84 tests).

### Changed
- Configured Dependabot grouped updates in `.github/dependabot.yml` to consolidate GitHub Actions and NuGet dependency bumps into batched PRs.

### Fixed
- Removed obsolete `gitsubmodule` entry from `.github/dependabot.yml`.
- Streamlined CodeQL query suite to `security-extended` to eliminate false-positive alerts on generated XAML and vendor interop files.

---

## [1.0.7] - 2026-10-25

### Added
- **Enterprise Testing, Security & CI/CD Blueprint:** Added `WpfAnalyzers`, `SecurityCodeScan`, `.NET 8 <NuGetAudit>`, `Gitleaks` secret scanning, `GitHub CodeQL` analysis, `CONTRIBUTING.md`, `TESTING.md`, and `OsIntegrationContractTests.cs`.
- Added Light Mode and Dark Mode UI screenshots and vector logo (`assets/logo.svg`) to `README.md`.
- Added multi-resolution 8-frame `app_icon.ico` for crisp High-DPI rendering.

### Fixed
- Increased system tray icon clarity and sizing on High-DPI displays.
- Removed obsolete empty `.gitmodules` file.

---

## [1.0.6] - 2026-10-08

### Fixed
- Updated `.csproj` assembly/file versioning and displayed the running application version in the UI footer.

---

## [1.0.5] - 2026-10-08

### Added
- **Active Process Indicator:** Added a green status dot on game cards whenever the associated game executable is detected running.

---

## [1.0.4] - 2026-10-08

### Added
- **Auto-Start Monitoring:** Added option to automatically start monitoring games on Windows startup.
- **Silent Boot:** Added `-startup` CLI flag so ReVibranceGUI boots silently to the system tray when configured.
- Added `StartupManagerTests` unit tests and versioned release zip filenames in CI.

### Fixed
- Dimmed disabled checkboxes globally when `IsEnabled` is `false`.
- Clarified startup checkbox wording in the UI.

---

## [1.0.3] - 2026-10-07

### Added
- **System Tray Context Menu:** Right-click tray menu to pause, resume, or exit.
- **Global Pause Hotkey:** Configurable global keyboard shortcut to pause/resume vibrance automation.
- **GitHub Release Version Checker:** Notifies users in the footer when a newer version is available.
- Added security-focused unit tests for `SettingsManager.Sanitize`.

### Fixed
- Prevented vertical layout shift when toggling the global pause hotkey setting.

---

## [1.0.2] - 2026-10-07

### Added
- Native MIT-licensed C# P/Invoke bindings for Intel IGCL (`IntelIGCL.cs`), removing external wrapper dependencies.

### Changed
- Updated CI GitHub Actions and xUnit test dependencies.

---

## [1.0.1] - 2026-10-07

### Added
- Experimental Intel GPU vibrance support and background hardware polling off the UI thread.
- Auto-minimize to system tray when starting monitoring (when enabled).
- Background poller to sync external NVIDIA Control Panel vibrance changes.

### Security
- Phase 2 security hardening: DLL search path hardening, input validation, and scanner bounds.
- CI release hardening: split build/release jobs, SHA-pinned actions, and SHA256 release checksums.

### Fixed
- Switched display resolution changes to temporary `CDS_FULLSCREEN` mode with `CDS_TEST` validation, restoring only modified displays.
- Changed hardware vibrance proxy fallbacks from `0%` to neutral `50%` to prevent monochrome screens on driver load failure.
- Updated NVIDIA proxy to query the primary monitor rather than an arbitrary first adapter.

---

## [1.0.0] - 2026-10-07

### Added
- Initial .NET 8 / WPF architectural rewrite of `vibranceGUI`.
- Per-process vibrance automation for NVIDIA (NVAPI) and AMD (ADL).
- Per-process custom display resolution switching and target display selection (Primary / All).
- Automatic game manifest scanners for Steam, Epic Games, GOG, and Blizzard Battle.net.
- Modern Dark/Light/Auto themes, atomic JSON settings persistence, and xUnit test suite.

[Unreleased]: https://github.com/roscocheeta/re-vibrance-gui/compare/v2.0.0...HEAD
[2.0.0]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.1.0...v2.0.0
[1.1.0]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.9...v1.1.0
[1.0.9]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.8...v1.0.9
[1.0.8]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.7...v1.0.8
[1.0.7]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.6...v1.0.7
[1.0.6]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.5...v1.0.6
[1.0.5]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.4...v1.0.5
[1.0.4]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.3...v1.0.4
[1.0.3]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.2...v1.0.3
[1.0.2]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/roscocheeta/re-vibrance-gui/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/roscocheeta/re-vibrance-gui/releases/tag/v1.0.0
