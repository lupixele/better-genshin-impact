using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service;
using Compunet.YoloSharp;
using Compunet.YoloSharp.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// battle scene
/// </summary>
public class CombatScenes : IDisposable
{
    /// <summary>
    /// Current lineup
    /// </summary>
    private Avatar[] Avatars { set; get; } = [];

    public int AvatarCount => Avatars.Length;

    /// <summary>
    /// The number of the most recently recognized character in combat, starting from 1, -1 means not recognized
    /// </summary>
    public int LastActiveAvatarIndex { get; set; } = -1;

    private int _lastTrySwitchTargetIndex = -1;

    internal bool UpdateTrySwitchTarget(int targetIndex)
    {
        var targetChanged = _lastTrySwitchTargetIndex != targetIndex;
        _lastTrySwitchTargetIndex = targetIndex;
        return targetChanged;
    }

    public MultiGameStatus? CurrentMultiGameStatus { set; get; }

    private readonly BgiYoloPredictor _predictor;
    private readonly bool _ownsPredictor;

    private readonly AutoFightAssets _autoFightAssets;

    private readonly ILogger _logger;

    /// <summary>
    /// Run environment for identifying teams, taking screenshots, and switching characters
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, taken from here when automatic combat configuration is not explicitly passed in
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Screen information of the operating environment (i.e. <see cref="GameRuntime.SystemInfo"/>)
    /// </summary>
    private readonly ISystemInfo _systemInfo;

    /// <summary>
    /// The running environment where this battle scene is located is used for condition evaluation, combat instructions, etc. of the holding scene to access the same running environment.
    /// </summary>
    public GameRuntime Runtime => _runtime;

    /// <summary>
    /// Create a battle scene
    /// </summary>
    /// <param name="runtime">The operating environment used to identify teams, take screenshots, and switch roles</param>
    /// <param name="config">Configure root </param>
    /// <param name="predictor">Character side avatar classifier, created internally and responsible for releasing when not passed </param>
    /// <param name="autoFightAssets">Automatic combat materials, if not uploaded, will be obtained according to the screen size of the running environment</param>
    /// <param name="logger">Log, when not uploading, use the task public log </param>
    public CombatScenes(GameRuntime runtime, AllConfig config, BgiYoloPredictor? predictor = null, AutoFightAssets? autoFightAssets = null, ILogger? logger = null)
    {
        _runtime = runtime;
        _config = config;
        if (predictor == null)
        {
            _predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>().CreateYoloPredictor(BgiOnnxModel.BgiAvatarSide);
            _ownsPredictor = true;
        }
        else
        {
            _predictor = predictor;
            _ownsPredictor = false;
        }
        _systemInfo = runtime.SystemInfo;
        var captureRect = _systemInfo.ScaleMax1080PCaptureRect;
        _autoFightAssets = autoFightAssets ?? AutoFightAssets.Get(captureRect.Width, captureRect.Height);    // todo BaseAssets is built directly from systemInfo after reconstruction, eliminating the need to pass it in?
        if (logger == null)
        {
            _logger = TaskControl.Logger;
        }
        else
        {
            _logger = logger;
        }
    }

    public int ExpectedTeamAvatarNum { get; private set; } = 4;

    /// <summary>
    /// Get a read-only Avatars
    /// </summary>
    /// <returns>Avatars</returns>
    public ReadOnlyCollection<Avatar> GetAvatars()
    {
        return Avatars.AsReadOnly();
    }


