using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoSkip.Audio;
using BetterGenshinImpact.GameTask.AutoSkip.Assets;
using BetterGenshinImpact.GameTask.AutoSkip.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using Vanara.PInvoke;
using Region = BetterGenshinImpact.GameTask.Model.Area.Region;

namespace BetterGenshinImpact.GameTask.AutoSkip;

/// <summary>
/// There is an option to click on the automatic plot
/// </summary>
public partial class AutoSkipTrigger : ITaskTrigger
{
    private readonly ILogger<AutoSkipTrigger> _logger = App.GetLogger<AutoSkipTrigger>();

    public string Name => "Auto Story";

    /// <summary>
    /// User switch, always read global configuration. Do not look at this value when the script is enabled (consistent with the original "forced enable")
    /// </summary>
    public bool IsEnabledByConfig => _allConfig.AutoSkipConfig.Enabled;

    public int Priority => 20;
    public bool IsExclusive => false;
    
    public bool SupportsGameUiCategory(GameUiCategory category) => category == GameUiCategory.Talk;

    /// <summary>
    /// Read the currently effective configuration (global configuration or configuration passed in by script) in real time
    /// </summary>
    public bool IsBackgroundRunning => _config.RunBackgroundEnabled;
    
    public bool UseBackgroundOperation { get; private set; }

    public bool IsUseInteractionKey { get; set; } = false;
    
    private const int PlayingFlagDisappearDelaySeconds = 10; // The number of seconds to continue recognition after the playback logo disappears
    private const int PageCloseRecognitionDelayMilliseconds = 200;

    /// <summary>
    /// The running environment bound to this trigger: only use it for front and back judgment, window activation, screenshots and clicks.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator. User switches and pickup keys can be read here; the automatic plot configuration that takes effect this time can be found in <see cref="_config"/>
    /// </summary>
    private readonly AllConfig _allConfig;

    /// <summary>
    /// Configuration specified during construction: global configuration when no custom configuration is passed, internal callers can pass in custom configuration
    /// </summary>
    private readonly AutoSkipConfig _defaultConfig;

    private readonly bool _isDefaultCustomConfiguration;

    /// <summary>
    /// The configuration that takes effect during this activation. The script uses it when passing in AutoSkipConfig via AddTrigger, otherwise it uses _defaultConfig
    /// </summary>
    private AutoSkipConfig _config;

    private readonly DialogueOptionAudioWaiter _dialogueOptionAudioWaiter;

    internal DialogueOptionAudioWaiter VoiceWaiter => _dialogueOptionAudioWaiter;

    /// <summary>
    /// Options that are not automatically clicked have a lower priority than clicks with orange text.
    /// </summary>
    private List<string> _defaultPauseList = [];

    /// <summary>
    /// Option not to click automatically
    /// </summary>
    private List<string> _pauseList = [];

    /// <summary>
    /// Prioritize automatic click options
    /// </summary>
    private List<string> _selectList = [];

    /// <summary>
    /// Plot synopsis display
    /// </summary>
    private SynopsisDisplayer? _synopsisDisplayer;
    
    private static RecognitionObject GetRecognitionObject(string objectName, ImageRegion region)
    {
        return RecognitionAssets.Get("AutoSkip", objectName, region.Width, region.Height);
    }

