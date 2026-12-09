using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ReVibranceGUI.AMD;
using ReVibranceGUI.Helpers;
using ReVibranceGUI.Intel;
using ReVibranceGUI.Models;
using ReVibranceGUI.Nvidia;
using ReVibranceGUI.Services;

namespace ReVibranceGUI
{
    public partial class MainWindow : Window
    {
        private static readonly SolidColorBrush NvidiaGreen = Freeze(System.Windows.Media.Color.FromRgb(0x76, 0xB9, 0x00));
        private static readonly SolidColorBrush AmdRed = Freeze(System.Windows.Media.Color.FromRgb(0xED, 0x1C, 0x24));
        private static readonly SolidColorBrush IntelBlue = Freeze(System.Windows.Media.Color.FromRgb(0x00, 0x68, 0xB5));
        private static readonly SolidColorBrush MixedBlue = Freeze(System.Windows.Media.Color.FromRgb(0x00, 0x78, 0xD7));
        private static readonly SolidColorBrush ActiveGreen = Freeze(System.Windows.Media.Color.FromRgb(0x4C, 0xAF, 0x50));
        private static readonly SolidColorBrush IdleGrey = Freeze(System.Windows.Media.Color.FromRgb(0x99, 0x99, 0x99));
        private static readonly SolidColorBrush StopButtonRed = Freeze(System.Windows.Media.Color.FromRgb(0xFF, 0x4B, 0x4B));
        private static readonly SolidColorBrush StartButtonBlue = Freeze(System.Windows.Media.Color.FromRgb(0x00, 0x96, 0x88));

        private readonly ModernNvidiaVibranceProxy _nvidiaProxy;
        private readonly ModernAmdVibranceProxy _amdProxy;
        private readonly ModernIntelVibranceProxy _intelProxy;
        private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
        private readonly DispatcherTimer _saveDebounce;
        private VibranceAutomator? _automator;
        private GlobalHotkey? _pauseHotkey;
        private bool _isInitializing = true;
        private bool _syncInFlight;
        private long _sliderChangeVersion;
        private readonly IUpdateService _updateService;
        private UpdateInfo? _pendingUpdate;

        // Serialises vendor-driver calls: the sync poll reads off the UI thread while ApplyProfile writes on it.
        private readonly object _hardwareLock = new();

        public ObservableCollection<GameProfile> TargetProcesses { get; } = new();
        public List<string> AvailableResolutions { get; } = DisplayManager.GetSupportedResolutions().Select(r => r.ToString()).ToList();

        private bool IsAutomatorRunning => _automator != null;

        private readonly bool _launchedOnStartup;

        public MainWindow(bool isStartup = false) : this(isStartup, new UpdateService())
        {
        }