    /// <summary>
    /// Identifying roles within the team through YOLO classifier
    /// </summary>
    /// <param name="imageRegion">Captured screenshots of full game screen</param>
    public CombatScenes InitializeTeam(ImageRegion imageRegion, AutoFightConfig? autoFightConfig = null)
    {
        if (autoFightConfig == null)
        {
            autoFightConfig = _config.AutoFightConfig;
        }

        AssertUtils.CheckGameResolution(_runtime);
        // Prioritize configuration
        if (!string.IsNullOrEmpty(autoFightConfig.TeamNames))
        {
            InitializeTeamFromConfig(autoFightConfig.TeamNames, autoFightConfig);
            return this;
        }


        // Determine online status
        CurrentMultiGameStatus = PartyAvatarSideIndexHelper.DetectedMultiGameStatus(imageRegion, _autoFightAssets, _logger);
        // Team character number and profile avatar position
        var (avatarIndexRectList, avatarSideIconRectList) = PartyAvatarSideIndexHelper.GetAllIndexRects(imageRegion, CurrentMultiGameStatus, _logger, _systemInfo);
        ExpectedTeamAvatarNum = avatarIndexRectList.Count;

        // Identify the team
        var names = new string[avatarSideIconRectList.Count];
        var displayNames = new string[avatarSideIconRectList.Count];
        try
        {
            for (var i = 0; i < avatarSideIconRectList.Count; i++)
            {
                using var ra = imageRegion.DeriveCrop(avatarSideIconRectList[i]);
                try
                {
                    var pair = ClassifyAvatarCnName(ra.CacheImage, i + 1);
                    names[i] = pair.Item1;
                    if (!string.IsNullOrEmpty(pair.Item2))
                    {
                        var costumeName = pair.Item2;
                        if (_autoFightAssets.AvatarCostumeMap.TryGetValue(costumeName, out string? name))
                        {
                            costumeName = name;
                        }

                        displayNames[i] = $"{pair.Item1}({costumeName})";
                    }
                    else
                    {
                        displayNames[i] = pair.Item1;
                    }
                }
                catch (Exception e)
                {
                    _logger.LogWarning(e.Message);
                    // If it fails, use OCR to find out.
                    var s = _systemInfo.AssetScale;
                    var indexRect = avatarIndexRectList[i];
                    using var ra2 = imageRegion.DeriveCrop(new Rect(indexRect.X - (int)(240 * s), indexRect.Y - indexRect.Height, (int)(240 * s), indexRect.Height * 3));
                    var rName = ra2.Find(RecognitionObject.OcrThis);
                    var name = StringUtils.ExtractChinese(rName.Text);
                    if (IsGenshinAvatarName(name))
                    {
                        names[i] = name;
                        displayNames[i] = name;
                    }
                    else
                    {
                        _logger.LogWarning("OCR identifies the {Index} character, and the result is {Text}, which is regarded as an unknown character.", i + 1, rName.Text);
                        names[i] = "unknown role";
                        displayNames[i] = "unknown role";
                    }
                }

            }

            _logger.LogInformation("Recognized team role:{Text}", string.Join(",", displayNames));
            Avatars = BuildAvatars([.. names], null, avatarIndexRectList, autoFightConfig);
        }
        catch (Exception e) // todo catch here swallows the error and makes troubleshooting inconvenient
        {
            _logger.LogWarning(e.Message);
        }

        return this;
    }

    /// <summary>
    /// Team recognition in silent mode (for background widgets)
    /// </summary>
    public CombatScenes InitializeTeamSilent(ImageRegion imageRegion, AutoFightConfig? autoFightConfig = null)
    {
        try
        {
            if (autoFightConfig == null)
            {
                autoFightConfig = _config.AutoFightConfig;
            }

            // Prioritize configuration
            if (!string.IsNullOrEmpty(autoFightConfig.TeamNames))
            {
                InitializeTeamFromConfig(autoFightConfig.TeamNames, autoFightConfig);
                return this;
            }

            // Use NullLogger to completely block the log output of underlying tool classes
            var nullLogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

            CurrentMultiGameStatus = PartyAvatarSideIndexHelper.DetectedMultiGameStatus(imageRegion, _autoFightAssets, nullLogger);
            var (avatarIndexRectList, avatarSideIconRectList) = PartyAvatarSideIndexHelper.GetAllIndexRects(imageRegion, CurrentMultiGameStatus, nullLogger, _systemInfo);
            ExpectedTeamAvatarNum = avatarIndexRectList.Count;
            
            var names = new string[avatarSideIconRectList.Count];
            for (var i = 0; i < avatarSideIconRectList.Count; i++)
            {
                using var ra = imageRegion.DeriveCrop(avatarSideIconRectList[i]);
                var pair = ClassifyAvatarCnName(ra.CacheImage, i + 1);
                names[i] = pair.Item1;
            }
            Avatars = BuildAvatars([.. names], null, avatarIndexRectList, autoFightConfig);
        }
        catch
        {
            // No exceptions are thrown or logged in silent mode.
        }
        return this;
    }