    /// <summary>
    /// Created by the scheduler, using global automatic plot configuration
    /// </summary>
    /// <param name="runtime">The running environment bound to this screenshot session</param>
    /// <param name="config">Configure root </param>
    public AutoSkipTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _allConfig = config;
        _dialogueOptionAudioWaiter = new DialogueOptionAudioWaiter(runtime);
        _defaultConfig = config.AutoSkipConfig;
        _config = _defaultConfig;
    }
    
    /// <summary>
    /// Used for other internal method calls. The caller needs to call OnEnabled(null) by itself before calling OnCapture.
    /// </summary>
    /// <param name="runtime">The running environment to which the caller belongs</param>
    /// <param name="config">Configure root </param>
    /// <param name="autoSkipConfig">Customized automatic plot configuration</param>
    public AutoSkipTrigger(GameRuntime runtime, AllConfig config, AutoSkipConfig autoSkipConfig)
    {
        _runtime = runtime;
        _allConfig = config;
        _dialogueOptionAudioWaiter = new DialogueOptionAudioWaiter(runtime);
        _defaultConfig = autoSkipConfig;
        _isDefaultCustomConfiguration = true;
        _config = autoSkipConfig;
    }

    /// <summary>
    /// Select the configuration that takes effect this time and reset the running status. Read the keyword file when using global configuration, and do not use keywords when using custom configuration.
    /// </summary>
    /// <param name="options">The AutoSkipConfig passed in by the script, if not, it will be null</param>
    public void OnEnabled(object? options)
    {
        var customConfig = options as AutoSkipConfig;
        _config = customConfig ?? _defaultConfig;
        // IsUseInteractionKey = _config.SelectChatOptionType == SelectChatOptionTypes.UseInteractionKey;

        _prevPlayingTime = DateTime.MinValue;
        _prevExecute = DateTime.MinValue;
        _prevHangoutExecute = DateTime.MinValue;
        _prevGetDailyRewardsTime = DateTime.MinValue;
        _prevClickTime = DateTime.MinValue;
        _prevBringToFrontTime = DateTime.MinValue;
        _chooseOptionDelayUntil = DateTime.MinValue;
        _chooseOptionWaitRecheckUntil = DateTime.MinValue;
        _pendingBringToFront = false;
        ResetPageCloseRecognition();

        _defaultPauseList = [];
        _pauseList = [];
        _selectList = [];
        if (customConfig == null && !_isDefaultCustomConfiguration)
        {
            InitKeyword();
        }

        if (_config.SynopsisEnabled)
        {
            // Initializing the Introduction Presenter
            _synopsisDisplayer = new SynopsisDisplayer(_config, _allConfig.MaskWindowConfig, _runtime); 
        }
    }

    public void OnDisabled()
    {
        ReleaseChooseOptionWait("trigger off");
        ResetPageCloseRecognition();
        _synopsisDisplayer?.OffShow();
        _synopsisDisplayer = null;  //  Release resources when closing the trigger
    }

    private void InitKeyword()
    {
        try
        {
            var defaultPauseListJson = Global.ReadAllTextIfExist(@"Assets\Config\Skip\default_pause_options.json");
            if (!string.IsNullOrEmpty(defaultPauseListJson))
            {
                _defaultPauseList = JsonSerializer.Deserialize<List<string>>(defaultPauseListJson, ConfigService.JsonOptions) ?? [];
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Reading the automatic plot defaults to pausing and clicking on the keyword list fails.");
            // Read on the screenshot thread and deliver the pop-up window to the UI thread without waiting for user confirmation.
            UIDispatcherHelper.BeginInvoke(() => ThemedMessageBox.Error("Failed to read the automatic plot default pause click keyword list. Please confirm whether the modified automatic plot default pause click keyword content format is correct!"));
        }

        try
        {
            var pauseListJson = Global.ReadAllTextIfExist(@"Assets\Config\Skip\pause_options.json");
            if (!string.IsNullOrEmpty(pauseListJson))
            {
                _pauseList = JsonSerializer.Deserialize<List<string>>(pauseListJson, ConfigService.JsonOptions) ?? [];
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read automatic plot pause click keyword list");
            UIDispatcherHelper.BeginInvoke(() => ThemedMessageBox.Error("Failed to read the automatic plot pause click keyword list. Please confirm whether the modified automatic plot pause click keyword content format is correct!"));
        }

        try
        {
            var selectListJson = Global.ReadAllTextIfExist(@"Assets\Config\Skip\select_options.json");
            if (!string.IsNullOrEmpty(selectListJson))
            {
                _selectList = JsonSerializer.Deserialize<List<string>>(selectListJson, ConfigService.JsonOptions) ?? [];
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read automatic plot priority click option list");
            UIDispatcherHelper.BeginInvoke(() => ThemedMessageBox.Error("Failed to read the automatic plot priority click option list. Please confirm whether the content format of the modified automatic plot priority click option is correct!"));
        }
    }

    /// <summary>
    /// Frame from last playback
    /// </summary>
    private DateTime _prevPlayingTime = DateTime.MinValue;

    private DateTime _prevExecute = DateTime.MinValue;
    private DateTime _prevHangoutExecute = DateTime.MinValue;

    private DateTime _prevGetDailyRewardsTime = DateTime.MinValue;

    private DateTime _prevClickTime = DateTime.MinValue;
    private DateTime _prevBringToFrontTime = DateTime.MinValue;
    private DateTime _chooseOptionDelayUntil = DateTime.MinValue;
    private DateTime _chooseOptionWaitRecheckUntil = DateTime.MinValue;
    private DateTime _pageCloseRecognitionStartTime = DateTime.MinValue;
    private bool _pendingBringToFront;

    public void OnCapture(CaptureContent content)
    {
        if (_config.SynopsisEnabled)
        {
            _synopsisDisplayer?.UpdateShow(); // Update display status with minimal performance overhead
            
            if (_config.SynopsisStyle != _synopsisDisplayer?.SynopsisStyle)
            {
                // Check whether introduction style switching is required. This is only triggered when the user manually changes the style options.
                _synopsisDisplayer?.OffShow();
                _synopsisDisplayer = new SynopsisDisplayer(_config, _allConfig.MaskWindowConfig, _runtime);
            }
        }
        else
        {
            _synopsisDisplayer?.OffShow(); // If the user has turned off the profile display option during a presentation, the presentation should be ended to avoid remaining on the screen.
            _synopsisDisplayer?.ResetDialogueShownFlag();
            _synopsisDisplayer?.ResetFailedCatchCount();
        }

        RefreshOperationMode();
        if (!_config.AutoWaitDialogueOptionVoiceEnabled)
        {
            if (_dialogueOptionAudioWaiter.IsWaiting)
            {
                CancelChooseOptionWait("Vocal detection configuration is turned off");
            }

            _dialogueOptionAudioWaiter.ReleaseDetector();
        }

        // Look for the plot auto button in the upper left corner

        var isPlaying = content.CurrentGameUiCategory == GameUiCategory.Talk
                        || Bv.IsInTalkUi(content.CaptureRectArea); // Playing

        if (IsChooseOptionWaiting())
        {
            if (!HasDialogueAdvanceTarget(content.CaptureRectArea, isPlaying))
            {
                CancelChooseOptionWait("Conversation or options changed");
            }
            else
            {
                UpdateChooseOptionWait();
                ResetPageCloseRecognition();
                return;
            }
        }

        if ((DateTime.Now - _prevExecute).TotalMilliseconds <= 200)
        {
            return;
        }

        _prevExecute = DateTime.Now;

        GetDailyRewardsEsc(_config, content);

        if (isPlaying && UseBackgroundOperation)
        {
            _pendingBringToFront = true;
        }
        else if (!isPlaying)
        {
            TryBringToFrontAfterBackgroundDialog();
        }

        if (_config.SynopsisEnabled && !isPlaying && (DateTime.Now - _prevPlayingTime).TotalSeconds >= 5) // I think that as long as the plot play continues within 5 seconds (some small cutscenes, etc.), it is the same conversation.
        {
            _synopsisDisplayer?.ResetFailedCatchCount(); // Leave the conversation and reset recognition count
            _synopsisDisplayer?.ResetDialogueShownFlag(); // Leave the conversation and reset the displayed label
            _synopsisDisplayer?.SpeedUp(); // Leave the conversation and shorten the profile presentation time
        }

        if (!isPlaying && (DateTime.Now - _prevPlayingTime).TotalSeconds <= PlayingFlagDisappearDelaySeconds)
        {
            
            // Close popup page
            if (_config.ClosePopupPagedEnabled)
            {
                ClosePopupPage(content);
                CloseItemPopup(content);
                CloseCharacterPopup(content);
            }
            else
            {
                ResetPageCloseRecognition();
            }

            // Automatic plot judgment within 3 seconds after clicking
            if ((DateTime.Now - _prevPlayingTime).TotalMilliseconds < 3000)
            {
                if (!_config.SubmitGoodsEnabled)
                {
                    return;
                }

                // Submit items
                if (SubmitGoods(content))
                {
                    return;
                }
            }
        }
        else
        {
            ResetPageCloseRecognition();
        }

        if (isPlaying)
        {
            _prevPlayingTime = DateTime.Now;

            if (_config.SynopsisEnabled)
            {
                // Capture the current conversation to use as a conversation introduction
                _synopsisDisplayer?.CatchDialogue(content.CaptureRectArea);
            }

            if (_config.QuicklySkipConversationsEnabled)
            {
                if (_config.BeforeClickConfirmDelay > 0)
                {
                    // Delay time before triggering click action
                    Thread.Sleep(_config.BeforeClickConfirmDelay);
                }
                if (IsUseInteractionKey)
                {
                    InputHub.Background.SimulateAction(GIActions.PickUpOrInteract); // Note that this is not an interactive key NOTE By Ayu0K: This is indeed an interactive key
                }
                else
                {
                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_SPACE);
                }
            }

            // Conversation option selection
            bool hasOption;
            if (UseBackgroundOperation || IsUseInteractionKey)
            {
                hasOption = ChatOptionChooseUseKey(content.CaptureRectArea);
            }
            else
            {
                hasOption = ChatOptionChoose(content.CaptureRectArea);
            }


            // Invitation option selection 1s 1 time
            if (_config.AutoHangoutEventEnabled && !hasOption)
            {
                if ((DateTime.Now - _prevHangoutExecute).TotalMilliseconds < 1200)
                {
                    return;
                }

                _prevHangoutExecute = DateTime.Now;
                HangoutOptionChoose(content.CaptureRectArea);
            }
        }
        else
        {
            ClickBlackGameScreen(content);
        }
    }

    private void TryBringToFrontAfterBackgroundDialog()
    {
        if (!_config.BringGameToFrontAfterBackgroundDialogEnabled || !_pendingBringToFront)
        {
            return;
        }

        if (_runtime.Window.IsForeground)
        {
            _pendingBringToFront = false;
            return;
        }

        if ((DateTime.Now - _prevPlayingTime).TotalSeconds <= PlayingFlagDisappearDelaySeconds
            || (DateTime.Now - _prevBringToFrontTime).TotalSeconds <= 3)
        {
            return;
        }

        _prevBringToFrontTime = DateTime.Now;
        _runtime.Window.Activate();
        _pendingBringToFront = false;
        _logger.LogInformation("Automatic plot: The background dialogue ends and the game is automatically switched back to the foreground.");
    }

    /// <summary>
    /// Black screen click judgment
    /// </summary>
    /// <param name="content"></param>
    /// <returns></returns>
    private bool ClickBlackGameScreen(CaptureContent content)
    {
        // You need to click the mouse (multiple times) when the screen is black. No need to click when it is almost completely black.
        if ((DateTime.Now - _prevClickTime).TotalMilliseconds > 1200)
        {
            using var grayMat = new Mat(content.CaptureRectArea.CacheGreyMat, new Rect(0, content.CaptureRectArea.CacheGreyMat.Height / 3, content.CaptureRectArea.CacheGreyMat.Width, content.CaptureRectArea.CacheGreyMat.Height / 3));
            var blackCount = OpenCvCommonHelper.CountGrayMatColor(grayMat, 0);
            var rate = blackCount * 1d / (grayMat.Width * grayMat.Height);
            if (rate is >= 0.5 and < 0.98999)
            {
                if (UseBackgroundOperation)
                {
                    InputHub.Background.Mouse.LeftButtonClick();
                }
                else
                {
                    InputHub.Foreground.Mouse.LeftButtonClick();
                }

                _logger.LogInformation("Automatic plot: {Text} Ratio {Rate}", "Click on the black screen", rate.ToString("F"));

                _prevClickTime = DateTime.Now;
                return true;
            }
        }

        return false;
    }

    private void HangoutOptionChoose(ImageRegion captureRegion)
    {
        var selectedRects = captureRegion.FindMulti(GetRecognitionObject("HangoutSelected", captureRegion));
        var unselectedRects = captureRegion.FindMulti(GetRecognitionObject("HangoutUnselected", captureRegion));
        if (selectedRects.Count > 0 || unselectedRects.Count > 0)
        {
            List<HangoutOption> hangoutOptionList =
            [
                .. selectedRects.Select(selectedRect => new HangoutOption(_runtime, selectedRect, true)),
                .. unselectedRects.Select(unselectedRect => new HangoutOption(_runtime, unselectedRect, false)),
            ];
            var allHangoutOptions = hangoutOptionList;
            try
            {
                // Recognition results that do not exist in the text area cannot be selected.
                hangoutOptionList = hangoutOptionList.Where(hangoutOption => hangoutOption.TextRect != null).ToList();
                if (hangoutOptionList.Count == 0)
                {
                    return;
                }

                // OCR recognition option text
                foreach (var hangoutOption in hangoutOptionList)
                {
                    var text = OcrFactory.Paddle.Ocr(hangoutOption.TextRect!.SrcMat);
                    hangoutOption.OptionTextSrc = StringUtils.RemoveAllEnter(text);
                }

                // The historical selected status does not affect the current route, and the target branch still needs to match all options first.
                var chooseList = HangoutConfig.Instance.GetOptions(_config.AutoHangoutCharacterChoose, _config.AutoHangoutEndChoose);
                if (chooseList != null)
                {
                    var target = FindHangoutTargetOption(hangoutOptionList, chooseList);
                    if (target != null)
                    {
                        HangoutOptionClick(target);
                        _logger.LogInformation("邀约分支[{Character} - {Text}]关键词命中，选择[{Option}]",
                            _config.AutoHangoutCharacterChoose, _config.AutoHangoutEndChoose, target.OptionTextSrc);
                        AutoHangoutSkipLog(target.OptionTextSrc);
                        captureRegion.DrawingBoard.Clear("HangoutSelected");
                        captureRegion.DrawingBoard.Clear("HangoutUnselected");
                        return;
                    }
                }

                // When the target branch is not hit, the unclicked option is preferred.
                var unselectedOption = hangoutOptionList.FirstOrDefault(hangoutOption => !hangoutOption.IsSelected);
                if (unselectedOption != null)
                {
                    HangoutOptionClick(unselectedOption);
                    AutoHangoutSkipLog(unselectedOption.OptionTextSrc);
                    captureRegion.DrawingBoard.Clear("HangoutSelected");
                    captureRegion.DrawingBoard.Clear("HangoutUnselected");
                    return;
                }

                // If there are no unclicked options, select the first clicked option to advance the conversation state.
                HangoutOptionClick(hangoutOptionList[0]);
                AutoHangoutSkipLog(hangoutOptionList[0].OptionTextSrc);
                captureRegion.DrawingBoard.Clear("HangoutSelected");
                captureRegion.DrawingBoard.Clear("HangoutUnselected");
            }
            finally
            {
                foreach (var hangoutOption in allHangoutOptions)
                {
                    hangoutOption.Dispose();
                }
            }
        }
        else
        {
            // No invitation option Looking for skip button
            if (_config.AutoHangoutPressSkipEnabled)
            {
                using var skipRa = captureRegion.Find(GetRecognitionObject("HangoutSkip", captureRegion));
                if (skipRa.IsExist())
                {
                    if (UseBackgroundOperation && !_runtime.Window.IsForeground)
                    {
                        skipRa.BackgroundClick();
                    }
                    else
                    {
                        skipRa.Click();
                    }

                    AutoHangoutSkipLog("Click the skip button");
                }
            }
        }
    }

    private static HangoutOption? FindHangoutTargetOption(
        IEnumerable<HangoutOption> options,
        IEnumerable<string> keywords)
    {
        var normalizedOptions = options
            .Select(option => new
            {
                Option = option,
                Text = NormalizeHangoutText(option.OptionTextSrc)
            })
            .Where(item => !string.IsNullOrEmpty(item.Text))
            .ToList();

        return keywords
            .Select(keyword => new
            {
                Keyword = keyword,
                Text = NormalizeHangoutText(keyword)
            })
            .Where(item => !string.IsNullOrEmpty(item.Text))
            .SelectMany(keyword => normalizedOptions
                .Where(option => option.Text.Contains(keyword.Text, StringComparison.Ordinal))
                .Select(option => new
                {
                    option.Option,
                    option.Text,
                    Keyword = keyword.Text,
                    IsExact = string.Equals(option.Text, keyword.Text, StringComparison.Ordinal)
                }))
            .OrderByDescending(item => item.IsExact)
            .ThenByDescending(item => item.Keyword.Length)
            .ThenBy(item => item.Option.IconRect.Top)
            .Select(item => item.Option)
            .FirstOrDefault();
    }

    private static string NormalizeHangoutText(string text)
    {
        return new string(text
            .Where(character => !char.IsWhiteSpace(character) && !char.IsPunctuation(character))
            .ToArray());
    }

    private bool IsOrangeOption(Mat textMat)
    {
        // Extract only orange
        // Cv2.ImWrite($"log/text{DateTime.Now:yyyyMMddHHmmssffff}.png", textMat);
        using var bMat = OpenCvCommonHelper.Threshold(textMat, new Scalar(243, 195, 48), new Scalar(255, 205, 55));
        var whiteCount = OpenCvCommonHelper.CountGrayMatColor(bMat, 255);
        var rate = whiteCount * 1.0 / (bMat.Width * bMat.Height);
        Debug.WriteLine($"Proportion of orange text area recognized:{rate}");
        if (rate > 0.06)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 10 seconds after receiving the daily commission reward, look for the original stone to see if it appears. If it does, click on the (960, 900) coordinates.
    /// </summary>
    private void GetDailyRewardsEsc(AutoSkipConfig config, CaptureContent content)
    {
        if (!config.AutoGetDailyRewardsEnabled)
        {
            return;
        }

        if ((DateTime.Now - _prevGetDailyRewardsTime).TotalSeconds > 10)
        {
            return;
        }

        content.CaptureRectArea.Find(GetRecognitionObject("Primogem", content.CaptureRectArea), primogemRa =>
        {
            Thread.Sleep(100);
            _runtime.GameRegion1080PPosMove(960, 900);
            InputHub.Background.Mouse.LeftButtonClick();
            _prevGetDailyRewardsTime = DateTime.MinValue;
            primogemRa.Dispose();
        });
    }

    [GeneratedRegex(@"^[a-zA-Z0-9]+$")]
    private static partial Regex EnOrNumRegex();

    /// <summary>
    /// In version 5.2, dialogue selection can be used directly by interacting with the key.
    /// </summary>
    /// <param name="region"></param>
    /// <returns></returns>
    private bool ChatOptionChooseUseKey(ImageRegion region)
    {
        if (_config.IsClickNoneChatOption())
        {
            return false;
        }
        
        using var chatOptionResult = region.Find(GetRecognitionObject("OptionIcon", region));
        var isInChat = false;
        isInChat = chatOptionResult.IsExist();
        if (!isInChat)
        {
            using var pickRa = region.Find(AutoPickAssets.Get(region, _allConfig.AutoPickConfig.PickKey).ChatPickRo);
            isInChat = pickRa.IsExist();
        }

        if (isInChat)
        {
            if (!PrepareBeforeChooseOption())
            {
                return true;
            }

            var fKey = AutoPickAssets.Get(region, _allConfig.AutoPickConfig.PickKey).PickVk;
            if (_config.IsClickFirstChatOption())
            {
                InputHub.Background.Keyboard.KeyPress(fKey);
            }
            else if (_config.IsClickRandomChatOption())
            {
                var random = new Random();
                // Random numbers from 0 to 4
                var r = random.Next(0, 5);
                for (var j = 0; j < r; j++)
                {
                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_S);
                    Thread.Sleep(100);
                }

                Thread.Sleep(50);
                InputHub.Background.Keyboard.KeyPress(fKey);
            }
            else
            {
                InputHub.Background.Keyboard.KeyPress(User32.VK.VK_W);
                Thread.Sleep(100);
                InputHub.Background.Keyboard.KeyPress(fKey);
            }
            
            AutoSkipLog("Interactive key click (backend)");

            return true;
        }

        return false;
    }

    /// <summary>
    /// New dialogue option selection
    ///
    /// Returning true indicates that the dialogue option exists, but it is not necessarily clicked.
    /// </summary>
    private bool ChatOptionChoose(ImageRegion region)
    {
        var assetScale = _runtime.SystemInfo.AssetScale;
        if (!_config.IsClickNoneChatOption())
        {
            // Exclamation mark recognition, click directly when encountering
            using var exclamationIconRa = region.Find(GetRecognitionObject("ExclamationIcon", region));
            if (!exclamationIconRa.IsEmpty())
            {
                if (!PrepareBeforeChooseOption())
                {
                    return true;
                }

                exclamationIconRa.Click();
                AutoSkipLog("Click on the exclamation mark option");
                return true;
            }
        }

        // Bubble recognition
        var chatOptionResultList = region.FindMulti(GetRecognitionObject("OptionIcon", region));
        if (chatOptionResultList.Count > 0)
        {
            // The first element is the bottom one
            chatOptionResultList = [.. chatOptionResultList.OrderByDescending(r => r.Y)];

            // Text recognition through the bubble box at the bottom
            var lowest = chatOptionResultList[0];
            var ocrRect = new Rect((int)(lowest.X + lowest.Width + 8 * assetScale), region.Height / 12,
                (int)(535 * assetScale), (int)(lowest.Y + lowest.Height + 30 * assetScale - region.Height / 12d));
            var ocrResList = region.FindMulti(new RecognitionObject
            {
                RecognitionType = RecognitionTypes.Ocr,
                RegionOfInterest = ocrRect
            });
            //using var ocrMat = new Mat(region.SrcGreyMat, ocrRect);
            //// Cv2.ImWrite("log/ocrMat.png", ocrMat);
            //var ocrRes = OcrFactory.Paddle.OcrResult(ocrMat);

            // Delete empty results and pure English results
            var rs = new List<Region>();
            // Sort by y coordinate
            ocrResList = [.. ocrResList.OrderBy(r => r.Y)];
            for (var i = 0; i < ocrResList.Count; i++)
            {
                var item = ocrResList[i];
                if (string.IsNullOrEmpty(item.Text) || (item.Text.Length < 5 && EnOrNumRegex().IsMatch(item.Text)))
                {
                    continue;
                }

                if (i != ocrResList.Count - 1)
                {
                    if (ocrResList[i + 1].Y - ocrResList[i].Y > 150)
                    {
                        Debug.WriteLine($"There is a result that the Y-axis deviation is too large, ignore:{item.Text}");
                        continue;
                    }
                }

                rs.Add(item);
            }

            if (_config.SynopsisEnabled)
            {
                // Reuse the identified answer option text to display the plot summary and avoid repeated identification
                // If the user sets the background operation method to skip the plot, the program will not run until this point, and the answer options will not be used for matching. Only lines will be used for matching. You can also use
                _synopsisDisplayer?.CatchResponse(rs.Select(item => item.Text).ToList());
                // _logger.LogDebug(string.Join("\n", rs.Select(item => item.Text).ToList()));
            }

            if (rs.Count > 0)
            {
                // Custom preference matching
                if (_config.CustomPriorityOptionsEnabled && !string.IsNullOrEmpty(_config.CustomPriorityOptions))  
                {  
                    var customOptions = _config.CustomPriorityOptions  
                        .Split(new[] { '\r', '\n', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)  
                        .Select(s => s.Trim())  
                        .Where(s => !string.IsNullOrEmpty(s))  
                        .ToList();  
      
                    foreach (var item in rs)  
                    {
                        foreach (var customOption in customOptions)  
                        {
                            if (item.Text.Contains(customOption))  
                            {
                                if (!ClickOcrRegion(item))
                                {
                                    return true;
                                }

                                return true;  
                            }  
                        }  
                    }  
                }
                
                if(_config.IsClickNoneChatOption()){
                    return false;
                }
                
                
                if (!_config.SkipBuiltInClickOptions)
                {
                    // Built-in keyword matching
                    foreach (var item in rs)
                    {
                        // Select keywords
                        if (_selectList.Any(s => item.Text.Contains(s)))
                        {
                            if (!ClickOcrRegion(item))
                            {
                                return true;
                            }

                            return true;
                        }

                        // Do not select keywords
                        if (_pauseList.Any(s => item.Text.Contains(s)))
                        {
                            return true;
                        }
                    }

                    // orange option
                    foreach (var item in rs)
                    {
                        var textMat = item.ToImageRegion().SrcMat;
                        if (IsOrangeOption(textMat))
                        {
                            if (_config.AutoGetDailyRewardsEnabled && (item.Text.Contains("daily") || item.Text.Contains("entrust")))
                            {
                                if (!ClickOcrRegion(item, "daily commission"))
                                {
                                    return true;
                                }

                                _runtime.Sleep(800);
                                
                                // 6.2 Daily prompt for confirmation
                                var ra1 = _runtime.CaptureToRectArea();
                                if (Bv.ClickBlackConfirmButton(ra1))
                                {
                                    _logger.LogInformation("Prompt exists and confirm");
                                }
                                ra1.Dispose();
                                
                                _prevGetDailyRewardsTime = DateTime.Now; // Record the time of collection
                            }
                            else if (_config.AutoReExploreEnabled && (item.Text.Contains("explore") || item.Text.Contains("send")))
                            {
                                if (!ClickOcrRegion(item, "Explore Dispatch"))
                                {
                                    return true;
                                }

                                Thread.Sleep(800); // Wait for the exploration dispatch interface to open
                                new OneKeyExpeditionTask(_runtime).Run();
                            }
                            else if (!item.Text.Contains("daily")
                                && !item.Text.Contains("entrust")
                                && !item.Text.Contains("explore")
                                && !item.Text.Contains("send"))
                            {
                                if (!ClickOcrRegion(item))
                                {
                                    return true;
                                }
                            }

                            return true;
                        }
                    }

                    // Keywords are not selected by default
                    foreach (var item in rs)
                    {
                        // Do not select keywords
                        if (_defaultPauseList.Any(s => item.Text.Contains(s)))
                        {
                            return true;
                        }
                    }
                }

                // Finally, select the default option
                var clickRegion = rs[^1];
                if (_config.IsClickFirstChatOption())
                {
                    clickRegion = rs[0];
                }
                else if (_config.IsClickRandomChatOption())
                {
                    var random = new Random();
                    clickRegion = rs[random.Next(0, rs.Count)];
                }

                if (!ClickOcrRegion(clickRegion))
                {
                    return true;
                }
            }
            else
            {
                var clickRect = lowest;
                if (_config.IsClickFirstChatOption())
                {
                    clickRect = chatOptionResultList[^1];
                }

                // If there is no OCR to the text, just choose the bubble option.
                if (!ClickOcrRegion(clickRect))
                {
                    return true;
                }

                var msg = _config.IsClickFirstChatOption() ? "first one" : "the last one";
                AutoSkipLog($"Click on the {msg} bubble option");
            }

            return true;
        }
        else
        {
            // Recognize F option when there are no bubbles
            var pickAssets = AutoPickAssets.Get(region, _allConfig.AutoPickConfig.PickKey);
            using var pickRa = region.Find(pickAssets.ChatPickRo);
            if (pickRa.IsExist())
            {
                InputHub.Background.Keyboard.KeyPress(pickAssets.PickVk);
                AutoSkipLog("There is no bubble icon, but there is an interaction key. Press the interaction key directly.");
            }
        }

        return false;
    }

    private bool ClickOcrRegion(Region region, string optionType = "")
    {
        if (string.IsNullOrEmpty(optionType))
        {
            if (!PrepareBeforeChooseOption())
            {
                return false;
            }
        }

        RefreshOperationMode();
        if (UseBackgroundOperation && !_runtime.Window.IsForeground)
        {
            region.BackgroundClick();
        }
        else
        {
            region.Click();
        }

        AutoSkipLog(region.Text);
        return true;
    }

    private bool PrepareBeforeChooseOption()
    {
        RefreshOperationMode();
        if (DateTime.Now <= _chooseOptionWaitRecheckUntil)
        {
            return true;
        }

        if (IsChooseOptionWaiting())
        {
            return false;
        }

        if (_config.AutoWaitDialogueOptionVoiceEnabled)
        {
            var waitingStarted = _dialogueOptionAudioWaiter.Start(
                Math.Clamp(_config.DialogueOptionVoiceMaxWaitSeconds, 0, 600) * 1000,
                _config.AfterChooseOptionSleepDelay,
                _logger);

            return !waitingStarted;
        }

        if (_config.AfterChooseOptionSleepDelay > 0)
        {
            _chooseOptionDelayUntil = DateTime.Now.AddMilliseconds(_config.AfterChooseOptionSleepDelay);
            return false;
        }

        return true;
    }

    private bool UpdateChooseOptionWait()
    {
        var waitCompleted = false;
        if (_dialogueOptionAudioWaiter.IsWaiting && _dialogueOptionAudioWaiter.Update(_logger))
        {
            waitCompleted = true;
        }

        if (_chooseOptionDelayUntil != DateTime.MinValue && DateTime.Now >= _chooseOptionDelayUntil)
        {
            _chooseOptionDelayUntil = DateTime.MinValue;
            waitCompleted = true;
        }

        if (!waitCompleted)
        {
            return false;
        }

        RefreshOperationMode();
        _chooseOptionWaitRecheckUntil = DateTime.Now.AddMilliseconds(1200);
        _logger.LogDebug("Automatic plot: The option wait is over, the old recognition results of this round are abandoned, and the next frame is waited for to re-judge the options and front and back status.");
        return true;
    }

    private bool IsChooseOptionWaiting()
    {
        return _dialogueOptionAudioWaiter.IsWaiting || _chooseOptionDelayUntil != DateTime.MinValue;
    }

    private void CancelChooseOptionWait(string reason)
    {
        if (!IsChooseOptionWaiting())
        {
            return;
        }

        _dialogueOptionAudioWaiter.Cancel();
        _chooseOptionDelayUntil = DateTime.MinValue;
        _chooseOptionWaitRecheckUntil = DateTime.MinValue;
        _logger.LogDebug("Automatic plot: option waiting for cancellation, reason: {Reason}", reason);
    }

    private void ReleaseChooseOptionWait(string reason)
    {
        var hadWait = IsChooseOptionWaiting();
        _dialogueOptionAudioWaiter.Cancel();
        _dialogueOptionAudioWaiter.ReleaseDetector();
        _chooseOptionDelayUntil = DateTime.MinValue;
        _chooseOptionWaitRecheckUntil = DateTime.MinValue;
        if (hadWait)
        {
            _logger.LogDebug("Automatic plot: option waiting for cancellation, reason: {Reason}", reason);
        }
    }

    private bool HasDialogueOption(ImageRegion region)
    {
        using var chatOptionResult = region.Find(GetRecognitionObject("OptionIcon", region));
        if (chatOptionResult.IsExist())
        {
            return true;
        }

        using var pickRa = region.Find(AutoPickAssets.Get(region, _allConfig.AutoPickConfig.PickKey).ChatPickRo);
        if (pickRa.IsExist())
        {
            return true;
        }

        using var exclamationIconRa = region.Find(GetRecognitionObject("ExclamationIcon", region));
        return !exclamationIconRa.IsEmpty();
    }

    private bool HasDialogueAdvanceTarget(ImageRegion region, bool isPlaying)
    {
        if (isPlaying && HasDialogueOption(region))
        {
            return true;
        }

        if (Bv.IsInMainUi(region) || Bv.IsInBigMapUi(region))
        {
            return false;
        }

        return TryHandleBottomTriangle(region, (_, _, _) => { });
    }

    private void RefreshOperationMode()
    {
        UseBackgroundOperation = IsBackgroundRunning && !_runtime.Window.IsForeground;
    }

    private void HangoutOptionClick(HangoutOption option)
    {
        if (_config.AutoHangoutChooseOptionSleepDelay > 0)
        {
            Thread.Sleep(_config.AutoHangoutChooseOptionSleepDelay);
        }

        if (UseBackgroundOperation && !_runtime.Window.IsForeground)
        {
            option.BackgroundClick();
        }
        else
        {
            option.Click();
        }
    }

    private void AutoHangoutSkipLog(string text)
    {
        if ((DateTime.Now - _prevClickTime).TotalMilliseconds > 1000)
        {
            _logger.LogInformation("Automatic invitation: {Text}", text);
        }

        _prevClickTime = DateTime.Now;
    }

    private void AutoSkipLog(string text)
    {
        if (text.Contains("daily commission") || text.Contains("Explore Dispatch"))
        {
            _logger.LogInformation("Automatic plot: {Text}", text);
        }
        else if ((DateTime.Now - _prevClickTime).TotalMilliseconds > 1000)
        {
            _logger.LogInformation("Automatic plot: {Text}", text);
        }

        _prevClickTime = DateTime.Now;
    }

    /// <summary>
    /// Close popup page
    /// </summary>
    /// <param name="content"></param>
    private void ClosePopupPage(CaptureContent content)
    {
        if (!_config.ClosePopupPagedEnabled)
        {
            ResetPageCloseRecognition();
            return;
        }
        
        content.CaptureRectArea.Find(GetRecognitionObject("PageClose", content.CaptureRectArea), pageCloseRoRa =>
        {
            using (pageCloseRoRa)
            {
                var now = DateTime.Now;
                if (_pageCloseRecognitionStartTime == DateTime.MinValue)
                {
                    _pageCloseRecognitionStartTime = now;
                    return;
                }

                if ((now - _pageCloseRecognitionStartTime).TotalMilliseconds < PageCloseRecognitionDelayMilliseconds)
                {
                    return;
                }

                using var guidingNotesRa = content.CaptureRectArea.Find(GetRecognitionObject("GuidingNotes", content.CaptureRectArea));
                using var chatHistoryRa = content.CaptureRectArea.Find(GetRecognitionObject("ChatHistory", content.CaptureRectArea));
                using var valiantChroniclesRa = content.CaptureRectArea.Find(GetRecognitionObject("ValiantChronicles", content.CaptureRectArea));
                if (!guidingNotesRa.IsEmpty() || !chatHistoryRa.IsEmpty()|| !valiantChroniclesRa.IsEmpty())
                {
                    return;
                }

                if (!Bv.IsInBigMapUi(content.CaptureRectArea))
                {
                    InputHub.Background.Keyboard.KeyPress(User32.VK.VK_ESCAPE);

                    AutoSkipLog("Close popup page");
                    ResetPageCloseRecognition();
                }
            }
        }, ResetPageCloseRecognition);
    }

    private void ResetPageCloseRecognition()
    {
        _pageCloseRecognitionStartTime = DateTime.MinValue;
    }
    
    private DateTime _prevCloseItemTime = DateTime.MinValue;
    /// <summary>
    /// Close the prop page that pops up in the plot
    /// </summary>
    /// <param name="content"></param>
    private void CloseItemPopup(CaptureContent content)
    {
        if ((DateTime.Now - _prevCloseItemTime).TotalMilliseconds < 1000)
        {
            return; 
        }
        
        if (Bv.IsInMainUi(content.CaptureRectArea) || Bv.IsInBigMapUi(content.CaptureRectArea))  
        {  
            return;  
        }  

        TryHandleBottomTriangle(content.CaptureRectArea, (croppedRegion, triangleRect, area) =>
        {
            if (!PrepareBeforeChooseOption())
            {
                return;
            }

            using var triangleRegion = croppedRegion.Derive(triangleRect);
            if (UseBackgroundOperation && !_runtime.Window.IsForeground)
            {
                triangleRegion.BackgroundClick();
            }
            else
            {
                triangleRegion.Click();
            }

            _prevCloseItemTime = DateTime.Now;
            _logger.LogInformation("Automatic plot: {Text} Area {Area}", "Click on the bottom triangle", area);
            _prevPlayingTime = DateTime.Now; // At this point, I think the plot is still going on automatically
        });
    }

    private bool TryHandleBottomTriangle(ImageRegion captureRegion, Action<ImageRegion, Rect, double> onFound)
    {
        // In the middle of the bottom of the screen, the position of the solid triangle
        var scale = _runtime.SystemInfo.AssetScale;
        //The height of the triangle in different scenes is different, and it can hardly be smaller.
        using var croppedRegion = captureRegion.DeriveCrop(945 * scale, 980 * scale, 30 * scale, 80 * scale);

        using var hsv = new Mat();
        Cv2.CvtColor(croppedRegion.SrcMat, hsv, ColorConversionCodes.BGR2HSV);

        using var yellowMask = new Mat();
        using var buleMask = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 240, 229), new Scalar(25, 255, 255), yellowMask);
        Cv2.InRange(hsv, new Scalar(90, 156, 145), new Scalar(99, 208, 253), buleMask);

        Cv2.FindContours(yellowMask, out var yellowContours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Cv2.FindContours(buleMask, out var buleMaskContours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        var mergedContours = yellowContours.Concat(buleMaskContours).ToArray();
        foreach (var contour in mergedContours)
        {
            var area = Cv2.ContourArea(contour);
            var approx = Cv2.ApproxPolyDP(contour, 0.04 * Cv2.ArcLength(contour, true), true);
            
            if (area < 10 || area > 50 || approx.Length != 3) continue; 

            onFound(croppedRegion, Cv2.BoundingRect(approx), area);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Close the first character information pop-up window that pops up in the plot
    /// </summary>
    /// <param name="content"></param>
    private void CloseCharacterPopup(CaptureContent content)
    {
        using var srcMat = content.CaptureRectArea.SrcMat.Clone();
        var scale = _runtime.SystemInfo.AssetScale;
        // Close the rectangle obscured by the character's avatar (assuming the rectangle exists)
        Cv2.Rectangle(srcMat, new Rect((int)(240 * scale), (int)(395 * scale), (int)(300 * scale), (int)(50 * scale)), new Scalar(229, 241, 245), -1);
        Cv2.Rectangle(srcMat, new Rect((int)(290 * scale), (int)(660 * scale), (int)(210 * scale), (int)(40 * scale)), new Scalar(101, 82, 74), -1);
        
        using var hsv = new Mat();
        Cv2.CvtColor(srcMat, hsv, ColorConversionCodes.BGR2HSV);

        // Color threshold segmentation - yellow and navy blue in the background color
        using var maskLight = new Mat();
        using var maskDark = new Mat();
        Cv2.InRange(hsv, new Scalar(18, 16, 234), new Scalar(27, 19, 250), maskLight);
        Cv2.InRange(hsv, new Scalar(101, 57, 95), new Scalar(118, 85, 106), maskDark);

        // Merge masks and perform morphological operations - reduce noise in the background
        using var combinedMask = new Mat();
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(21, 21));
        Cv2.BitwiseOr(maskLight, maskDark, combinedMask);
        Cv2.MorphologyEx(combinedMask, combinedMask, MorphTypes.Close, kernel);
        Cv2.MorphologyEx(combinedMask, combinedMask, MorphTypes.Open, kernel);

        // Find contours  
        Cv2.FindContours(combinedMask, out var contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

        var imgHeight = srcMat.Height;
        var imgWidth = srcMat.Width;

        // Filter pop-up window outlines 
        foreach (var contour in contours)
        {
            var bbox = Cv2.BoundingRect(contour);
            if (bbox.Height == 0) continue;

            // area check
            var areaRatio = (double)(bbox.Width * bbox.Height) / (imgWidth * imgHeight);
            if (areaRatio <= 0.24 || areaRatio >= 0.3) continue; // The height of the pop-up window is about 300, and the area ratio is about 0.27
            _logger.LogDebug("Automatic plot: Close the character pop-up window - area check passed");

            // aspect ratio check
            var aspectRatio = (double)bbox.Width / bbox.Height;
            if (aspectRatio < 5.6 || aspectRatio > 7.2) continue;
            _logger.LogDebug("Automatic plot: Close character pop-up window - aspect ratio check passed");

            // location check
            if (bbox.Y <= imgHeight * 0.3 || bbox.Y + bbox.Height >= imgHeight * 0.7) continue;
            _logger.LogDebug("Automatic plot: Close character pop-up window - location check passed");


            // Check if two colors are included  
            var lightCount = Cv2.CountNonZero(new Mat(maskLight, bbox));
            var darkCount = Cv2.CountNonZero(new Mat(maskDark, bbox));
            if (lightCount <= 0 || darkCount <= 0) continue;

            if (UseBackgroundOperation && !_runtime.Window.IsForeground)
            {
                content.CaptureRectArea.Derive(bbox).BackgroundClick();
            }
            else
            {
                content.CaptureRectArea.ClickTo(100, 100); // Click outside the character banner to skip
            }

            _logger.LogInformation("Automatic plot: close the character pop-up window");
            _prevPlayingTime  = DateTime.Now; // At this point, I think the plot is still going on automatically
            return;
        }
    }

    private bool SubmitGoods(CaptureContent content)
    {
        using var exclamationRa = content.CaptureRectArea.Find(GetRecognitionObject("SubmitExclamationIcon", content.CaptureRectArea));
        if (!exclamationRa.IsEmpty())
        {
            // var rects = MatchTemplateHelper.MatchOnePicForOnePic(content.CaptureRectArea.SrcMat.CvtColor(ColorConversionCodes.BGRA2BGR),
            //     _autoSkipAssets.SubmitGoodsMat, TemplateMatchModes.SqDiffNormed, null, 0.9, 4);
            var param = new MorphologyParam(new Size(5,5), MorphTypes.Close, 2);
            var rects = ContoursHelper.FindSpecifyColorRects(content.CaptureRectArea.SrcMat, new Scalar(233, 229, 220), 100, 20, param);
            if (rects.Count == 0)
            {
                return false;
            }

            // Draw a rectangle and save it
            // foreach (var rect in rects)
            // {
            //     Cv2.Rectangle(content.CaptureRectArea.SrcMat, rect, Scalar.Red, 1);
            // }
            // Cv2.ImWrite("log/submit items.png", content.CaptureRectArea.SrcMat);

            for (var i = 0; i < rects.Count; i++)
            {
                content.CaptureRectArea.Derive(rects[i]).Click();
                _logger.LogInformation("Submitted items: {Text}", "1. Select items" + i);
                _runtime.Sleep(800);

                using var ra1 = _runtime.CaptureToRectArea();
                var btnBlackConfirmRa = ra1.Find(ElementRecognition.Get("BtnBlackConfirm", ra1));
                if (!btnBlackConfirmRa.IsEmpty())
                {
                    btnBlackConfirmRa.Click();
                    _logger.LogInformation("Submitted items: {Text}", "2. put in" + i);
                    _runtime.Sleep(200);
                }
            }

            _runtime.Sleep(500);

            using var ra2 = _runtime.CaptureToRectArea();
            using var btnWhiteConfirmRa = ra2.Find(ElementRecognition.Get("BtnWhiteConfirm", ra2));
            if (!btnWhiteConfirmRa.IsEmpty())
            {
                btnWhiteConfirmRa.Click();
                _logger.LogInformation("Submitted items: {Text}", "3. Delivery");

                ra2.DrawingBoard.ClearAll();
            }

            // Up to 4 items, supports one now
            // var prevGoodsRect = Rect.Empty;
            // for (var i = 1; i <= 4; i++)
            // {
            //     //Continuously intercept the items on the right
            //     TaskControl.Sleep(200);
            //     content = TaskControl.CaptureToContent();
            //     var gameArea = content.CaptureRectArea;
            //     if (prevGoodsRect != Rect.Empty)
            //     {
            //         var r = content.CaptureRectArea.ToRect();
            //         var newX = prevGoodsRect.X + prevGoodsRect.Width;
            //         gameArea = content.CaptureRectArea.Crop(new Rect(newX, 0, r.Width - newX, r.Height));
            //         Cv2.ImWrite($"log/item{i}.png", gameArea.SrcMat);
            //     }
            //
            //     var goods = gameArea.Find(_autoSkipAssets.SubmitGoodsRo);
            //     if (!goods.IsEmpty())
            //     {
            //         prevGoodsRect = goods.ConvertRelativePositionToCaptureArea();
            //         goods.ClickCenter();
            //         _logger.LogInformation("Submit items: {Text}", "1. Select items" + i);
            //
            //         TaskControl.Sleep(800);
            //         content = TaskControl.CaptureToContent();
            //
            //         var btnBlackConfirmRa = content.CaptureRectArea.Find(ElementAssets.Instance().BtnBlackConfirm);
            //         if (!btnBlackConfirmRa.IsEmpty())
            //         {
            //             btnBlackConfirmRa.ClickCenter();
            //             _logger.LogInformation("Submit items: {Text}", "2. Put in" + i);
            //
            //             TaskControl.Sleep(800);
            //             content = TaskControl.CaptureToContent();
            //
            //             btnBlackConfirmRa = content.CaptureRectArea.Find(ElementAssets.Instance().BtnBlackConfirm);
            //             if (!btnBlackConfirmRa.IsEmpty())
            //             {
            //                 _logger.LogInformation("Submitted items: {Text}", "2. There are still items");
            //                 continue;
            //             }
            //             else
            //             {
            //                 var btnWhiteConfirmRa = content.CaptureRectArea.Find(ElementAssets.Instance().BtnWhiteConfirm);
            //                 if (!btnWhiteConfirmRa.IsEmpty())
            //                 {
            //                     btnWhiteConfirmRa.ClickCenter();
            //                     _logger.LogInformation("Submit items: {Text}", "3. Delivery");
            //
            //                     VisionContext.Instance().DrawContent.ClearAll();
            //                     return true;
            //                 }
            //                 break;
            //             }
            //         }
            //     }
            //     else
            //     {
            //         break;
            //     }
            // }
        }

        return false;
    }
}