        internal MainWindow(bool isStartup, IUpdateService updateService)
        {
            _launchedOnStartup = isStartup;
            _updateService = updateService;
            InitializeComponent();
            DataContext = this;

            // R4: save shortly after any change instead of only on close.
            _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            _saveDebounce.Tick += (_, _) => { _saveDebounce.Stop(); SaveSettings(); };

            _notifyIcon = CreateTrayIcon();

            StartupManager.RepairIfStale();
            RunOnStartupCheckBox.IsChecked = StartupManager.IsEnabled();

            _nvidiaProxy = new ModernNvidiaVibranceProxy();
            _amdProxy = new ModernAmdVibranceProxy();
            _intelProxy = new ModernIntelVibranceProxy();

            int hwLevel = InitializeHardwareFooter();
            WindowsVibranceSlider.Value = hwLevel;
            if (WindowsVibranceValue != null)
            {
                WindowsVibranceValue.Text = $"{hwLevel}%";
            }

            LoadSettings();

            TargetProcesses.CollectionChanged += (_, _) => ScheduleSave();
            MinimizeToTrayCheckBox.Checked += (_, _) => ScheduleSave();
            MinimizeToTrayCheckBox.Unchecked += (_, _) => ScheduleSave();
            AutoStartMonitoringCheckBox.Checked += (_, _) => ScheduleSave();
            AutoStartMonitoringCheckBox.Unchecked += (_, _) => ScheduleSave();

            // Background poller to sync external NVIDIA Control Panel changes.
            // The driver read runs off the UI thread and is skipped while the window is hidden.
            var syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            syncTimer.Tick += async (_, _) =>
            {
                if (_syncInFlight || IsAutomatorRunning || !IsVisible || WindowState == WindowState.Minimized
                    || WindowsVibranceSlider.IsMouseCaptureWithin)
                {
                    return;
                }

                _syncInFlight = true;
                long versionBeforeRead = _sliderChangeVersion;
                try
                {
                    int? currentHwLevel = await Task.Run(ReadDesktopVibranceLevel);
                    if (currentHwLevel.HasValue
                        && _sliderChangeVersion == versionBeforeRead
                        && !IsAutomatorRunning
                        && currentHwLevel.Value != (int)WindowsVibranceSlider.Value)
                    {
                        WindowsVibranceSlider.Value = currentHwLevel.Value;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("Hardware vibrance sync failed", ex);
                }
                finally
                {
                    _syncInFlight = false;
                }
            };
            syncTimer.Start();

            // R6: Background poller to update the "Detected running" visual indicator on game cards.
            var processStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            processStatusTimer.Tick += async (_, _) =>
            {
                if (!IsVisible || WindowState == WindowState.Minimized || TargetProcesses.Count == 0) return;

                var exeNamesToUpdate = TargetProcesses.Select(p => p.ExeName).Distinct().ToList();

                var runningStates = await Task.Run(() =>
                {
                    var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    var runningNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var p in Process.GetProcesses())
                    {
                        using (p) { try { runningNames.Add(p.ProcessName); } catch { } }
                    }

                    foreach (var exe in exeNamesToUpdate)
                    {
                        string norm = VibranceAutomator.NormalizeProcessName(exe);
                        states[exe] = runningNames.Contains(norm);
                    }
                    return states;
                });

                foreach (var profile in TargetProcesses)
                {
                    if (runningStates.TryGetValue(profile.ExeName, out bool isRunning) && profile.IsRunning != isRunning)
                    {
                        profile.IsRunning = isRunning;
                    }
                }
            };
            processStatusTimer.Start();

            var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (currentVersion != null)
            {
                VersionText.Text = $"v{currentVersion.ToString(3)}";
            }

            _isInitializing = false;

            if (_launchedOnStartup && AutoStartMonitoringCheckBox.IsChecked == true && RunOnStartupCheckBox.IsChecked == true)
            {
                Dispatcher.BeginInvoke(new Action(() => ToggleMonitoring()), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        // ───────────────────────────── Setup ─────────────────────────────

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            _pauseHotkey = new GlobalHotkey(this, () => Dispatcher.Invoke(() => ToggleMonitoring(true)));

            var settings = SettingsManager.Load();
            if (!string.IsNullOrEmpty(settings.PauseHotkey))
            {
                PauseHotkeyTextBox.Text = settings.PauseHotkey;
                if (EnablePauseHotkeyCheckBox.IsChecked == true)
                {
                    RegisterHotkeyFromString(settings.PauseHotkey);
                }
            }

            CheckForUpdatesAsync();
        }

        private async void CheckForUpdatesAsync()
        {
            try
            {
                var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
                _pendingUpdate = await _updateService.CheckForUpdateAsync(currentVersion);

                if (_pendingUpdate != null)
                {
                    Dispatcher.Invoke(() =>
                    {
                        UpdateBannerTitle.Text = $"🚀 Update Available: {_pendingUpdate.TagName}";
                        UpdateBannerNotes.Text = FormatReleaseNotesSnippet(_pendingUpdate.ReleaseNotes);
                        if (UpdateService.IsWinGetInstall())
                        {
                            InstallUpdateButton.Content = "Copy 'winget upgrade revibrancegui'";
                        }
                        UpdateBanner.Visibility = Visibility.Visible;
                        UpdateTextBlock.Visibility = Visibility.Visible;
                    });
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Failed to check for updates", ex);
            }
        }

        internal static string FormatReleaseNotesSnippet(string notes)
        {
            if (string.IsNullOrWhiteSpace(notes))
            {
                return "A newer version of ReVibranceGUI is available with improvements and fixes.";
            }

            var lines = notes.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                             .Select(l => l.Trim().TrimStart('#', '-', '*', ' '))
                             .Where(l => !string.IsNullOrWhiteSpace(l))
                             .Take(2);

            string snippet = string.Join(" • ", lines);
            if (snippet.Length > 160)
            {
                snippet = snippet.Substring(0, 157) + "...";
            }

            return string.IsNullOrWhiteSpace(snippet)
                ? "A newer version of ReVibranceGUI is available with improvements and fixes."
                : snippet;
        }

        private void DismissUpdateBanner_Click(object sender, RoutedEventArgs e)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
        }

        private void UpdateHyperlink_Click(object sender, RoutedEventArgs e)
        {
            UpdateBanner.Visibility = Visibility.Visible;
        }

        private void ViewReleaseNotesButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string url = !string.IsNullOrEmpty(_pendingUpdate?.HtmlUrl)
                    ? _pendingUpdate.HtmlUrl
                    : "https://github.com/roscocheeta/re-vibrance-gui/releases/latest";

                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                {
                    Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to open release notes link", ex);
            }
        }

        private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (_pendingUpdate == null)
            {
                return;
            }

            if (UpdateService.IsWinGetInstall())
            {
                try
                {
                    System.Windows.Clipboard.SetText("winget upgrade revibrancegui");
                    InstallUpdateButton.Content = "Copied! Run in terminal";
                    InstallUpdateButton.IsEnabled = false;
                    await Task.Delay(2500);
                    InstallUpdateButton.Content = "Copy 'winget upgrade revibrancegui'";
                    InstallUpdateButton.IsEnabled = true;
                }
                catch (Exception ex)
                {
                    Logger.Warn("Failed to copy winget upgrade command to clipboard", ex);
                    UpdateStatusError.Text = "Run in terminal: winget upgrade revibrancegui";
                    UpdateStatusError.Visibility = Visibility.Visible;
                }
                return;
            }

            InstallUpdateButton.IsEnabled = false;
            ViewReleaseNotesButton.IsEnabled = false;
            UpdateStatusError.Visibility = Visibility.Collapsed;
            UpdateProgressPanel.Visibility = Visibility.Visible;
            UpdateProgressBar.Value = 0;
            UpdateProgressText.Text = "Starting download...";

            var progress = new Progress<UpdateProgress>(p =>
            {
                UpdateProgressBar.Value = p.Percentage;
                UpdateProgressText.Text = p.StatusMessage;
            });

            try
            {
                string stagingDir = await _updateService.DownloadAndPrepareUpdateAsync(_pendingUpdate, progress: progress);
                UpdateProgressText.Text = "Applying update & restarting...";
                await Task.Delay(500);
                _updateService.ApplyUpdateAndRestart(stagingDir);
            }
            catch (Exception ex)
            {
                Logger.Error("Update installation failed", ex);
                UpdateProgressPanel.Visibility = Visibility.Collapsed;
                InstallUpdateButton.IsEnabled = true;
                InstallUpdateButton.Content = "Retry Update";
                ViewReleaseNotesButton.IsEnabled = true;
                UpdateStatusError.Text = $"Failed: {ex.Message}";
                UpdateStatusError.Visibility = Visibility.Visible;
            }
        }

