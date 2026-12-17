using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX.SVTR;
using BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
// Both Newtonsoft.Json and System.Text.Json have JsonSerializer, only the required JsonConvert is introduced.
using JsonConvert = Newtonsoft.Json.JsonConvert;

namespace BetterGenshinImpact.GameTask.AutoPick;

public partial class AutoPickTrigger : ITaskTrigger
{
    private readonly ILogger<AutoPickTrigger> _logger = App.GetLogger<AutoPickTrigger>();

    public string Name => "Auto Pickup";
    public bool IsEnabledByConfig => _config.AutoPickConfig.Enabled;
    public int Priority => 30;
    public bool IsExclusive => false;

    /// <summary>
    /// The running environment bound to this screenshot session, the material scaling ratio is taken from its screen information
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    private AutoPickAssets _autoPickAssets = null!;

    /// <summary>
    /// Blacklist mode no-pickup list
    /// </summary>
    private HashSet<string> _blackList = [];

    /// <summary>
    /// No-pickup list in blacklist mode (fuzzy matching)
    /// </summary>
    private List<string> _fuzzyBlackList = [];

    /// <summary>
    /// Blacklist mode pickup list
    /// </summary>
    private HashSet<string> _whiteList = [];

    /// <summary>
    /// The list that whitelist mode ultimately needs to pick up
    /// </summary>
    private HashSet<string> _whitelistModeFinalPickList = [];

    /// <summary>
    /// The whitelist mode does not pick up the list, and does not perform fuzzy matching when the OCR original text is hit.
    /// </summary>
    private HashSet<string> _whitelistModeDoNotPickList = [];

    /// <summary>
    /// OCR word fuzzy matcher in whitelist mode, containing only rules whose exact names are in the final pick list
    /// </summary>
    private AutoPickFuzzyMatcher _whitelistFuzzyMatcher = AutoPickFuzzyMatcher.Empty;

    private RecognitionObject _pickRo = null!;

    /// <summary>
    /// The external configuration passed in by the script is only valid during this activation period.
    /// </summary>
    private AutoPickExternalConfig? _externalConfig;

    /// <summary>
    /// List file version number. It increments after the interface modifies the list file, and the trigger rereads it the next time it is picked up.
    /// </summary>
    private static int _listVersion;

    /// <summary>
    /// The cache key corresponding to the current list. If the key remains unchanged, the file will not be reread.
    /// </summary>
    private (AutoPickMode Mode, bool BlacklistModePickEnabled, bool WhitelistModeDoNotPickEnabled, int Version)? _loadedListKey;

    /// <summary>
    /// Create an auto-pickup trigger
    /// </summary>
    /// <param name="runtime">The running environment bound to this screenshot session</param>
    /// <param name="config">Configure root </param>
    public AutoPickTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// The list file is called after it is modified by the interface and will be reread the next time it is picked up.
    /// </summary>
    public static void ReloadLists()
    {
        Interlocked.Increment(ref _listVersion);
    }

    public void OnEnabled(object? options)
    {
        _externalConfig = options as AutoPickExternalConfig;
        _lastText = string.Empty;
        _prevClickFrameIndex = -1;
    }

    public void OnDisabled()
    {
        _externalConfig = null;
    }

    /// <summary>
    /// Reread the list when the pickup mode, list switch or list file changes, otherwise the cache is used directly
    /// </summary>
    private void EnsureLists(AutoPickConfig config)
    {
        var key = (config.Mode, config.BlacklistModePickEnabled, config.WhitelistModeDoNotPickEnabled, Volatile.Read(ref _listVersion));
        if (_loadedListKey == key)
        {
            return;
        }

        // This key is also recorded when the read fails. The same configuration is only prompted once.
        _loadedListKey = key;
        LoadLists(config);
    }

