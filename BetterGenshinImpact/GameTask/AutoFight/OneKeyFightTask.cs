using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight;

/// <summary>
/// One-click combat macro
/// </summary>
public class OneKeyFightTask : Singleton<OneKeyFightTask>
{
    public static readonly string HoldOnMode = "Repeat while pressed (new)";
    public static readonly string HoldFinishMode = "Repeat while pressed (old)";
    public static readonly string TickMode = "trigger";

    private Dictionary<string, List<CombatCommand>>? _avatarMacros;
    private CancellationTokenSource? _cts = null;
    private Task? _fightTask;

    private volatile bool _isKeyDown = false;
    private int _activeMacroPriority = -1;
    private DateTime _lastUpdateTime = DateTime.MinValue;

    private CombatScenes? _currentCombatScenes;

    /// <summary>
    /// The operating environment used when identifying <see cref="_currentCombatScenes"/>. When the operating environment is changed, the last identification result will be invalidated.
    /// </summary>
    private GameRuntime? _currentCombatScenesRuntime;

    private Avatar? _lastMacroAvatar;

    /// <summary>
    /// Configure root. If the hotkey singleton has no creator, it can pass the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;
    private readonly object _pressedKeysLock = new();
    private readonly HashSet<string> _pressedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pressedMouseKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Hotkey Press: Start or stop a one-click macro according to the configured trigger mode
    /// </summary>
    /// <param name="runtime">The running environment when the hotkey is triggered, macro screenshots and keystrokes are executed in this running environment</param>
    public void KeyDown(GameRuntime runtime)
    {
        if (_isKeyDown || !IsEnabled())
        {
            return;
        }

        _isKeyDown = true;
        if (_activeMacroPriority != Config.MacroConfig.CombatMacroPriority ||
            IsAvatarMacrosEdited())
        {
            _activeMacroPriority = Config.MacroConfig.CombatMacroPriority;
            _avatarMacros = LoadAvatarMacros();
            Logger.LogInformation("Loading one-click macro configuration is completed");
        }

        if (IsHoldOnMode() || IsHoldFinishMode())
        {
            if (_cts == null || _cts.Token.IsCancellationRequested)
            {
                _cts = CreateMacroCts(runtime);
                _fightTask = FightTask(runtime, _cts.Token, IsHoldOnMode());
                if (!_fightTask.IsCompleted)
                {
                    _fightTask.Start();
                }
            }
        }
        else if (IsTickMode())
        {
            if (_cts == null || _cts.Token.IsCancellationRequested)
            {
                _cts = CreateMacroCts(runtime);
                _fightTask = FightTask(runtime, _cts.Token, false);
                if (!_fightTask.IsCompleted)
                {
                    _fightTask.Start();
                }
            }
            else
            {
                _cts.Cancel();
            }
        }
    }

    public void KeyUp()
    {
        _isKeyDown = false;
        if (!IsEnabled())
        {
            return;
        }

        if (IsHoldOnMode() || IsHoldFinishMode())
        {
            _cts?.Cancel();
            if (IsHoldOnMode())
            {
                // New one-key macros allow commands to remain pressed, requiring the remaining key to be immediately released when the hotkey is released.
                ReleasePressedMacroKeys();
            }
        }
    }

    // public void Run()
    // {
    //     if (!IsEnabled())
    //     {
    //         return;
    //     }
    //     _avatarMacros ??= LoadAvatarMacros();
    //
    //     if (IsHoldOnMode())
    //     {
    //         if (_fightTask == null || _fightTask.IsCompleted)
    //         {
    //             _fightTask = FightTask(_cts);
    //             _fightTask.Start();
    //         }
    //         Thread.Sleep(100);
    //     }
    //     else if (IsTickMode())
    //     {
    //         if (_cts.Token.IsCancellationRequested)
    //         {
    //             _cts = new CancellationTokenSource();
    //             Task.Run(() => FightTask(_cts));
    //         }
    //         else
    //         {
    //             _cts.Cancel();
    //         }
    //     }
    // }

    /// <summary>
    /// Create a cancellation source for a macro execution: manual when the hotkey is released, automatic when the runtime environment is stopped.
    /// The previous cancellation source has been canceled at this time, release it to unregister the callback on the runtime environment stop token
    /// </summary>
    /// <param name="runtime">The running environment where this macro is located</param>
    private CancellationTokenSource CreateMacroCts(GameRuntime runtime)
    {
        _cts?.Dispose();
        return CancellationTokenSource.CreateLinkedTokenSource(runtime.Stopping);
    }

