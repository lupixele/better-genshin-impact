using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using BetterGenshinImpact.Genshin.Settings;
using Microsoft.Win32;
using Newtonsoft.Json;
using JsonSerializerOptions = System.Text.Json.JsonSerializerOptions;

namespace BetterGenshinImpact.Genshin.Settings2;

public class GenshinGameSettings
{
    [JsonProperty("deviceUUID")]
    public string DeviceUUID { get; set; } // device unique identifier

    [JsonProperty("userLocalDataVersionId")]
    public string UserLocalDataVersionId { get; set; } // User local data version ID

    [JsonProperty("deviceLanguageType")]
    public int DeviceLanguageType { get; set; } // Device language type

    [JsonProperty("deviceVoiceLanguageType")]
    public int DeviceVoiceLanguageType { get; set; } // Device voice language type

    [JsonProperty("selectedServerName")]
    public string SelectedServerName { get; set; } // Selected server name

    [JsonProperty("localLevelIndex")]
    public int LocalLevelIndex { get; set; } // local level index

    [JsonProperty("deviceID")]
    public string DeviceID { get; set; } // Device ID

    [JsonProperty("targetUID")]
    public string TargetUID { get; set; } // target user id

    [JsonProperty("curAccountName")]
    public string CurAccountName { get; set; } // Current account name

    [JsonProperty("uiSaveData")]
    public string UiSaveData { get; set; } // UI save data

    [JsonProperty("inputData")]
    public string InputData { get; set; } // Enter setup data

    [JsonProperty("graphicsData")]
    public string GraphicsData { get; set; } // Graphic settings data

    [JsonProperty("globalPerfData")]
    public string GlobalPerfData { get; set; } // Global performance data

    [JsonProperty("miniMapConfig")]
    public int MiniMapConfig { get; set; } // Minimap lock 0: Lock player perspective 1: Lock direction

    [JsonProperty("enableCameraSlope")]
    public bool EnableCameraSlope { get; set; } // Enable camera slope

    [JsonProperty("enableCameraCombatLock")]
    public bool EnableCameraCombatLock { get; set; } // Enable camera combat lock

    [JsonProperty("completionPkg")]
    public bool CompletionPkg { get; set; } // completed package

    [JsonProperty("completionPlayGoPkg")]
    public bool CompletionPlayGoPkg { get; set; } // Completed PlayGo package

    [JsonProperty("onlyPlayWithPSPlayer")]
    public bool OnlyPlayWithPSPlayer { get; set; } // Play only with PS players

    [JsonProperty("onlyPlayWithXboxPlayer")]
    public bool OnlyPlayWithXboxPlayer { get; set; } // Play only with Xbox players

    [JsonProperty("needPlayGoFullPkgPatch")]
    public bool NeedPlayGoFullPkgPatch { get; set; } // Requires PlayGo full package patch

    [JsonProperty("resinNotification")]
    public bool ResinNotification { get; set; } // Resin Notice

    [JsonProperty("exploreNotification")]
    public bool ExploreNotification { get; set; } // Explore notifications

    [JsonProperty("volumeGlobal")]
    public int VolumeGlobal { get; set; } // global volume

    [JsonProperty("volumeSFX")]
    public int VolumeSFX { get; set; } // sound effect volume

    [JsonProperty("volumeMusic")]
    public int VolumeMusic { get; set; } // music volume

    [JsonProperty("volumeVoice")]
    public int VolumeVoice { get; set; } // Voice volume

    [JsonProperty("audioAPI")]
    public int AudioAPI { get; set; } // Audio API

    [JsonProperty("audioDynamicRange")]
    public int AudioDynamicRange { get; set; } // audio dynamic range

    [JsonProperty("audioOutput")]
    public int AudioOutput { get; set; } // audio output

    [JsonProperty("_audioSuccessInit")]
    public bool AudioSuccessInit { get; set; } // Audio initialized successfully

    [JsonProperty("enableAudioChangeAndroidMinimumBufferCapacity")]
    public bool EnableAudioChangeAndroidMinimumBufferCapacity { get; set; } // Enable changing Android minimum buffer size for audio

    [JsonProperty("audioAndroidMiniumBufferCapacity")]
    public int AudioAndroidMiniumBufferCapacity { get; set; } // Android audio minimum buffer size

    [JsonProperty("vibrationLevel")]
    public int VibrationLevel { get; set; } // Vibration level

    [JsonProperty("vibrationIntensity")]
    public int VibrationIntensity { get; set; } // Vibration intensity

    [JsonProperty("usingNewVibrationSetting")]
    public bool UsingNewVibrationSetting { get; set; } // Use new vibration settings

    [JsonProperty("motionBlur")]
    public bool MotionBlur { get; set; } // motion blur

    [JsonProperty("gyroAiming")]
    public bool GyroAiming { get; set; } // Gyro aiming

    [JsonProperty("gyroHorMoveSpeedIndex")]
    public int GyroHorMoveSpeedIndex { get; set; } // Gyroscope horizontal movement speed index

