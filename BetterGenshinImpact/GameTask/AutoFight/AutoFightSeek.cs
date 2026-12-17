using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using OpenCvSharp;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using System;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using System.Linq;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using  OpenCvSharp;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoFight
{
    public static  class MoveForwardTask
    {

        /// <summary>
        /// Move towards the enemy according to the position of the first health bar on the screen
        /// </summary>
        /// <param name="runtime">The running environment used in the screenshot</param>
        /// <param name="scalarLower">The lower limit of blood bar color</param>
        /// <param name="scalarHigher">The upper limit of blood bar color</param>
        /// <param name="logger">Log</param>
        /// <param name="ct">Cancel token</param>
        public static async Task ExecuteAsync(GameRuntime runtime, Scalar scalarLower, Scalar scalarHigher, ILogger logger, CancellationToken ct)
        {
            await MoveForwardAsync(runtime, scalarLower, scalarHigher, logger, ct);
        }

        /// <summary>
        /// Move towards the enemy according to the position of the first health bar on the screen
        /// </summary>
        /// <param name="runtime">The running environment used in the screenshot</param>
        /// <param name="scalarLower">The lower limit of blood bar color</param>
        /// <param name="scalarHigher">The upper limit of blood bar color</param>
        /// <param name="logger">Log</param>
        /// <param name="ct">Cancel token</param>
        public static Task<bool?> MoveForwardAsync(GameRuntime runtime, Scalar scalarLower, Scalar scalarHigher, ILogger logger, CancellationToken ct)
        {
            using var image2 = runtime.CaptureToRectArea();
            using var imageCrop = image2.DeriveCrop(0, 0, image2.Width * 1570 / 1920, image2.Height * 970 / 1080);
            using Mat mask2 = OpenCvCommonHelper.Threshold(
                imageCrop.SrcMat,
                scalarLower,
                scalarHigher
            );

            using Mat labels2 = new Mat();
            using Mat stats2 = new Mat();
            using Mat centroids2 = new Mat();

            int numLabels2 = Cv2.ConnectedComponentsWithStats(mask2, labels2, stats2, centroids2, connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

            // logger.LogInformation("Detection quantity:{numLabels2}", numLabels2 - 1);

            if (numLabels2 > 1)
            {
                // Get statistics of the first connected object (label 1)
                using Mat firstRow = stats2.Row(1); // Get the data for row 1 (label 1)
                int[] stats;
                bool success = firstRow.GetArray(out stats); // Use out parameter to receive array data

                if (success)
                {
                    int x = stats[0];
                    int y = stats[1];
                    // int width = stats[2];
                    int height = stats[3];

                    Point firstPixel = new Point(x, y);
                    logger.LogInformation("Enemy position: ({firstPixel.X}, {firstPixel.Y}), HP height: {height}", firstPixel.X, firstPixel.Y, height);
                    
                    if (firstPixel.X < 580 || firstPixel.X > 1315 || firstPixel.Y > 800)
                    {
                        // Processing logic for non-central areas
                        if (firstPixel.X < 500 && firstPixel.Y < 800)
                        {
                            // upper left area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is on the upper left, move forward and left");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else if (firstPixel.X > 1315 && firstPixel.Y < 800)
                        {
                            // upper right area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is on the upper right, move forward and right");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else if (firstPixel.X < 500 && firstPixel.Y > 800)
                        {
                            // lower left area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is on the lower left, move backward and to the left");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else if (firstPixel.X > 1315 && firstPixel.Y > 800)
                        {
                            // lower right area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is on the lower right, move backward and to the right");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                                    InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else if (firstPixel.Y < 800)
                        {
                            // upper area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is above, move forward");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else if (firstPixel.Y > 800)
                        {
                            // lower area
                            if (height <= 6)
                            {
                                logger.LogInformation("The enemy is below, move backwards");
                                Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                                    Task.Delay(1000, ct).Wait();
                                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                                }, ct);
                            }
                        }
                        else
                        {
                            // If it is not the above-mentioned area and is not the central area, judge the left and right
                            if (firstPixel.X < 920 && height > 6)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                                logger.LogInformation("The enemy is on the left and does not move");
                            }
                            else if (firstPixel.X > 920 && height > 6)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                                logger.LogInformation("The enemy is on the right and does not move");
                            }
                        }
                    }
                    else // central area
                    {
                        if (height > 6)
                        {
                            InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                            logger.LogInformation("The enemy is in the center and has a height greater than 6 and does not move.");
                        }
                        else if (firstPixel.X < 1315 && firstPixel.X > 500 && firstPixel.Y < 800 && height > 2)
                        {
                            logger.LogInformation("The enemy is above, move forward");
                            Task.Run(() =>
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                Task.Delay(1000, ct).Wait();
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                            }, ct);
                        }
                        else if (firstPixel.X < 1315 && firstPixel.X > 500 && firstPixel.Y > 800 && height > 2)
                        {
                            logger.LogInformation("The enemy is below, move backwards");
                            Task.Run(() =>
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                                Task.Delay(1000, ct).Wait();
                                InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
                            }, ct);
                        }
                        else if (height < 3)
                        {
                            InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                            logger.LogInformation("The enemy's health height is less than 3 and does not move.");
                        }
                        else
                        {
                            InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                            logger.LogInformation("Not moving");
                        }
                    }
                }
                else
                {
                    logger.LogError("Unable to get statistics array");
                }
            }
            
            return Task.FromResult<bool?>(null);
        }
    }

    public class AutoFightSeek
    {
        public static int RotationCount = 0;
        
        private static readonly Dictionary<int, int> RotaryFactorMapping = new Dictionary<int, int> //Rotation factor mapping table
        {
            { 1, 100 }, { 2, 90 }, { 3, 80}, { 4, 70 }, { 5, 60}, { 6,45 },
            { 7, 30 }, { 8, 15 }, { 9, 6 }, { 10, 1 }, { 11,-10 }, { 12,-50 }, { 13, -60 }
        };
        
        /// <summary>
        /// Rotate the camera to find the enemy, and if necessary, open the formation interface to confirm whether the battle is over.
        /// </summary>
        /// <param name="runtime">The running environment used for screenshots and waiting</param>
        /// <param name="logger">Log</param>
        /// <param name="detectDelayTime">Delay between opening the formation interface and detection (milliseconds) </param>
        /// <param name="delayTime">Delay before opening the formation interface (milliseconds) </param>
        /// <param name="ct">Cancel token</param>
        /// <param name="isEndCheck"> Check whether it is the end of the battle (when true, do not return to the formation interface to check) </param>
        /// <param name="rotaryFactor">Rotation factor (1-13) </param>
        /// <returns>true The battle is over; false the enemy is found; null the enemy is not found</returns>
        public static async Task<bool?> SeekAndFightAsync(GameRuntime runtime, ILogger logger, int detectDelayTime,int delayTime,CancellationToken ct,bool isEndCheck = false,int rotaryFactor = 6)
        {
            Scalar bloodLower = new Scalar(255, 90, 90);
            
            var adjustedX = RotaryFactorMapping[rotaryFactor];
            var adjustedDivisor = rotaryFactor<=12 ? 2 : 1.3;
            
            // Logger.LogInformation("Start looking for enemy {Text}...",adjustedX);
            
            int retryCount = isEndCheck? 1 : 0;

            while (retryCount < 25+(int)(adjustedX / 5))
            {
                int imageWidth;
                int imageHeight;
                using (var image = runtime.CaptureToRectArea())
                using (var imageCrop = image.DeriveCrop(0, 0, 1500, 900))
                using (var mask = OpenCvCommonHelper.Threshold(imageCrop.SrcMat, bloodLower))
                using (var labels = new Mat())
                using (var stats = new Mat())
                using (var centroids = new Mat())
                {
                    imageWidth = image.Width;
                    imageHeight = image.Height;
                    int numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
                        connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);
                    // if (retryCount == 0) logger.LogInformation("Number of enemies in initial inspection: {numLabels}", numLabels - 1);

                    if (numLabels > 1)
                    {
                        // logger.LogInformation("There is a suspected enemy in the detection screen, continue fighting...");

                        using Mat firstRow = stats.Row(1);
                        bool success = firstRow.GetArray(out int[] statsArray);
                        if (success && statsArray.Length >= 4)
                        {
                            int height = statsArray[3];
                            int x = statsArray[0];
                            // Logger.LogInformation("Enemy position: ({x}, HP height: {height}", x, height);

                            if (isEndCheck)
                            {
                                await Task.Run(() =>
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                    Task.Delay(100, ct).Wait();;
                                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                                }, ct);
                            }
                            else
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward);
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward);
                            }

                            if (height > 2 && height < 7)
                            {
                                // logger.LogInformation("An enemy is found in the screen, try to move...");
                                Task.Run(() => { MoveForwardTask.MoveForwardAsync(runtime, bloodLower, bloodLower, logger, ct); }, ct);
                                return false;
                            }

                            if (height > 6 && height < 25)
                            {
                                if ((x == 758 || x == 722) && (height ==7 || height == 8))//Monsters with fixed health bars, try rotating to find them
                                {
                                    await Task.Run(() =>
                                    {
                                        InputHub.Foreground.Mouse.MoveMouseBy(960, 0);
                                        Task.Delay(200, ct).Wait();
                                        InputHub.Foreground.Mouse.MiddleButtonClick();
                                    }, ct);
                                }
                                // logger.LogInformation("An enemy is found in the screen, continue fighting...");
                                return false;
                            }

                            if (height < 3 || height > 25)
                            {
                                return  null;
                            }
                        }
                    }
                }
                
                if (retryCount == 0)
                {
                    await runtime.Delay(delayTime,ct);
                    // Logger.LogInformation("Open the formation interface to check whether the battle is over, delay {detectDelayTime} milliseconds to check", detectDelayTime);
                    Logger.LogInformation("Open the formation interface to check whether the battle is over");
                    InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);
                    await runtime.Delay(detectDelayTime, ct);
                    using var ra3 = runtime.CaptureToRectArea();
                    var b33 = ra3.SrcMat.At<Vec3b>(50, 790); // progress bar color
                    var whiteTile3 = ra3.SrcMat.At<Vec3b>(50, 768); // White block
                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                
                    if (IsWhite(whiteTile3.Item2, whiteTile3.Item1, whiteTile3.Item0) &&
                        IsYellow(b33.Item2, b33.Item1, b33.Item0))
                    {
                        logger.LogInformation("Recognize the end of the battle -s");
                        InputHub.Foreground.SimulateAction(GIActions.OpenPartySetupScreen);
                        return true;
                    }
                }

                if (RotationCount == 3 && retryCount == 0)
                {
                    InputHub.Foreground.Mouse.MiddleButtonClick();
                    await Task.Delay(500, ct);
                }
                
                if (retryCount <= 2)
                {
                   var offsets = new (int x, int y)[] {
                        (imageWidth / 6, imageHeight / 7),
                        (imageWidth / 6, 0),
                        (imageWidth / 6, -imageHeight / 5),
                        (imageWidth / 6, -imageHeight),
                    };

                    var offsetIndex = RotationCount < 2 ? 0 : (RotationCount == 2) ? 1 : (RotationCount >= 3) ? 2 : 3;
                    InputHub.Foreground.Mouse.MoveMouseBy(offsets[offsetIndex].x, offsets[offsetIndex].y);
                }
                else
                {
                    InputHub.Foreground.Mouse.MoveMouseBy(imageWidth / 6, 0);
                }

                await Task.Delay(50+(int)(adjustedX/adjustedDivisor),ct);

                using (var image = runtime.CaptureToRectArea())
                using (var secondImageCrop = image.DeriveCrop(0, 0, 1500, 900))
                using (var mask = OpenCvCommonHelper.Threshold(secondImageCrop.SrcMat, bloodLower))
                using (var labels = new Mat())
                using (var stats = new Mat())
                using (var centroids = new Mat())
                {
                    int numLabels = Cv2.ConnectedComponentsWithStats(mask, labels, stats, centroids,
                        connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

                    if (numLabels > 1)
                    {
                        // logger.LogInformation("Detect enemy {retryCount} time: {numLabels}", retryCount + 1, numLabels - 1);
                        using Mat firstRow2 = stats.Row(1); // Get the data for row 1 (label 1)
                        bool success2 = firstRow2.GetArray(out int[] statsArray2); // Use out parameter to receive array data
                        if (success2 && statsArray2.Length >= 4)
                        {
                            int height2 = statsArray2[3];
                            // logger.LogInformation("Enemy HP:{height2}", height2);

                            if (isEndCheck) await Task.Run(() =>
                            {
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                                Task.Delay(100, ct).Wait();
                                InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                            }, ct);

                            if (height2 > 2 && height2 < 7)
                            {
                                // logger.LogInformation("An enemy is found in the screen, try to move...");
                                Task.Run(() => { MoveForwardTask.MoveForwardAsync(runtime, bloodLower, bloodLower, logger, ct); }, ct);
                                return false;
                            }

                            if (height2 > 6 && height2 < 25)
                            {
                                // logger.LogInformation("An enemy is found in the screen, continue fighting...");
                                return false;
                            }

                            if (height2 < 3 || height2 > 25)
                            {
                                return null;
                            }
                        }
                    }
                }
                
                retryCount++;
            }
            
            logger.LogInformation("Find enemies: {Text}", "none");
            return null;
        }
        
        private static bool IsYellow(int r, int g, int b)
        {
            //Logger.LogInformation($"IsYellow({r},{g},{b})");
            // Yellow range: R high, G high, B low
            return (r >= 200 && r <= 255) &&
                   (g >= 200 && g <= 255) &&
                   (b >= 0 && b <= 100);
        }

        private static bool IsWhite(int r, int g, int b)
        {
            //Logger.LogInformation($"IsWhite({r},{g},{b})");
            // White range: R high, G high, B low
            return (r >= 240 && r <= 255) &&
                   (g >= 240 && g <= 255) &&
                   (b >= 240 && b <= 255);
        }
    }

    public class AutoFightSkill
    {
        /// <summary>
        /// Priority for skills in the shield position: Before switching to other characters, make sure the combat skills (or bursts) of the character in the shield position have been released.
        /// </summary>
        /// <param name="runtime">The running environment used for screenshots and waiting</param>
        public static async Task EnsureGuardianSkill(GameRuntime runtime, Avatar guardianAvatar, CombatCommand command, string lastFightName,
            string guardianAvatarName, bool guardianAvatarHold, int retryCount, CancellationToken ct,bool guardianCombatSkip = false,
            bool burstEnabled = false)
        {
            int attempt = 0;

            if (guardianAvatar.IsSkillReady())
            {
                while (attempt < retryCount)
                {
                    if (guardianAvatar.TrySwitch(10))
                    {
                        guardianAvatar.ManualSkillCd = -1;
                        if (await AvatarSkillAsync(runtime, Logger, guardianAvatar, false, 1, ct))
                        {
                            var cd1 = guardianAvatar.AfterUseSkill();
                            if (cd1 > 0)
                            {
                                Logger.LogInformation("Priority No. {text} Shield Milk Position {GuardianAvatar} Combat Skill Cd Detection: {cd} Seconds", guardianAvatarName,
                                    guardianAvatar.Name, cd1);
                                guardianAvatar.ManualSkillCd = -1;
                                return;
                            }
                        }
            
                        guardianAvatar.UseSkill(guardianAvatarHold);
                        var imageAfterUseSkill = runtime.CaptureToRectArea();
                        var retry = 50;
                        try
                        {
                            while (!(await AvatarSkillAsync(runtime, Logger, guardianAvatar, false, 1, ct,imageAfterUseSkill)) && retry > 0)
                            {
                                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill);
                                //Prevent flying or wall climbing in Nata
                                InputHub.ReleaseAll();
                                if (retry % 3 == 0)
                                {
                                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                                }
                                var previousImage = imageAfterUseSkill;
                                imageAfterUseSkill = runtime.CaptureToRectArea();
                                previousImage.Dispose();
                                await Task.Delay(30, ct);
                                // Logger.LogInformation("Priority No. 333 {t}", retry);
                                retry -= 1;
                            }
                        }
                        finally
                        {
                            imageAfterUseSkill.Dispose();
                        }
                        
                        if (retry > 0)
                        {
                            Logger.LogInformation("Priority No. {text} Shield slot {GuardianAvatar} Release combat skills: {t}",
                                guardianAvatarName, guardianAvatar.Name,"success");
                            guardianAvatar.LastSkillTime = DateTime.UtcNow;
                            guardianAvatar.ManualSkillCd = -1;
                            return;
                        }
                        
                        Logger.LogInformation("Prioritize No. {text} Shield slot {GuardianAvatar} Release combat skills: Fail and retry {attempt} times",
                            guardianAvatarName, guardianAvatar.Name, attempt + 1);
                        guardianAvatar.ManualSkillCd = 0;
                        guardianAvatar.UseSkill(guardianAvatarHold);
                        //prevent flying in nata or
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                        InputHub.Foreground.SimulateAction(GIActions.Drop);
                    }
                    attempt++;
                }
            }
            else if (burstEnabled)
            {
                using var image = runtime.CaptureToRectArea();
                if (!guardianAvatar.IsActive(image))
                {
                    var skillArea = AutoFightAssets.Get(image).AvatarQRectListMap[guardianAvatar.Index - 1];//Q skill area
                    // First, preprocess the image and convert it to grayscale.
                    using var grayImage = image.DeriveCrop(skillArea).SrcMat.CvtColor(ColorConversionCodes.BGR2GRAY);
                
                    //for debugging
                    // grayImage.SaveImage("D:\\Images\\grayImage.png");
                    // Cv2.ImShow("Grayscale Image", grayImage);
                    
                    // Calculate the average brightness of an image
                    var meanBrightness = Cv2.Mean(grayImage);
                    var avgBrightness = meanBrightness.Val0;
                    // Dynamically adjust the threshold of Canny edge detection based on average brightness
                    var threshold1 = avgBrightness * 0.9;
                    var threshold2 = avgBrightness * 2;
                
                    // Logger.LogInformation("Character {i} Average brightness {avgBrightness}", i, avgBrightness);
                
                    Cv2.Canny(grayImage, grayImage, threshold1: (float)threshold1, threshold2: (float)threshold2); // edge detection
                    
                    // Detect circles using Hough transform
                    var circles = Cv2.HoughCircles(grayImage, HoughModes.Gradient, dp: 1.2, minDist: 20,
                        param1: 70, param2: 30, minRadius: 25, maxRadius: 34);

                    if (circles.Length > 0)
                    {
                        Logger.LogInformation("Priority No. {text} Shield slot {GuardianAvatar} Elemental burst status: {attempt}, try to release",
                            guardianAvatarName, guardianAvatar.Name, "ready");
                        
                        if (guardianAvatar.TrySwitch(8))
                        {
                            InputHub.Foreground.SimulateAction(GIActions.ElementalBurst);
                            runtime.Sleep(500, ct);
                            InputHub.ReleaseAll();
                        
                            //Use basic attack to prevent flying in Nata
                            InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
                            using (var imageAfterBurst = runtime.CaptureToRectArea())
                            {
                                if (AvatarSkillAsync(runtime, Logger, guardianAvatar, true, 1, ct).Result 
                                    || !Bv.IsInMainUi(imageAfterBurst)) //Q skill CD (cooling detection) or not in the main interface (ultimate move animation is playing)
                                {
                                    guardianAvatar.IsBurstReady = false;
                                }
                                else
                                {
                                    runtime.Sleep(500, ct);
                                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack);//Use basic attack to prevent flying in Nata
                                    InputHub.Foreground.SimulateAction(GIActions.ElementalBurst);//Try to put it again without checking
                                    guardianAvatar.IsBurstReady = true;
                                }
                                Logger.LogInformation("Priority No. {guardianAvatarName} Shield slot {GuardianAvatar} Release elemental burst: {text}",
                                    guardianAvatarName, guardianAvatar.Name, !guardianAvatar.IsBurstReady ? "success" : "fail");
                            }
                        }
                    }
                }
            }
        }
        
        //New method, backup, non-OCR recognition, color block judgment, faster
        //The detection skill icon contains a white color block. Confirm the role switch before detection. Skills: false means E skill, true means Q skill.
        /// <summary>
        /// Detect character skill cooldown status
        /// </summary>
        /// <param name="runtime">The running environment used for screenshots when no image is passed in</param>
        /// <param name="logger">Logger</param>
        /// <param name="guardianAvatar">Character Object</param>
        /// <param name="skills">Skill type, false is E skill, true is Q skill </param>
        /// <param name="retryCount">Number of retries</param>
        /// <param name="ct">Cancel token</param>
        /// <param name="image">Image object</param>
        /// <param name="needLog">Do you need log output</param>
        /// <param name="isResetCd">Whether to reset skill cooling status</param>
        /// <returns>Skills ready</returns>
        public static async Task<bool> AvatarSkillAsync(GameRuntime runtime, ILogger logger, Avatar guardianAvatar, bool skills , int retryCount, 
            CancellationToken ct,ImageRegion? image = null,bool needLog = false, bool isResetCd = false)
        {
            if (guardianAvatar.TrySwitch())
            {
                Scalar bloodLower = new Scalar(255, 255, 255);
                int attempt = 0;
                while (attempt < retryCount)
                {
                    using var ownedImage = image == null ? runtime.CaptureToRectArea() : null;
                    var image2 = image ?? ownedImage!;

                    // var image2 = CaptureToRectArea();

                    var skillAra = !skills
                        ? new Rect(image2.Width * 1688 / 1920, image2.Height * 988 / 1080,
                            image2.Width * 22 / 1920, image2.Height * 12 / 1080) //E skill area
                        
                        : new Rect(image2.Width * 1809 / 1920, image2.Height * 968 / 1080,
                            image2.Width * 30 / 1920, image2.Height * 15 / 1080); //Q skill area
                    
                    using var skillRegion = image2.DeriveCrop(skillAra);
                    using var mask2 = OpenCvCommonHelper.Threshold(
                        skillRegion.SrcMat,
                        bloodLower,
                        bloodLower
                    );

                    using var labels2 = new Mat();
                    using var stats2 = new Mat();
                    using var centroids2 = new Mat();

                    int numLabels2 = Cv2.ConnectedComponentsWithStats(mask2, labels2, stats2, centroids2,
                        connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

                    if (needLog) Logger.LogInformation("Skill status: {guardianAvatar.Name} - {skills} Status {text}", 
                        guardianAvatar.Name, skills?"Q skill":"E skills", numLabels2 > 1?"Cooling down":"ready");
                    
                    // Logger.LogInformation("Skill status: {numLabels2} quantity", numLabels2);
                    if (numLabels2 > 2)
                    {
                        if (!isResetCd)
                        {
                            return true;
                        }
                        if (skills)
                        {
                            guardianAvatar.IsBurstReady = true;
                        }
                        else
                        {
                            guardianAvatar.ManualSkillCd = 0;
                        }
                        
                        return true;
                    }
                    
                    attempt++;
                   if (retryCount > 1) await Task.Delay(100, ct);
                }
            }

            if (!isResetCd)
            {
                return false;
            }

            if (skills)
            {
                guardianAvatar.IsBurstReady = false;
            }
            else
            {
                guardianAvatar.AfterUseSkill();
            }

            return false;

        }
        
        /// <summary>
        /// Team Q detection function, backup, can be used for automatic EQ development in the future
        /// Because it is no longer recommended to use, you can refer to the BetterGenshinImpact.GameTask.AutoFight.Model.Avatar.IsBurstReadyByClassify method for faster recognition and better results.
        /// </summary>
        /// <param name="runtime">The running environment used for screenshots when no image is passed in</param>
        /// <param name="image"></param>
        /// <param name="useEqList"></param>
        /// <param name="avatarCurrent"></param>
        /// <returns></returns>
        [Obsolete]
        public static Task<List<int>> AvatarQSkillAsync(GameRuntime runtime, ImageRegion? image = null, List<int>? useEqList = null,int? avatarCurrent = null)
        {
            var ownImage = image == null;
            image ??= runtime.CaptureToRectArea();
            try
            {
                image.SrcMat.ConvertTo(image.SrcMat, MatType.CV_8UC3, alpha: 2, beta: -200); // Increase brightness and contrast
                var useMedicine = new List<int>();
                var eqList = useEqList ?? new List<int> { 1, 2, 3, 4 };

                foreach (var i in eqList)
                {
                    var skillArea = i != avatarCurrent ? AutoFightAssets.Get(image).AvatarQRectListMap[i - 1]: new Rect(1762, 915, 114, 111);

                    using var grayImage = image.DeriveCrop(skillArea).SrcMat.CvtColor(ColorConversionCodes.BGR2GRAY);

                    var meanBrightness = Cv2.Mean(grayImage);
                    var avgBrightness = meanBrightness.Val0;
                    var threshold1 = avgBrightness * 0.9;
                    var threshold2 = avgBrightness * 2;

                    Cv2.Canny(grayImage, grayImage, threshold1: (float)threshold1, threshold2: (float)threshold2);

                    var circles = Cv2.HoughCircles(grayImage, HoughModes.Gradient, dp: 1.2, minDist: 20,
                        param1: 90, param2:i != avatarCurrent ? 25 : 35, minRadius: i != avatarCurrent ? 25 : 50, maxRadius:i != avatarCurrent ? 34 : 60);

                    if (circles.Length > 0)
                    {
                        useMedicine.Add(i);
                    }
                }

                if (useMedicine.Count > 0)
                {
                    return Task.FromResult(useMedicine);
                }

                return Task.FromResult(new List<int>());
            }
            finally
            {
                if (ownImage) image.Dispose();
            }
        }
    }

}
