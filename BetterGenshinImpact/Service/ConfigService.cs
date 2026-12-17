using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using OpenCvSharp;
using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Configure reading and writing services.
/// <para>
/// Save link (see Docs/design/config-persistence.md for details):
/// 1. Any thread modifies the configuration → <see cref="RequestSave"/> Only changes are registered, and multiple changes within the 500ms window are merged into one disk write;
/// 2. Snapshots (serialization) are generated on the UI thread to avoid competition with collection modifications on the UI thread;
/// 3. The disk writing is completed in the background thread. The temporary file is written first and then replaced atomically to avoid configuration damage caused by half-writing.
/// </para>
/// </summary>
public class ConfigService : IConfigService
{
    private const string ConfigRelativePath = @"User/config.json";
    private const string ConfigFileName = "config.json";
    private const string BackupFolderName = "backup";

    /// <summary>
    /// Anti-shake window: multiple changes within the window are merged into one disk write
    /// </summary>
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The maximum time to wait for the UI thread to generate a snapshot, and return to the current thread after timeout.
    /// </summary>
    private static readonly TimeSpan UiSnapshotTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Cleaning threshold for residual temporary files (to avoid accidentally deleting temporary files being written by other instances)
    /// </summary>
    private static readonly TimeSpan StaleTempFileAge = TimeSpan.FromMinutes(1);

