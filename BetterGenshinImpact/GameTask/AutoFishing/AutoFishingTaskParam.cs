using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using Microsoft.ClearScript;
using System.Globalization;

namespace BetterGenshinImpact.GameTask.AutoFishing
{
    /// <summary>
    /// Automatic fishing task parameters
    /// </summary>
    public class AutoFishingTaskParam : BaseTaskParam
    {
        /// <summary>
        /// Configure root. The parameter class is directly constructed by scripts and interfaces. No creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        /// </summary>
        private static AllConfig Config => ConfigService.Config!;

        /// <summary>
        /// Create parameters with default values ​​(consistent with the default value of <see cref="AutoFishingConfig"/>) for use by JSON deserialization and default parameters
        /// </summary>
        public AutoFishingTaskParam() : base(null)
        {
        }

        /// <summary>
        /// Create parameter with specified value
        /// </summary>
        /// <param name="wholeProcessTimeoutSeconds">Entire task timeout (seconds) </param>
        /// <param name="throwRodTimeOutTimeoutSeconds">Timeout time (seconds) after throwing the rod without taking the bait </param>
        /// <param name="fishingTimePolicy">Day and Night Strategy</param>
        /// <param name="saveScreenshotOnKeyTick">Whether to save keyframe screenshots</param>
        /// <param name="cultureInfo">Game language, when null, read the configuration </param>
        public AutoFishingTaskParam(int wholeProcessTimeoutSeconds, int throwRodTimeOutTimeoutSeconds, FishingTimePolicy fishingTimePolicy, bool saveScreenshotOnKeyTick, CultureInfo? cultureInfo) : base(cultureInfo)
        {
            WholeProcessTimeoutSeconds = wholeProcessTimeoutSeconds;
            ThrowRodTimeOutTimeoutSeconds = throwRodTimeOutTimeoutSeconds;
            FishingTimePolicy = fishingTimePolicy;
            SaveScreenshotOnKeyTick = saveScreenshotOnKeyTick;
        }

        /// <summary>
        /// The entire task timeout (seconds), default 300
        /// </summary>
        public int WholeProcessTimeoutSeconds { get; set; } = 300;

        /// <summary>
        /// Timeout (seconds) for not taking the bait after throwing the rod, default 15
        /// </summary>
        public int ThrowRodTimeOutTimeoutSeconds { get; set; } = 15;

        /// <summary>
        /// Day and night strategy: catch fish all day, only catch fish during the day or night, do not adjust the time, default all day
        /// </summary>
        public FishingTimePolicy FishingTimePolicy { get; set; } = FishingTimePolicy.All;

        /// <summary>
        /// Whether to save keyframes and error screenshots, not saved by default
        /// </summary>
        public bool SaveScreenshotOnKeyTick { get; set; }

        /// <summary>
        /// Build task parameters from JS request parameters
        /// </summary>
        /// <param name="config"></param>
        /// <returns></returns>
        public static AutoFishingTaskParam BuildFromSoloTaskConfig(object? config)
        {
            if (config == null)
            {
                return BuildFromConfig(Config.AutoFishingConfig);
            }

            var autoFishingConfig = Config.AutoFishingConfig;

            var jsObject = (ScriptObject)config;
            var wholeProcessTimeoutSeconds = ScriptObjectConverter.GetValue(jsObject, "wholeProcessTimeoutSeconds", autoFishingConfig.WholeProcessTimeoutSeconds);
            var throwRodTimeOutTimeoutSeconds = ScriptObjectConverter.GetValue(jsObject, "throwRodTimeOutTimeoutSeconds", autoFishingConfig.AutoThrowRodTimeOut);
            var fishingTimePolicy = (FishingTimePolicy)ScriptObjectConverter.GetValue(jsObject, "fishingTimePolicy", (int)autoFishingConfig.FishingTimePolicy);
            var saveScreenshotOnKeyTick = ScriptObjectConverter.GetValue(jsObject, "saveScreenshotOnKeyTick", false);

            return new AutoFishingTaskParam(wholeProcessTimeoutSeconds, throwRodTimeOutTimeoutSeconds, fishingTimePolicy, saveScreenshotOnKeyTick, null);
        }

        /// <summary>
        /// Build task parameters from configuration file
        /// </summary>
        /// <param name="config"></param>
        /// <param name="saveScreenshotOnKeyTick"></param>
        /// <returns></returns>
        public static AutoFishingTaskParam BuildFromConfig(AutoFishingConfig config, bool saveScreenshotOnKeyTick = false)
        {
            CultureInfo cultureInfo = new CultureInfo(Config.OtherConfig.GameCultureInfoName);
            return new AutoFishingTaskParam(config.WholeProcessTimeoutSeconds, config.AutoThrowRodTimeOut, config.FishingTimePolicy, saveScreenshotOnKeyTick, cultureInfo);
        }
    }
}