    private void LoadLists(AutoPickConfig config)
    {
        var blackList = new HashSet<string>();
        var fuzzyBlackList = new List<string>();
        var whiteList = new HashSet<string>();
        var whitelistModeFinalPickList = new HashSet<string>();
        var whitelistModeDoNotPickList = new HashSet<string>();
        var whitelistFuzzyMatcher = AutoPickFuzzyMatcher.Empty;

        if (config.Mode == AutoPickMode.Blacklist)
        {
            blackList = ReadJson(@"Assets\Config\Pick\default_pick_black_lists.json");
            blackList.UnionWith(ReadText(@"User\pick_black_lists.txt"));
            fuzzyBlackList = ReadTextList(@"User\pick_fuzzy_black_lists.txt");

            if (config.BlacklistModePickEnabled)
            {
                whiteList = ReadText(@"User\pick_white_lists.txt");
            }
        }
        else
        {
            whitelistModeFinalPickList = ReadJson(@"Assets\Config\Pick\default_pick_white_lists.json");
            whitelistModeFinalPickList.UnionWith(ReadText(@"User\pick_whitelist_mode_pick_lists.txt"));
            if (config.WhitelistModeDoNotPickEnabled)
            {
                whitelistModeDoNotPickList = ReadText(@"User\pick_whitelist_mode_do_not_pick_lists.txt");
                whitelistModeFinalPickList.ExceptWith(whitelistModeDoNotPickList);
            }

            // Fuzzy matching rules must be read after the final pick list is determined and used to filter the rules
            whitelistFuzzyMatcher = ReadFuzzyRules(@"Assets\Config\Pick\default_pick_fuzzy_white_lists.json", whitelistModeFinalPickList);
        }

        // Replace old collections with complete new collections to prevent old data from being left behind after turning off a rule or switching modes.
        _blackList = blackList;
        _fuzzyBlackList = fuzzyBlackList;
        _whiteList = whiteList;
        _whitelistModeFinalPickList = whitelistModeFinalPickList;
        _whitelistModeDoNotPickList = whitelistModeDoNotPickList;
        _whitelistFuzzyMatcher = whitelistFuzzyMatcher;
    }

    /// <summary>
    /// Read the fuzzy matching rules of the whitelist pattern (internal configuration, the key is the matching pattern, and the value is the exact name). If the file does not exist, it is considered to have no rule.
    /// Illegal rules are skipped and warnings are recorded; rules whose exact names are not in the final picking list are directly discarded, so that non-picking rules also constrain fuzzy matching.
    /// </summary>
    /// <param name="jsonFilePath">Relative path to the rule file</param>
    /// <param name="finalPickList">Whitelist mode final pickup list</param>
    private AutoPickFuzzyMatcher ReadFuzzyRules(string jsonFilePath, HashSet<string> finalPickList)
    {
        try
        {
            var json = Global.ReadAllTextIfExist(jsonFilePath);
            if (string.IsNullOrEmpty(json))
            {
                return AutoPickFuzzyMatcher.Empty;
            }

            // New internal configuration, use Newtonsoft.Json according to project agreement
            var ruleMap = JsonConvert.DeserializeObject<Dictionary<string, string?>>(json);
            if (ruleMap is null || ruleMap.Count == 0)
            {
                return AutoPickFuzzyMatcher.Empty;
            }

            var rules = new List<AutoPickFuzzyRule>(ruleMap.Count);
            foreach (var (pattern, text) in ruleMap)
            {
                var error = AutoPickFuzzyMatcher.Validate(pattern, text);
                if (error is not null)
                {
                    _logger.LogWarning("Automatically pick up fuzzy matching rules {Pattern} Invalid: {Reason}", pattern, error);
                    continue;
                }

                if (finalPickList.Contains(text!))
                {
                    rules.Add(new AutoPickFuzzyRule(pattern, text!));
                }
            }

            return rules.Count == 0 ? AutoPickFuzzyMatcher.Empty : new AutoPickFuzzyMatcher(rules);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read pickup list configuration");
            ShowListReadError();
        }

        return AutoPickFuzzyMatcher.Empty;
    }

    /// <summary>
    /// The list is read on the screenshot thread, and the pop-up window is delivered to the UI thread without waiting for user confirmation.
    /// </summary>
    private static void ShowListReadError()
    {
        UIDispatcherHelper.BeginInvoke(() => ThemedMessageBox.Error("Failed to read the pickup list configuration. Please confirm whether the format of the modified list content is correct!"));
    }