    private const int MaxSnapshotFailures = 3;
    private const int ReplaceRetryCount = 5;
    private const int ReplaceRetryDelayMs = 50;

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new OpenCvPointJsonConverter(),
            new OpenCvRectJsonConverter(),
        },
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly object _initLocker = new();

    /// <summary>
    /// Ensure that snapshots are generated in order so that the order of version numbers is consistent with the new and old content.
    /// </summary>
    private readonly object _snapshotLocker = new();

    /// <summary>
    /// Only file writing within this process (between writing and writing) is serialized, and reading is not affected.
    /// </summary>
    private readonly object _fileLocker = new();

    private readonly object _scheduleLocker = new();
    private readonly Timer _saveTimer;
    private bool _saveScheduled;

    /// <summary>
    /// +1 for each save request
    /// </summary>
    private long _changeSeq;

    /// <summary>
    /// <see cref="_changeSeq"/> corresponding to the disk snapshot
    /// </summary>
    private long _persistedSeq;

    private int _snapshotFailures;

    /// <summary>
    /// A globally unique configuration instance that can be read and written by any thread.
    /// Writing only registers changes and writes them to disk asynchronously, and serialization is performed uniformly on the UI thread.
    /// </summary>
    public static AllConfig? Config { get; private set; }

    public ConfigService()
    {
        _saveTimer = new Timer(OnSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
    }

    private void OnSaveTimerElapsed(object? state)
    {
        _ = SaveScheduledAsync();
    }

    private bool HasPendingChanges => Interlocked.Read(ref _changeSeq) != Interlocked.Read(ref _persistedSeq);

    public AllConfig Get()
    {
        lock (_initLocker)
        {
            if (Config == null)
            {
                CleanupStaleTempFiles();
                Config = Read();
                Config.OnAnyChangedAction = RequestSave;
                Config.InitEvent();
                // Override Environment.Exit and other exit paths that do not go through Application.Exit
                AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            }

            return Config;
        }
    }

    /// <summary>
    /// Synchronize disk writing immediately
    /// </summary>
    public void Save()
    {
        if (Config == null)
        {
            return;
        }

        // Make this snapshot the latest version: even if there are unnotified changes (such as directly modifying the List), they will not be overwritten by the background snapshot generated earlier.
        Interlocked.Increment(ref _changeSeq);
        SaveNow(showDialogOnError: true);
    }

    /// <summary>
    /// Immediately synchronize disk writing when there are unsaved changes
    /// </summary>
    public void Flush()
    {
        if (Config == null || !HasPendingChanges)
        {
            return;
        }

        SaveNow(showDialogOnError: true);
    }

    /// <summary>
    /// Register a change and write to the disk after the anti-shake window ends. It can be called by any thread.
    /// </summary>
    public void RequestSave()
    {
        Interlocked.Increment(ref _changeSeq);
        ScheduleSave();
    }

    /// <summary>
    /// Read configuration from disk.
    /// Not mutually exclusive with writing: writing is "temporary file + atomic replacement", the reader will only see the complete old file or new file, and will not be blocked by writing
    /// </summary>
    public AllConfig Read()
    {
        var filePath = Global.Absolute(ConfigRelativePath);
        try
        {
            if (!File.Exists(filePath))
            {
                return MigrateLegacyConfig(new AllConfig());
            }

            var json = File.ReadAllText(filePath);
            var config = JsonSerializer.Deserialize<AllConfig>(json, JsonOptions);
            if (config == null)
            {
                return MigrateLegacyConfig(new AllConfig());
            }

            return MigrateLegacyConfig(config);
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);
            BackupConfigFile(filePath);
            ShowConfigExceptionDialog("read", e);
            return MigrateLegacyConfig(new AllConfig());
        }
    }

    /// <summary>Unified migration of read or newly created configurations; all Read return branches pass here. </summary>
    /// <param name="config">Deserialized or newly created configuration. </param>
    /// <returns>The configuration of old field migration has been completed. </returns>
    private static AllConfig MigrateLegacyConfig(AllConfig config)
    {
        config.AutoPickConfig.MigrateLegacyConfig();
        config.AutoDomainConfig.MigrateLegacyResinUsage();
        config.AutoStygianOnslaughtConfig.MigrateLegacyResinUsage();
        config.AutoBossConfig.MigrateLegacyResinUsage();
        config.AutoLeyLineOutcropConfig.MigrateLegacyResinUsage();
        return config;
    }

    public void Write(AllConfig config)
    {
        if (ReferenceEquals(config, Config))
        {
            Save();
            return;
        }

        // Non-current instance: keep old interface semantics, serialize and write directly
        try
        {
            var json = JsonSerializer.Serialize(config, JsonOptions);
            lock (_fileLocker)
            {
                WriteJsonAtomically(json);
            }
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);
            ShowConfigExceptionDialog("write", e);
        }
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        try
        {
            if (Config != null && HasPendingChanges)
            {
                // The process is about to end and the pop-up window is meaningless
                SaveNow(showDialogOnError: false);
            }
        }
        catch
        {
            // No exception is thrown during exit phase
        }
    }

    private void ScheduleSave()
    {
        lock (_scheduleLocker)
        {
            if (_saveScheduled)
            {
                return;
            }

            _saveScheduled = true;
            _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Anti-shake timer callback (thread pool thread)
    /// </summary>
    private async Task SaveScheduledAsync()
    {
        lock (_scheduleLocker)
        {
            _saveScheduled = false;
        }

        try
        {
            if (Config == null || !HasPendingChanges)
            {
                return;
            }

            ConfigSnapshot snapshot;
            try
            {
                snapshot = await CaptureSnapshotOnUiThreadAsync().ConfigureAwait(false);
                Interlocked.Exchange(ref _snapshotFailures, 0);
            }
            catch (Exception e)
            {
                // Most likely other threads are modifying the collection, try again later.
                var failures = Interlocked.Increment(ref _snapshotFailures);
                Serilog.Log.Warning(e, "Configuration serialization failed (time {Count})", failures);
                if (failures < MaxSnapshotFailures)
                {
                    ScheduleSave();
                }
                else
                {
                    // Stop automatic retries and wait for the next change or exit before trying again
                    Interlocked.Exchange(ref _snapshotFailures, 0);
                    ShowConfigExceptionDialog("serialization", e);
                }

                return;
            }

            WriteSnapshot(snapshot, showDialogOnError: true);
        }
        catch (Exception e)
        {
            // Exceptions in timer callbacks cannot be thrown
            Serilog.Log.Error(e, "Configuration save failed");
        }
    }

    private void SaveNow(bool showDialogOnError)
    {
        ConfigSnapshot snapshot;
        try
        {
            snapshot = CaptureSnapshotOnUiThread();
        }
        catch (Exception)
        {
            try
            {
                // It may conflict with collection modifications of other threads. Try again in the current thread.
                snapshot = CaptureSnapshot();
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
                Console.WriteLine(e.StackTrace);
                if (showDialogOnError)
                {
                    ShowConfigExceptionDialog("serialization", e);
                }

                return;
            }
        }

        WriteSnapshot(snapshot, showDialogOnError);
    }

    private ConfigSnapshot CaptureSnapshot()
    {
        lock (_snapshotLocker)
        {
            // The version number must be read before serialization: changes during serialization will make the version number larger and continue to be considered unsaved
            var seq = Interlocked.Read(ref _changeSeq);
            var json = JsonSerializer.Serialize(Config!, JsonOptions);
            return new ConfigSnapshot(seq, json);
        }
    }

    /// <summary>
    /// Use when executing on the UI thread: exceptions are brought back to the caller with return values ​​to avoid entering the Dispatcher's unhandled exception process
    /// </summary>
    private SnapshotResult TryCaptureSnapshot()
    {
        try
        {
            return new SnapshotResult(CaptureSnapshot(), null);
        }
        catch (Exception e)
        {
            return new SnapshotResult(null, e);
        }
    }

    private static ConfigSnapshot Unwrap(SnapshotResult result)
    {
        if (result.Error != null)
        {
            ExceptionDispatchInfo.Capture(result.Error).Throw();
        }

        return result.Snapshot!;
    }

    private static bool CanCaptureOnCurrentThread(out Dispatcher? dispatcher)
    {
        dispatcher = Application.Current?.Dispatcher;
        return dispatcher == null || dispatcher.CheckAccess() || dispatcher.HasShutdownStarted;
    }

    private ConfigSnapshot CaptureSnapshotOnUiThread()
    {
        if (CanCaptureOnCurrentThread(out var dispatcher))
        {
            return CaptureSnapshot();
        }

        SnapshotResult? result = null;
        try
        {
            result = dispatcher!.Invoke(TryCaptureSnapshot, DispatcherPriority.Send, CancellationToken.None, UiSnapshotTimeout);
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutException)
        {
            // Dispatcher is down or UI thread is busy
        }

        // When the timeout is not executed, Invoke returns null and returns to the current thread.
        return result == null ? CaptureSnapshot() : Unwrap(result);
    }

    private async Task<ConfigSnapshot> CaptureSnapshotOnUiThreadAsync()
    {
        if (CanCaptureOnCurrentThread(out var dispatcher))
        {
            return CaptureSnapshot();
        }

        var operation = dispatcher!.InvokeAsync(TryCaptureSnapshot, DispatcherPriority.Background);
        try
        {
            return Unwrap(await operation.Task.WaitAsync(UiSnapshotTimeout).ConfigureAwait(false));
        }
        catch (TimeoutException)
        {
            // The UI thread is busy for a long time: if the execution has not started, it will be canceled and generated in the current thread. If it has started, wait for it to complete.
            if (operation.Abort())
            {
                return CaptureSnapshot();
            }

            return Unwrap(await operation.Task.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Dispatcher is closed
            return CaptureSnapshot();
        }
    }

    private void WriteSnapshot(ConfigSnapshot snapshot, bool showDialogOnError)
    {
        lock (_fileLocker)
        {
            if (snapshot.Seq <= Interlocked.Read(ref _persistedSeq))
            {
                // The updated snapshot has been released
                return;
            }

            try
            {
                WriteJsonAtomically(snapshot.Json);
                Interlocked.Exchange(ref _persistedSeq, snapshot.Seq);
            }
            catch (Exception e)
            {
                // _persistedSeq is not updated, will try again the next time it is changed or exited
                Console.WriteLine(e.Message);
                Console.WriteLine(e.StackTrace);
                Serilog.Log.Error(e, "Configuration write failed");
                if (showDialogOnError)
                {
                    ShowConfigExceptionDialog("write", e);
                }
            }
        }
    }

    /// <summary>
    /// Write the temporary file first and then replace it atomically. The reader will only see the complete old file or new file.
    /// </summary>
    private static void WriteJsonAtomically(string json)
    {
        var file = Global.Absolute(ConfigRelativePath);
        var directory = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(directory);

        // Bring the process ID and GUID to prevent multiple instances such as the main instance and the desktop clone from stepping on the same temporary file.
        var tempFile = Path.Combine(directory, $"{ConfigFileName}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = Utf8NoBom.GetBytes(json);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            ReplaceWithRetry(tempFile, file);
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    private static void ReplaceWithRetry(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Same volume as rename, replacement is atomic
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception e) when (attempt < ReplaceRetryCount && e is IOException or UnauthorizedAccessException)
            {
                // The target file may be being read by other processes (the share is not open for deletion). Try again later.
                Thread.Sleep(ReplaceRetryDelayMs);
            }
        }
    }

    private static void CleanupStaleTempFiles()
    {
        try
        {
            var directory = Path.GetDirectoryName(Global.Absolute(ConfigRelativePath))!;
            if (!Directory.Exists(directory))
            {
                return;
            }

            var threshold = DateTime.UtcNow - StaleTempFileAge;
            foreach (var tempFile in Directory.EnumerateFiles(directory, $"{ConfigFileName}.*.tmp"))
            {
                if (File.GetLastWriteTimeUtc(tempFile) < threshold)
                {
                    TryDeleteFile(tempFile);
                }
            }
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Failure to clean up does not affect the main process
        }
    }

    private static void BackupConfigFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return;
            }

            var directoryPath = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(directoryPath))
            {
                return;
            }

            var backupDirectory = Path.Combine(directoryPath, BackupFolderName);
            Directory.CreateDirectory(backupDirectory);

            var backupFileName = $"config_{DateTime.Now:yyyyMMdd_HHmmss_fff}.json.bak";
            var backupFilePath = Path.Combine(backupDirectory, backupFileName);
            File.Copy(filePath, backupFilePath, false);
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
            Console.WriteLine(ex.StackTrace);
        }
    }

    private static void ShowConfigExceptionDialog(string operation, Exception exception)
    {
        var current = Application.Current;
        if (current?.Dispatcher == null)
        {
            return;
        }

        var coreException = exception.GetBaseException();
        var coreStack = string.IsNullOrWhiteSpace(coreException.StackTrace) ? "No stack information available" : coreException.StackTrace;
        var message = $"Profile {operation} failed with \n Error: {coreException.Message}\n Stack: \n{coreStack}";
        _ = ThemedMessageBox.ErrorAsync(message, "Configuration file exception");
    }

    /// <param name="Seq">Changed version number </param> when generating snapshot
    /// <param name="Json">Serialized configuration content</param>
    private sealed record ConfigSnapshot(long Seq, string Json);

    private sealed record SnapshotResult(ConfigSnapshot? Snapshot, Exception? Error);
}

public class OpenCvRectJsonConverter : JsonConverter<Rect>
{
    public override unsafe Rect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        RectHelper helper = JsonSerializer.Deserialize<RectHelper>(ref reader, options);
        return *(Rect*)&helper;
    }

    public override unsafe void Write(Utf8JsonWriter writer, Rect value, JsonSerializerOptions options)
    {
        RectHelper helper = *(RectHelper*)&value;
        JsonSerializer.Serialize(writer, helper, options);
    }

    // DO NOT MODIFY: Keep the layout same as OpenCvSharp.Rect
    private struct RectHelper
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }
}

public class OpenCvPointJsonConverter : JsonConverter<Point>
{
    public override unsafe Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        PointHelper helper = JsonSerializer.Deserialize<PointHelper>(ref reader, options);
        return *(Point*)&helper;
    }

    public override unsafe void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options)
    {
        PointHelper helper = *(PointHelper*)&value;
        JsonSerializer.Serialize(writer, helper, options);
    }

    // DO NOT MODIFY: Keep the layout same as OpenCvSharp.Point
    private struct PointHelper
    {
        public int X { get; set; }
        public int Y { get; set; }
    }
}
