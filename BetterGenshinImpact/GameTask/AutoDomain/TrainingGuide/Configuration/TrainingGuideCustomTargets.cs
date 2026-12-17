using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

/// <summary>The target inventory for this run; no persistence settings are written. </summary>
public static class TrainingGuideCustomTargets
{
    public static Dictionary<TrainingGuideMaterial, int>? Parse(string? json)
    {
        if (json == null) return null;
        var rows = JArray.Parse(json);
        if (rows.Count == 0) throw new ArgumentException("Custom training goals cannot be an empty array");
        var result = new Dictionary<TrainingGuideMaterial, int>();
        foreach (var row in rows)
        {
            if (row is not JObject obj || obj["material"]?.Type != JTokenType.String ||
                obj["target"]?.Type != JTokenType.Integer || obj.Properties().Any(p => p.Name is not ("material" or "target")))
                throw new ArgumentException("Targets only support material (full material name) and target (positive integer target inventory)");
            var material = TrainingGuideMaterialCatalog.Find((string)obj["material"]!)
                ?? throw new ArgumentException($"Unknown culture material:{obj["material"]}");
            var target = obj["target"]!.Value<long>();
            if (target <= 0 || target > int.MaxValue) throw new ArgumentException("Target inventory must be a valid positive integer");
            if (!result.TryAdd(material, (int)target)) throw new ArgumentException($"Repeat training target: {material.Name}");
            if (!TrainingGuideEntryCatalog.Entries.Any(e => e.Family == material.Family && e.IsWeapon == material.IsWeapon))
                throw new ArgumentException($"The material does not correspond to the secret realm entrance: {material.Name}");
        }
        return result;
    }
}
