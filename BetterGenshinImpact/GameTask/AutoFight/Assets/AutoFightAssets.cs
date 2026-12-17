using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model.Assets;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.GameTask.Model.Area;


namespace BetterGenshinImpact.GameTask.AutoFight.Assets;

public sealed class AutoFightAssets
{
    private static readonly CaptureAssetsCache<AutoFightAssets> Cache = new(static size => new AutoFightAssets(size));
    private readonly int _captureWidth;
    private readonly int _captureHeight;
    public Rect TeamRectNoIndex { get; private set; }
    public Rect TeamRect { get; private set; }
    public IReadOnlyList<Rect> AvatarSideIconRectList { get; private set; } // Sidebar character avatar offline
    public IReadOnlyList<Rect> AvatarIndexRectList { get; private set; } // The white block corresponding to the character avatar in the sidebar when offline
    public IReadOnlyList<Rect> AvatarQRectListMap { get; private set; } // Q skill icon corresponding to the character avatar

    public Rect ERect { get; private set; }
    public Rect ECooldownRect { get; private set; }
    public Rect ERectForClassify { get; private set; }
    public Rect QRect { get; private set; }
    public Rect QRectForClassify { get; private set; }
    public Rect ZCooldownRect { get; private set; }
    public Rect EndTipsUpperRect { get; private set; } // Challenge completion tips
    public Rect EndTipsRect { get; private set; }

    public IReadOnlyDictionary<string, string> AvatarCostumeMap { get; private set; }

    public IReadOnlyDictionary<string, List<Rect>> AvatarSideIconRectListMap { get; private set; } // Sidebar character avatar online
    public IReadOnlyDictionary<string, List<Rect>> AvatarIndexRectListMap { get; private set; } // The white block corresponding to the character avatar in the sidebar is online.

    // prop location
    public Rect GadgetRect { get; private set; }

    /// <summary>
    /// Experience value template identification object list, used to detect the experience value digital icon dropped when the monster dies.
    /// </summary>
    public IReadOnlyList<RecognitionObject> ExperienceRecognitionObjects { get; private set; } = Array.Empty<RecognitionObject>();

    private Rect CaptureRect { get; }
    private double AssetScale { get; }

#pragma warning disable CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.
    private AutoFightAssets(CaptureSize captureSize)
    {
        _captureWidth = captureSize.Width;
        _captureHeight = captureSize.Height;
        CaptureRect = captureSize.CaptureRect;
        AssetScale = captureSize.AssetScale;
        Initialization();
    }
#pragma warning restore CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.