    /// <summary>
    /// Loop through combat macros
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots and identification</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="releasePressedKeysOnStop"> Whether to release the keys pressed in the macro when stopping </param>
    private Task FightTask(GameRuntime runtime, CancellationToken ct, bool releasePressedKeysOnStop)
    {
        if (!ReferenceEquals(_currentCombatScenesRuntime, runtime))
        {
            // The last identification result belongs to another operating environment and cannot be used.
            _currentCombatScenes = null;
            _currentCombatScenesRuntime = null;
        }

        var imageRegion = runtime.CaptureToRectArea();
        var combatScenes = new CombatScenes(runtime, Config).InitializeTeam(imageRegion);
        if (!combatScenes.CheckTeamInitialized())
        {
            if (_currentCombatScenes == null)
            {
                Logger.LogError("First team role identification failed");
                return Task.CompletedTask;
            }
            else
            {
                Logger.LogWarning("Team role recognition failed, the last recognition result will be used, there will be no impact if the team is not switched.");
            }
        }
        else
        {
            _currentCombatScenes = combatScenes;
            _currentCombatScenesRuntime = runtime;
        }

        // Find the role to play
        // var activeAvatar = _currentCombatScenes.GetAvatars().First(avatar => avatar.IsActive(imageRegion));
        var avatarName = _currentCombatScenes.CurrentAvatar(true, imageRegion, ct);
        if (avatarName is null)
        {
            Logger.LogError("Unable to identify combat character");
            return Task.CompletedTask;
        }

        var activeAvatar = _currentCombatScenes.SelectAvatar(avatarName);
        if (activeAvatar is null)
        {
            Logger.LogError("Failed to obtain combat character {Name}", avatarName);
            return Task.CompletedTask;
        }
        if (releasePressedKeysOnStop)
        {
            // When a new one-key macro is stopped, the same character object must be used to reissue KeyUp/MouseUp.
            _lastMacroAvatar = activeAvatar;
        }

        if (_avatarMacros != null && _avatarMacros.TryGetValue(activeAvatar.Name, out var combatCommands))
        {
            if (!releasePressedKeysOnStop)
            {
                return new Task(() =>
                {
                    var round = 1;
                    while (!ct.IsCancellationRequested && IsEnabled())
                    {
                        Logger.LogInformation("→ {Name}Execute Macro (Round {Round})", activeAvatar.Name, round);
                        if ((IsHoldOnMode() || IsHoldFinishMode()) && !_isKeyDown)
                        {
                            break;
                        }

                        // Universal combat strategy
                        foreach (var command in combatCommands)
                        {
                            if (command.ActivatingRound != null && command.ActivatingRound.Count > 0 && !command.ActivatingRound.Contains(round))
                            {
                                // Skip mandatory first round instructions
                                continue;
                            }
                            command.Execute(activeAvatar);
                        }
                        round++;
                    }

                    Logger.LogInformation("→ {Name}Stop macro", activeAvatar.Name);
                });
            }

            // The new one-key macro will track the keys pressed within the macro to avoid leaving the keyboard or mouse status after canceling the task.
            return new Task(() =>
            {
                try
                {
                    var round = 1;
                    while (!ct.IsCancellationRequested && IsEnabled())
                    {
                        Logger.LogInformation("→ {Name}Execute Macro (Round {Round})", activeAvatar.Name, round);
                        if ((IsHoldOnMode() || IsHoldFinishMode()) && !_isKeyDown)
                        {
                            break;
                        }

                        // Universal combat strategy
                        foreach (var command in combatCommands)
                        {
                            if (releasePressedKeysOnStop && (ct.IsCancellationRequested || !_isKeyDown))
                            {
                                // The new one-key macro will not continue to execute subsequent instructions after releasing the hot key, but will directly enter the finally release button.
                                break;
                            }

                            if (command.ActivatingRound != null && command.ActivatingRound.Count > 0 && !command.ActivatingRound.Contains(round))
                            {
                                // Skip mandatory first round instructions
                                continue;
                            }
                            ExecuteCommand(activeAvatar, command);
                        }
                        round++;
                    }
                }
                finally
                {
                    if (releasePressedKeysOnStop)
                    {
                        ReleasePressedMacroKeys(activeAvatar);
                    }

                    Logger.LogInformation("→ {Name}Stop macro", activeAvatar.Name);
                }
            });
        }
        else
        {
            Logger.LogWarning("→ {Name}配置[{Priority}]为空，请先配置一键宏", activeAvatar.Name, _activeMacroPriority);
            return Task.CompletedTask;
        }
    }

