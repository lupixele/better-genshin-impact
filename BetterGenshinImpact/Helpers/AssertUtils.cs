using System;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Helpers;

public class AssertUtils
{
    public static void IsTrue(bool b, string msg)
    {
        if (!b)
        {
            throw new System.Exception(msg);
        }
    }
    
    
    /// <summary>
    /// Mandatory game resolution check
    /// Requirements feature must be enabled
    /// </summary>
    /// <param name="runtime">The operating environment to be checked</param>
    /// <param name="msg">Function name, used for log </param>
    public static void CheckGameResolution(GameRuntime runtime, string msg = "")
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(runtime.Window.Handle);
        if (gameScreenSize.Width * 9 != gameScreenSize.Height * 16)
        {
            TaskControl.Logger.LogError("The game window resolution is not 16:9! The current resolution is {Width}x{Height}, and games with non-16:9 resolution cannot use the {Msg} function normally!", gameScreenSize.Width, gameScreenSize.Height, msg);
            throw new Exception("Game window resolution is not 16:9");
        }
    }
}