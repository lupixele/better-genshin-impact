using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using TimeSpan = System.TimeSpan;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

public class CombatCommand
{
    public string Name { get; set; }

    public Method Method { get; set; }

    public List<string>? Args { get; set; }

    public List<int> ActivatingRound { get; set; }

    public CombatCommand(string name, string command)
    {
        Name = name.Trim();
        command = command.Trim();
        var startIndex = command.IndexOf('(');
        if (startIndex > 0)
        {
            var endIndex = command.IndexOf(')');
            var method = command[..startIndex];
            method = method.Trim();
            Method = Method.GetEnumByCode(method);

            var parameters = command.Substring(startIndex + 1, endIndex - startIndex - 1);
            Args = [..parameters.Split(',', StringSplitOptions.TrimEntries)];
        }
        else
        {
            Method = Method.GetEnumByCode(command);
            Args = [];
        }

        // Check parameters
        if (Method == Method.Walk)
        {
            AssertUtils.IsTrue(Args.Count == 2, "The walk method must have two input parameters, the first parameter is the direction, and the second parameter is the walking time. Example: walk(s, 0.2)");
            var s = ParseSeconds(Args[1]);
            AssertUtils.IsTrue(s > 0, "Walking time must be greater than 0");
        }
        else if (Method == Method.W || Method == Method.A || Method == Method.S || Method == Method.D)
        {
            AssertUtils.IsTrue(Args.Count == 1, "w/a/s/d方法必须有一个入参，代表行走时间。例：d(0.5)");
        }
        else if (Method == Method.MoveBy)
        {
            AssertUtils.IsTrue(Args.Count == 2, "The moveby method must have two input parameters, x and y. Example: moveby(100, 100))");
        }
        else if (Method == Method.KeyDown || Method == Method.KeyUp || Method == Method.KeyPress)
        {
            AssertUtils.IsTrue(Args.Count == 1, $"{Method.Alias[0]}The method must have an input parameter, which represents the button");
            try
            {
                User32Helper.ToVk(Args[0]);
            }
            catch
            {
                throw new ArgumentException($"{Method.Alias[0]}The input parameter of the method must be the value in the VirtualKeyCodes enumeration. The current input parameter{Args[0]}illegal");
            }
        }
        else if (Method == Method.Scroll)
        {
            AssertUtils.IsTrue(Args.Count == 1, "The scroll method must have an input parameter, representing the number of scrolling cells. Example: scroll(1) or scroll(-1)");
            AssertUtils.IsTrue(int.TryParse(Args[0], out _), "The number of scrolling cells must be an integer");
        }
    }
    
    /// <summary>
    /// Parses the argument in seconds. The decimal point in the policy text is fixed to '.' and cannot follow the system locale.
    /// Otherwise, "0.85" will be read as 85 in a range with ',' as the decimal point and '.' as the thousandth place (such as pt-BR, de-DE).
    /// </summary>
    internal static double ParseSeconds(string value)
    {
        return double.Parse(value, CultureInfo.InvariantCulture);
    }

    public override string ToString()
    {
        return $"<CombatCommand {Name}, {Method}({Args}) (rounds {ActivatingRound})>";
    }

    public void Execute(CombatScenes combatScenes, CombatCommand? lastCommand = null)
    {
        Avatar? avatar;
        if (Name == CombatScriptParser.CurrentAvatarName)
        {
            var currentName = combatScenes.CurrentAvatar(true);
            avatar = currentName != null ? combatScenes.SelectAvatar(currentName) : combatScenes.SelectAvatar(1);
        }
        else
        {
            // In other cases, role switching is required
            avatar = combatScenes.SelectAvatar(Name);
            if (avatar == null)
            {
                return;
            }

            if (lastCommand != null && lastCommand.Name != Name)
            {
                // The previous command and the current command are not the same role, switch roles directly
                avatar.Switch();
            }
            else
            {
                // Non-macro script, waiting for role switching to be successful
                if (Method != Method.Wait
                    && Method != Method.MouseDown
                    && Method != Method.MouseUp
                    && Method != Method.Click
                    && Method != Method.MoveBy
                    && Method != Method.KeyDown
                    && Method != Method.KeyUp
                    && Method != Method.KeyPress
                    && Method != Method.Scroll
                    && Method != Method.Ready)
                {
                    avatar.Switch();
                }
            }
        }
        Execute(avatar);
    }