    private HashSet<string> ReadJson(string jsonFilePath)
    {
        try
        {
            var json = Global.ReadAllTextIfExist(jsonFilePath);
            if (!string.IsNullOrEmpty(json))
            {
                return JsonSerializer.Deserialize<HashSet<string>>(json, ConfigService.JsonOptions) ?? [];
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read pickup list configuration");
            ShowListReadError();
        }

        return [];
    }

    private HashSet<string> ReadText(string textFilePath)
    {
        try
        {
            var txt = Global.ReadAllTextIfExist(textFilePath);
            if (!string.IsNullOrEmpty(txt))
            {
                // Explicitly specify the use of the char[] overloaded version
                return new HashSet<string>(txt.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read pickup list configuration");
            ShowListReadError();
        }

        return [];
    }

    private List<string> ReadTextList(string textFilePath)
    {
        try
        {
            var txt = Global.ReadAllTextIfExist(textFilePath);
            if (!string.IsNullOrEmpty(txt))
            {
                // Explicitly specify the use of the char[] overloaded version
                return [..txt.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)];
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read pickup list configuration");
            ShowListReadError();
        }

        return [];
    }


    /// <summary>
    /// Used for log output only once
    /// </summary>
    private string _lastText = string.Empty;

    /// <summary>
    /// Used for log output only once
    /// </summary>
    private int _prevClickFrameIndex = -1;

    //private int _fastModePickCount = 0;

    public void OnCapture(CaptureContent content)
    {
        _autoPickAssets = AutoPickAssets.Get(content.CaptureRectArea, _config.AutoPickConfig.PickKey);
        _pickRo = _autoPickAssets.PickRo;

        var speedTimer = new SpeedTimer();

        using var foundRectArea = content.CaptureRectArea.Find(_pickRo);

        if (foundRectArea.IsEmpty())
        {
            // If the F key is not recognized, first determine whether there is wheel icon information.
            if (HasScrollIcon(content.CaptureRectArea))
            {
                // Under the roller
                InputHub.Foreground.Mouse.VerticalScroll(2);
                Thread.Sleep(50);
            }

            return;
        }

        speedTimer.Record($"Pick key recognized");

        if (_externalConfig is { ForceInteraction: true })
        {
            LogPick(content, "Pick up directly");
            InputHub.Foreground.Keyboard.KeyPress(_autoPickAssets.PickVk);
            return;
        }

        var scale = _runtime.SystemInfo.AssetScale;
        var config = _config.AutoPickConfig;
        EnsureLists(config);

        // The existence of L key is Adventure of a Thousand Stars, no need to pick it up
        using var lKeyRa = content.CaptureRectArea.Find(RecognitionAssets.Get("AutoPick", "L", content.CaptureRectArea));
        if (lKeyRa.IsExist())
        {
            return;
        }

        // Recognize the pick-up key and start to recognize the item icon
        var isExcludeIcon = false;
        var iconRoi = new Rect(
            foundRectArea.X + (int)(config.ItemIconLeftOffset * scale), foundRectArea.Y,
            (int)((config.ItemTextLeftOffset - config.ItemIconLeftOffset) * scale), foundRectArea.Height);
        var chatIconRo = RecognitionAssets.Get("AutoSkip", "ChatIcon", content.CaptureRectArea).Clone();
        chatIconRo.RegionOfInterest = iconRoi;
        using var chatIconRa = content.CaptureRectArea.Find(chatIconRo);
        speedTimer.Record("Identify the chat icon");
        if (!chatIconRa.IsEmpty())
        {
            // The item icon is a chat bubble, usually an NPC conversation. The text is not in the whitelist and will not be picked up.
            isExcludeIcon = true;
        }
        else
        {
            var settingsIconRo = RecognitionAssets.Get("AutoPick", "SettingsIcon", content.CaptureRectArea).Clone();
            settingsIconRo.RegionOfInterest = iconRoi;
            using var settingsIconRa = content.CaptureRectArea.Find(settingsIconRo);
            speedTimer.Record("Identify settings icon");
            if (!settingsIconRa.IsEmpty())
            {
                // Item icons are setting icons, usually puzzles, activities, elevators, etc.
                isExcludeIcon = true;
            }
        }

        if (config.Mode == AutoPickMode.Whitelist)
        {
            // In whitelist mode, safe icon exclusion takes precedence over the pickup list.
            if (isExcludeIcon)
            {
                return;
            }
        }
        else if (!config.BlacklistModePickEnabled && isExcludeIcon)
        {
            // The default is not to pick up and there is no picking rule to directly give up OCR.
            return;
        }

        //if (config.FastModeEnabled && !isExcludeIcon)
        //{
        //    _fastModePickCount++;
        //    if (_fastModePickCount > 2)
        //    {
        //        _fastModePickCount = 0;
        //        LogPick(content, "Rapid Pickup");
        //        InputHub.Foreground.Keyboard.KeyPress(VirtualKeyCode.VK_F);
        //    }
        //    return;
        //}

        // This type of text recognition is quite special. It is all text recognition for a certain scene, so it has not been abstracted into the recognition object for the time being.
        // Calculate text area
        var textRect = new Rect(foundRectArea.X + (int)(config.ItemTextLeftOffset * scale), foundRectArea.Y,
            (int)((config.ItemTextRightOffset - config.ItemTextLeftOffset) * scale), foundRectArea.Height);
        if (textRect.X + textRect.Width > content.CaptureRectArea.CacheGreyMat.Width
            || textRect.Y + textRect.Height > content.CaptureRectArea.CacheGreyMat.Height)
        {
            Debug.WriteLine("AutoPickTrigger: text area out of range");
            return;
        }

        using var gradMat = new Mat(content.CaptureRectArea.CacheGreyMat,
            new Rect(textRect.X, textRect.Y, textRect.Width, Math.Min(textRect.Height, 3)));
        using var sobelMat = gradMat.Sobel(MatType.CV_32F, 1, 0);
        var avgGrad = sobelMat.Mean().Val0;
        if (avgGrad < -3)
        {
            Debug.WriteLine($"AutoPickTrigger: Already picking, skip this pick {avgGrad}");
            return;
        }

        string text;
        if (config.OcrEngine == nameof(PickOcrEngineEnum.Yap))
        {
            using var textMat = new Mat(content.CaptureRectArea.CacheGreyMat, textRect);
            text = TextInferenceFactory.Pick.Value.Inference(textMat);
        }
        else
        {
            using var textMat = new Mat(content.CaptureRectArea.SrcMat, textRect);
            var boundingRect = TextRectExtractor.GetTextBoundingRect(textMat);
            // var boundingRect = new Rect(); // Do not use your own text area extraction
            // If a valid area is found
            if (boundingRect.X < 20 && boundingRect.Width > 5 && boundingRect.Height > 5)
            {
                // Capture an area containing only text
                using var textOnlyMat = new Mat(textMat, new Rect(0, 0,
                    boundingRect.Right + 5 < textMat.Width ? boundingRect.Right + 5 : textMat.Width, textMat.Height));
                text = OcrFactory.Paddle.OcrWithoutDetector(textOnlyMat);

                // if (RuntimeHelper.IsDebug)
                // {
                //     //If it is not equal to the correct text, save the image
                //     if (text != "Cooking")
                //     {
                //         var path = Global.Absolute("log/pick");
                //         Directory.CreateDirectory(path);
                //         var str = $"{DateTime.Now:yyyyMMddHHmmssfff}";
                //         // textMat.SaveImage(Path.Combine(path, $"pick_ocr_ori_{str}.png"));
                //         // Draw boundingRect
                //         Cv2.Rectangle(textMat, boundingRect, new Scalar(0, 0, 255), 1);
                //         textMat.SaveImage(Path.Combine(path, $"pick_ocr_rect_{str}.png"));
                //         bin.SaveImage(Path.Combine(path, $"bin_{str}.png"));
                //     }
                // }
            }
            else
            {
                Debug.WriteLine("-- Unable to identify valid text area, try direct OCR DET");
                text = OcrFactory.Paddle.Ocr(textMat);
            }
        }

        speedTimer.Record("text recognition");
        if (!string.IsNullOrEmpty(text))
        {
            // Process OCR recognition results, clean invalid characters and ensure quotation marks are paired
            text = ProcessOcrText(text);

            if (DoNotPick(text))
            {
                return;
            }

            // Single characters are not picked up, except salt and sugar.
            if (text.Length <= 1 && text != "Salt" && text != "sugar")
            {
                return;
            }

            if (config.Mode == AutoPickMode.Whitelist)
            {
                if (_whitelistModeFinalPickList.Contains(text))
                {
                    LogPick(content, text);
                    InputHub.Foreground.Keyboard.KeyPress(_autoPickAssets.PickVk);
                }
                else if (_whitelistFuzzyMatcher.TryMatch(text, out var fuzzyRule)
                         && !_whitelistModeDoNotPickList.Contains(text))
                {
                    // Fuzzy matching will be attempted only if there is an exact miss; if the original OCR text hits the list but is not picked up, it will be subject to user exclusion.
                    LogFuzzyPick(content, fuzzyRule, text);
                    InputHub.Foreground.Keyboard.KeyPress(_autoPickAssets.PickVk);
                }

                return;
            }

            if (config.BlacklistModePickEnabled && _whiteList.Contains(text))
            {
                LogPick(content, text);
                InputHub.Foreground.Keyboard.KeyPress(_autoPickAssets.PickVk);
                return;
            }

            speedTimer.Record("Whitelist judgment");

            if (isExcludeIcon)
            {
                //Debug.WriteLine("AutoPickTrigger: The item icon is a chat bubble, usually an NPC conversation, and is not picked up");
                return;
            }

            if (_blackList.Contains(text))
            {
                return;
            }

            if (_fuzzyBlackList.Count > 0)
            {
                if (_fuzzyBlackList.Any(item => text.Contains(item)))
                {
                    return;
                }
            }

            speedTimer.Record("Blacklist judgment");

            LogPick(content, text);
            InputHub.Foreground.Keyboard.KeyPress(_autoPickAssets.PickVk);
        }

        speedTimer.DebugPrint();
    }

    private bool DoNotPick(string text)
    {
        // The only dynamic pickup item, special treatment, no pickup
        if (text.Contains("long time"))
        {
            return true;
        }

        // The Chinese name of the Nata tribe is treated specially and is not picked up.
        if (text.Contains("I am here") && (text.Contains("prestige") || text.Contains("echo") || text.Contains("Hanging Wood Man") ||
                                    text.Contains("flowing spring")))
        {
            return true;
        }

        // The Chinese name of Nodka Lai Gathering is specially treated and will not be picked up.
        if (text.Contains("gathering place"))
        {
            return true;
        }

        if (text.Contains("frost moon") && text.Contains("square"))
        {
            return true;
        }

        if (text.Contains("jingle") || text.Contains("orbital beetle") || (text.Contains("egg rolls") && text.Contains("square")))
        {
            return true;
        }

        if (text.Contains("The west wind forms a fortress") || text.Contains("Wangya Yingbi") || text.Contains("Witch's Garden"))
        {
            return true;
        }
        
        if (text.Contains("Holy Moon Medal"))
        {
            return true;
        }

        return false;
    }

    public static Rect GetWhiteTextBoundingRect(Mat textMat)
    {
        // Preprocessing to extract pure white text
        var processedMat = new Mat();
        // Extract white text (255,255,255)
        Cv2.InRange(textMat, new Scalar(254, 254, 254), new Scalar(255, 255, 255), processedMat);
        // Morphological operation, first etch and then expand, remove noise and keep text intact
        var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2, 2));
        Cv2.MorphologyEx(processedMat, processedMat, MorphTypes.Open, kernel, iterations: 1);
        Cv2.Dilate(processedMat, processedMat, kernel, iterations: 1);
        // Find non-zero area, i.e. text area
        Rect boundingRect = Cv2.BoundingRect(processedMat);
        return boundingRect;
    }


    private bool HasScrollIcon(ImageRegion captureRectArea)
    {
        // Fixed area color judgment
        // (1062,537) (255,233,44) yellow
        // (1062,524) (255,255,255) white
        // (1062,583) (255,255,255) white
        var mat = captureRectArea.SrcMat;
        var color1 = mat.At<Vec3b>(537, 1062);
        var color2 = mat.At<Vec3b>(524, 1062);
        var color3 = mat.At<Vec3b>(554, 1062);
        // BGR format
        if (color1.Item2 == 255 && color1.Item1 == 233 && color1.Item0 == 44
            && color2.Item2 == 255 && color2.Item1 == 255 && color2.Item0 == 255
            && color3.Item2 == 255 && color3.Item1 == 255 && color3.Item0 == 255)
        {
            return true;
        }

        return false;
    }


    /// <summary>
    /// The same text is only output once within 3 frames before and after
    /// </summary>
    /// <param name="content"></param>
    /// <param name="text"></param>
    private void LogPick(CaptureContent content, string text)
    {
        if (ShouldLogPick(content, text))
        {
            _logger.LogInformation("Interact or pick up: {Text}", text);
        }
    }

    /// <summary>
    /// Logs picked up by fuzzy matching are deduplicated according to their exact names. The deduplication rules are the same as <see cref="LogPick"/>.
    /// The exact name must be the first placeholder: LogParse Press Interaction or Pickup: "(.+?)" Statistics for picked items.
    /// </summary>
    /// <param name="content">Screenshot content</param>
    /// <param name="rule">hit fuzzy matching rule </param>
    /// <param name="ocrText">OCR recognized text</param>
    private void LogFuzzyPick(CaptureContent content, AutoPickFuzzyRule rule, string ocrText)
    {
        if (ShouldLogPick(content, rule.Text))
        {
            _logger.LogInformation("Interact or pick up: {Text}", rule.Text);
            _logger.LogInformation("Fuzzy matching is successful, OCR recognition is {OcrText})",ocrText);
        }
    }

    /// <summary>
    /// Determine whether this pickup needs to output logs, and record the text and frame number of this pickup.
    /// </summary>
    /// <param name="content">Screenshot content</param>
    /// <param name="text">Text used to remove duplicates</param>
    /// <returns>Do you need to output logs</returns>
    private bool ShouldLogPick(CaptureContent content, string text)
    {
        var shouldLog = _lastText != text || (_lastText == text && Math.Abs(content.FrameIndex - _prevClickFrameIndex) >= 5);
        _lastText = text;
        _prevClickFrameIndex = content.FrameIndex;
        return shouldLog;
    }

    /// <summary>
    /// High-performance processing of text results recognized by OCR
    /// 1. Replace [, [ with ", replace ], ] with "
    /// 2. Clean up non-" characters and Chinese characters on the left
    /// 3. Clean up the non-" characters and Chinese characters on the right  
    /// 4. Make sure the quotation marks match: there must be "must have" and "must have"
    /// </summary>
    /// <param name="text">Original text recognized by OCR</param>
    /// <returns>Processed text</returns>
    private static string ProcessOcrText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        // 0. First replace similar bracket characters and remove newlines and spaces. Use Span<char> to perform in-place replacement for best performance.
        Span<char> chars = stackalloc char[text.Length];
        text.AsSpan().CopyTo(chars);

        int writeIndex = 0;
        bool hasChanges = false;

        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];

