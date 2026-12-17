namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>
/// The inventory, demand, and expected drop of a single secret realm for a certain level of material in a material family.
/// The rank list must be passed to the calculator in order from lowest to highest.
/// </summary>
public sealed record TrainingGuideMaterialLevel(
    string Name,
    int Stock,
    int Required,
    decimal ExpectedDropPerRun = 0);
