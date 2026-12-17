using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

public sealed record TrainingGuideEntry(string Domain, string Entry, string Family, bool IsWeapon);

/// <summary>The entrance name determines the family; the most difficult material icons are arranged from high level to low level. </summary>
public static class TrainingGuideEntryCatalog
{
    // For the correspondence between materials and secret realms, please refer to BWIKI weapon talent materials.
    // https://wiki.biligame.com/ys/Weapon talent material
    // Each secret realm is listed in order of 1, 4, 2, 5 and 36. It is for maintenance and reading only, and the entrance is not inferred based on the array position.
    public static IReadOnlyList<TrainingGuideEntry> Entries { get; } = Array.AsReadOnly<TrainingGuideEntry>([
        new("cecilia nursery", "Secret Martial Arts Realm: City of Water and Light", "The lonely king of the tower", true),
        new("cecilia nursery", "Secret Martial Arts Realm: Valley of Depth", "Howling Wind Running Wolf", true),
        new("cecilia nursery", "Secret Martial Arts Realm: A Wasteland Thirsty for Water", "Lion's Tooth Fighter", true),
        new("Thunderous Mountain Secret Palace", "Secret Martial Arts Realm: Thunder Cloud Altar", "Guyunhanlin", true),
        new("Thunderous Mountain Secret Palace", "Martial Arts Secret Realm: Minglei City Ruins", "Sea of ​​fog and clouds", true),
        new("Thunderous Mountain Secret Palace", "Martial Arts Secret Realm: Ancient Thunder Proving Ground", "Jet black meteorite", true),
        new("Garden of Sandflow", "Secret Martial Arts Realm: The Abyss of Sinking Sand", "Far sea and land", true),
        new("Garden of Sandflow", "Martial Arts Secret Realm: Sand Sacrifice", "Narukami Yuling", true),
        new("Garden of Sandflow", "Secret Martial Arts Realm: Burial in Quicksand", "Dramas of the past and present", true),
        new("Roofed Tower", "The Secret Realm of Martial Arts: Yun Guo", "Silent Lin Juanlu", true),
        new("Roofed Tower", "The Secret Realm of Martial Arts: Siyu", "Oasis Garden", true),
        new("Roofed Tower", "The secret realm of martial arts training: inducing karma", "The power of the scorching sun", true),
        new("The reverberation of the deep tide", "The Secret Realm of Martial Arts: Jisi", "Ancient string sounds", true),
        new("The reverberation of the deep tide", "The Secret Realm of Martial Arts: Craftsmanship", "Drops of pure holy dew", true),
        new("The reverberation of the deep tide", "Martial Arts Secret Realm: Strange Weapons", "The Immaculate Sea", true),
        new("Shengu Observatory", "The Secret Realm of Martial Arts: Mingjian", "Tribute and burning heart", true),
        new("Shengu Observatory", "The Secret Realm of Martial Arts: A Study", "Lord of Delirium", true),
        new("Shengu Observatory", "The Secret Realm of Martial Arts: Measurement", "Shenhe secret smoke", true),
        new("Lost Moon Garden", "Secret realm of martial arts training: Minghui", "Kit Kat Secret Weapon", true),
        new("Lost Moon Garden", "The Secret Realm of Martial Arts: Prayer", "long night fire", true),
        new("Lost Moon Garden", "Martial Arts Secret Realm: Sacrifice to the Moon", "Heir to the North", true),
        new("scars of delusion", "Secret realm of martial arts: cast iron", "Cangxing military force", true),
        new("scars of delusion", "Martial Arts Secret Realm: Chain Track", "Cellar Spiritual Serum", true),
        new("scars of delusion", "Martial Arts Secret Realm: Broken Steel", "Linxue Emperor", true),
        new("Gorge of Oblivion", "Mastery of Secrets: Frost Altar", "'free'", false),
        new("Gorge of Oblivion", "Master the Secret Realm: The Frozen Abyss", "'Fight'", false),
        new("Gorge of Oblivion", "Mastery of Secrets: Slumbering Kingdom", "'Poetry'", false),
        new("Taishan Mansion", "Mastery of the Secret Realm: Fiery Sacrifice", "'Prosperity'", false),
        new("Taishan Mansion", "Mastery of the Secret Realm: Deep Flame Bottom", "'Diligent'", false),
        new("Taishan Mansion", "Mastery of Secrets: Burning Circle", "'gold'", false),
        new("The Garden of Color", "Master the Secret Realm: The Land of Admiration", "'Floating World'", false),
        new("The Garden of Color", "Mastery of the Secret Realm: Valley of the First Thunder", "'Elegance'", false),
        new("The Garden of Color", "Mastering the Secret Realm: Zhenge Abandoned Capital", "'Tianguang'", false),
        new("Tower of unconsciousness", "Mastery of the Secret Realm: Round Mirror", "'Criticism'", false),
        new("Tower of unconsciousness", "Mastery of Secrets: Punchline", "'Ingenuity'", false),
        new("Tower of unconsciousness", "Mastery of the Secret Realm: Vinaya", "'Practice diligently'", false),
        new("pale legacy", "Master the Secret Realm: Rhyme", "'fair'", false),
        new("pale legacy", "Mastery of Secrets: Proverbs", "'justice'", false),
        new("pale legacy", "Master the Secret Realm: Lang Chan", "'order'", false),
        new("The ruins of fire", "Master the Secret Realm: Zhuanjing", "'Competition'", false),
        new("The ruins of fire", "Mastery of the Secret Realm: Konghua", "'Burning'", false),
        new("The ruins of fire", "Mastery of Secrets: Resurrection", "'Dispute'", false),
        new("The lightless deep city", "Master the Secret Realm: Ruins", "'moonlight'", false),
        new("The lightless deep city", "Mastery of Secrets: The Shadow", "'paradise'", false),
        new("The lightless deep city", "Mastery of Secrets: Overturning the Nest", "'Wandering'", false),
        new("The ruins of the ruins", "Mastery of Secrets: Meditation", "'love'", false),
        new("The ruins of the ruins", "Master the Secret Realm: Seclusion", "'Perseverance'", false),
        new("The ruins of the ruins", "Mastering the Secret Realm: Shared Observation", "'Glory'", false),
    ]);

