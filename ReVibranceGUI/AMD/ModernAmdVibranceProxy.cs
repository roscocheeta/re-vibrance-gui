using ReVibranceGUI.Services;
using vibrance.GUI.AMD.vendor;

namespace ReVibranceGUI.AMD
{
    public class ModernAmdVibranceProxy
    {
        private readonly IAmdAdapter? _amdAdapter;
        private readonly Func<IEnumerable<DisplayDevice>> _getDisplays;
        private int _lastAppliedLevel = 50;

        public bool IsInitialized { get; private set; }

        /// <summary>
        /// Upstream ADL wrapper does not expose a saturation getter, so external hardware sync
        /// must not overwrite the UI slider from AMD reads.
        /// </summary>
        public bool SupportsHardwareRead => false;

        public ModernAmdVibranceProxy()
        {
            _getDisplays = DisplayManager.GetDisplays;
            try
            {
                _amdAdapter = Environment.Is64BitProcess ? new AmdAdapter64() : new AmdAdapter32();

                IsInitialized = _amdAdapter.IsAvailable();
                if (IsInitialized)
                {
                    _amdAdapter.Init();
                    Logger.Info("AMD ADL initialized.");
                }
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                Logger.Info($"AMD ADL not available ({ex.GetType().Name}); AMD support disabled.");
            }
        }

        internal ModernAmdVibranceProxy(IAmdAdapter amdAdapter, Func<IEnumerable<DisplayDevice>>? getDisplays = null)
        {
            _amdAdapter = amdAdapter;
            _getDisplays = getDisplays ?? DisplayManager.GetDisplays;
            try
            {
                IsInitialized = _amdAdapter.IsAvailable();
                if (IsInitialized)
                {
                    _amdAdapter.Init();
                }
            }
            catch (Exception ex)
            {
                IsInitialized = false;
                Logger.Info($"AMD ADL not available ({ex.GetType().Name}); AMD support disabled.");
            }
        }

        public string GetGpuNames()
        {
            if (!IsInitialized || _amdAdapter == null) return "AMD GPU";

            try
            {
                var names = _amdAdapter.GetAdapterNames();
                if (names is { Count: > 0 })
                {
                    return string.Join(" / ", names);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Error getting AMD GPU names", ex);
            }
            return "AMD GPU";
        }

        public int GetCurrentVibranceLevel()
        {
            // The upstream ADL wrapper does not expose a saturation getter.
            // Return the last level we applied (defaulting to neutral 50% at startup)
            // so startup never resets the screen to monochrome.
            return _lastAppliedLevel;
        }

        public void SetVibranceLevel(int level, string targetDisplay = "All")
        {
            if (!IsInitialized || _amdAdapter == null) return;

            try
            {
                int clamped = VibranceMath.ClampUi(level);
                int amdLevel = VibranceMath.UiToAmd(clamped);
                if (targetDisplay == "All")
                {
                    _amdAdapter.SetSaturationOnAllDisplays(amdLevel);
                    _lastAppliedLevel = clamped;
                }
                else if (targetDisplay == "Primary")
                {
                    var primary = _getDisplays().FirstOrDefault(d => d.IsPrimary);
                    if (primary != null)
                    {
                        // The AMD wrapper expects the display name
                        _amdAdapter.SetSaturationOnDisplay(amdLevel, primary.DeviceName);
                        _lastAppliedLevel = clamped;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"Error setting AMD saturation for level {level}", ex);
            }
        }
    }
}