    public Dictionary<string, List<CombatCommand>> LoadAvatarMacros()
    {
        var jsonPath = GetAvatarMacroJsonPath();
        var json = File.ReadAllText(jsonPath);
        _lastUpdateTime = File.GetLastWriteTime(jsonPath);
        var avatarMacros = JsonSerializer.Deserialize<List<AvatarMacro>>(json, ConfigService.JsonOptions);
        if (avatarMacros == null)
        {
            return [];
        }

        var result = new Dictionary<string, List<CombatCommand>>();
        foreach (var avatarMacro in avatarMacros)
        {
            var commands = avatarMacro.LoadCommands();
            if (commands != null)
            {
                result.Add(avatarMacro.Name, commands);
            }
        }

        return result;
    }

    public bool IsAvatarMacrosEdited()
    {
        // Determine whether it has been edited by the modification time
        var jsonPath = GetAvatarMacroJsonPath();
        var lastWriteTime = File.GetLastWriteTime(jsonPath);
        return lastWriteTime > _lastUpdateTime;
    }
    
    public static string GetAvatarMacroJsonPath()
    {
        var path = Global.Absolute("User/avatar_macro.json");
        if (!File.Exists(path))
        {
            File.Copy(Global.Absolute("User/avatar_macro_default.json"), path);
        }
        return path;
    }

    public static bool IsEnabled()
    {
        return Config.MacroConfig.CombatMacroEnabled;
    }

    public static bool IsHoldOnMode()
    {
        return Config.MacroConfig.CombatMacroHotkeyMode == HoldOnMode;
    }

    public static bool IsHoldFinishMode()
    {
        return Config.MacroConfig.CombatMacroHotkeyMode == HoldFinishMode;
    }

    public static bool IsTickMode()
    {
        return Config.MacroConfig.CombatMacroHotkeyMode == TickMode;
    }

    /// The new one-key macro records the pressed state when executing instructions, making it easier to release the unraised key when stopping.
    private void ExecuteCommand(Avatar avatar, CombatCommand command)
    {
        command.Execute(avatar);

        if (command.Method == Method.KeyDown)
        {
            TrackPressedKey(command.Args![0]);
        }
        else if (command.Method == Method.KeyUp)
        {
            TrackReleasedKey(command.Args![0]);
        }
        else if (command.Method == Method.MouseDown)
        {
            TrackPressedMouseKey(command.Args is { Count: > 0 } ? command.Args[0] : "left");
        }
        else if (command.Method == Method.MouseUp)
        {
            TrackReleasedMouseKey(command.Args is { Count: > 0 } ? command.Args[0] : "left");
        }
    }

    private void TrackPressedKey(string key)
    {
        lock (_pressedKeysLock)
        {
            _pressedKeys.Add(key);
        }
    }

    private void TrackReleasedKey(string key)
    {
        lock (_pressedKeysLock)
        {
            _pressedKeys.Remove(key);
        }
    }

    private void TrackPressedMouseKey(string key)
    {
        lock (_pressedKeysLock)
        {
            _pressedMouseKeys.Add(key);
        }
    }

    private void TrackReleasedMouseKey(string key)
    {
        lock (_pressedKeysLock)
        {
            _pressedMouseKeys.Remove(key);
        }
    }

    /// <summary>
    /// Releases the keyboard and mouse press state of a new one-click macro record.
    /// </summary>
    private void ReleasePressedMacroKeys(Avatar? avatar = null)
    {
        string[] keys;
        string[] mouseKeys;
        lock (_pressedKeysLock)
        {
            keys = [.. _pressedKeys];
            mouseKeys = [.. _pressedMouseKeys];
            _pressedKeys.Clear();
            _pressedMouseKeys.Clear();
        }

        var releaseAvatar = avatar ?? _lastMacroAvatar;
        if (releaseAvatar == null)
        {
            return;
        }

        foreach (var key in keys)
        {
            releaseAvatar.KeyUp(key);
        }

        foreach (var mouseKey in mouseKeys)
        {
            releaseAvatar.MouseUp(mouseKey);
        }
    }
}