    [JsonProperty("gyroVerMoveSpeedIndex")]
    public int GyroVerMoveSpeedIndex { get; set; } // Gyroscope vertical movement speed index

    [JsonProperty("gyroHorReverse")]
    public bool GyroHorReverse { get; set; } // Gyro horizontal inversion

    [JsonProperty("gyroVerReverse")]
    public bool GyroVerReverse { get; set; } // Gyroscope vertical inversion

    [JsonProperty("gyroRotateType")]
    public int GyroRotateType { get; set; } // Gyro rotation type

    [JsonProperty("gyroExcludeRightStickVerInput")]
    public bool GyroExcludeRightStickVerInput { get; set; } // Gyroscope excludes right stick vertical input

    [JsonProperty("firstHDRSetting")]
    public bool FirstHDRSetting { get; set; } // First time HDR setup

    [JsonProperty("maxLuminosity")]
    public float MaxLuminosity { get; set; } // maximum brightness

    [JsonProperty("uiPaperWhite")]
    public float UiPaperWhite { get; set; } // UI white

    [JsonProperty("scenePaperWhite")]
    public float ScenePaperWhite { get; set; } // The scene is blank

    /// <summary>
    /// 2.200000047683716
    /// </summary>
    [JsonProperty("gammaValue")]
    public string GammaValue { get; set; } // gamma value

    [JsonProperty("enableHDR")]
    public bool EnableHDR { get; set; } // Enable HDR

    [JsonProperty("_overrideControllerMapKeyList")]
    public List<string> OverrideControllerMapKeyList { get; set; } // Override controller map key list

    [JsonProperty("_overrideControllerMapValueList")]
    public List<string> OverrideControllerMapValueList { get; set; } // Override controller mapping value list

    [JsonProperty("overrideInputKeyMapKeyList")]
    public List<int>? OverrideInputKeyMapKeyList { get; set; } // New version of keyboard and mouse mapping configuration key list

    [JsonProperty("overrideInputKeyMapValueList")]
    public List<string>? OverrideInputKeyMapValueList { get; set; } // New version of keyboard and mouse mapping configuration value list

    [JsonProperty("pcTpsAimControlType")]
    public TpsAimControlType? PcTpsAimControlType { get; set; } // Winter third-person shooting operation defaults, 0: Default plan two 1: Default plan one

    [Newtonsoft.Json.JsonIgnore]
    public InputKeyMapSettings InputKeyMap { get; private set; } = InputKeyMapSettings.Empty;

    [JsonProperty("rewiredMapMigrateRecord")]
    public List<string> RewiredMapMigrateRecord { get; set; } // Rewiring map migration record

    [JsonProperty("rewiredDisableKeyboard")]
    public bool RewiredDisableKeyboard { get; set; } // Rewiring disables the keyboard

    [JsonProperty("rewiredEnableKeyboard")]
    public bool RewiredEnableKeyboard { get; set; } // Rewire enabled keyboard

    [JsonProperty("rewiredEnableEDS")]
    public bool RewiredEnableEDS { get; set; } // Rewire to enable EDS

    [JsonProperty("disableRewiredDelayInit")]
    public bool DisableRewiredDelayInit { get; set; } // Disable rewiring delayed initialization

    [JsonProperty("disableRewiredInitProtection")]
    public bool DisableRewiredInitProtection { get; set; } // Disable rewiring initialization protection

    [JsonProperty("disableSetJoyInfoForWebViewOnPCMobile")]
    public bool DisableSetJoyInfoForWebViewOnPCMobile { get; set; } // Disable WebView settings Joy information on PC and mobile devices

    [JsonProperty("conflictKeyBindingElementId")]
    public List<int> ConflictKeyBindingElementId { get; set; } // Conflicting keybind element ID

    [JsonProperty("conflictKeyBindingActionId")]
    public List<int> ConflictKeyBindingActionId { get; set; } // Conflicting key binding action ID

    [JsonProperty("lastSeenPreDownloadTime")]
    public long LastSeenPreDownloadTime { get; set; } // Last seen pre-download time

    [JsonProperty("lastSeenSettingResourceTabScriptVersion")]
    public string LastSeenSettingResourceTabScriptVersion { get; set; } // Last seen version of the set resource tag script

    [JsonProperty("enableEffectAssembleInEditor")]
    public bool EnableEffectAssembleInEditor { get; set; } // Enable assembling effects in the editor

    [JsonProperty("forceDisableQuestResourceManagement")]
    public bool ForceDisableQuestResourceManagement { get; set; } // Forcefully disable task resource management

    [JsonProperty("needReportQuestResourceDeleteStatusFiles")]
    public bool NeedReportQuestResourceDeleteStatusFiles { get; set; } // Need to report task resource deletion status file

    [JsonProperty("disableTeamPageBackgroundSwitch")]
    public bool DisableTeamPageBackgroundSwitch { get; set; } // Disable team page background switching

    [JsonProperty("disableHttpDns")]
    public bool DisableHttpDns { get; set; } // Disable HTTP DNS

