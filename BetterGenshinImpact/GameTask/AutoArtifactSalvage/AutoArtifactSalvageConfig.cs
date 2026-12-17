using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage;

[Serializable]
public partial class AutoArtifactSalvageConfig : ObservableObject
{
    // JavaScript
    [ObservableProperty]
    private string _javaScript = @"var hasATK = Array.from(ArtifactStat.MinorAffixes).some(affix => affix.Type == 'ATK');
var hasDEF = Array.from(ArtifactStat.MinorAffixes).some(affix => affix.Type == 'DEF');
var hasHP = Array.from(ArtifactStat.MinorAffixes).some(affix => affix.Type == 'HP');
Output = (hasATK && hasDEF) || (hasHP && hasDEF);";

    // JavaScript
    [ObservableProperty]
    private string _artifactSetFilter = "";

    // regular expression
    [Obsolete]
    [ObservableProperty]
    private string _regularExpression = @"(?=[\S\s]*攻击力\+[\d]*\n)(?=[\S\s]*防御力\+[\d]*\n)";

    // Maximum star rating for quickly decomposing holy relics
    // 1~4
    [ObservableProperty]
    private string _maxArtifactStar = "4";

    // How many holy relics can be checked at most?
    [ObservableProperty]
    private int _maxNumToCheck = 100;

    // Single identification failure strategy
    [ObservableProperty]
    private RecognitionFailurePolicy _recognitionFailurePolicy = RecognitionFailurePolicy.Skip;
}