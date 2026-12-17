using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers.Ui;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Media;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using Region = BetterGenshinImpact.GameTask.Model.Area.Region;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service.I18n;

namespace BetterGenshinImpact.GameTask.AutoSkip;

/*
File description

1. Function introduction.
    When a dialogue is triggered, the plot summary of this round of dialogue will be displayed on the game screen.

2. Implementation method.
    1. This function is completely offline. Most of the plot synopses of Genshin Impact have been generated through the large language model in the early stage, and the results are stored in the Assets/Config/Skip/Synopsis directory provided by BetterGI.Assets.Other. (The specific implementation methods and tools have been open sourced at https://github.com/hrz-x/genshin-impact-synopsis）
    2. Each item in the DialogueSynopsis.json file represents a complete dialogue. The key value is the ID of the conversation (from 0 to n-1), and the value stores the plot summary of the conversation and the hash of some lines of this conversation.
    3. What SynopsisDisplayer (this file) does is to continuously identify the dialogue content and match it with the line hash until a certain hash is matched, and then use MaskWindow to display the introduction on the screen. 

3. Generation of line hash.
    1. OCR extracts conversation text. It is divided into two situations: one is the text of the dialog box, which is extracted as <讲述者>+<对话内容>; the other is the player’s answer (i.e., options), which is extracted as all the answer options and spliced ​​into one.
    2. Eliminate irrelevant characters. Remove all characters except Chinese characters, numbers, and uppercase and lowercase English characters. This is for better matching and compatibility with some OCR recognition errors.
    3. Eliminate repeated text. In order to ensure the uniqueness of the match, only text that appears once is retained. This step removes all meaningless text, such as "..." and "Hmm!". This step will eliminate ~10% of the lines and retain ~90% of high-quality and meaningful lines.
    4. Hash the retained text. The selected algorithm is MD5, which takes the first 12 hexadecimal characters. This method ensures that all 200,000+ lines have no duplicate hash values, and the json file size and memory usage are reduced as much as possible.
    5. According to the number of dialogue lines, keep the hashes of the first 5 to 20 lines of the dialogue. The longer the dialogue, the more hashes are given.
    
4. Performance overhead.
    1. The offline plot summary file is about 5MB, and the loading time of all content is ~100ms.
    2. OCR recognition is divided into two categories: 1) Dialogue content recognition is carried out under the `if(isPlaying)` branch in the OnCapture function, the frequency is controlled to 0.5s once, and the recognition range is only the dialog box below the game; 2) Answer option recognition reuses already implemented functions without additional overhead.
    3. If the conversation has been matched, there will be no matching in this round of conversation. (Most dialogues can be matched successfully in the first 5 sentences)
    4. The collision between md5 and hash takes very little time and is at the subtle level.
    5. This function can be selectively turned on, and there is no performance overhead when turned off.
    6. No additional overhead for non-dialogue scenes. (OnCapture is not called by the trigger)
    7. If there are 15 consecutive OCR failures (if the current dialogue is not in a quick skip dialogue, relax to 40 times) (that is, OCR is performed but the line hash is not matched), in order to avoid continuing to occupy resources, this function will be locked in this round of dialogue.
        Note: This situation often occurs when [players stay in the dialog box for too long before correctly matching the lines]. If quick skipping of plot is enabled, this will generally not happen. This is a compromise to prevent excessive performance at the expense of a small portion of the experience. The [Performance Level] item can be set in the configuration to allow players to make their own choices.
    8. Possible abnormal behavior:
        i) If the name of the key person in the conversation is a rare character, OCR will most likely not be able to recognize it, and it will probably not be matched.
        ii) If the game language is not Simplified Chinese, please do not enable this function, otherwise it will occupy unnecessary OCR resources.
        iii) When the resolution is too low (lower than 1280 * 720), the font of the narrator's title (some characters exist) will be too small, resulting in poor line recognition for such characters.

5. Additional explanation.
    1. The complete dialogue text of Genshin Impact is crawled from [https://gi.yatta.moe/chs/archive/quest]. This website is under continuous maintenance. This feature will continue to be synchronized with version updates.
    2. Currently includes all demon missions, legendary missions, world missions, event missions and commissioned missions in version [7.2] and before. (A very small amount of content may not be covered due to special circumstances. If you encounter it, you are welcome to raise an issue to point it out)
    3. The currently used large model model is [DeepSeek-V4.1-Flash-1017].
    4. Currently there are 2 versions [serious version] and [funny version], which are generated by different styles of prompt words. Players with multiple games can experience the funny version.
    5. Currently, only the game language is [Chinese] and the display language is [Chinese].
    6. Adapt to most game screen resolutions, without limiting the 16:9 ratio. (If anything is not suitable, please contact me https://github.com/hrz-x）


*/

