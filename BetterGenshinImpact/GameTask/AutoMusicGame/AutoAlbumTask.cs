using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoMusicGame;

/// <summary>
/// Automatic music album: Play unfinished music one by one on the theme album interface, and play partial combinations <see cref="AutoMusicGameTask"/>
/// </summary>
[SoloTaskInfo(TaskId, "Autoplay album", Group = "mini games", Order = 530, Scopes = SoloTaskScopes.Standalone,
    WaitForMainUi = false)]
public class AutoAlbumTask : ISoloTask<AutoMusicGameParam, NoData>
{
    /// <summary>
    /// Stable task ID
    /// </summary>
    public const string TaskId = "auto_album";

    /// <summary>
    /// The running environment used for this run: only use it for screenshots, waiting and clicking.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Responsible for the music game task of playing a single piece of music. Each piece of music calls RunAsync once with this parameter.
    /// </summary>
    private readonly AutoMusicGameTask _autoMusicGameTask;

    /// <summary>
    /// The task parameters for this run are assigned at the beginning of <see cref="RunAsync"/> and are passed to the music game task when playing each piece of music.
    /// </summary>
    private AutoMusicGameParam _taskParam = null!;

    /// <summary>
    /// Create automatic audio game album task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public AutoAlbumTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _autoMusicGameTask = new AutoMusicGameTask(runtime, config);
    }

    /// <summary>
    /// Run an AutoPlay album. Returns failure when not in the theme album interface; throws an exception when canceling and stopping the running environment
    /// </summary>
    /// <param name="param">The task parameters are passed to the music game task </param> as they are when playing each piece of music.
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(AutoMusicGameParam param, CancellationToken ct)
    {
        _taskParam = param;
        try
        {
            AutoMusicGameTask.Init(_runtime);
            Notify.Event(NotificationEvent.AlbumStart).Success("Automatic audio game album startup");
            Logger.LogInformation("Start automatically playing the unfinished music of the entire album");
            var result = await StartOneAlbum(ct);
            if (result.Kind == SoloTaskResultKind.Failed)
            {
                // Keep original album exception notifications
                Notify.Event(NotificationEvent.AlbumError).Error($"Automatic audio game album exception: {result.Message}");
                return result;
            }

            Notify.Event(NotificationEvent.AlbumEnd).Success("Automatic audio game album ends");
            return result;
        }
        catch (Exception e) when (e is not OperationCanceledException and not NormalEndException)
        {
            // Canceling and stopping the running environment are directly thrown upward; other exceptions are retained in the album exception notification and handed over to the caller for recording.
            Logger.LogDebug(e, "Automatic music album task exception details");
            Notify.Event(NotificationEvent.AlbumError).Error("Automatic music game album abnormality", e);
            throw;
        }
    }

    /// <summary>
    /// Play unfinished songs from the current album
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Return fails when not in the theme album interface, returns unconfirmed after all performances are completed</returns>
    private async Task<SoloTaskResult<NoData>> StartOneAlbum(CancellationToken ct)
    {
        using var ra1 = _runtime.CaptureToRectArea();
        using var iconRa = ra1.Find(RecognitionAssets.Get("AutoMusicGame", "UiLeftTopAlbumIcon", ra1));
        if (!iconRa.IsExist())
        {
            return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached,
                "You are not currently in the theme album interface. Please run this task on the album interface. Note that this task cannot be run on the all song list page!");
        }
        else
        {
            // After OCR, judge again to distinguish whether it is a page of all songs.
            using var ocrArea = ra1.DeriveCrop(iconRa.Right, iconRa.Top, ra1.Width * 0.16, iconRa.Height);
            var ocrRes = ocrArea.FindMulti(RecognitionObject.OcrThis);
            if (ocrRes.Any(region => region.Text.Contains("all")))
            {
                return SoloTaskResult.Failed(SoloTaskReasons.PageNotReached,
                    "Currently on the All Songs page, this task cannot be run on this page. Please return to the main interface and select the country-themed album page in the album list!");
            }
        }

        var musicLevel = _config.AutoMusicGameConfig.MusicLevel;
        if (string.IsNullOrEmpty(musicLevel))
        {
            musicLevel = "legend";
        }

        Logger.LogInformation("Auto-music music difficulty level: {Text}", musicLevel);

        // Traverse 4 difficulty levels
        var defaultDifficultyLevels = new[]
        {
            ("ordinary", 480, 600, RecognitionAssets.Get("AutoMusicGame", "MusicCanorusLevel1", ra1)),
            ("difficulty", 800, 600, RecognitionAssets.Get("AutoMusicGame", "MusicCanorusLevel2", ra1)),
            ("master", 1150, 600, RecognitionAssets.Get("AutoMusicGame", "MusicCanorusLevel3", ra1)),
            ("legend", 1400, 600, RecognitionAssets.Get("AutoMusicGame", "MusicCanorusLevel4", ra1))
        };

        var difficultyLevels = defaultDifficultyLevels;
        if (musicLevel != "all")
        {
            difficultyLevels = [Array.Find(defaultDifficultyLevels, level => level.Item1 == musicLevel)];
        }

        foreach (var (difficultyName, xPos, yPos, canorusAsset) in difficultyLevels)
        {
            Logger.LogInformation("Start playing a piece of difficulty {Difficulty}", difficultyName);

            // 12 songs per difficulty
            for (int i = 0; i < 13; i++)
            {
                if (_config.AutoMusicGameConfig.MustCanorusLevel)
                {
                    using var canoraArea = _runtime.CaptureToRectArea();
                    using var canoraRa = canoraArea.Find(canorusAsset);
                    if (canoraRa.IsExist())
                    {
                        Logger.LogInformation("Music {Num} - {Difficulty} Level: Completed [Great Sound of Nature], switch to the next song", i + 1, difficultyName);
                        _runtime.GameRegion1080PPosClick(310, 220);
                        await _runtime.Delay(800, ct);
                        continue;
                    }

                    Logger.LogInformation("The {Num}song of {Difficulty} difficulty: {Message}", i + 1, difficultyName, "Not finished [Great Sound of Nature]");
                }
                else
                {
                    using var doneArea = _runtime.CaptureToRectArea();
                    using var doneRa = doneArea.Find(RecognitionAssets.Get("AutoMusicGame", "AlbumMusicComplate", doneArea));
                    if (doneRa.IsExist())
                    {
                        Logger.LogInformation("All rewards for the current song {Num} have been collected, switch to the next song", i + 1);
                        _runtime.GameRegion1080PPosClick(310, 220);
                        await _runtime.Delay(800, ct);
                        continue;
                    }

                    Logger.LogInformation("The current song {Num} exists and the reward has not been collected. Go to play.", i + 1);
                }


                // Click the confirm button
                using (var confirmArea = _runtime.CaptureToRectArea())
                {
                    Bv.ClickWhiteConfirmButton(confirmArea);
                }
                await _runtime.Delay(800, ct);

                // Choose difficulty
                _runtime.GameRegion1080PPosClick(xPos, yPos);
                await _runtime.Delay(200, ct);

                // start playing
                using (var startArea = _runtime.CaptureToRectArea())
                {
                    Bv.ClickWhiteConfirmButton(startArea);
                }
                await _runtime.Delay(500, ct);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

                // End of performance inspection tasks
                var checkTask = Task.Run(async () =>
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        await _runtime.Delay(5000, cts.Token); // Check every 5 seconds
                        using var listArea = _runtime.CaptureToRectArea();
                        using var listRa = listArea.Find(RecognitionAssets.Get("AutoMusicGame", "BtnList", listArea));
                        if (listRa.IsExist())
                        {
                            Logger.LogDebug("Back to list button detected, performance ended");
                            listRa.Click();
                            return;
                        }
                    }
                }, cts.Token);

                // Performance task: call the music game task in combination and run it with this parameter until cts is cancelled.
                var musicTask = _autoMusicGameTask.RunAsync(_taskParam, cts.Token);

                // If either side ends first, it means that the song is ready to end.
                await Task.WhenAny(checkTask, musicTask);
                // Notify the other side of the unfinished task to exit as soon as possible.
                await cts.CancelAsync();

                try
                {
                    // Wait for both tasks to actually end to avoid background polling or keystrokes dragging the task to the next song.
                    await Task.WhenAll(checkTask, musicTask);
                }
                catch (Exception ex) when (
                    (ex is OperationCanceledException || ex is NormalEndException)
                    && cts.IsCancellationRequested
                    && !ct.IsCancellationRequested)
                {
                    // Ignore cancellation or normal end exceptions generated when actively stopping the task on the other side
                }

                Logger.LogInformation("Completed the performance of the {Num}difficulty piece {Difficulty}", i + 1, difficultyName);
                await _runtime.Delay(2000, ct);

                await Bv.WaitUntilFound(_runtime, RecognitionAssets.Get("AutoMusicGame", "UiLeftTopAlbumIcon", _runtime.SystemInfo), ct);
                Logger.LogDebug("Switch to next song");
                _runtime.GameRegion1080PPosClick(310, 220);
                await _runtime.Delay(800, ct);
            }

            Logger.LogInformation("Complete the performance of all music on {Difficulty}difficulty", difficultyName);
        }

        Logger.LogInformation("All songs in the current album have been played.");
        return SoloTaskResult.Unverified("All songs in the current album have been played.");
    }
}