            // Skip whitespace characters such as line feeds, carriage returns, spaces, tabs, etc.
            if (char.IsWhiteSpace(c))
            {
                hasChanges = true;
                continue;
            }

            // Replace bracket characters
            if (c == '【' || c == '[')
            {
                chars[writeIndex++] = '「';
                hasChanges = true;
            }
            else if (c == '】' || c == ']')
            {
                chars[writeIndex++] = '」';
                hasChanges = true;
            }
            else
            {
                chars[writeIndex++] = c;
            }
        }

        // If there are changes, use the processed characters; otherwise, use the Span of the original string.
        ReadOnlySpan<char> span = hasChanges ? chars.Slice(0, writeIndex) : text.AsSpan();
        int start = 0;
        int end = span.Length - 1;

        // 1. Starting from the left, delete non-characters and Chinese characters
        while (start <= end)
        {
            char c = span[start];
            if (c == '「' || (c >= 0x4E00 && c <= 0x9FFF)) // "Characters or Chinese characters
                break;
            start++;
        }

        // 2. Starting from the right, delete non-" characters and Chinese characters
        while (end >= start)
        {
            char c = span[end];
            if (c == '」' || c == '！' || (c >= 0x4E00 && c <= 0x9FFF)) // ” characters or Chinese characters
                break;
            end--;
        }

        // If all characters are removed
        if (start > end)
            return string.Empty;

        // Get the cleaned text
        var cleanedSpan = span.Slice(start, end - start + 1);

        // 3. Check and add quotation mark matching
        bool hasLeftQuote = false;
        bool hasRightQuote = false;

        // Quickly scan for the presence of quotes
        for (int i = 0; i < cleanedSpan.Length; i++)
        {
            if (cleanedSpan[i] == '「')
                hasLeftQuote = true;
            else if (cleanedSpan[i] == '」')
                hasRightQuote = true;
        }

        // Supplement according to quotation mark matching rules
        if (hasLeftQuote && !hasRightQuote)
        {
            // If there is "but not", add it at the end.
            Debug.WriteLine("Add missing closing quotes");
            return string.Concat(cleanedSpan, "」");
        }
        else if (hasRightQuote && !hasLeftQuote)
        {
            // "Yes" but not ", add "" at the beginning
            Debug.WriteLine("Add missing opening quote");
            return string.Concat("「", cleanedSpan);
        }

        return cleanedSpan.ToString();
    }
}