/// <summary>
/// Show synopsis
/// </summary>
public partial class SynopsisDisplayer
{
    private readonly ILogger<SynopsisDisplayer> _logger = App.GetLogger<SynopsisDisplayer>();
    private readonly AutoSkipConfig _config;

    /// <summary>
    /// Mask configuration: display area, font size and color of plot summary
    /// </summary>
    private readonly MaskWindowConfig _maskConfig;

    /// <summary>
    /// Introduction style
    /// 【Serious style】SynopsisStyleType.Serious 
    /// 【Funny Style】SynopsisStyleType.Funny
    /// </summary>
    public string SynopsisStyle { get; }
    private static readonly Dictionary<string, string> AssetsFilePathDict = new()
    {
        [nameof(SynopsisStyleType.Serious)] = Global.Absolute(@"Assets\Config\Skip\Synopsis\DialogueSynopsis.json"),
        [nameof(SynopsisStyleType.Funny)] = Global.Absolute(@"Assets\Config\Skip\Synopsis\DialogueSynopsisFunny.json"),
    };

    /// <summary>
    /// Store the most recent MaxRecentMatchCount matching text to avoid repeated matching
    /// </summary>
    private readonly Queue<string> _recentMatchTexts = new();
    private const int MaxRecentMatchCount = 10;

    /// <summary>
    /// Maximum number of consecutive capture failures. The dialogue advances quickly when skipping quickly, and 15 times is enough; otherwise, relax to 40 times.
    /// Derived directly from the current configuration, the switch can take effect immediately during operation.
    /// </summary>
    private int MaxFailedCatchCount
    {
        get
        {   
            switch (_config.SynopsisPerformance)
            {
                case "Low":
                    return _config.QuicklySkipConversationsEnabled ? 10 : 20;
                case "middle":
                    return _config.QuicklySkipConversationsEnabled ? 15 : 40;
                case "Height":
                    return _config.QuicklySkipConversationsEnabled ? 30 : 60;
                default:
                    return _config.QuicklySkipConversationsEnabled ? 15 : 40;
            }
           
        }
    }
    /// <summary>
    /// Current number of consecutive capture failures
    /// </summary>
    private int _failedCatchCount = 0;
    public void ResetFailedCatchCount() => _failedCatchCount = 0;
    /// <summary>
    /// Minimum continuous capture time interval
    /// </summary>
    private int MinCatchInterval
    {
        get
        {   
            switch (_config.SynopsisPerformance)
            {
                case "Low":
                    return 800;
                case "middle":
                    return 500;
                case "Height":
                    return 200;
                default:
                    return 500;
            }
           
        }
    }
    private DateTime _prevCatchTime = DateTime.MinValue;


    // Plot summary list, subscripted by conversation ID
    private List<string> _synopsis = [];
    // Mapping of line hashes to conversation IDs
    private Dictionary<string, int> _hashToID = new Dictionary<string, int>();
    

    // The following are parameters used to control display
    private const string OverlayKey = "Synopsis";
    private readonly GameRuntime _runtime;
    private DateTime _prevShowTime = DateTime.MinValue;
    
    private bool _isShowing = false;
    private bool _hasSpedUp = false;
    
    /// <summary>
    /// Whether the introduction has been shown for this conversation. Show end (or first show) is followed by true,
    /// Used to prevent repeated identification and repeated display within the same dialogue cycle.
    /// </summary>
    private bool _shownThisDialogue = false;
    public void ResetDialogueShownFlag() => _shownThisDialogue = false;

    public SynopsisDisplayer(AutoSkipConfig config, MaskWindowConfig maskConfig, GameRuntime runtime)
    {
        _runtime = runtime;
        _config = config;
        _maskConfig = maskConfig;
        SynopsisStyle = _config.SynopsisStyle;
        
        LoadAssets();
        _logger.LogInformation("The synopsis is now open! 【{Style}】", SynopsisStyle);
    }

