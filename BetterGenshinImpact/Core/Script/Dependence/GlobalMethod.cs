using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Helpers;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Vanara.PInvoke;
using static Vanara.PInvoke.User32;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// Global method registered to JS.
/// Methods that have nothing to do with the running environment and game size (pure input, version number, text input, etc.) remain static, and C# code can also be called directly;
/// Methods that rely on the game size set by the runtime environment or script are instance methods, one instance per script engine (created by EngineExtend.InitHost),
/// Therefore, the size set by setGameMetrics only affects the current script and is no longer shared among multiple scripts.
/// </summary>
public class GlobalMethod
{
    /// <summary>
    /// The running environment used for running this script, coordinate conversion and screenshots are all applied to it.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, used when creating team identification objects
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The game width declared by the script (script coordinate system), default 1920
    /// </summary>
    private int _gameWidth = 1920;

    /// <summary>
    /// The game height declared by the script (script coordinate system), default 1080
    /// </summary>
    private int _gameHeight = 1080;

    /// <summary>
    /// DPI scaling declared by the script (script coordinate system), default 1
    /// </summary>
    private double _dpi = 1;

    /// <summary>
    /// Create a global method instance bound to the specified runtime environment
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    /// <param name="config">Configure root </param>
    public GlobalMethod(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Waits asynchronously for the specified time using the current script execution token.
    /// </summary>
    public static async Task Sleep(int millisecondsTimeout, CancellationToken ct)
    {
        // Register this round of JS host operations; after the script stops, you must wait for the business method to actually exit before releasing the game ownership.
        using var scriptOperation = ScriptHostOperations.Enter();
        await Task.Delay(millisecondsTimeout, ct);
    }
    
    public static string GetVersion()
    {
        return Global.Version;
    }

    #region 键盘操作

    // Mouse keys (VK_LBUTTON, VK_RBUTTON, VK_MBUTTON, VK_XBUTTON1, VK_XBUTTON2) are converted from input channels to corresponding mouse keys.
    // The processing of extended keys is also done inside the channel
    public static void KeyDown(string key)
    {
        InputHub.Foreground.Keyboard.KeyDown(KeyBindingsSettingsPageViewModel.MappingKey(ToVk(key)));
    }

    public static void KeyUp(string key)
    {
        InputHub.Foreground.Keyboard.KeyUp(KeyBindingsSettingsPageViewModel.MappingKey(ToVk(key)));
    }

    public static void KeyPress(string key)
    {
        InputHub.Foreground.Keyboard.KeyPress(KeyBindingsSettingsPageViewModel.MappingKey(ToVk(key)));
    }

    private static User32.VK ToVk(string key)
    {
        try
        {
            return User32Helper.ToVk(key);
        }
        catch
        {
            throw new ArgumentException($"The keyboard encoding must be the value in the VirtualKeyCodes enumeration. The currently passed in {key} is illegal.");
        }
    }

    #endregion 键盘操作

    #region 鼠标操作

    public void SetGameMetrics(int width, int height, double dpi = 1)
    {
        // Requires 16:9 resolution
        if (width * 9 != height * 16)
        {
            throw new ArgumentException("The game resolution must be 16:9 resolution");
        }

        _gameWidth = width;
        _gameHeight = height;
        _dpi = dpi;
    }

    public double[] GetGameMetrics()
    {
        return [_gameWidth, _gameHeight, _dpi];
    }

    public void MoveMouseBy(int x, int y)
    {
        // The displacement is converted according to the ratio of the DPI of this running environment to the DPI declared by the script.
        var realDpi = _runtime.SystemInfo.DpiScale;
        x = (int)(x * realDpi / _dpi);
        y = (int)(y * realDpi / _dpi);
        InputHub.Foreground.Mouse.MoveMouseBy(x, y);
    }

    public void MoveMouseTo(int x, int y)
    {
        if (x < 0 || x > _gameWidth || y < 0 || y > _gameHeight)
        {
            throw new ArgumentException("Mouse coordinates exceed the scope of the game window");
        }

        _runtime.GameRegionMove((size, s2) =>
        {
            var scale = 1920.0 / _gameWidth;
            return (x * scale * s2, y * scale * s2);
        });
    }

    public void Click(int x, int y)
    {
        MoveMouseTo(x, y);
        LeftButtonClick();
    }

    public static void LeftButtonClick()
    {
        InputHub.Foreground.Mouse.LeftButtonDown().Sleep(60).LeftButtonUp();
    }

    public static void LeftButtonDown()
    {
        InputHub.Foreground.Mouse.LeftButtonDown();
    }

    public static void LeftButtonUp()
    {
        InputHub.Foreground.Mouse.LeftButtonUp();
    }

    public static void RightButtonClick()
    {
        InputHub.Foreground.Mouse.RightButtonDown().Sleep(60).RightButtonUp();
    }

    public static void RightButtonDown()
    {
        InputHub.Foreground.Mouse.RightButtonDown();
    }

    public static void RightButtonUp()
    {
        InputHub.Foreground.Mouse.RightButtonUp();
    }

    public static void MiddleButtonClick()
    {
        InputHub.Foreground.Mouse.MiddleButtonClick();
    }

    public static void MiddleButtonDown()
    {
        InputHub.Foreground.Mouse.MiddleButtonDown();
    }

    public static void MiddleButtonUp()
    {
        InputHub.Foreground.Mouse.MiddleButtonUp();
    }

    public static void VerticalScroll(int scrollAmountInClicks)
    {
        InputHub.Foreground.Mouse.VerticalScroll(scrollAmountInClicks);
    }

    #endregion 鼠标操作

    #region 识图操作

    public ImageRegion CaptureGameRegion()
    {
        return _runtime.CaptureToRectArea();
    }

    public string[] GetAvatars()
    {
        var combatScenes = new CombatScenes(_runtime, _config).InitializeTeam(CaptureGameRegion());
        ReadOnlyCollection<Avatar> avatars = combatScenes.GetAvatars();
        return avatars.Count > 0
            ? avatars.Select(avatar => avatar.Name).ToArray()
            : [];
    }
    #endregion 识图操作

    #region 文字输入操作

    /// <summary>
    /// Enter text via the native clipboard + Ctrl+V.
    /// <para>
    /// Note: Yuanyuanshen web version (WebSdk backend) has not been adapted yet. Writing to the local clipboard does not work on the cloud, and Ctrl+V cannot paste the content.
    /// If necessary, you can replace "write to local clipboard" in the <c>InputHub.Backend is WebSdkInputBackend web</c> branch.
    /// <c>web.Sdk.Invoke("sendClipboard", text)</c> and then send Ctrl+V, or directly call <c>web.Sdk.Invoke("sendIme", text)</c>.
    /// Both methods have not been tested in practice.
    /// </para>
    /// </summary>
    public static void InputText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // Save the current clipboard content. The save and restore function is not working properly.
        // string? originalClipboardText = null;
        // UIDispatcherHelper.Invoke(() => originalClipboardText = Clipboard.GetText());
        try
        {
            // Copy the text to be entered to the clipboard
            UIDispatcherHelper.Invoke(() => Clipboard.SetDataObject(text));

            // Enter text via Clipboard + Ctrl+V, only for keyboard and mouse backends.
            // The controller scene does not require text input, so there is no controller adaptation here; if necessary in the future, please implement it separately and do not rely on Ctrl mapping.
            InputHub.Foreground.Keyboard.KeyDown(VK.VK_CONTROL);
            Thread.Sleep(20);
            InputHub.Foreground.Keyboard.KeyPress(VK.VK_V);
            Thread.Sleep(20);
            InputHub.Foreground.Keyboard.KeyUp(VK.VK_CONTROL);

            // Wait a short time to make sure the paste is complete
            Thread.Sleep(100);
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogDebug("An error occurred while entering text: {Msg}", ex.Message);
        }
        finally
        {
            // //Restore original clipboard contents
            // if (!string.IsNullOrEmpty(originalClipboardText))
            // {
            //     UIDispatcherHelper.Invoke(() => Clipboard.SetDataObject(originalClipboardText));
            // }
        }
    }

    #endregion 文字输入操作
}