        private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try
            {
                if (e.Uri != null && (e.Uri.Scheme == Uri.UriSchemeHttps || e.Uri.Scheme == Uri.UriSchemeHttp))
                {
                    Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                }
                else
                {
                    Logger.Warn($"Blocked attempt to open non-http/https URI: {e.Uri}");
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to open update link", ex);
            }
            e.Handled = true;
        }

        private void RegisterHotkeyFromString(string hotkeyStr)
        {
            try
            {
                var parts = hotkeyStr.Split('+');
                Key key = Key.None;
                ModifierKeys modifiers = ModifierKeys.None;

                foreach (var part in parts)
                {
                    if (Enum.TryParse(part, out ModifierKeys mod))
                        modifiers |= mod;
                    else if (Enum.TryParse(part, out Key k))
                        key = k;
                }

                if (key != Key.None)
                {
                    _pauseHotkey?.Register(key, modifiers);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to parse hotkey {hotkeyStr}", ex);
            }
        }

        private System.Windows.Forms.NotifyIcon CreateTrayIcon()
        {
            var icon = new System.Windows.Forms.NotifyIcon
            {
                Text = "ReVibranceGUI",
                Visible = true
            };

            string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            if (System.IO.File.Exists(iconPath))
            {
                // Load the exact icon frame matching the system tray metrics for the current DPI scaling
                icon.Icon = new System.Drawing.Icon(iconPath, System.Windows.Forms.SystemInformation.SmallIconSize);
            }
            else if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                icon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
            }

            var contextMenu = new System.Windows.Forms.ContextMenuStrip();
            var toggleItem = new System.Windows.Forms.ToolStripMenuItem("Start / Stop Monitoring");
            toggleItem.Click += (_, _) => Dispatcher.Invoke(() => ToggleMonitoring());
            contextMenu.Items.Add(toggleItem);

            var exitItem = new System.Windows.Forms.ToolStripMenuItem("Exit");
            exitItem.Click += (_, _) => Dispatcher.Invoke(Close);
            contextMenu.Items.Add(exitItem);

            icon.ContextMenuStrip = contextMenu;

            icon.DoubleClick += (_, _) =>
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            };
            return icon;
        }

