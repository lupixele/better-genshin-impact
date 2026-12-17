using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Helpers;
using System;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Script.Dependence.Simulator;

/// <summary>
/// new PostMessage() in JS script uses the background channel.
/// The channel is taken from InputHub each time it is called, and it will automatically take effect after the backend is switched; it is the same as the frontend channel in the web version.
/// </summary>
public class PostMessage
{
    private static IInputChannel Channel => InputHub.Background;

    public void KeyDown(string key)
    {
        Channel.Keyboard.KeyDown(ToVk(key));
    }

    public void KeyUp(string key)
    {
        Channel.Keyboard.KeyUp(ToVk(key));
    }

    public void KeyPress(string key)
    {
        Channel.Keyboard.KeyPress(ToVk(key));
    }

    public void Click()
    {
        Channel.Mouse.LeftButtonClick();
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
}
