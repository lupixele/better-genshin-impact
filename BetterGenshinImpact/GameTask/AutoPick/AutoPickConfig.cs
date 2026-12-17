using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.AutoPick
{
    public enum AutoPickMode
    {
        Blacklist,
        Whitelist
    }

    /// <summary>
    /// May not work properly in resolutions other than 16:9
    /// </summary>
    [Serializable]
    public partial class AutoPickConfig : ObservableObject
    {
        /// <summary>
        /// Is the trigger enabled?
        /// </summary>
        [ObservableProperty] private bool _enabled = true;

        /// <summary>
        /// Starting offset on the left side of picked text in 1080p
        /// </summary>
        [ObservableProperty] private int _itemIconLeftOffset = 60;

        /// <summary>
        /// Starting offset of picked text at 1080p
        /// </summary>
        [ObservableProperty] private int _itemTextLeftOffset = 115;

        /// <summary>
        /// Termination offset of picked text at 1080p
        /// </summary>
        [ObservableProperty] private int _itemTextRightOffset = 400;

        /// <summary>
        /// text recognition engine
        /// - Paddle
        /// - Yap
        /// </summary>
        [ObservableProperty]
        private string _ocrEngine = PickOcrEngineEnum.Paddle.ToString();

        /// <summary>
        /// Rapid mode
        /// Ignore the text recognition results and pick them directly
        /// </summary>

        [ObservableProperty] private bool _fastModeEnabled = false;

        /// <summary>
        /// Custom key pickup
        /// </summary>
        [ObservableProperty] private string _pickKey = "F";

        /// <summary>
        /// Automatic pickup list mode
        /// </summary>
        [ObservableProperty]
        [property: JsonConverter(typeof(JsonStringEnumConverter<AutoPickMode>))]
        private AutoPickMode _mode = AutoPickMode.Whitelist;

        // Blacklist mode pickup rule enabled status
        [ObservableProperty]
        private bool _blacklistModePickEnabled = false;

        // Whitelist mode no-pickup rule enabled status
        [ObservableProperty]
        private bool _whitelistModeDoNotPickEnabled = true;

        /// <summary>
        /// Compatible with the old version of the whitelist switch, the picking rules will be migrated to the blacklist mode after reading.
        /// </summary>
        [JsonPropertyName("whiteListEnabled")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? LegacyWhiteListEnabled { get; set; }

        public void MigrateLegacyConfig()
        {
            if (LegacyWhiteListEnabled is null)
            {
                return;
            }

            Mode = AutoPickMode.Blacklist;
            BlacklistModePickEnabled = LegacyWhiteListEnabled.Value;
            LegacyWhiteListEnabled = null;
        }
    }
}