    private static string NormalizeEntry(string text)
    {
        var normalized = TrainingGuideMaterialCatalog.Normalize(text).Replace(':', '：')
            .Replace("abyss of sand", "abyss of sinking sand");
        normalized = Regex.Replace(normalized, @"[（(].*$", "");
        return Regex.Replace(normalized, @"[IVXⅠⅡⅢⅣⅤⅥ]+$", "", RegexOptions.IgnoreCase);
    }

    // Entrance aliases are matched by full name and restricted to the secret realm they belong to.
    private static readonly IReadOnlyDictionary<(string Domain, string Entry), string> OcrCorrections =
        new Dictionary<(string Domain, string Entry), string>
        {
            [("The Garden of Color", "Mastering the Secret Realm: The Country of Dong Ran")] = "Master the Secret Realm: The Land of Admiration",
            [("pale legacy", "Mastery of the Secret Realm: Ming")] = "Mastery of Secrets: Proverbs",
            [("The ruins of fire", "Master the Secret Realm: Transfer Competition")] = "Master the Secret Realm: Zhuanjing",
        };

    public static TrainingGuideEntry? Find(string domain, string entry)
    {
        var normalizedDomain = TrainingGuideMaterialCatalog.Normalize(domain);
        var normalizedEntry = NormalizeEntry(entry);
        if (OcrCorrections.TryGetValue((normalizedDomain, normalizedEntry), out var corrected))
            normalizedEntry = corrected;
        return Entries.SingleOrDefault(e =>
            TrainingGuideMaterialCatalog.Normalize(e.Domain) == normalizedDomain &&
            NormalizeEntry(e.Entry) == normalizedEntry);
    }
}