    [JsonProperty("mtrCached")]
    public bool MtrCached { get; set; } // MTR cache

    [JsonProperty("mtrIsOpen")]
    public bool MtrIsOpen { get; set; } // Is MTR on?

    [JsonProperty("mtrMaxTTL")]
    public int MtrMaxTTL { get; set; } // MTR maximum TTL

    [JsonProperty("mtrTimeOut")]
    public int MtrTimeOut { get; set; } // MTR timeout

    [JsonProperty("mtrTraceCount")]
    public int MtrTraceCount { get; set; } // MTR tracking times

    [JsonProperty("mtrAbortTimeOutCount")]
    public int MtrAbortTimeOutCount { get; set; } // MTR abort timeout count

    [JsonProperty("mtrAutoTraceInterval")]
    public int MtrAutoTraceInterval { get; set; } // MTR automatic tracking interval

    [JsonProperty("mtrTraceCDEachReason")]
    public int MtrTraceCDEachReason { get; set; } // MTR cooldown per reason

    [JsonProperty("mtrTimeInterval")]
    public int MtrTimeInterval { get; set; } // MTR time interval

    [JsonProperty("mtrBanReasons")]
    public List<string> MtrBanReasons { get; set; } // Reasons for MTR ban

    [JsonProperty("_customDataKeyList")]
    public List<string> CustomDataKeyList { get; set; } // Custom data key list

    [JsonProperty("_customDataValueList")]
    public List<string> CustomDataValueList { get; set; } // Custom data value list

    [JsonProperty("_serializedCodeSwitches")]
    public List<int> SerializedCodeSwitches { get; set; } // serialization code switch

    [JsonProperty("urlCheckCached")]
    public bool UrlCheckCached { get; set; } // URL check cache

    [JsonProperty("urlCheckIsOpen")]
    public bool UrlCheckIsOpen { get; set; } // URL check is enabled

    [JsonProperty("urlCheckAllIP")]
    public bool UrlCheckAllIP { get; set; } // URL check all IPs

    [JsonProperty("urlCheckTimeOut")]
    public int UrlCheckTimeOut { get; set; } // URL check timeout

    [JsonProperty("urlCheckSueecssTraceCount")]
    public int UrlCheckSuccessTraceCount { get; set; } // URL check success tracking count

    [JsonProperty("urlCheckErrorTraceCount")]
    public int UrlCheckErrorTraceCount { get; set; } // URL check error tracking count

    [JsonProperty("urlCheckAbortTimeOutCount")]
    public int UrlCheckAbortTimeOutCount { get; set; } // URL check abort timeout count

    [JsonProperty("urlCheckTimeInterval")]
    public int UrlCheckTimeInterval { get; set; } // URL check interval

    [JsonProperty("urlCheckCDEachReason")]
    public int UrlCheckCDEachReason { get; set; } // URL check cooldown per reason

    [JsonProperty("urlCheckBanReasons")]
    public List<string> UrlCheckBanReasons { get; set; } // URL check prohibited reasons

    [JsonProperty("mtrUseOldWinVersion")]
    public bool MtrUseOldWinVersion { get; set; } // MTR using older versions of Windows

    [JsonProperty("greyTestDeviceUniqueId")]
    public string GreyTestDeviceUniqueId { get; set; } // Grayscale test device unique ID

    [JsonProperty("muteAudioOnAppMinimized")]
    public bool MuteAudioOnAppMinimized { get; set; } // Silence when app is minimized

    [JsonProperty("disableFallbackControllerType")]
    public bool DisableFallbackControllerType { get; set; } // Disable fallback controller type

    [JsonProperty("lastShowDoorProgress")]
    public float LastShowDoorProgress { get; set; } // Door progress last shown

    [JsonProperty("globalPerfSettingVersion")]
    public int GlobalPerfSettingVersion { get; set; } // Global performance settings version


    public static string? GetStrFromRegistry()
    {
        if (GenshinRegistry.GetRegistryKey() is not { } hk)
        {
            return null;
        }

        using (hk)
        {
            string value_name = SearchRegistryName(hk);
            if (hk.GetValue(value_name) is not byte[] rawBytes)
            {
                return null;
            }

            var str = Encoding.UTF8.GetString(rawBytes);
            // Debug.WriteLine(str);

            return str;
        }
    }

    public static GenshinGameSettings? Parse(string json)
    {
        GenshinGameSettings? settings = JsonConvert.DeserializeObject<GenshinGameSettings>(json);
        if (settings is not null)
        {
            settings.InputKeyMap = InputKeyMapSettings.Parse(
                settings.OverrideInputKeyMapKeyList,
                settings.OverrideInputKeyMapValueList);
        }

        return settings;
    }


    private static string SearchRegistryName(RegistryKey key)
    {
        string value_name = string.Empty;
        string[] names = key.GetValueNames();

        foreach (string name in names)
        {
            if (name.Contains("GENERAL_DATA"))
            {
                value_name = name;
                break;
            }
        }

        if (value_name == string.Empty)
        {
            throw new ArgumentException(value_name);
        }

        return value_name;
    }
}