    /// <summary>
    /// This method is mainly used to find the expected number of character number boxes when the judgment of the cut is wrong. There are only two situations at this time
    /// 1. A's progress bar caused the character number box to shift. B's shift remained unchanged after leaving the team. C's shift was restored after the independent map was transferred.
    /// 2. The edge environment of the map causes the character number box to be ineffective in judging people.
    /// This method can only be used if it is determined that there must be an ExpectedTeamAvatarNum number of IndexRectLists.
    /// </summary>
    /// <param name="imageRegion"></param>
    /// <returns>false: Use this method when IndexRectList exists. When false is returned, it is likely to be in the edge environment of the map </returns>
    public bool RefreshTeamAvatarIndexRectList(ImageRegion imageRegion)
    {
        // Only use new methods to judge
        try
        {
            var (avatarIndexRectList, _) = PartyAvatarSideIndexHelper.GetAllIndexRectsNew(imageRegion, CurrentMultiGameStatus!, _logger, _systemInfo);
            if (avatarIndexRectList.Count != ExpectedTeamAvatarNum)
            {
                _logger.LogWarning("The number of team characters re-identified is inconsistent with the previous one. Previously, there were {Old} and now there are {New}.", ExpectedTeamAvatarNum, avatarIndexRectList.Count);
                return false;
            }

            for (var i = 0; i < ExpectedTeamAvatarNum; i++)
            {
                Avatars[i].IndexRect = avatarIndexRectList[i];
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to use new method to obtain role number position");
            _logger.LogWarning("[重新识别角色编号位置]使用新方法获取角色编号位置失败，原因：" + ex.Message);
            return false;
        }
    }

    // public static List<Rect> FindAvatarIndexRectList(ImageRegion imageRegion)
    // {
    //     var i1 = imageRegion.Find(ElementAssets.Instance.Index1);
    //     var i2 = imageRegion.Find(ElementAssets.Instance.Index2);
    //     var i3 = imageRegion.Find(ElementAssets.Instance.Index3);
    //     var i4 = imageRegion.Find(ElementAssets.Instance.Index4);
    //     var curr = imageRegion.Find(ElementAssets.Instance.CurrentAvatarThreshold);
    //     // Debug.WriteLine($"i1:{i1.X},{i1.Y},{i1.Width},{i1.Height}; i2:{i2.X},{i2.Y},{i2.Width},{i2.Height}; i3:{i3.X},{i3.Y},{i3.Width},{i3.Height}; i4:{i4.X},{i4.Y},{i4.Width},{i4.Height}; curr:{curr.X},{curr.Y},{curr.Width},{curr.Height}");
    //     return null;
    // }


    public (string, string) ClassifyAvatarCnName(Image<Rgb24> img, int index)
    {
        var className = ClassifyAvatarName(img, index);

        var nameEn = className;
        var costumeName = "";
        var i = className.IndexOf("Costume", StringComparison.Ordinal);
        if (i > 0)
        {
            nameEn = className[..i];
            costumeName = className[(i + 7)..];
        }

        var avatar = DefaultAutoFightConfig.CombatAvatarNameEnMap[nameEn];
        return (avatar.Name, costumeName);
    }

    public string ClassifyAvatarName(Image<Rgb24> img, int index)
    {
        SpeedTimer speedTimer = new();
        speedTimer.Record("Character side avatar image conversion");
        var result = _predictor.Predictor.Classify(img);
        speedTimer.Record("Character side avatar classification and recognition");
        Debug.WriteLine($"Character side profile recognition result: {result}");
        speedTimer.DebugPrint();
        var topClass = result.GetTopClass();
        if (topClass.Name.Name.StartsWith("Qin") || topClass.Name.Name.Contains("Costume"))
        {
            // Reduce the recognition rate requirements for Qin and Clothing characters
            if (topClass.Confidence < 0.51)
            {
                img.SaveAsPng(Global.Absolute($@"log\avatar_side_classify_error.png"));
                throw new Exception(
                    $"Unable to identify the {index} character, confidence level {topClass.Confidence:F1}, result: {topClass.Name.Name}. Please re-read the Getting Started Quickly in the BetterGI documentation!");
            }
        }
        else
        {
            if (topClass.Confidence < 0.7)
            {
                img.SaveAsPng(Global.Absolute($@"log\avatar_side_classify_error.png"));
                throw new Exception(
                    $"Unable to identify the {index} character, confidence level {topClass.Confidence:F1}, result: {topClass.Name.Name}. Please re-read the Getting Started Quickly in the BetterGI documentation!");
            }
        }

        return topClass.Name.Name;
    }

    private void InitializeTeamFromConfig(string teamNames, AutoFightConfig autoFightConfig)
    {
        var names = teamNames.Split(["，", ","], StringSplitOptions.TrimEntries);
        if (names.Length != 4)
        {
            throw new Exception($"The number of mandatory team characters is incorrect. It must be 4. Currently, there are {names.Length}.");
        }

        // Aliases converted to fully qualified names
        for (var i = 0; i < names.Length; i++)
        {
            names[i] = DefaultAutoFightConfig.AvatarAliasToStandardName(names[i]);
        }

        _logger.LogInformation("Forced team role assignment:{Text}", string.Join(",", names));
        autoFightConfig.TeamNames = string.Join(",", names);
        Avatars = BuildAvatars([.. names], autoFightConfig: autoFightConfig);
    }

    public bool CheckTeamInitialized()
    {
        if (Avatars.Length != ExpectedTeamAvatarNum)
        {
            return false;
        }

        return true;
    }


    private Avatar[] BuildAvatars(List<string> names, List<Rect>? nameRects = null, List<Rect>? avatarIndexRectList = null, AutoFightConfig? autoFightConfig = null)
    {
        if (autoFightConfig == null)
        {
            autoFightConfig = _config.AutoFightConfig;
        }
        var cdConfig = autoFightConfig.ActionSchedulerByCd;
        if (avatarIndexRectList == null && ExpectedTeamAvatarNum == 4)
        {
            avatarIndexRectList = [.. _autoFightAssets.AvatarIndexRectList];
        }

        if (avatarIndexRectList == null)
        {
            throw new Exception("In the online state, this method must pass in the team character number and position information.");
        }

        var namesCount = names.Count;
        var avatars = new Avatar[namesCount];
        for (var i = 0; i < namesCount; i++)
        {
            var nameRect = nameRects?[i] ?? default;
            // Optimize CD based on manually written move list
            var cd = Avatar.ParseActionSchedulerByCd(names[i], cdConfig);
            avatars[i] = new Avatar(_runtime, _config, this, names[i], i + 1, nameRect, cd ?? -1)
            {
                IndexRect = avatarIndexRectList[i]
            };
        }

        return avatars;
    }

    /// <summary>
    /// Update CD for role manual settings
    /// </summary>
    /// <param name="cdConfig">Configuration string</param>
    /// <returns> Returns the valid role name in the configuration </returns>
    public List<string> UpdateActionSchedulerByCd(string cdConfig)
    {
        List<string> names = [];
        foreach (var t in Avatars)
        {
            var mCd = Avatar.ParseActionSchedulerByCd(t.Name, cdConfig);
            t.ManualSkillCd = mCd ?? -1;
            if (mCd is null) continue;
            names.Add(t.Name);
        }

        return names;
    }

    /// <summary>
    /// Instantiate combat scenes with given team members for reuse when carrying Avatar instances across tasks (such as automatic combo building sessions)
    /// It will first re-identify the current team in the game and verify that it is consistent with the given members (regardless of the order). If it is inconsistent or the identification fails, an exception will be thrown;
    /// After passing the verification, replace the team in the recognition result with the given member (correct its CombatScenes back reference and running environment), and synchronize the position of the numbering box
    /// </summary>
    /// <param name="runtime">The running environment used for this run, the taken-over member is bound to it instead </param>
    /// <param name="config">Configure root </param>
    /// <param name="avatars">Team member to take over</param>
    public static CombatScenes FromAvatars(GameRuntime runtime, AllConfig config, Avatar[] avatars)
    {
        // Reuse the recognition and retry logic to obtain the current team scene. The identified members are replaced and discarded, and the scene itself is used as the takeover carrier.
        var scenes = GetCombatScenesWithRetry(runtime, config);
        var currentNames = scenes.GetAvatars().Select(a => a.Name).ToList();
        var takenNames = avatars.Select(a => a.Name).ToList();
        var missing = takenNames.Except(currentNames).ToList();
        var extra = currentNames.Except(takenNames).ToList();
        if (missing.Count > 0 || extra.Count > 0)
        {
            scenes.Dispose();
            throw new Exception(
                $"The given team members are inconsistent with the current in-game team (given: {string.Join('、', takenNames)}; current: {string.Join('、', currentNames)})");
        }

        // The position of the number box is taken from this identification, and the created instance taken over may have expired.
        var indexRects = scenes.GetAvatars().ToDictionary(a => a.Name, a => a.IndexRect);
        scenes.Avatars = avatars;
        foreach (var avatar in avatars)
        {
            // Corrected the scene back reference held by Avatar to avoid accessing the discarded creation scene during runtime;
            // The running environment is also changed to this run, and the members of the established session may be identified in another running environment.
            avatar.AttachTo(scenes, runtime);
            avatar.IndexRect = indexRects[avatar.Name];
            // Reset the readiness cache remaining across runs (Avatar instances are carried with the session, and the old cache is no longer trusted for new battles)
            avatar.IsBurstReady = false;
        }

        return scenes;
    }

    /// <summary>
    /// Take screenshots to identify team characters and initialize the battle scene. If failed, retry (up to 5 times, with an interval of 1 second). If all failures fail, an exception will be thrown.
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots and identification</param>
    /// <param name="config">Configure root </param>
    public static CombatScenes GetCombatScenesWithRetry(GameRuntime runtime, AllConfig config)
    {
        const int maxRetries = 5;
        const int retryDelayMs = 1000;
        var allConfig = config;

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            using var imageRegion = runtime.CaptureToRectArea();
            var combatScenes = new CombatScenes(runtime, allConfig).InitializeTeam(imageRegion);
            if (combatScenes.CheckTeamInitialized())
            {
                return combatScenes;
            }

            if (attempt < maxRetries)
            {
                Thread.Sleep(retryDelayMs);
            }
        }

        throw new Exception("Failed to identify team role (retried 5 times)");
    }

