using System;
using System.Windows.Forms;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Platform.Wine;

namespace BetterGenshinImpact.Core.Monitor
{
    public partial class MouseKeyMonitor
    {
        private WinePlatformAddon? _wineAddon;

        /// <summary>
        /// [Wine-specific] Try to initialize the polling mechanism
        /// </summary>
        private void TrySubscribeWinePolling()
        {
            // If it’s not Wine, just go back and be safe
            if (!WinePlatformAddon.IsRunningOnWine)
                return;

            // Initialize the Addon tool
            _wineAddon = new WinePlatformAddon(null);

            // To start polling, point to PollingLoop below
            _wineAddon.StartPolling(PollingLoop, 15);
        }

        /// <summary>
        /// [Wine-specific] Polling loop logic
        /// </summary>
        private void PollingLoop()
        {
            // 1. Handling F keys (interaction keys)
            bool isFDown = WinePlatformAddon.IsKeyDown(_pickUpKey);
            if (isFDown)
            {
                if (_firstFKeyDownTime == DateTime.MaxValue)
                {
                    _firstFKeyDownTime = DateTime.Now; // just pressed
                }
                else
                {
                    // Hold down: Check if the burst threshold is reached
                    var timeSpan = DateTime.Now - _firstFKeyDownTime;
                    if (
                        timeSpan.TotalMilliseconds > 200
                        && Config.MacroConfig.FPressHoldToContinuationEnabled
                        && !_fTimer.Enabled
                    )
                    {
                        _fTimer.Start();
                    }
                }
            }
            else
            {
                // release
                if (_firstFKeyDownTime != DateTime.MaxValue)
                {
                    _firstFKeyDownTime = DateTime.MaxValue;
                    _fTimer.Stop();
                }
            }

            // 2. Handle Space key (jump key)
            bool isSpaceDown = WinePlatformAddon.IsKeyDown(_releaseControlKey);
            if (isSpaceDown)
            {
                if (_firstSpaceKeyDownTime == DateTime.MaxValue)
                {
                    _firstSpaceKeyDownTime = DateTime.Now;
                }
                else
                {
                    var timeSpan = DateTime.Now - _firstSpaceKeyDownTime;
                    if (
                        timeSpan.TotalMilliseconds > 300
                        && Config.MacroConfig.SpacePressHoldToContinuationEnabled
                        && !_spaceTimer.Enabled
                    )
                    {
                        _spaceTimer.Start();
                    }
                }
            }
            else
            {
                if (_firstSpaceKeyDownTime != DateTime.MaxValue)
                {
                    _firstSpaceKeyDownTime = DateTime.MaxValue;
                    _spaceTimer.Stop();
                }
            }
        }

        private void DisposeWineAddon()
        {
            _wineAddon?.Dispose();
            _wineAddon = null;
        }
    }
}