        /// <summary>
        /// Reads the current desktop vibrance from the first available vendor that supports
        /// hardware level queries (NVIDIA, then Intel). Returns null when only AMD (write-only ADL)
        /// or no GPU is initialized so the sync timer never overwrites the user's slider.
        /// Safe to call from a background thread; takes the hardware lock.
        /// </summary>
        private int? ReadDesktopVibranceLevel()
        {
            lock (_hardwareLock)
            {
                if (_nvidiaProxy.IsInitialized) return _nvidiaProxy.GetCurrentVibranceLevel();
                if (_intelProxy.IsInitialized) return _intelProxy.GetCurrentVibranceLevel();
                if (_amdProxy.IsInitialized && _amdProxy.SupportsHardwareRead) return _amdProxy.GetCurrentVibranceLevel();
                return null;
            }
        }

        /// <summary>Populates the footer (once, at startup) and returns the current desktop vibrance level.</summary>
        private int InitializeHardwareFooter()
        {
            bool nv = _nvidiaProxy.IsInitialized;
            bool amd = _amdProxy.IsInitialized;
            bool intel = _intelProxy.IsInitialized;

            var gpus = new List<string>();

            if (nv) gpus.Add(_nvidiaProxy.GetGpuNames());
            if (amd) gpus.Add(_amdProxy.GetGpuNames());
            if (intel) gpus.Add(_intelProxy.GetGpuNames());

            if (gpus.Count == 0)
            {
                HardwareText.Text = "No Supported GPU Detected";
                ToggleAutomationButton.IsEnabled = false;
                Logger.Warn("No supported GPU detected.");
                return VibranceMath.UiMin;
            }

            HardwareText.Text = string.Join(" & ", gpus);

            if (gpus.Count > 1) HardwareIcon.Fill = MixedBlue;
            else if (nv) HardwareIcon.Fill = NvidiaGreen;
            else if (amd) HardwareIcon.Fill = AmdRed;
            else HardwareIcon.Fill = IntelBlue;

            return ReadDesktopVibranceLevel() ?? (_amdProxy.IsInitialized ? _amdProxy.GetCurrentVibranceLevel() : VibranceMath.UiMin);
        }

        // ──────────────────────────── Settings ───────────────────────────

        private void LoadSettings()
        {
            var settings = SettingsManager.Load();
            MinimizeToTrayCheckBox.IsChecked = settings.MinimizeToTray;
            EnablePauseHotkeyCheckBox.IsChecked = settings.EnablePauseHotkey;
            AutoStartMonitoringCheckBox.IsChecked = settings.AutoStartMonitoring;

            foreach (var profile in settings.GameProfiles)
            {
                profile.IconImage = IconHelper.GetIcon(profile.ExePath);
                TargetProcesses.Add(profile);
            }

            switch (settings.Theme)
            {
                case "Light": ThemeLightBtn.IsChecked = true; break;
                case "Dark": ThemeDarkBtn.IsChecked = true; break;
                default: ThemeAutoBtn.IsChecked = true; break;
            }
        }

        private void ScheduleSave()
        {
            if (_isInitializing) return;
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }

        private void SaveSettings()
        {
            SettingsManager.Save(new AppSettings
            {
                MinimizeToTray = MinimizeToTrayCheckBox.IsChecked == true,
                Theme = ThemeLightBtn.IsChecked == true ? "Light" : ThemeDarkBtn.IsChecked == true ? "Dark" : "Auto",
                EnablePauseHotkey = EnablePauseHotkeyCheckBox.IsChecked == true,
                PauseHotkey = PauseHotkeyTextBox.Text,
                AutoStartMonitoring = AutoStartMonitoringCheckBox.IsChecked == true,
                GameProfiles = TargetProcesses.ToList()
            });
        }

