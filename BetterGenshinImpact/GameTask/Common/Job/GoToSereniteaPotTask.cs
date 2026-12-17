using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.QuickSereniteaPot;
using BetterGenshinImpact.GameTask.QuickTeleport.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.View.Pages.SoloTaskSettings;
using BetterGenshinImpact.ViewModel.SoloTaskSettings;
using BetterGenshinImpact.GameTask.I18n;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using BetterGenshinImpact.Core.Recognition.OCR;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Receive rewards from the Chensong Pot: Enter the Chensong Pot, find A Yuan to receive favor and treasure money, and purchase Dongtian Baobao products according to the parameters, and finally teleport back to the main world.
/// </summary>
[SoloTaskInfo(TaskId, "Receive rewards from Dust Song Pot", Group = "daily rewards", Order = 140, OneDragonOrder = 8)]
[SoloTaskSettingsView(typeof(SereniteaPotSettingsView), typeof(SereniteaPotSettingsViewModel))]
public class GoToSereniteaPotTask : ISoloTask<SereniteaPotParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "serenitea_pot_rewards";

    /// <summary>
    /// Did the search for Madoka fail?
    /// </summary>
    private bool fail = false;

    /// <summary>
    /// The parameters of this run are assigned at the beginning of RunAsync
    /// </summary>
    private SereniteaPotParam _param = new();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Continue the conversation and select the option subtask
    /// </summary>
    private readonly ChooseTalkOptionTask _chooseTalkOptionTask;

    private readonly string ayuanHeyString;
    private readonly string ayuanHuolingString;
    private readonly string ayuanHuoling2String;
    private readonly string ayuanBelieveString;
    private readonly string ayuanShopString;

    /// <summary>
    /// The recognized cave name is used to find Ah Yuanqian to adjust his position; if it is not recognized, it is an empty string.
    /// </summary>
    private string dongTianName = string.Empty;


    /// <summary>
    /// Create a task to receive rewards from the Dust Song Pot
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public GoToSereniteaPotTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _chooseTalkOptionTask = new ChooseTalkOptionTask(runtime);
        var gameLanguage = config.OtherConfig.GameCultureInfoName;
        this.ayuanHeyString = GameTextService.Instance.Get(GameTextKeys.SereniteaPot.Ayuan, gameLanguage);
        this.ayuanHuolingString = GameTextService.Instance.Get(GameTextKeys.SereniteaPot.Tubby, gameLanguage);
        this.ayuanHuoling2String = GameTextService.Instance.Get(GameTextKeys.SereniteaPot.TubbyTitle, gameLanguage);
        this.ayuanBelieveString = GameTextService.Instance.Get(GameTextKeys.SereniteaPot.Trust, gameLanguage);
        this.ayuanShopString = GameTextService.Instance.Get(GameTextKeys.SereniteaPot.RealmDepot, gameLanguage);
    }

    private async Task<bool> IntoSereniteaPot(CancellationToken ct)
    {
        // Exit to main page
        await new ReturnMainUiTask(_runtime).Start(ct);

        await _runtime.Delay(200, ct);

        InputHub.Background.SimulateAction(GIActions.OpenMap); // Open Map
        await _runtime.Delay(900, ct);

        // Enter the pot
        var tpTask = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
        await tpTask.SwitchArea("Dustsong Pot");
        
        // If ElementAssets.Instance.SereniteaPotRo is not found, it is already in the Dust Song Pot.
        for (int i = 0; i < 5; i++){
            using var ra = _runtime.CaptureToRectArea();
            //Determine the name of the cave
            var list = ra.FindMulti(new RecognitionObject
            {
                RecognitionType = RecognitionTypes.Ocr,
                RegionOfInterest = new Rect((int)(ra.Width * 0.86), ra.Height*9/10, (int)(ra.Width * 0.073), (int)(ra.Height*0.04))
            });
            if (list.Count > 0)
            {
                dongTianName = list[0].Text;
                Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Cave name:" + dongTianName);
                await Task.Delay(100, ct);
                break;
            }
            else
            {
                dongTianName = "";
                Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "The name of the cave is not recognized");
            }
            await Task.Delay(100, ct);
        }

        for (int i = 0; i < 5; i++)
        {
            using var currentRa = _runtime.CaptureToRectArea();
            var sereniteaPotHomeIcon = currentRa.Find(ElementRecognition.Get("SereniteaPotHome", currentRa));
            if (!sereniteaPotHomeIcon.IsExist())
            {
                Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "House icon not found, adjust map zoom to 2.");
                await Task.Delay(1000, ct);
                await new Core.Script.Dependence.Genshin(_runtime, _config, ct).SetBigMapZoomLevel(2.5-i*0.2);//Try zooming the map
                await Task.Delay(1000, ct);
            }
            else
            {
                await _runtime.Delay(100, ct);
                InputHub.ReleaseAll();
                await _runtime.Delay(200, ct);
                sereniteaPotHomeIcon.Click();
                await _runtime.Delay(500, ct);
                break;
            }
        }

        for (int attempt = 0; attempt < 10; attempt++) // Try clicking the send button
        {
            using var ra = _runtime.CaptureToRectArea();
            var teleportBtn = ra.Find(RecognitionAssets.Get("QuickTeleport", "TeleportButton", ra));
            if (teleportBtn.IsExist())
            {
                await _runtime.Delay(300, ct);
                teleportBtn.Click();
                await _runtime.Delay(500, ct);
        
                bool isReClickRequired = true;
                for(int i = 0; i < 10; i++)     
                {
                    using var buttonCapture = _runtime.CaptureToRectArea();
                    teleportBtn = buttonCapture.Find(RecognitionAssets.Get("QuickTeleport", "TeleportButton", buttonCapture));
                    if (!teleportBtn.IsExist())     //Send button disappears
                    {
                        isReClickRequired = false;
                        break;
                    }
                    await _runtime.Delay(500, ct);   // The teleport button is still there, waiting for the game to react.
                }

                if (isReClickRequired)
                {
                    continue;   //The send button does not disappear, try clicking again
                }
                break; // Find and click the send button, exit the loop after the confirm button disappears.
            }
        
            //No transfer button found, click the transfer home button
            var teleportSereniteaPotHome = ra.Find(ElementRecognition.Get("TeleportSereniteaPotHome", ra));
            if (teleportSereniteaPotHome.IsExist())
            {
                teleportSereniteaPotHome.Click();
                await _runtime.Delay(800, ct);  
                continue; // Find and click the Teleport Home button and click the Teleport button again
            }
        
            if (attempt == 9)
            {
                Logger.LogWarning("Reward for receiving the Dust Song Pot: {text}", "Failed to teleport to Dustsong Pot");
                return false;
            }
        
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "The transfer button and the transfer home button were not found, try again.");
            await _runtime.Delay(800, ct);    // Retry interval
        }
        
        await NewRetry.WaitForAction(_runtime, () =>
        {
            using var capture = _runtime.CaptureToRectArea();
            return Bv.IsInMainUi(capture);
        }, ct);
        return true;
    }

    /// <summary>
    /// Enter the Dustsong Pot through the pot in your backpack
    /// </summary>
    /// <param name="ct"></param>
    /// <returns> Successfully enter the pot and initialize the pot name to return true. </returns>
    private async Task<bool> IntoSereniteaPotByBag(CancellationToken ct)
    {
        // Try using the backpack's pot to enter.
        QuickSereniteaPotTask.Done(_runtime);
        await _runtime.Delay(5000, ct); // The special loading page after clicking the pot will have mainUI
        await Bv.WaitForMainUi(_runtime, ct);
        // Determine whether it is in the Dust Song Pot
        using var ra0 = _runtime.CaptureToRectArea();
        if (ra0.Find(ElementRecognition.Get("FingerIcon", ra0)).IsExist())
        {
            await _runtime.Delay(1000, ct);
            // Try to get the name of the Dust Song Kettle
            InputHub.Background.SimulateAction(GIActions.OpenMap); // Open Map
            await _runtime.Delay(1000, ct);
            for (int i = 0; i < 5; i++)
            {
                using var ra = _runtime.CaptureToRectArea();
                //Determine the name of the cave
                var list = ra.FindMulti(new RecognitionObject
                {
                    RecognitionType = RecognitionTypes.Ocr,
                    RegionOfInterest = new Rect((int)(ra.Width * 0.86), ra.Height * 9 / 10, (int)(ra.Width * 0.073), (int)(ra.Height * 0.04))
                });
                if (list.Count > 0)
                {
                    dongTianName = list[0].Text;
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Cave name:" + dongTianName);
                    await Task.Delay(100, ct);
                    for(int z  = 1; z < 5; z++) { 
                        InputHub.Background.SimulateAction(GIActions.OpenMap); await _runtime.Delay(1000, ct);
                        using var mainUiCapture = _runtime.CaptureToRectArea();
                        if (Bv.IsInMainUi(mainUiCapture))
                        {
                            break;
                        }
                    }
                    await Task.Delay(100, ct);
                    return true;
                }
                else
                {
                    dongTianName = "";
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "The name of the cave is not recognized");
                }
                await _runtime.Delay(200, ct);
            }
            return false;
        }
        Logger.LogInformation("Receive dust song pot reward: Finger not recognized");
        return false;
    }

    // Find Madoka and get closer
    private async Task FindAYuan(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(dongTianName)){
            await _runtime.Delay(500, ct);
            switch (dongTianName)
            {
                case "Miaoxianglin":
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "In Miaoxianglin, adjust the position");
                    InputHub.Background.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                    await _runtime.Delay(200, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    break;
                case "qingqiongdao":
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "On Qingqiong Island, adjust the position");
                    InputHub.Background.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
                    await _runtime.Delay(100, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
                    await _runtime.Delay(300, ct);
                    InputHub.Foreground.Mouse.MiddleButtonClick();
                    await _runtime.Delay(500, ct);
                    break;
                case "Hui Qiting":
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "In Hui Qiting, adjust the position");
                    InputHub.Background.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
                    await _runtime.Delay(1300, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
                    await _runtime.Delay(500, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                    await _runtime.Delay(600, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                    await _runtime.Delay(300, ct);
                    InputHub.Foreground.Mouse.MiddleButtonClick();
                    await _runtime.Delay(800, ct);
                    break;
                case "Xuanliu Island":
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "On Whirlpool Island, adjust the position");
                    InputHub.Background.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                    await _runtime.Delay(900, ct);
                    InputHub.Background.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                    await _runtime.Delay(300, ct);
                    InputHub.Foreground.Mouse.MiddleButtonClick();
                    await _runtime.Delay(800, ct);
                    break;
            }
        }
        Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Looking for A Yuan");
        // Middle click to return to normal view
        InputHub.Foreground.Mouse.MiddleButtonClick();
        await _runtime.Delay(900, ct);
        int continuousCount = 0;
        while (!ct.IsCancellationRequested)
        {
            using var ra = _runtime.CaptureToRectArea();
            var list = ra.FindMulti(new RecognitionObject
            {
                RecognitionType = RecognitionTypes.Ocr,
                RegionOfInterest = new Rect(ra.Width / 5, ra.Height / 15, (int)(ra.Width * 0.65), ra.Height / 2)
            });
            Region? ayuanIcon = list.FirstOrDefault(r =>
                r.Text.Contains(ayuanHeyString) || r.Text.Contains(ayuanHuolingString)||
                 r.Text.Contains(ayuanHuoling2String)); 
            if (ayuanIcon == null)
            {
                InputHub.Foreground.Mouse.MoveMouseBy(ra.Width / 10, 0);
                continuousCount++;
            }
            else
            {
                // Determine whether A Yuan's icon is one quarter of the screen to avoid character occlusion
                if ((ayuanIcon.Height / 2 + ayuanIcon.Y) > (ra.Height / 4))
                {
                    var moveY = (ayuanIcon.Height / 2 + ayuanIcon.Y) - (ra.Height / 4) + 100; // Add an offset to quickly converge
                    InputHub.Foreground.Mouse.MoveMouseBy(0, (int)(moveY * _runtime.SystemInfo.DpiScale));
                    await _runtime.Delay(300, ct);
                    continue;
                }
                var middle = ra.Width / 2;
                var ayuanMiddle = ayuanIcon.X + ayuanIcon.Width / 2;
                if (Math.Abs(middle - ayuanMiddle) > ayuanIcon.Width*1.4) //Broaden the scope and find Yuan as soon as possible
                {
                    if(ayuanMiddle - middle > 0)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy((ayuanMiddle - middle)/2, 0);//Small turn before alignment
                        await _runtime.Delay(300, ct);
                    }
                    else if(ayuanMiddle - middle < 0)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy((ayuanMiddle - middle)*3/2, 0);//Turn your head and turn to increase the distance
                        await _runtime.Delay(300, ct);
                    }
                }
                else
                {
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Looking for A Yuan Success");
                    break;
                }
                await _runtime.Delay(300, ct);
            }
            await _runtime.Delay(500, ct); // Motion blur is enabled by default. If the pause time is too short, the screenshot may be blurred, resulting in recognition failure.
            if (continuousCount > 180)
            {
                fail = true;
                Logger.LogWarning("Reward for receiving the Dust Song Pot: {text}", "Failed to find A Yuan");
                return;
            }
        }

        ct.ThrowIfCancellationRequested();
        try
        {
            InputHub.Background.SimulateAction(GIActions.MoveForward, KeyType.KeyDown); // go forward
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Close to Madoka");
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                using var capture = _runtime.CaptureToRectArea();
                if (Bv.FindF(capture, text: this.ayuanHeyString))
                {
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Close to A Yuan's success");
                    break;
                }
                InputHub.Background.SimulateAction(GIActions.Drop);//Prevent wall climbing
                await _runtime.Delay(50, ct);
            }
        }
        finally
        {
            // Release the forward key when ending normally, canceling, or abnormally.
            InputHub.Background.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        }
    }

    private async Task BuyMaxNumber(CancellationToken ct)
    {
        using var ra = _runtime.CaptureToRectArea();
        var list = ra.FindMulti(new RecognitionObject
        {
            RecognitionType = RecognitionTypes.Ocr,
            RegionOfInterest = new Rect((int)(ra.Width * 0.7), (int)(ra.Height * 0.35), (int)(ra.Width * 0.2), (int)(ra.Height * 0.15))
        });
        string shopOff = "sold";
        var shopOffRo = list.FirstOrDefault(r => r.Text.Contains(shopOff));
        if (shopOffRo != null)
        {
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Store items sold out");
            return;
        }

        Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Maximum quantity of store items purchased");
        // var numberBtn = ra.Find(ElementAssets.Instance.SereniteapotShopNumberBtn);
        // if (numberBtn.IsExist())
        // {
        //     numberBtn.Move();
        //     await Delay(600, ct);//Slow down the speed, delay caused by device differences
        //     InputHub.Foreground.Mouse.LeftButtonDown();
        //     await Delay(600, ct);
        //     numberBtn.MoveTo(ra.Width/7,0);//moveby will exceed the boundary, use MoveTo instead
        //     await Delay(600, ct);
        //     InputHub.Foreground.Mouse.LeftButtonUp();
        // }

        // await Delay(600, ct);
        ra.Find(ElementRecognition.Get("BtnWhiteConfirm", ra)).Click();
        await _runtime.Delay(600, ct);
        InputHub.Background.SimulateAction(GIActions.OpenPaimonMenu); // ESC 
    }

    private async Task GetReward(CancellationToken ct)
    {
        // Guaranteed to talk to A Yuan
        await NewRetry.WaitForAction(_runtime, () =>
        {
            using var capture = _runtime.CaptureToRectArea();
            return Bv.FindFAndPress(capture, text: this.ayuanHeyString);
        }, ct);
        //var ra = CaptureToRectArea();
        //Bv.FindFAndPress(ra,text:this.ayuanHeyString); // Start conversation
        await _runtime.Delay(500, ct);
        // Claim Rewards
        var rewardOption = await _chooseTalkOptionTask.SingleSelectText(this.ayuanBelieveString, ct);
        if (rewardOption == TalkOptionRes.FoundAndClick)
        {
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Receive favor and treasure money");
            await _runtime.Delay(1000, ct);

            using var getAare = _runtime.CaptureToRectArea();
            using var countArea = getAare.DeriveCrop(getAare.Width* 1801 / 1920,
                getAare.Height* 609 / 1080,getAare.Width * 75 / 1920,getAare.Width * 46 / 1920);
            var count = OcrFactory.Paddle.OcrWithoutDetector(countArea.SrcMat);
            
            var match = System.Text.RegularExpressions.Regex.Match(count, @"(\d+)\s*[/17]\s*(8)");
            var shouldClick = true;
            if (match.Success)
            {
                var numericPart = StringUtils.TryParseInt(match.Groups[1].Value);
                if (numericPart == 0)
                {
                    Logger.LogWarning("Reward for receiving the Dust Song Pot: {text}", "There is no character to receive favor from"); //Have a good impression
                    shouldClick = false;
                }
            }
            
            if (shouldClick)
            {
                getAare.Find(ElementRecognition.Get("SereniteaPotLove", getAare), a => a.Click());
            }
            
            await _runtime.Delay(500, ct);
            using var ra = _runtime.CaptureToRectArea();
            var list = ra.FindMulti(new RecognitionObject
            {
                RecognitionType = RecognitionTypes.Ocr,
                RegionOfInterest = new Rect((int)(ra.Width * 0.35), (int)(ra.Height * 0.45), (int)(ra.Width * 0.3), (int)(ra.Height * 0.05))
            });
            var tem = list.FirstOrDefault(a => a.Text.Contains("Unable to receive favorability experience"));
            if (tem != null)
            {
                tem.Click();
                await _runtime.Delay(200, ct);
            }

            using var ra1 = _runtime.CaptureToRectArea();
            if (ra1.Find(ElementRecognition.Get("SereniteapotPageClose", ra1), a => a.Click()).IsExist())
            {
                await _runtime.Delay(500, ct);
            }

            using var ra2 = _runtime.CaptureToRectArea();
            ra2.Find(ElementRecognition.Get("SereniteaPotMoney", ra2), a => a.Click());
            await _runtime.Delay(500, ct);
            using var ra3 = _runtime.CaptureToRectArea();
            ra3.Find(ElementRecognition.Get("SereniteapotPageClose", ra3), a => a.Click());
            await _runtime.Delay(500, ct);
            using var ra4 = _runtime.CaptureToRectArea();
            ra4.Find(ElementRecognition.Get("PageCloseWhite", ra4)).Click();
        }
        
        await _runtime.Delay(900, ct);
        // Store purchase: The first item is the purchase date, followed by the product name
        var secretTreasureObjects = _param.SecretTreasureObjects ?? [];
        if (secretTreasureObjects.Count == 0) 
        {
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Not configured to buy store items");
            return; 
        }
        DateTimeOffset serverTime = ServerTimeHelper.GetServerTimeNow();
        DayOfWeek currentDayOfWeek = serverTime.Hour >= 4 ? serverTime.DayOfWeek : serverTime.AddDays(-1).DayOfWeek;
        DayOfWeek? configDayOfWeek = GetDayOfWeekFromConfig(secretTreasureObjects.First());
        if (configDayOfWeek.HasValue || secretTreasureObjects.First() == "Repeat every day" && secretTreasureObjects.Count > 1)
        {
            // Compares the day of the week of the current date to the configured day of the week
            if (configDayOfWeek.HasValue && currentDayOfWeek == configDayOfWeek.Value || secretTreasureObjects.First() == "Repeat every day")
            {
                var shopOption = await _chooseTalkOptionTask.SingleSelectText(this.ayuanShopString, ct);
                if (shopOption == TalkOptionRes.FoundAndClick)
                {
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Buy store items");
                    await _runtime.Delay(500, ct);
                    // List of items purchased
                    var buy = new List<RecognitionObject>();
                    // Skip the first item (purchase date) and do not modify the list in the parameter to avoid losing the date when the parameter is reused.
                    var buyItemNames = secretTreasureObjects.Skip(1).ToList();
                    Logger.LogInformation("Purchase cave treasure items: {text}",string.Join(" / ", buyItemNames)); // Output all items that need to be purchased
                    foreach (var potBuyItem in buyItemNames)
                    {
                        switch (potBuyItem)
                        {
                            case "Fabric":
                                buy.Add(ElementRecognition.Get("AYuanCloth", _runtime.SystemInfo));
                                break;
                            case "Transient Resin":
                                buy.Add(ElementRecognition.Get("AYuanresin", _runtime.SystemInfo));
                                break;
                            case "Hero's Wit":
                                buy.Add(ElementRecognition.Get("SereniteapotExpBook", _runtime.SystemInfo));
                                break;
                            case "Wanderer's Advice":
                                buy.Add(ElementRecognition.Get("SereniteapotExpBookSmall", _runtime.SystemInfo));
                                break;
                            case "Mystic Enhancement Ore":
                                buy.Add(ElementRecognition.Get("AYuanMagicmineralprecision", _runtime.SystemInfo));
                                break;
                            case "Mora":
                                buy.Add(ElementRecognition.Get("AYuanMOla", _runtime.SystemInfo));
                                break;
                            case "Sanctifying Essence":
                                buy.Add(ElementRecognition.Get("AYuanExpBottleBig", _runtime.SystemInfo));
                                break;
                            case "Sanctifying Unction":
                                buy.Add(ElementRecognition.Get("AYuanExpBottleSmall", _runtime.SystemInfo));
                                break;
                            default:
                                Logger.LogInformation("Unknown product");
                                break;
                        }
                    }
                    
                    //Compare the successful purchase and the quantity bought. If not, try again.
                    var buyCount = 0;
                    var retryBuy= 0;
                    // Direct purchase maximum quantity
                    while (retryBuy < 2)
                    {
                        foreach (var item in buy)
                        {
                            using var itemCapture = _runtime.CaptureToRectArea();
                            var itemRo = itemCapture.Find(item);
                            if (itemRo.IsExist())
                            {
                                buyCount++;
                                Logger.LogInformation("Receive dust song pot reward: Purchase {text}", item.Name);
                                itemRo.Click();
                                await _runtime.Delay(600, ct);
                                await BuyMaxNumber(ct);
                                await _runtime.Delay(1000, ct);//Wait for the purchase animation to end
                            }
                            else
                            {
                                await _runtime.Delay(700, ct);
                                Logger.LogInformation("Reward for receiving the Dust Song Pot: {text} Not found", item.Name);
                            }
                            await _runtime.Delay(700, ct);
                        }
                        if (buyCount < buy.Count)
                        {
                            retryBuy++;
                            await _runtime.Delay(500, ct);
                        }else
                        {
                            break;
                        }
                    }
                    await _runtime.Delay(900, ct);
                    Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Purchase of store items completed");
                    // Purchase completed close page
                    using var ra5 = _runtime.CaptureToRectArea();
                    ra5.Find(ElementRecognition.Get("PageCloseWhite", ra5), a => a.Click());
                }
            }
            else
            {
                Logger.LogInformation("Receive the Dust Song Pot reward: Today is not the day to buy store items {text}", secretTreasureObjects.First());     
            }
        }
        else
        {
            Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Not configured to buy store items");
        }

        await _runtime.Delay(900, ct);
    }

    // Handle final finishing operations
    private async Task Finished(CancellationToken ct)
    {
        Logger.LogInformation("Reward for receiving the Dust Song Pot: {text}", "Exit to homepage");
        // Identify the page close button.
        using var ra6 = _runtime.CaptureToRectArea();
        if (ra6.Find(ElementRecognition.Get("PageCloseWhite", ra6), a => a.Click()).IsExist())
        {
            await _runtime.Delay(1000, ct);
        }

        var isMainUi = await _chooseTalkOptionTask.ClickChatExitUntilMainUi(ct);
        if (!isMainUi)
        {
            Logger.LogError("Reward for receiving the Dust Song Pot: {text}", "A round dialog box exited with an error.");
            return;
        }

        await _runtime.Delay(500, ct);

        // TP back to the main world
        var tp = Pluggable.Get<ITpTaskFactory>().Create(_runtime, _config, ct);
        await tp.Tp(4508.97509765625, 3630.557373046875); // TP to Fontaine
    }

    /// <summary>
    /// Execute the Chensong Pot reward process once. Recognition or operation exceptions are thrown out directly, and the caller decides whether to swallow them; no matter what the result is, all keys are released at the end.
    /// </summary>
    /// <param name="param">Receive the dust song pot reward parameter </param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Failed to enter the pot or did not find Ah Yuan and returned to Failed (page_not_reached); reached the collection and closing stage and returned to Unverified (unable to confirm whether the reward has actually been received) </returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(SereniteaPotParam param, CancellationToken ct)
    {
        _param = param;
        fail = false;
        try
        {
            // /**
            //  * 1. First exit to the main page
            //  * 2. Enter the Dust Song Pot
            //  * 3. Rotate the perspective to find A Yuan
            //  * 4. Get close to Madoka to a place where you can talk, and talk to him
            //  * 5. Receive rewards
            //  */
            // Enter the Dust Song Pot: "Map Teleport" to move around the big map, and other methods to use the Dust Song Pot props in the backpack
            var success = false;
            if (_param.TeleportType == "map transfer")
            {
                success = await IntoSereniteaPot(ct);
            }
            else
            {
                success = await IntoSereniteaPotByBag(ct);
            }
            if (!success)
            {
                await Finished(ct);
                return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "The Chensong Pot reward process has not yet reached the receiving and finalizing stage.");
            }
            
            // Find Madoka and get closer
            await FindAYuan(ct);
            // Claim Rewards
            if (fail)
            {
                await Finished(ct);
                return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached, "The Chensong Pot reward process has not yet reached the receiving and finalizing stage.");
            }

            await _runtime.Delay(500, ct);
            await GetReward(ct);

            // Final operation - exit to the main page - teleport to Teyvat continent
            await Finished(ct);
            return SoloTaskResult.Unverified("The dust song pot reward collection process has ended.");
        }
        finally
        {
            // Consistent with the original Start: release all keys at the end to avoid residual presses on the mobile keys
            InputHub.ReleaseAll();
        }
    }
    
    private DayOfWeek? GetDayOfWeekFromConfig(string configDay)
    {
        switch (configDay)
        {
            case "Monday":
                return DayOfWeek.Monday;
            case "Tuesday":
                return DayOfWeek.Tuesday;
            case "Wednesday":
                return DayOfWeek.Wednesday;
            case "Thursday":
                return DayOfWeek.Thursday;
            case "Friday":
                return DayOfWeek.Friday;
            case "Saturday":
                return DayOfWeek.Saturday;
            case "Sunday":
                return DayOfWeek.Sunday;
            case "Repeat every day":
                return null; // Return null to indicate repeated purchases every day
            default:
                return null; // Returns null to indicate that the value in the configuration is not a valid day of the week
        }
    }
    
}