    /// <summary>
    /// Load pre-generated conversation profile data from a file
    /// </summary>
    private void LoadAssets()
    {
        var sw = Stopwatch.StartNew();

        var filePath = AssetsFilePathDict[SynopsisStyle];
        string json = File.ReadAllText(filePath);

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        };

        var fileContent = JsonSerializer.Deserialize<Dictionary<string, SynopsisNode>>(json, options)
                          ?? throw new Exception("DialogueSynopsis.json deserialize failed");

        _synopsis = [];
        _hashToID = new Dictionary<string, int>();

        var ordered = fileContent
            .OrderBy(kv => int.Parse(kv.Key))
            .ToList();

        foreach (var kv in ordered)
        {
            int id = int.Parse(kv.Key);
            var node = kv.Value;

            while (_synopsis.Count <= id)
            {
                _synopsis.Add(string.Empty);
            }
            _synopsis[id] = node.Summary ?? string.Empty;

            if (node.Hash != null)
            {
                foreach (var hash in node.Hash)
                {
                    if (string.IsNullOrEmpty(hash))
                        continue;

                    if (!_hashToID.ContainsKey(hash))
                    {
                        _hashToID[hash] = id;
                    }
                    else
                    {
                        _logger.LogWarning("Duplicate hash: {Hash}, original ID={OldId}, new ID={NewId}, ignored",
                            hash, _hashToID[hash], id);
                    }
                }
            }
        }