    public void Execute(Avatar avatar)
    {
        if (Method == Method.Skill)
        {
            var hold = Args != null && Args.Contains("hold");
            var wait = Args != null && Args.Contains("wait");
            var fast = Args != null && Args.Contains("fast");
            if (fast)
            {
                // Quick skip e
                if (!avatar.IsSkillReady(true))
                {
                    return;
                }
            }
            else if (wait)
            {
                // Wait for e to end, synchronize waiting
                avatar.WaitSkillCd().Wait();
            }

            avatar.UseSkill(hold);
        }
        else if (Method == Method.Burst)
        {
            avatar.UseBurst();
        }
        else if (Method == Method.Attack)
        {
            if (Args is { Count: > 0 })
            {
                var s = ParseSeconds(Args![0]);
                avatar.Attack((int)TimeSpan.FromSeconds(s).TotalMilliseconds);
            }
            else
            {
                avatar.Attack();
            }
        }
        else if (Method == Method.Charge)
        {
            if (Args is { Count: > 0 })
            {
                var s = ParseSeconds(Args![0]);
                avatar.Charge((int)TimeSpan.FromSeconds(s).TotalMilliseconds);
            }
            else
            {
                avatar.Charge();
            }
        }
        else if (Method == Method.Walk)
        {
            var s = ParseSeconds(Args![1]);
            avatar.Walk(Args![0], (int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.W)
        {
            var s = ParseSeconds(Args![0]);
            avatar.Walk("w", (int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.A)
        {
            var s = ParseSeconds(Args![0]);
            avatar.Walk("a", (int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.S)
        {
            var s = ParseSeconds(Args![0]);
            avatar.Walk("s", (int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.D)
        {
            var s = ParseSeconds(Args![0]);
            avatar.Walk("d", (int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.Wait)
        {
            var s = ParseSeconds(Args![0]);
            avatar.Wait((int)TimeSpan.FromSeconds(s).TotalMilliseconds);
        }
        else if (Method == Method.Ready)
        {
            avatar.Ready();
        }
        else if (Method == Method.Check)
        {
            // The check action is processed in the AutoFightTask main loop, and no operation is performed here.
        }
        else if (Method == Method.Aim)
        {
            throw new NotImplementedException();
        }
        else if (Method == Method.Dash)
        {
            if (Args is { Count: > 0 })
            {
                var s = ParseSeconds(Args![0]);
                avatar.Dash((int)TimeSpan.FromSeconds(s).TotalMilliseconds);
            }
            else
            {
                avatar.Dash();
            }
        }
        else if (Method == Method.Jump)
        {
            avatar.Jump();
        }
        // Macro
        else if (Method == Method.MouseDown)
        {
            if (Args is { Count: > 0 })
            {
                avatar.MouseDown(Args![0]);
            }
            else
            {
                avatar.MouseDown();
            }
        }
        else if (Method == Method.MouseUp)
        {
            if (Args is { Count: > 0 })
            {
                avatar.MouseUp(Args![0]);
            }
            else
            {
                avatar.MouseUp();
            }
        }
        else if (Method == Method.Click)
        {
            if (Args is { Count: > 0 })
            {
                avatar.Click(Args![0]);
            }
            else
            {
                avatar.Click();
            }
        }
        else if (Method == Method.MoveBy)
        {
            if (Args is { Count: 2 })
            {
                var x = int.Parse(Args![0]);
                var y = int.Parse(Args[1]);
                avatar.MoveBy(x, y);
            }
            else
            {
                throw new ArgumentException("The moveby method must have two input parameters, x and y. Example: moveby(100, 100)");
            }
        }
        else if (Method == Method.KeyDown)
        {
            avatar.KeyDown(Args![0]);
        }
        else if (Method == Method.KeyUp)
        {
            avatar.KeyUp(Args![0]);
            TryTriggerESkillCdCheck(avatar, Args![0]);
        }
        else if (Method == Method.KeyPress)
        {
            avatar.KeyPress(Args![0]);
            TryTriggerESkillCdCheck(avatar, Args![0]);
        }
        else if (Method == Method.Scroll)
        {
            avatar.Scroll(int.Parse(Args![0]));
        }
        else if (Method == Method.Round)
        {
            // Used as a turn marker, does nothing
        }
        else
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// When KeyUp/KeyPress is the E key, E skill CD detection is triggered (processed by the scheduling layer and does not invade the key layer).
    /// Inline implementation: OCR screenshot detection is retried up to 4 times, anti-shaking is handled by ESkillCdTracker.TriggerECheck.
    /// </summary>
    private static void TryTriggerESkillCdCheck(Avatar avatar, string key)
    {
        try
        {
            if (User32Helper.ToVk(key) != User32.VK.VK_E) return;
        }
        catch
        {
            return;
        }

        // The command is parsed data and does not hold the running environment; the screenshot uses the running environment of the character executing the command.
        var runtime = avatar.Runtime;
        ESkillCdTracker.TriggerECheck(() =>
        {
            try
            {
                double cd = 0;
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    using var region = runtime.CaptureToRectArea();
                    cd = avatar.AfterUseSkill(region);
                    if (cd > 0) break;
                    if (attempt < 3) Thread.Sleep(100);
                }
                return cd;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return 0;
            }
        }, avatar.Name, avatar.Ct);
    }
}