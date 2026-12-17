using System.Text.RegularExpressions;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

public sealed record TrainingGuideMaterialReading(
    TrainingGuideMaterial Material, int Stock, int Required, bool IsTarget);

/// <summary>Only parses inventory and culture targets for local OCR. The missing number is not equal to zero. </summary>
public static class TrainingGuidePopupParser
{
    /// <summary>Material identity confirmed by icon; only clear inventory/culture label accepted, no reliance on description, source or craftable quantity. </summary>
    public static TrainingGuideMaterialReading? ParseQuantities(TrainingGuideMaterial material, string footer)
    {
        var lines = footer.Replace('／', '/').Split('\n');
        TrainingGuideMaterialReading? result = null;
        foreach (var raw in lines)
        {
            var line = Regex.Replace(raw, @"\s+", "");
            var demand = Regex.Match(line, @"^培养需求[:：]?([0-9]+)/([0-9]+)$");
            var inventory = Regex.Match(line, @"^当前拥有[:：]?([0-9]+)$");
            if (!demand.Success && !inventory.Success)
            {
                if (line.Contains("Cultivate needs") || line.Contains("currently own")) return null;
                continue;
            }
            if (result != null) return null;
            if (!int.TryParse((demand.Success ? demand : inventory).Groups[1].Value, out var stock)) return null;
            var required = 0;
            if (demand.Success && (!int.TryParse(demand.Groups[2].Value, out required) || required <= 0)) return null;
            result = new(material, stock, required, demand.Success);
        }
        return result;
    }
}