        sw.Stop();
        _logger.LogInformation(
            "The synopsis is loaded, which takes {ElapsedMs} ms. There are {Count} dialogues and {HashCount} line hashes.",
            sw.ElapsedMilliseconds, _synopsis.Count, _hashToID.Count);
    }

    /// <summary>
    /// Calculate MD5 for text and take the first 12 hexadecimal characters (lowercase)
    /// </summary>
    private static string Md5Hash12(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        byte[] inputBytes = Encoding.UTF8.GetBytes(text);
        byte[] hashBytes = MD5.HashData(inputBytes);

        // Convert hexadecimal lowercase string
        var sb = new StringBuilder(32);
        foreach (var b in hashBytes)
        {
            sb.Append(b.ToString("x2"));
        }

        return sb.ToString(0, 12);
    }
    
    /// <summary>
    /// Remove all characters other than Chinese characters, numbers, and uppercase and lowercase English letters
    /// </summary>
    private static string FilterNonAlphanumericChinese(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
        {
            if (IsAllowedChar(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool IsAllowedChar(char c)
    {
        // Numbers 0-9
        if (c >= '0' && c <= '9') return true;
        // Lowercase English letters a-z
        if (c >= 'a' && c <= 'z') return true;
        // Uppercase English letters A-Z
        if (c >= 'A' && c <= 'Z') return true;
        // Chinese characters (CJK unified ideographic basic area U+4E00–U+9FFF)
        if (c >= '\u4E00' && c <= '\u9FFF') return true;

        return false;
    }
    
    public void OffShow()
    {
        _runtime.MaskWindowDrawingBoard.Clear(OverlayKey);
        _isShowing = false;
        _hasSpedUp = false;
    }

    public void UpdateShow()
    {
        if (!_isShowing)
        {
            return;
        }
        if ((DateTime.Now - _prevShowTime).TotalMilliseconds > _config.SynopsisDisplayDurationTimeSecond * 1000)
        {
            OffShow();
        }
    }

    public void SpeedUp()
    {
        // Accelerate display when exiting the conversation: Push the display start time forward to shorten the remaining display time accordingly
        if (!_isShowing || _hasSpedUp || _prevShowTime == DateTime.MinValue)
        {
            return;
        }

        _hasSpedUp = true;
        
        _prevShowTime = _prevShowTime.AddSeconds(-_config.SynopsisDisplaySpeedUpSecond);
    }

    private void Show(string synopsis)
    {
        var mask = _maskConfig;
        var systemInfo = _runtime.SystemInfo;

        // The font size and other text on the mask use the same set of scaling rules (mask font scaling switch, resolution, system DPI), the unit is DIP
        var fontSize = MaskWindowConfig.ComputeEffectiveSize(mask.SynopsisFontSize, mask.SynopsisFontScale,
            systemInfo.ScaleTo1080PRatio, systemInfo.DpiScale, mask.OverlayScalingEnabled);
        var panelStyle = new MaskWindowDrawingTextPanelStyle(
            OverlayStyleHelper.ParseColorOrDefault(mask.SynopsisTextColor, DefaultColor(MaskWindowConfig.DefaultSynopsisTextColor)),
            OverlayStyleHelper.ParseColorOrDefault(mask.SynopsisBackgroundColor, DefaultColor(MaskWindowConfig.DefaultSynopsisBackgroundColor)),
            OverlayStyleHelper.ParseColorOrDefault(mask.SynopsisAccentColor, DefaultColor(MaskWindowConfig.DefaultSynopsisAccentColor)),
            fontSize);

        // The display area is converted into captured pixels according to the mask ratio (the mask covers the entire game screen)
        var screen = systemInfo.GameScreenSize;
        var bounds = new System.Windows.Rect(
            mask.SynopsisLeftRatio * screen.Width,
            mask.SynopsisTopRatio * screen.Height,
            mask.SynopsisWidthRatio * screen.Width,
            mask.SynopsisHeightRatio * screen.Height);

        // The introduction generated by LLM uses <b> to mark keywords and converts them into emphasis intervals, and the remaining tags are directly eliminated.
        var (body, highlights) = MaskWindowTextMarkup.Parse(synopsis);

        var panel = new MaskWindowDrawingTextPanel(
            bounds,
            body,
            panelStyle,
            I18nService.Instance.Translate("Plot synopsis"),
            highlights);
        _runtime.MaskWindowDrawingBoard.Set(new MaskWindowDrawingGroup(OverlayKey, MaskWindowDrawingKind.Feature), [panel]);

        _prevShowTime = DateTime.Now;
        _hasSpedUp = false;
        _isShowing = true;
        _shownThisDialogue = true; 
    }

    /// <summary>
    /// Parse default color constants
    /// </summary>
    private static Color DefaultColor(string value) => OverlayStyleHelper.ParseColorOrDefault(value, Colors.White);

    private void Match(string keyText)
    {
        keyText = FilterNonAlphanumericChinese(keyText);

        if (_recentMatchTexts.Contains(keyText))
            return;

        _recentMatchTexts.Enqueue(keyText);
        while (_recentMatchTexts.Count > MaxRecentMatchCount)
            _recentMatchTexts.Dequeue();

        var hash = Md5Hash12(keyText);
        // _logger.LogDebug("Matching text: {Text}, hash: {Hash}", keyText, hash);

        if (_hashToID.TryGetValue(hash, out int id))
        {
            var summary = id < _synopsis.Count ? _synopsis[id] : null;
            if (!string.IsNullOrEmpty(summary))
            {
                _logger.LogDebug("Hit dialogue ID={Id}, number of OCR attempts: {Num} Introduction: {Summary}", id, _failedCatchCount, summary);
                _failedCatchCount = 0;

                Show(summary);
            }
            else
            {
                _logger.LogWarning("Hit hash but the profile is empty, ID={Id}", id);
            }
        }
        else
        {
            // _logger.LogDebug("No hash hit");
        }
    }

    public void CatchResponse(List<string> options)
    {
        if (_shownThisDialogue) return; 
        if (_isShowing) return;  
        
        // _logger.LogDebug("Response options recognized: \n{Options}", string.Join("\n", options));
        if (options.Count == 1)
        {
            // When there is only one answer option, the data source (https://gi.yatta.moe) treat this situation directly as Speaker is the line of ‘traveler’
            Match("traveler" + options[0]);
        }
        else
        {
            Match(string.Join("\n", options));
        }
    }
    
    /// <summary>
    /// Capture the contents of the current conversation window
    /// </summary>
    public void CatchDialogue(ImageRegion region)
    {
        if (_shownThisDialogue) return;   
        if (_isShowing) return;
        
        // frequency control
        if ((DateTime.Now - _prevCatchTime).TotalMilliseconds < MinCatchInterval)
        {
            return;
        }
        _prevCatchTime = DateTime.Now;
        
        if (_failedCatchCount >= MaxFailedCatchCount)
        {
        //    _logger.LogDebug("The current conversation has reached the maximum allowed number of OCR recognitions and will no longer be recognized [{Number}times]", MaxFailedCatchCount); 
           return;
        }
        _failedCatchCount += 1;

        // The following code is to obtain the position of the dialog text box and is applicable to all resolutions (any scale)
        var dialogueBoxPixel1080P = new
        {
            Left = 200,
            Right = 1920 - 200,
            Top = 840,
            Bottom = 1040,
        };
        var scaleX = region.Width / 1920d;
        var scaleY = region.Height / 1080d;
        var rectHeightFixedPixel = (1080 - dialogueBoxPixel1080P.Top) *  Math.Min(scaleX, 1.0);

        // current dialog box
        var ocrRect = new Rect(
            (int)(dialogueBoxPixel1080P.Left * scaleX), 
            (int)(region.Height - rectHeightFixedPixel), 
            (int)((dialogueBoxPixel1080P.Right - dialogueBoxPixel1080P.Left) * scaleX), 
            (int)(dialogueBoxPixel1080P.Bottom  * scaleY - (region.Height - rectHeightFixedPixel)) 
        );
        // new Region(ocrRect, region,
        //         new BetterGenshinImpact.GameTask.Model.Area.Converter.TranslationConverter(ocrRect.X,
        //             ocrRect.Y))
        //     .DrawSelf("test");

        // The following code is to obtain the identification frame position of the conversation narrator. There is no need to use such a large frame to identify the narrator, thus saving OCR resources.
        var speakerBoxPixel1080P = new
        {
            Left = 700,
            Right = 1920 - 700,
            Height = 82
        };

        // current dialog box
        var ocrRectSpeaker = new Rect(
            (int)(speakerBoxPixel1080P.Left * scaleX), 
            (int)(region.Height - rectHeightFixedPixel), // TopY and ocrRect are the same
            (int)((speakerBoxPixel1080P.Right - speakerBoxPixel1080P.Left) * scaleX), 
            (int)(speakerBoxPixel1080P.Height  * scaleY) 
        );
        // new Region(ocrRectSpeaker, region,
        //         new BetterGenshinImpact.GameTask.Model.Area.Converter.TranslationConverter(ocrRectSpeaker.X,
        //             ocrRectSpeaker.Y))
        //     .DrawSelf("test");

        // Match the narrator with yellow
        var dialogueSpeaker = region.Find(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.ColorRangeAndOcr,
            ColorConversionCode = ColorConversionCodes.BGR2HLS,
            LowerColor = new Scalar(20, 100, 150), // H: yellowish, S: saturated enough, L: bright
            UpperColor = new Scalar(40, 255, 255), // H: yellow to yellow-green, S/L: full
            RegionOfInterest = ocrRectSpeaker
        }).Text;
        // _logger.LogDebug(dialogueSpeaker);

        // Match complete lines
        var dialogueContent = region.Find(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = ocrRect
        }).Text;
        // _logger.LogDebug(dialogueContent);
        
        // Use the following code to remove the narrator's title
        string keyText;  
        if (dialogueSpeaker.Contains("\n"))// If there is a title, then dialogueSpeaker is two lines
        {
            // When the narrator has a title, the magical OCR often recognizes the small flower on the left side of the title as the word "heart". We will deal with it specially here. However, the problem is that the title that originally started with "heart" will lose this word.
            dialogueSpeaker = dialogueSpeaker.Replace("\nheart", "\n");
            int idx = dialogueContent.IndexOf("\nheart", StringComparison.Ordinal);
            if (idx >= 0)
            {
                dialogueContent = dialogueContent.Remove(idx, 2).Insert(idx, "\n");
            }
        }
        if (FilterNonAlphanumericChinese(dialogueContent).StartsWith(FilterNonAlphanumericChinese(dialogueSpeaker)))
        {
            keyText = dialogueSpeaker.Split('\n')[0] + FilterNonAlphanumericChinese(dialogueContent).Substring(FilterNonAlphanumericChinese(dialogueSpeaker).Length);
        }
        else
        {
            keyText = dialogueContent;
        }
        
        // Use <讲述者>+<对话内容> to match
        Match(keyText);
    }
}

internal sealed class SynopsisNode
{
    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("hash")]
    public List<string> Hash { get; set; } = new();
}