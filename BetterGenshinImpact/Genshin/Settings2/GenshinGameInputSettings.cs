using Newtonsoft.Json;

namespace BetterGenshinImpact.Genshin.Settings2;

public class GenshinGameInputSettings
{
    [JsonProperty("scriptVersion")]
    public string ScriptVersion { get; set; } // script version

    [JsonProperty("mouseSensitivity")]
    public string MouseSensitivity { get; set; } // Mouse sensitivity

    [JsonProperty("joypadSenseIndex")]
    public int JoypadSenseIndex { get; set; } // Handle sensitivity index

    [JsonProperty("joypadFocusSenseIndex")]
    public int JoypadFocusSenseIndex { get; set; } // Controller focus sensitivity index

    [JsonProperty("joypadInvertCameraX")]
    public bool JoypadInvertCameraX { get; set; } // Handle X-axis reverse camera

    [JsonProperty("joypadInvertCameraY")]
    public bool JoypadInvertCameraY { get; set; } // Handle Y-axis reverse camera

    [JsonProperty("joypadInvertFocusCameraX")]
    public bool JoypadInvertFocusCameraX { get; set; } // Handle X-axis inversion focus camera

    [JsonProperty("joypadInvertFocusCameraY")]
    public bool JoypadInvertFocusCameraY { get; set; } // Handle Y-axis inversion focus camera

    [JsonProperty("mouseSenseIndex")]
    public int MouseSenseIndex { get; set; } // Mouse sensitivity index

    [JsonProperty("mouseFocusSenseIndex")]
    public int MouseFocusSenseIndex { get; set; } // Mouse focus sensitivity index

    [JsonProperty("touchpadSenseIndex")]
    public int TouchpadSenseIndex { get; set; } // Touchpad sensitivity index

    [JsonProperty("touchpadFocusSenseIndex")]
    public int TouchpadFocusSenseIndex { get; set; } // Touchpad focus sensitivity index

    [JsonProperty("enableTouchpadFocusAcceleration")]
    public bool EnableTouchpadFocusAcceleration { get; set; } // Enable touchpad focus acceleration

    [JsonProperty("lastJoypadDefaultScale")]
    public float LastJoypadDefaultScale { get; set; } // Last handle default scaling

    [JsonProperty("lastJoypadFocusScale")]
    public float LastJoypadFocusScale { get; set; } // Last handle focus zoom

    [JsonProperty("lastPCDefaultScale")]
    public float LastPCDefaultScale { get; set; } // Last PC default scaling

    [JsonProperty("lastPCFocusScale")]
    public float LastPCFocusScale { get; set; } // Last PC focus zoom

    [JsonProperty("lastTouchDefaultScale")]
    public float LastTouchDefaultScale { get; set; } // Last touch default zoom

    [JsonProperty("lastTouchFcousScale")]
    public float LastTouchFocusScale { get; set; } // last touch focus zoom

    [JsonProperty("switchWalkRunByBtn")]
    public bool SwitchWalkRunByBtn { get; set; } // Switch between walking and running with buttons

    [JsonProperty("skiffCameraAutoFix")]
    public bool SkiffCameraAutoFix { get; set; } // Boat camera automatic correction

    [JsonProperty("skiffCameraAutoFixInCombat")]
    public bool SkiffCameraAutoFixInCombat { get; set; } // Automatic correction of boat camera during battle

    [JsonProperty("cameraDistanceRatio")]
    public float CameraDistanceRatio { get; set; } // Camera distance ratio

    [JsonProperty("wwiseVibration")]
    public bool WwiseVibration { get; set; } // Wwise vibration

    [JsonProperty("isYInited")]
    public bool IsYInited { get; set; } // Is the Y axis initialized?

    [JsonProperty("joypadSenseIndexY")]
    public int JoypadSenseIndexY { get; set; } // Handle Y-axis sensitivity index

    [JsonProperty("joypadFocusSenseIndexY")]
    public int JoypadFocusSenseIndexY { get; set; } // Handle Y-axis focus sensitivity index

    [JsonProperty("mouseSenseIndexY")]
    public int MouseSenseIndexY { get; set; } // Mouse Y-axis sensitivity index

    [JsonProperty("mouseFocusSenseIndexY")]
    public int MouseFocusSenseIndexY { get; set; } // Mouse Y-axis focus sensitivity index

    [JsonProperty("touchpadSenseIndexY")]
    public int TouchpadSenseIndexY { get; set; } // Touchpad Y-axis sensitivity index

    [JsonProperty("touchpadFocusSenseIndexY")]
    public int TouchpadFocusSenseIndexY { get; set; } // Touchpad Y-axis focus sensitivity index

    [JsonProperty("lastJoypadDefaultScaleY")]
    public float LastJoypadDefaultScaleY { get; set; } // The last handle Y-axis default scaling

    [JsonProperty("lastJoypadFocusScaleY")]
    public float LastJoypadFocusScaleY { get; set; } // Last handle Y axis focus scaling

    [JsonProperty("lastPCDefaultScaleY")]
    public float LastPCDefaultScaleY { get; set; } // The last PC Y-axis default scaling

    [JsonProperty("lastPCFocusScaleY")]
    public float LastPCFocusScaleY { get; set; } // Last PC Y axis focus zoom

    [JsonProperty("lastTouchDefaultScaleY")]
    public float LastTouchDefaultScaleY { get; set; } // Last touch Y axis default scaling

    [JsonProperty("lastTouchFcousScaleY")]
    public float LastTouchFocusScaleY { get; set; } // Last touch Y axis focus zoom

    public static GenshinGameInputSettings? Parse(string json)
    {
        return JsonConvert.DeserializeObject<GenshinGameInputSettings>(json);
    }
}