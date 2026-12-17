using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.Model;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Linq;
using System.Windows.Forms;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.QuickTeleport;

internal class QuickTeleportTrigger : ITaskTrigger
{
    public string Name => "Fast Teleport";
    public bool IsEnabledByConfig => _teleportConfig.Enabled;
    public int Priority => 21;
    public bool IsExclusive { get; set; }

    public bool SupportsGameUiCategory(GameUiCategory category) => category == GameUiCategory.BigMap;

    private QuickTeleportAssets? _assets;

    private DateTime _prevClickOptionButtonTime = DateTime.MinValue;

    // private DateTime _prevClickTeleportButtonTime = DateTime.MinValue;
    private DateTime _prevExecute = DateTime.MinValue;

    /// <summary>
    /// The running environment to which this trigger belongs
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Quick transfer configuration
    /// </summary>
    private readonly QuickTeleportConfig _teleportConfig;
    private readonly HotKeyConfig _hotkeyConfig;

    /// <summary>
    /// Create a quick transfer trigger
    /// </summary>
    /// <param name="runtime">The running environment to which this trigger belongs</param>
    /// <param name="config">Configure root </param>
    public QuickTeleportTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _teleportConfig = config.QuickTeleportConfig;
        _hotkeyConfig = config.HotKeyConfig;
    }

    public void OnDisabled()
    {
        IsExclusive = false;
    }

    private static RecognitionObject GetRecognitionObject(string objectName, Region region)
    {
        return RecognitionAssets.Get("QuickTeleport", objectName, region);
    }

    public void OnCapture(CaptureContent content)
    {
        _assets = QuickTeleportAssets.Get(content.CaptureRectArea);
        if ((DateTime.Now - _prevExecute).TotalMilliseconds <= 300)
        {
            return;
        }

        IsExclusive = false;

        // When the shortcut key transfer configuration is enabled and activated when the shortcut key is pressed
        if (_teleportConfig.HotkeyTpEnabled && !string.IsNullOrEmpty(_hotkeyConfig.QuickTeleportTickHotkey))
        {
            if (!IsHotkeyPressed())
            {
                return;
            }
        }

        _prevExecute = DateTime.Now;

        // 1. Determine whether you are in the map interface
        if (content.CurrentGameUiCategory == GameUiCategory.BigMap
            || Bv.IsInBigMapUi(content.CaptureRectArea))
        {
            // 2. Determine whether there is a send button
            var hasTeleportButton = CheckTeleportButton(content.CaptureRectArea);

            if (!hasTeleportButton)
            {
                // There is a map close button, indicating that the transfer point is not selected and returns directly.
                var mapCloseRa = content.CaptureRectArea.Find(GetRecognitionObject("MapCloseButton", content.CaptureRectArea));
                if (!mapCloseRa.IsEmpty())
                {
                    return;
                }

                // There is a map selection button, indicating that the transfer point is not selected and returns directly.
                var mapChooseRa = content.CaptureRectArea.Find(GetRecognitionObject("MapChoose", content.CaptureRectArea));
                if (!mapChooseRa.IsEmpty())
                {
                    return;
                }

                // 3. Loop to determine whether there is a transfer point in the option list
                var hasMapChooseIcon = CheckMapChooseIcon(content);
                if (hasMapChooseIcon)
                {
                    _runtime.Sleep(_teleportConfig.WaitTeleportPanelDelay);
                    using var teleportPanelRegion = _runtime.CaptureToRectArea();
                    CheckTeleportButton(teleportPanelRegion);
                }
            }
        }
    }

    private bool CheckTeleportButton(ImageRegion imageRegion)
    {
        var hasTeleportButton = false;
        imageRegion.Find(GetRecognitionObject("TeleportButton", imageRegion), ra =>
        {
            ra.Click();
            hasTeleportButton = true;
            // if ((DateTime.Now - _prevClickTeleportButtonTime).TotalSeconds > 1)
            // {
            //     TaskControl.Logger.LogInformation("Quick transmission: transmission");
            // }
            // _prevClickTeleportButtonTime = DateTime.Now;
        });
        return hasTeleportButton;
    }

    /// <summary>
    /// Match all and perform text recognition
    /// 60ms ~200ms
    /// </summary>
    /// <param name="content"></param>
    /// <returns></returns>
    private bool CheckMapChooseIcon(CaptureContent content)
    {
        var hasMapChooseIcon = false;
        var isHdrCapture = _config.CaptureMode == nameof(CaptureModes.WindowsGraphicsCaptureHdr);

        // Match all
        var assets = _assets ?? QuickTeleportAssets.Get(content.CaptureRectArea);
        using var mapChooseIconRoi = content.CaptureRectArea.CacheGreyMat[assets.MapChooseIconRoi];
        var rResultList = MatchTemplateHelper.MatchMultiPicForOnePic(mapChooseIconRoi, assets.MapChooseIconGreyMatList, isHdrCapture ? 0.7 : 0.8);

        // Sort by height
        if (rResultList.Count > 0)
        {
            rResultList = [.. rResultList.OrderBy(x => x.Y)];
            // Click on the highest
            foreach (var iconRect in rResultList)
            {
                // 200 width text area
                using var ra = content.CaptureRectArea.DeriveCrop(assets.MapChooseIconRoi.X + iconRect.X + iconRect.Width, assets.MapChooseIconRoi.Y + iconRect.Y - 8, 200, iconRect.Height + 16);
                using var textRegion = ra.Find(new RecognitionObject
                {
                    // RecognitionType = RecognitionTypes.Ocr,
                    RecognitionType = RecognitionTypes.ColorRangeAndOcr,
                    ColorConversionCode = ColorConversionCodes.BGR2HLS,
                    LowerColor = new Scalar(0, 245, 0),
                    UpperColor = new Scalar(180, 255, 15),
                });
                if (string.IsNullOrEmpty(textRegion.Text) || textRegion.Text.Length == 1)
                {
                    continue;
                }

                if ((DateTime.Now - _prevClickOptionButtonTime).TotalMilliseconds > 500)
                {
                    TaskControl.Logger.LogInformation("Quick transfer: click {Option}", textRegion.Text.Replace(">", ""));
                }

                _prevClickOptionButtonTime = DateTime.Now;
                _runtime.Sleep(_teleportConfig.TeleportListClickDelay);
                ra.Click();
                hasMapChooseIcon = true;
                break;
            }
        }

        // List<RectArea> raResultList = new();
        // foreach (var ro in _assets.MapChooseIconRoList)
        // {
        //     var ra = content.CaptureRectArea.Find(ro);
        //     if (!ra.IsEmpty())
        //     {
        //         var text = GetOptionText(content.CaptureRectArea.SrcGreyMat, ra, 200);
        //         if (string.IsNullOrEmpty(text) || text.Length == 1)
        //         {
        //             continue;
        //         }
        //
        //         if ((DateTime.Now - _prevClickOptionButtonTime).TotalMilliseconds > 500)
        //         {
        //             TaskControl.Logger.LogInformation("Quick transmission: click {Option}", text);
        //         }
        //
        //         _prevClickOptionButtonTime = DateTime.Now;
        //         TaskControl.Sleep(_config.TeleportListClickDelay);
        //         raResultList.Add(ra);
        //     }
        // }

        // if (raResultList.Count > 0)
        // {
        //     var highest = raResultList[0];
        //     foreach (var ra in raResultList)
        //     {
        //         if (ra.Y < highest.Y)
        //         {
        //             highest = ra;
        //         }
        //     }
        //
        //     highest.ClickCenter();
        //     hasMapChooseIcon = true;
        //
        //     foreach (var ra in raResultList)
        //     {
        //         ra.Dispose();
        //     }
        // }

        return hasMapChooseIcon;
    }

    // /// <summary>
    // /// Get the text of the option
    // /// </summary>
    // /// <param name="captureMat"></param>
    // /// <param name="foundIconRect"></param>
    // /// <param name="chatOptionTextWidth"></param>
    // /// <returns></returns>
    // [Obsolete]
    // private string GetOptionText(Mat captureMat, Rect foundIconRect, int chatOptionTextWidth)
    // {
    //     var textRect = new Rect(foundIconRect.X + foundIconRect.Width, foundIconRect.Y, chatOptionTextWidth, foundIconRect.Height);
    //     using var mat = new Mat(captureMat, textRect);
    //     var text = OcrFactory.Paddle.Ocr(mat);
    //     return text;
    // }

    private bool IsHotkeyPressed()
    {
        if (HotKey.IsMouseButton(_hotkeyConfig.QuickTeleportTickHotkey))
        {
            if (MouseHook.AllMouseHooks.TryGetValue((MouseButtons)Enum.Parse(typeof(MouseButtons), _hotkeyConfig.QuickTeleportTickHotkey), out var mouseHook))
            {
                if (mouseHook.IsPressed)
                {
                    return true;
                }
            }
        }
        else
        {
            if (KeyboardHook.AllKeyboardHooks.TryGetValue((Keys)Enum.Parse(typeof(Keys), _hotkeyConfig.QuickTeleportTickHotkey), out var keyboardHook))
            {
                if (keyboardHook.IsPressed)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
