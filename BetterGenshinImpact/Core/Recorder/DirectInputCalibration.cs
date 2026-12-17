// using System;
// using System.Diagnostics;
// using System.Threading.Tasks;
// using BetterGenshinImpact.Core.Monitor;
// using BetterGenshinImpact.Core.Simulator;
// using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
// using BetterGenshinImpact.GameTask;
// using BetterGenshinImpact.GameTask.Common.Element.Assets;
// using BetterGenshinImpact.GameTask.Common.Map;
// using BetterGenshinImpact.GameTask.Model.Area;
// 
// using BetterGenshinImpact.View.Drawable;
// using BetterGenshinImpact.ViewModel.Pages;
// using Microsoft.Extensions.Logging;
// using OpenCvSharp;
// using Vanara.PInvoke;
// using static BetterGenshinImpact.GameTask.Common.TaskControl;
//
// namespace BetterGenshinImpact.Core.Recorder;
//
// /// <summary>
// /// Calibration between DirectInput, mouse movement distance, and viewing angle
// /// </summary>
// [Obsolete]
// public class DirectInputCalibration
// {
//     //View offset movement unit
//     private const int CharMovingUnit = 500;
//
//     public async void Start()
//     {
//         var hasLock = false;
//         try
//         {
//             hasLock = await TaskSemaphore.WaitAsync(0);
//             if (!hasLock)
//             {
//                 Logger.LogError("Failed to start the viewing angle calibration function: There is currently an independent task running, please do not repeat the task!");
//                 return;
//             }
//
//             Init();
//
//             await Task.Run(() =>
//             {
//                 GetOffsetAngle();
//             });
//         }
//         catch (Exception e)
//         {
//             Logger.LogError(e.Message);
//             Logger.LogDebug(e.StackTrace);
//         }
//         finally
//         {
//             VisionContext.Instance().DrawContent.ClearAll();
//             TaskTriggerDispatcher.Instance().SetCacheCaptureMode(DispatcherCaptureModeEnum.NormalTrigger);
//             TaskSettingsPageViewModel.SetSwitchAutoFightButtonText(false);
//             Logger.LogInformation("→ {Text}", "View calibration completed");
//
//             if (hasLock)
//             {
//                 TaskSemaphore.Release();
//             }
//         }
//     }
//
//     private void Init()
//     {
//         _runtime.Window.Activate();
//         Logger.LogInformation("→ {Text}", "View calibration, start!");
//         TaskTriggerDispatcher.Instance().SetCacheCaptureMode(DispatcherCaptureModeEnum.OnlyCacheCapture);
//         _runtime.Sleep(_config.TriggerInterval * 5); // Wait for cached image
//     }
//
//     public int GetOffsetAngle()
//     {
//         var directInputMonitor = new DirectInputMonitor();
//         var ms1 = directInputMonitor.GetMouseState();
//         Logger.LogInformation("Current mouse status: {X} {Y}", ms1.X, ms1.Y);
//         var angle1 = GetCharacterOrientationAngle();
//         Simulation.SendInput.Mouse.MoveMouseBy(CharMovingUnit, 0);
//         Sleep(500);
//
//         Simulation.SendInput.Keyboard.KeyDown(User32.VK.VK_W).Sleep(100).KeyUp(User32.VK.VK_W);
//         Sleep(1000);
//
//         var ms2 = directInputMonitor.GetMouseState();
//         Logger.LogInformation("Current mouse status: {X} {Y}", ms2.X, ms2.Y);
//         var angle2 = GetCharacterOrientationAngle();
//         var angleOffset = angle2 - angle1;
//         var directInputXOffset = ms2.X - ms1.X;
//         Logger.LogInformation("Lateral movement offset calibration: mouse translation {CharMovingUnit} unit, angle rotation {AngleOffset}, DirectInput movement {DirectInputXOffset}",
//             CharMovingUnit, angleOffset, directInputXOffset);
//
//         var angle2MouseMoveByX = CharMovingUnit * 1d / angleOffset;
//         var angle2DirectInputX = directInputXOffset * 1d / angleOffset;
//         Logger.LogInformation("Calibration result: For every 1 degree movement of the viewing angle, the distance required for MouseMoveBy is {Angle2MouseMoveByX}, and the unit of DirectInput movement required is {Angle2DirectInputX}",
//                        angle2MouseMoveByX, angle2DirectInputX);
//
//         return angleOffset;
//     }
//
//     public Mat? GetMiniMapMat(ImageRegion ra)
//     {
//         var paimon = ra.Find(ElementAssets.Instance.PaimonMenuRo);
//         if (paimon.IsExist())
//         {
//             return new Mat(ra.SrcMat, new Rect(paimon.X + 24, paimon.Y - 15, 210, 210));
//         }
//
//         return null;
//     }
//
//     public int GetCharacterOrientationAngle()
//     {
//         var ra = GetRectAreaFromDispatcher();
//         var miniMapMat = GetMiniMapMat(ra);
//         if (miniMapMat == null)
//         {
//             throw new InvalidOperationException("Currently not in the main interface");
//         }
//
//         var angle = CharacterOrientation.Compute(miniMapMat);
//         Logger.LogInformation("Current angle:{Angle}", angle);
//         // CameraOrientation.DrawDirection(ra, angle);
//         return angle;
//     }
// }