        // ─────────────────────────── Lifecycle ───────────────────────────

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Minimized && MinimizeToTrayCheckBox.IsChecked == true)
            {
                Hide();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _saveDebounce.Stop();
            SaveSettings();

            _pauseHotkey?.Dispose();

            _automator?.Stop();
            _automator = null;

            DisplayManager.RestoreAll();

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            (_updateService as IDisposable)?.Dispose();
            base.OnClosed(e);
        }

        // ──────────────────────────── Vibrance ───────────────────────────

        private void ApplyProfile(GameProfile? profile) => ApplyProfile(profile, touchResolution: true);

        /// <param name="touchResolution">
        /// False for live desktop-slider previews, which must never change or restore the display mode.
        /// </param>
        private void ApplyProfile(GameProfile? profile, bool touchResolution)
        {
            Dispatcher.InvokeAsync(() =>
            {
                int vibranceLevel = profile?.VibranceLevel ?? (int)WindowsVibranceSlider.Value;
                string targetDisplay = profile?.TargetDisplay ?? "All";

                lock (_hardwareLock)
                {
                    if (_nvidiaProxy.IsInitialized) _nvidiaProxy.SetVibranceLevel(vibranceLevel, targetDisplay);
                    if (_amdProxy.IsInitialized) _amdProxy.SetVibranceLevel(vibranceLevel, targetDisplay);
                    if (_intelProxy.IsInitialized) _intelProxy.SetVibranceLevel(vibranceLevel, targetDisplay);
                }

                if (!touchResolution) return;

                var res = profile != null && profile.ChangeResolution ? DisplayResolution.Parse(profile.TargetResolution) : null;
                if (res != null)
                {
                    string? devName = targetDisplay == "Primary" ? DisplayManager.GetDisplays().FirstOrDefault(d => d.IsPrimary)?.DeviceName : null;
                    DisplayManager.SetResolution(devName, res.Width, res.Height, res.RefreshRate);
                }
                else
                {
                    // No-op unless a previous profile changed the mode; then restores the user's configured mode.
                    DisplayManager.RestoreAll();
                }
            });
        }

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isInitializing || WindowsVibranceValue == null) return;

            _sliderChangeVersion++;
            int level = (int)WindowsVibranceSlider.Value;
            WindowsVibranceValue.Text = $"{level}%";

            // Live desktop preview (whether or not monitoring is running); never alters the display mode.
            ApplyProfile(null, touchResolution: false);
        }

        private void GameSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isInitializing) return;
            _automator?.UpdateProfiles(TargetProcesses.ToList());
            ScheduleSave();
        }

        private void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _automator?.UpdateProfiles(TargetProcesses.ToList());
            ScheduleSave();
        }

        private void ToggleMonitoring(bool fromHotkey = false)
        {
            if (!IsAutomatorRunning)
            {
                if (TargetProcesses.Count == 0) return;

                _automator = new VibranceAutomator(TargetProcesses.ToList(), ApplyProfile);
                _automator.Start();
                Logger.Info($"Monitoring started for {TargetProcesses.Count} game(s).");

                ToggleAutomationButton.Content = "STOP MONITORING";
                ToggleAutomationButton.Background = StopButtonRed;
                MonitoringDot.Fill = ActiveGreen;
                MonitoringText.Text = "Active";
                AddGameButton.IsEnabled = false;
                ProfilesMenuButton.IsEnabled = false;
                ProcessListBox.IsHitTestVisible = false;
                ProcessListBox.Opacity = 0.5;

                if (!fromHotkey && MinimizeToTrayCheckBox.IsChecked == true)
                {
                    WindowState = WindowState.Minimized;
                }
            }
            else
            {
                _automator?.Stop();
                _automator = null;
                Logger.Info("Monitoring stopped.");

                ToggleAutomationButton.Content = "START MONITORING";
                ToggleAutomationButton.Background = StartButtonBlue;
                MonitoringDot.Fill = IdleGrey;
                MonitoringText.Text = fromHotkey ? "Paused" : "Idle";
                AddGameButton.IsEnabled = true;
                ProfilesMenuButton.IsEnabled = true;
                ProcessListBox.IsHitTestVisible = true;
                ProcessListBox.Opacity = 1.0;
            }
        }

        private void ToggleAutomationButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleMonitoring();
        }

        private void PauseHotkeyTextBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            e.Handled = true;

            var key = (e.Key == Key.System ? e.SystemKey : e.Key);

            if (key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            var modifiers = Keyboard.Modifiers;
            _pauseHotkey?.Unregister();

            if (_pauseHotkey != null && _pauseHotkey.Register(key, modifiers))
            {
                string keyName = key.ToString();
                string modName = modifiers == ModifierKeys.None ? "" : modifiers.ToString().Replace(", ", "+") + "+";
                PauseHotkeyTextBox.Text = $"{modName}{keyName}";

                var settings = SettingsManager.Load();
                settings.PauseHotkey = PauseHotkeyTextBox.Text;
                SettingsManager.Save(settings);
            }
            else
            {
                PauseHotkeyTextBox.Text = "Failed to register";
            }
        }

        private void ClearPauseHotkey_Click(object sender, RoutedEventArgs e)
        {
            _pauseHotkey?.Unregister();
            PauseHotkeyTextBox.Text = string.Empty;
            var settings = SettingsManager.Load();
            settings.PauseHotkey = string.Empty;
            SettingsManager.Save(settings);
        }

        private void EnablePauseHotkeyCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            if (EnablePauseHotkeyCheckBox.IsChecked == true)
            {
                if (!string.IsNullOrEmpty(PauseHotkeyTextBox.Text) && PauseHotkeyTextBox.Text != "Failed to register")
                {
                    RegisterHotkeyFromString(PauseHotkeyTextBox.Text);
                }
            }
            else
            {
                _pauseHotkey?.Unregister();
            }
            ScheduleSave();
        }

        // ─────────────────────────── Game list ───────────────────────────

        private void AddProfile(GameProfile profile)
        {
            if (GameProfileFactory.ContainsExe(TargetProcesses, profile.ExeName)) return;
            TargetProcesses.Add(profile);
            _automator?.UpdateProfiles(TargetProcesses.ToList());
        }

        private void RemoveProcess_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button { DataContext: GameProfile profile })
            {
                TargetProcesses.Remove(profile);
                _automator?.UpdateProfiles(TargetProcesses.ToList());
            }
        }

        private void AddGameButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button { ContextMenu: not null } btn)
            {
                btn.ContextMenu.PlacementTarget = btn;
                btn.ContextMenu.IsOpen = true;
            }
        }

        private void ProfilesMenuButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button { ContextMenu: not null } btn)
            {
                ExportProfilesMenuItem.IsEnabled = TargetProcesses.Count > 0;
                btn.ContextMenu.PlacementTarget = btn;
                btn.ContextMenu.IsOpen = true;
            }
        }

        private void ExportProfilesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (TargetProcesses.Count == 0) return;

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Game Profiles",
                Filter = "ReVibranceGUI Profiles (*.json)|*.json",
                DefaultExt = ".json",
                FileName = "revibrance-profiles.json"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                ProfileSharingService.ExportToFile(TargetProcesses, dialog.FileName);
                Logger.Info($"Exported {TargetProcesses.Count} profile(s) to {dialog.FileName}");
                System.Windows.MessageBox.Show(
                    $"Exported {TargetProcesses.Count} profile(s) successfully.",
                    "Export Profiles", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to export profiles", ex);
                System.Windows.MessageBox.Show(
                    $"Failed to export profiles: {ex.Message}",
                    "Export Profiles", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ImportProfilesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Game Profiles",
                Filter = "ReVibranceGUI Profiles (*.json)|*.json",
                DefaultExt = ".json"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                var (incoming, droppedInvalid) = ProfileSharingService.ImportFromFile(dialog.FileName);
                var result = ProfileSharingService.MergeInto(TargetProcesses, incoming, droppedInvalid);

                if (result.AddedCount > 0)
                {
                    _automator?.UpdateProfiles(TargetProcesses.ToList());
                    ScheduleSave();
                }

                string summary = $"Imported {result.AddedCount} profile(s).";
                if (result.SkippedDuplicateCount > 0)
                {
                    summary += $"\nSkipped {result.SkippedDuplicateCount} existing profile(s).";
                }
                if (result.DroppedInvalidCount > 0)
                {
                    summary += $"\nIgnored {result.DroppedInvalidCount} invalid entry(ies).";
                }

                Logger.Info($"Imported profiles from {dialog.FileName}: added={result.AddedCount}, skipped={result.SkippedDuplicateCount}, invalid={result.DroppedInvalidCount}");
                System.Windows.MessageBox.Show(summary, "Import Profiles", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to import profiles", ex);
                System.Windows.MessageBox.Show(
                    $"Failed to import profiles: {ex.Message}",
                    "Import Profiles", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ScanGamesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            List<Scanners.GameInstall> games;
            try
            {
                games = await Task.Run(() =>
                {
                    var results = new List<Scanners.GameInstall>();
                    Scanners.IGameScanner[] scanners =
                    {
                        new Scanners.SteamScanner(),
                        new Scanners.EpicScanner(),
                        new Scanners.GOGScanner(),
                        new Scanners.BlizzardScanner()
                    };
                    foreach (var scanner in scanners)
                    {
                        try { results.AddRange(scanner.Scan()); }
                        catch (Exception ex) { Logger.Warn($"{scanner.GetType().Name} failed", ex); }
                    }
                    return results;
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Game scan failed", ex);
                return;
            }

            var labelled = games
                .Where(g => g.ExeName != "unknown.exe")
                .Select(g => (Label: GameProfileFactory.FormatScanLabel(g.Platform, g.Name, g.ExeName), Game: g))
                .ToList();

            var window = new SelectionWindow("Scan Results", "Select a game to monitor:", labelled.Select(x => x.Label).ToList())
            {
                Owner = this
            };
            if (window.ShowDialog() != true || window.SelectedItem is not string selected) return;

            var match = labelled.FirstOrDefault(x => x.Label == selected).Game;
            string? exePath = null;
            if (match != null)
            {
                exePath = !string.IsNullOrEmpty(match.ExePath)
                    ? match.ExePath
                    : !string.IsNullOrEmpty(match.InstallPath) ? System.IO.Path.Combine(match.InstallPath, match.ExeName) : null;
            }

            AddProfile(GameProfileFactory.Create(selected, GameProfileFactory.ExtractExeName(selected), exePath));
        }

        private void RunningProcessesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var procMap = new Dictionary<string, string?>();

            foreach (var p in Process.GetProcesses())
            {
                using (p) // R1: dispose every Process handle.
                {
                    try
                    {
                        if (string.IsNullOrEmpty(p.MainWindowTitle)) continue;

                        string label = $"{p.MainWindowTitle} ({p.ProcessName}.exe)";
                        string? path = null;
                        try { path = p.MainModule?.FileName; } catch { /* Access denied for elevated/protected processes. */ }
                        procMap.TryAdd(label, path);
                    }
                    catch
                    {
                        // Process exited while enumerating.
                    }
                }
            }

            var sorted = procMap.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase).ToList();
            var window = new SelectionWindow("Running Processes", "Select a running process:", sorted) { Owner = this };
            if (window.ShowDialog() != true || window.SelectedItem is not string selected) return;

            procMap.TryGetValue(selected, out string? exePath);
            AddProfile(GameProfileFactory.Create(selected, GameProfileFactory.ExtractExeName(selected), exePath));
        }

        private void BrowseMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                DefaultExt = ".exe",
                Filter = "Executables (.exe)|*.exe"
            };
            if (dialog.ShowDialog() != true) return;

            string exeName = System.IO.Path.GetFileName(dialog.FileName);
            AddProfile(GameProfileFactory.Create($"[Manual] {exeName}", exeName, dialog.FileName));
        }

        // ──────────────────────────── Options ────────────────────────────

        private void RunOnStartupCheckBox_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            try
            {
                StartupManager.Enable();
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to enable run on startup", ex);
                System.Windows.MessageBox.Show($"Failed to set startup registry key: {ex.Message}");
            }
        }

        private void RunOnStartupCheckBox_Unchecked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            try
            {
                StartupManager.Disable();
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to disable run on startup", ex);
                System.Windows.MessageBox.Show($"Failed to remove startup registry key: {ex.Message}");
            }
        }

        private void ThemeRadioButton_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.RadioButton { IsChecked: true, Content: string theme })
            {
                ApplyTheme(theme);
                ScheduleSave();
            }
        }

        private static void ApplyTheme(string theme)
        {
            bool isDark = true;
            if (theme == "Auto")
            {
                try
                {
                    using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                    if (key?.GetValue("AppsUseLightTheme") is int useLight)
                    {
                        isDark = useLight == 0;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("Could not read Windows theme preference", ex);
                }
            }
            else
            {
                isDark = theme == "Dark";
            }

            if (System.Windows.Application.Current is App app)
            {
                app.Resources.MergedDictionaries.Clear();
                string themeUri = isDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml";
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(themeUri, UriKind.Relative) });
            }
        }

        private static SolidColorBrush Freeze(System.Windows.Media.Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
