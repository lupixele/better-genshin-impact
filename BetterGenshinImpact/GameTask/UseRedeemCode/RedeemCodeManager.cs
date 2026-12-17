using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers.Security;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.View.Windows;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace BetterGenshinImpact.GameTask.UseRedeemCode;

public class RedeemCodeManager
{
    /// <summary>
    /// Configure root. Static methods that have no creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    public static HashSet<string> CancelClipboardHash { get; } = [];

    private static readonly Regex UrlStripRegex =
        new(@"https?://\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    
    public static void AddNotDetectClipboardText(string clipboardText)
    {
        var md5Hash = MD5Helper.ComputeMD5(clipboardText);
        CancelClipboardHash.Add(md5Hash);
    }
    
    public static async Task ImportFromClipboard(string clipboardText)
    {
        if (!Config.AutoRedeemCodeConfig.ClipboardListenerEnabled)
        {
            return;
        }
        
        var md5Hash = MD5Helper.ComputeMD5(clipboardText);
        if (CancelClipboardHash.Contains(md5Hash))
        {
            return;
        }

        var cleanedText = UrlStripRegex.Replace(clipboardText, "");  
        var codes = ExtractAllCodes(cleanedText);
        if (codes.Count == 0)
        {
            return;
        }

        var multilineTextBox = new TextBox
        {
            TextWrapping = TextWrapping.Wrap,
            Height = 340,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = codes.Aggregate("", (current, code) => current + $"{code}\n"),
        };
        var p = new PromptDialog(
            "I got the redemption code below from the cut version. Will it be used automatically?",
            "Auto Redeem Codes",
            multilineTextBox,
            null);
        p.Height = 500;
        p.ShowDialog();

        if (p.DialogResult != true)
        {
            if (CancelClipboardHash.Count > 10)
            {
                CancelClipboardHash.Clear();
            }
            CancelClipboardHash.Add(md5Hash);
            return;
        }

        Clipboard.Clear();
        // The task is constructed after getting the running environment of the current round.
        await new TaskRunner().RunSoloTaskAsync(rt => new UseRedemptionCodeTask(rt), new UseRedemptionCodeParam { Codes = codes });
    }

    public static List<string> ExtractAllCodes(string clipboardText)
    {
        if (string.IsNullOrEmpty(clipboardText))
        {
            return [];
        }

        var regex = new Regex(@"(?<![A-Z0-9])(?=[A-Z0-9]*[A-Z])[A-Z0-9]{12}(?![A-Z0-9])");
        return regex.Matches(clipboardText)
            .Select(m => m.Value)
            .ToList();
    }
}