    private void Initialization()
    {
        TeamRectNoIndex = new Rect(CaptureRect.Width - (int)(355 * AssetScale), (int)(220 * AssetScale),
            (int)((355 - 85) * AssetScale), (int)(465 * AssetScale));
        TeamRect = new Rect(CaptureRect.Width - (int)(355 * AssetScale), (int)(220 * AssetScale),
            (int)(355 * AssetScale), (int)(465 * AssetScale));
        ERect = new Rect(CaptureRect.Width - (int)(267 * AssetScale), CaptureRect.Height - (int)(132 * AssetScale),
            (int)(77 * AssetScale), (int)(77 * AssetScale));
        ECooldownRect = new Rect(CaptureRect.Width - (int)(241 * AssetScale), CaptureRect.Height - (int)(97 * AssetScale),
            (int)(41 * AssetScale), (int)(18 * AssetScale));
        ERectForClassify = new Rect(CaptureRect.Width - (int)(262 * AssetScale), CaptureRect.Height - (int)(130 * AssetScale),
            (int)(82 * AssetScale), (int)(82 * AssetScale));
        QRect = new Rect(CaptureRect.Width - (int)(157 * AssetScale), CaptureRect.Height - (int)(165 * AssetScale),
            (int)(110 * AssetScale), (int)(110 * AssetScale));
        QRectForClassify = new Rect(CaptureRect.Width - (int)(172 * AssetScale), CaptureRect.Height - (int)(166 * AssetScale),
            (int)(137 * AssetScale), (int)(137 * AssetScale));
        ZCooldownRect = new Rect(CaptureRect.Width - (int)(130 * AssetScale), (int)(814 * AssetScale),
            (int)(60 * AssetScale), (int)(24 * AssetScale));
        // Prop location 1920-133,800,60,50
        GadgetRect = new Rect(CaptureRect.Width - (int)(133 * AssetScale), (int)(800 * AssetScale),
            (int)(60 * AssetScale), (int)(50 * AssetScale));
        // The end prompt starts from the middle to find the relative position.
        EndTipsUpperRect = new Rect(CaptureRect.Width / 2 - (int)(100 * AssetScale), (int)(243 * AssetScale),
            (int)(200 * AssetScale), (int)(50 * AssetScale));
        EndTipsRect = new Rect(CaptureRect.Width / 2 - (int)(200 * AssetScale), CaptureRect.Height - (int)(160 * AssetScale),
            (int)(400 * AssetScale), (int)(80 * AssetScale));

        AvatarIndexRectList =
        [
            new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(256 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(352 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(448 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(544 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
        ];

        AvatarQRectListMap =
        [
            new Rect(CaptureRect.Width - (int)(336 * AssetScale), (int)(216 * AssetScale), (int)(64 * AssetScale), (int)(84 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(336 * AssetScale), (int)(316 * AssetScale), (int)(64 * AssetScale), (int)(84 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(336 * AssetScale), (int)(416 * AssetScale), (int)(64 * AssetScale), (int)(84 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(336 * AssetScale), (int)(516 * AssetScale), (int)(64 * AssetScale), (int)(84 * AssetScale)),
        ];

        AvatarSideIconRectList =
        [
            new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(225 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(315 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(410 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
            new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(500 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
        ];

        AvatarCostumeMap = new Dictionary<string, string>
        {
            { "Flamme", "Yin Hong all night" },
            { "Bamboo", "Rain turns into bamboo body" },
            { "Dai", "Cold Flower Dew" },
            { "Yu", "Xuanyu Yaofang" },
            { "Dancer", "Sail Shadow Traveling in the Wind" },
            { "Witch", "Qihua Xingzhu" },
            { "Wic", "harmonious" },
            { "Studentin", "Ye Yinfangming" },
            { "Fruhling", "Letters from time to time" },
            { "Highness", "Extreme night dream" },
            { "Feather", "neon dress dancing" },
            { "Floral", "Orchid in the yarn" },
            { "Summertime", "Shining Concerto" },
            { "Sea", "Sea Breeze Dream" },
        };

        // online
        // 1p_2 and p_2 are at the same position
        // 1p_4 and p_4 are at the same position
        AvatarSideIconRectListMap = new Dictionary<string, List<Rect>>
        {
            {
                "1p_2", [
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(375 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(470 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                ]
            },
            {
                "1p_3", [
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(375 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(470 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                ]
            },
            { "1p_4", [new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(515 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale))] },
            {
                "p_2", [
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(375 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(470 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale)),
                ]
            },
            { "p_3", [new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(475 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale))] },
            { "p_4", [new Rect(CaptureRect.Width - (int)(155 * AssetScale), (int)(515 * AssetScale), (int)(76 * AssetScale), (int)(76 * AssetScale))] },
        };

        AvatarIndexRectListMap = new Dictionary<string, List<Rect>>
        {
            {
                "1p_2", [
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(412 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(508 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                ]
            },
            {
                "1p_3", [
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(459 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(555 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                ]
            },
            { "1p_4", [new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(552 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale))] },
            {
                "p_2", [
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(412 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                    new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(508 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale)),
                ]
            },
            { "p_3", [new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(412 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale))] },
            { "p_4", [new Rect(CaptureRect.Width - (int)(61 * AssetScale), (int)(507 * AssetScale), (int)(28 * AssetScale), (int)(24 * AssetScale))] },
        };

        // Load the experience value template image (the experience value digital icon used to detect the death of elite monsters)
        try
        {
            LoadExperienceRecognitionObjects();
        }
        catch (Exception)
        {
            // Experience value template loading failure should not prevent AutoFightAssets from initializing
            ExperienceRecognitionObjects = Array.Empty<RecognitionObject>();
        }
    }

    public static AutoFightAssets Get(Region region)
    {
        return Cache.Get(region);
    }

    public static AutoFightAssets Get(int captureWidth, int captureHeight)
    {
        return Cache.Get(captureWidth, captureHeight);
    }

    /// <summary>
    /// Load the experience value template image, skip if the file is missing, and do not affect other functions
    /// </summary>
    private void LoadExperienceRecognitionObjects()
    {
        var experienceValues = new[] { 57, 58, 60 };
        var threshold = CaptureRect.Width > 1920 ? 0.6 : 0.9;
        var roi = new Rect(
            (int)(CaptureRect.Width * 0.145),
            (int)(CaptureRect.Height * 0.5),
            (int)(CaptureRect.Width * 0.02),
            (int)(CaptureRect.Height * 0.22));

        var list = new List<RecognitionObject>();
        foreach (var exp in experienceValues)
        {
            var fileName = $"experience_{exp}.png";
            try
            {
                var ro = new RecognitionObject
                {
                    Name = $"Experience_{exp}",
                    RecognitionType = RecognitionTypes.TemplateMatch,
                    TemplateImageMat = GameTaskManager.LoadAssetImage("AutoFight", fileName, _captureWidth, _captureHeight),
                    RegionOfInterest = roi,
                    UseMask = true,
                    Threshold = threshold,
                    DrawOnWindow = true,
                }.InitTemplate();
                list.Add(ro);
            }
            catch (Exception)
            {
                // Logger may be unavailable during construction phase, missing templates are silently skipped
            }
        }

        ExperienceRecognitionObjects = list.AsReadOnly();
    }
}
