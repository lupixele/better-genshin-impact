using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.ViewModel.Message;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Core.Recorder;

/// <summary>Recording and saving services shared by recording page, hotkeys and combat strategy controls. </summary>
public sealed class KeyMouseRecordService
{
    /// <summary>Game running environment service; reads the current environment every time it starts. </summary>
    private readonly GameRuntimeService _runtimeService;
    /// <summary>Record error log. </summary>
    private readonly ILogger<KeyMouseRecordService> _logger;
    /// <summary>The occupancy mark during startup and recording phases prevents repeated startup of different entries. </summary>
    private int _isRecording;
    /// <summary>Stop process occupation mark to avoid repeated saving of multiple entries. </summary>
    private int _isStopping;
    /// <summary>This save directory. </summary>
    private string? _saveFolder;
    /// <summary>Weak reference to the initiator, the life cycle of the control will not be extended during recording. </summary>
    private WeakReference<object>? _requester;

    /// <summary>Whether it is starting or recording. </summary>
    public bool IsRecording => Volatile.Read(ref _isRecording) != 0;

    /// <summary>Create a recording singleton service. </summary>
    public KeyMouseRecordService(GameRuntimeService runtimeService, ILogger<KeyMouseRecordService> logger)
    {
        _runtimeService = runtimeService;
        _logger = logger;
    }

    /// <summary>Start recording, the saving subdirectory must be located in the recording root directory; if there is no screenshot maker, it will prompt and return false. </summary>
    public async Task<bool> StartAsync(string? subFolder = null, object? requester = null)
    {
        if (Interlocked.CompareExchange(ref _isRecording, 1, 0) != 0) return false;
        var started = false;
        try
        {
            if (_runtimeService.Current is not { IsStopping: false } runtime)
            {
                UIDispatcherHelper.Invoke(() => Toast.Warning("Please start the screenshot taker on the startup page before using this function."));
                return false;
            }
            var root = Path.GetFullPath(Global.Absolute(@"User\KeyMouseScript"));
            var folder = Path.GetFullPath(Path.Combine(root, subFolder ?? ""));
            if (!folder.Equals(root, StringComparison.OrdinalIgnoreCase)
                && !folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The recording and saving directory cannot exceed the keyboard and mouse script directory.", nameof(subFolder));
            Directory.CreateDirectory(folder);
            _saveFolder = folder;
            _requester = requester == null ? null : new WeakReference<object>(requester);
            BroadcastState();
            started = await GlobalKeyMouseRecord.Instance.StartRecord(runtime);
            return started;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to start keyboard and mouse recording");
            UIDispatcherHelper.Invoke(() => Toast.Error($"Failed to start recording: {ex.Message}"));
            return false;
        }
        finally
        {
            if (!started)
            {
                _requester = null;
                _saveFolder = null;
                Interlocked.Exchange(ref _isRecording, 0);
                BroadcastState();
            }
        }
    }

    /// <summary>Stop recording and save; returns null if it has not started or is counting down. </summary>
    public string? Stop()
    {
        if (!IsRecording || GlobalKeyMouseRecord.Instance.Status != KeyMouseRecorderStatus.Recording
            || Interlocked.CompareExchange(ref _isStopping, 1, 0) != 0) return null;
        try
        {
            var macro = GlobalKeyMouseRecord.Instance.StopRecord();
            // Genshin Copilot Macro: Follow the recording file naming rules and UTF-8 BOM-free encoding.
            var path = Path.Combine(_saveFolder!, $"BetterGI_GCM_{DateTime.Now:yyyyMMddHHmmssffff}.json");
            File.WriteAllText(path, macro, new UTF8Encoding(false));
            object? requester = null;
            _requester?.TryGetTarget(out requester);
            UIDispatcherHelper.Invoke(() => WeakReferenceMessenger.Default.Send(new KeyMouseRecordSavedMessage(path, requester)));
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Stop recording or fail to save file");
            UIDispatcherHelper.Invoke(() => Toast.Error($"Failed to save recording: {ex.Message}"));
            return null;
        }
        finally
        {
            _requester = null;
            _saveFolder = null;
            Interlocked.Exchange(ref _isRecording, 0);
            Interlocked.Exchange(ref _isStopping, 0);
            BroadcastState();
        }
    }

    /// <summary>Switch the status notification on the hotkey thread back to the UI thread. </summary>
    private void BroadcastState()
        => UIDispatcherHelper.Invoke(() => WeakReferenceMessenger.Default.Send(new KeyMouseRecordStateChangedMessage(IsRecording)));
}