    public void BeforeTask(CancellationToken ct)
    {
        for (var i = 0; i < AvatarCount; i++)
        {
            Avatars[i].Ct = ct;
        }
    }

    public void AfterTask()
    {
        // Release all keys
        InputHub.ReleaseAll();

        var mwk = SelectAvatar("Mavica");
        if (mwk != null)
        {
            foreach (var avatar in Avatars)
            {
                if (avatar.Name != "Mavica")
                {
                    avatar.Switch();
                }
            }
        }
    }

    public Avatar? SelectAvatar(string name)
    {
        return Avatars.FirstOrDefault(avatar => avatar.Name.Equals(name));
    }

    /// <summary>
    /// Switch roles using numbers
    /// </summary>
    /// <param name="avatarIndex">Start from 1</param>
    /// <returns></returns>
    public Avatar SelectAvatar(int avatarIndex)
    {
        if (avatarIndex < 1 || avatarIndex > AvatarCount)
        {
            _logger.LogError("Wrong character number switching, current character number {Count}, number {Index}", AvatarCount, avatarIndex);
            throw new Exception("Non-existent role number");
        }

        return Avatars[avatarIndex - 1];
    }

    /// <summary>
    /// Get the name of the currently playing character
    /// Refreshing the number box position is not considered
    /// Not recommended
    /// </summary>
    /// <param name="force"></param>
    /// <param name="region"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    public string? CurrentAvatar(bool force = false, ImageRegion? region = null,
        CancellationToken ct = default)
    {
        if (!force && LastActiveAvatarIndex > 0)
        {
            return Avatars[LastActiveAvatarIndex - 1].Name;
        }

        using var imageRegion = region ?? _runtime.CaptureToRectArea();

        var rectArray = Avatars.Select(t => t.IndexRect).ToArray();
        int index = PartyAvatarSideIndexHelper.GetAvatarIndexIsActiveWithContext(imageRegion, rectArray, new AvatarActiveCheckContext());

        if (index > 0)
        {
            LastActiveAvatarIndex = index;
            return Avatars[LastActiveAvatarIndex - 1].Name;
        }

        return null;
    }

    /// <summary>
    /// Recommended
    /// Automatically refresh the number box position after failure
    /// </summary>
    /// <param name="imageRegion"></param>l
    /// <param name="context"></param>
    /// <returns></returns>
    public int GetActiveAvatarIndex(ImageRegion imageRegion, AvatarActiveCheckContext context)
    {
        var rectArray = Avatars.Select(t => t.IndexRect).ToArray();
        int index = PartyAvatarSideIndexHelper.GetAvatarIndexIsActiveWithContext(imageRegion, rectArray, context);

        if (index > 0)
        {
            LastActiveAvatarIndex = index;
            return index;
        }
        else
        {
            // If the recognition fails multiple times, try to refresh the role number position.
            // Dealing with Grass Dew Problems
            if (context.TotalCheckFailedCount % 3 == 0 && context.TotalCheckFailedCount > 0 && context.TotalCheckFailedCount < 10)
            {
                // Failed multiple times to identify whether there is a numbered box that meets the expectations
                if (PartyAvatarSideIndexHelper.CountIndexRect(imageRegion) == Avatars.Length)
                {
                    bool res = RefreshTeamAvatarIndexRectList(imageRegion);
                    _logger.LogWarning("Failed to identify the character in battle multiple times. Try to refresh the character number position. Refresh result: {Result}", res ? "success" : "fail");
                    imageRegion.SrcMat.SaveImage(Global.Absolute("log\\refresh_avatar_index_rect.png"));
                    if (res)
                    {
                        context.TotalCheckFailedCount = 0;
                    }
                }
            }
        }


        return -1;
    }


    #region OCR识别队伍（已弃用）

    /// <summary>
    /// Identify roles within the team through OCR
    /// </summary>
    /// <param name="content">Captured screenshots of full game screen</param>
    [Obsolete]
    public CombatScenes InitializeTeamOldOcr(CaptureContent content)
    {
        // Prioritize configuration
        if (!string.IsNullOrEmpty(_config.AutoFightConfig.TeamNames))
        {
            InitializeTeamFromConfig(_config.AutoFightConfig.TeamNames, _config.AutoFightConfig);
            return this;
        }

        // Cut out the team area
        var teamRa = content.CaptureRectArea.DeriveCrop(_autoFightAssets.TeamRectNoIndex);
        // filter out white
        var hsvFilterMat =
            OpenCvCommonHelper.InRangeHsv(teamRa.SrcMat, new Scalar(0, 0, 210), new Scalar(255, 30, 255));

        // Identify roles within the team
        var result = OcrFactory.Paddle.OcrResult(hsvFilterMat);
        ParseTeamOcrResult(result, teamRa);
        return this;
    }

    [Obsolete]
    private void ParseTeamOcrResult(OcrResult result, ImageRegion rectArea)
    {
        List<string> names = [];
        List<Rect> nameRects = [];
        foreach (var item in result.Regions)
        {
            var name = StringUtils.ExtractChinese(item.Text);
            name = ErrorOcrCorrection(name);
            if (IsGenshinAvatarName(name))
            {
                names.Add(name);
                nameRects.Add(item.Rect.BoundingRect());
            }
        }

        if (names.Count != 4)
        {
            _logger.LogWarning("The number of recognized team characters is incorrect, current recognition result: {Text}", string.Join(",", names));
        }

        if (names.Count == 3)
        {
            // Special treatment for homeless people
            // Teams with more than 4 people do not support wanderer identification.
            var wanderer = rectArea.Find(RecognitionAssets.Get("AutoFight", "WandererIcon", rectArea));
            if (wanderer.IsEmpty())
            {
                wanderer = rectArea.Find(RecognitionAssets.Get("AutoFight", "WandererIconNoActive", rectArea));
            }

            if (wanderer.IsEmpty())
            {
                // Supplementary identification of homeless people
                _logger.LogWarning("The second attempt to identify failed, current identification result: {Text}", string.Join(",", names));
            }
            else
            {
                names.Clear();
                foreach (var item in result.Regions)
                {
                    var name = StringUtils.ExtractChinese(item.Text);
                    name = ErrorOcrCorrection(name);
                    if (IsGenshinAvatarName(name))
                    {
                        names.Add(name);
                        nameRects.Add(item.Rect.BoundingRect());
                    }

                    var rect = item.Rect.BoundingRect();
                    if (rect.Y > wanderer.Y && wanderer.Y + wanderer.Height > rect.Y + rect.Height &&
                        !names.Contains("wanderer"))
                    {
                        names.Add("wanderer");
                        nameRects.Add(item.Rect.BoundingRect());
                    }
                }

                if (names.Count != 4)
                {
                    _logger.LogWarning("The image recognized the homeless man, but failed to identify the position information within the team.");
                }
            }
        }

        _logger.LogInformation("Recognized team role:{Text}", string.Join(",", names));
        Avatars = BuildAvatars(names, nameRects);
    }

    private bool IsGenshinAvatarName(string name)
    {
        if (DefaultAutoFightConfig.CombatAvatarNames.Contains(name))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Correct OCR recognition results
    /// TODO There is still a problem that single-character names (drill, piano) cannot be recognized.
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [Obsolete]
    public string ErrorOcrCorrection(string name)
    {
        if (name.Contains("Naxi"))
        {
            return "Nasida";
        }

        return name;
    }

    #endregion OCR识别队伍（已弃用）

    public void Dispose()
    {
        if (_ownsPredictor)
        {
            _predictor.Dispose();
        }
    }
}
