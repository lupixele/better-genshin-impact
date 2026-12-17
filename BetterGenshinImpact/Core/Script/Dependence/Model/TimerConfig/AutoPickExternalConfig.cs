namespace BetterGenshinImpact.Core.Script.Dependence.Model.TimerConfig;

public class AutoPickExternalConfig
{

    // Text that requires F (dialogue, pickup)
    public string[] TextList { get; set; } = [];

    // Ignore the text and icons and click F when you encounter them
    public bool ForceInteraction { get; set; } = false;
}
