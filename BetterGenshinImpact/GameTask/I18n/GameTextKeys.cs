namespace BetterGenshinImpact.GameTask.I18n;

/// <summary>
/// The key to identify text in the game. The value is shown in <see cref="GameTextService"/>. The text table is located in GameTask/I18n/{language}.json.
/// The key is an English semantic identifier in the format of &lt;Module&gt;.&lt;Name&gt;; the annotation is the value of zh-Hans.
/// When adding a new key, it must be registered in zh-Hans.json at the same time.
/// </summary>
public static class GameTextKeys
{
    public static class Common
    {
        /// <summary>Recovery</summary>
        public const string Revive = "Common.Revive";

        /// <summary>Delegated to </summary>
        public const string Commissions = "Common.Commissions";

        /// <summary>Skip </summary>
        public const string Skip = "Common.Skip";

        /// <summary>Click anywhere to close</summary>
        public const string ClickAnywhereToClose = "Common.ClickAnywhereToClose";

        /// <summary> uses </summary>
        public const string Use = "Common.Use";

        /// <summary>Cancel</summary>
        public const string Cancel = "Common.Cancel";
    }

    public static class Resin
    {
        /// <summary>Original Resin</summary>
        public const string Original = "Resin.Original";

        /// <summary>Concentrated resin</summary>
        public const string Condensed = "Resin.Condensed";

        /// <summary>Resin</summary>
        public const string Transient = "Resin.Transient";

        /// <summary>Fragile resin</summary>
        public const string Fragile = "Resin.Fragile";

        /// <summary>Supplement original resin</summary>
        public const string ReplenishOriginal = "Resin.ReplenishOriginal";

        /// <summary>The quantity is insufficient for </summary>
        public const string Insufficient = "Resin.Insufficient";
    }

    public static class Domain
    {
        /// <summary>(Challenge|Achieve)</summary>
        public const string ChallengeCompleted = "Domain.ChallengeCompleted";

        /// <summary>(Auto|Exit)</summary>
        public const string AutoLeaving = "Domain.AutoLeaving";

        /// <summary>Abnormal ground veins</summary>
        public const string LeyLineDisorder = "Domain.LeyLineDisorder";

        /// <summary>Match Challenge</summary>
        public const string MatchingChallenge = "Domain.MatchingChallenge";

        /// <summary>Quick Formation</summary>
        public const string QuickSetup = "Domain.QuickSetup";

        /// <summary>All open for a limited time</summary>
        public const string LimitedTimeFullyOpen = "Domain.LimitedTimeFullyOpen";

        /// <summary>Open for a limited time</summary>
        public const string LimitedTimeOpen = "Domain.LimitedTimeOpen";

        /// <summary>Solo challenge</summary>
        public const string SinglePlayerChallenge = "Domain.SinglePlayerChallenge";

        /// <summary>Start the challenge</summary>
        public const string StartChallenge = "Domain.StartChallenge";

        /// <summary>Do you still want to.*Challenge.*Secret Realm</summary>
        public const string RetryPrompt = "Domain.RetryPrompt";

        /// <summary>Petrified Ancient Tree</summary>
        public const string PetrifiedTree = "Domain.PetrifiedTree";
    }

    public static class Artifact
    {
        /// <summary>Quick selection</summary>
        public const string QuickSelect = "Artifact.QuickSelect";

        /// <summary>1 Star Holy Relic</summary>
        public const string Star1 = "Artifact.Star1";

        /// <summary>2 Star Saint Relic</summary>
        public const string Star2 = "Artifact.Star2";

        /// <summary>3 Star Holy Relic</summary>
        public const string Star3 = "Artifact.Star3";

        /// <summary>4 Star Holy Relic</summary>
        public const string Star4 = "Artifact.Star4";

        /// <summary>To be activated</summary>
        public const string AffixUnactivated = "Artifact.AffixUnactivated";

        public static class Affix
        {
            /// <summary>Attack power</summary>
            public const string ATK = "Artifact.Affix.ATK";

            /// <summary>Defense</summary>
            public const string DEF = "Artifact.Affix.DEF";

            /// <summary>Health </summary>
            public const string HP = "Artifact.Affix.HP";

            /// <summary>Crit rate</summary>
            public const string CRITRate = "Artifact.Affix.CRITRate";

            /// <summary>Crit Damage</summary>
            public const string CRITDMG = "Artifact.Affix.CRITDMG";

            /// <summary>Elemental Mastery</summary>
            public const string ElementalMastery = "Artifact.Affix.ElementalMastery";

            /// <summary>Elemental charging efficiency</summary>
            public const string EnergyRecharge = "Artifact.Affix.EnergyRecharge";

            /// <summary>Healing Bonus</summary>
            public const string HealingBonus = "Artifact.Affix.HealingBonus";

            /// <summary>Physical damage bonus</summary>
            public const string PhysicalDMGBonus = "Artifact.Affix.PhysicalDMGBonus";

            /// <summary>Fire element damage bonus</summary>
            public const string PyroDMGBonus = "Artifact.Affix.PyroDMGBonus";

            /// <summary>Water element damage bonus</summary>
            public const string HydroDMGBonus = "Artifact.Affix.HydroDMGBonus";

            /// <summary>Grass elemental damage bonus</summary>
            public const string DendroDMGBonus = "Artifact.Affix.DendroDMGBonus";

            /// <summary>Thunder element damage bonus</summary>
            public const string ElectroDMGBonus = "Artifact.Affix.ElectroDMGBonus";

            /// <summary>Wind element damage bonus</summary>
            public const string AnemoDMGBonus = "Artifact.Affix.AnemoDMGBonus";

            /// <summary>Ice element damage bonus</summary>
            public const string CryoDMGBonus = "Artifact.Affix.CryoDMGBonus";

            /// <summary>Rock elemental damage bonus</summary>
            public const string GeoDMGBonus = "Artifact.Affix.GeoDMGBonus";
        }
    }

    public static class Fishing
    {
        /// <summary>Fishing</summary>
        public const string Fish = "Fishing.Fish";

        /// <summary>Take the bait</summary>
        public const string Bite = "Fishing.Bite";
    }

    public static class Map
    {
        public static class Area
        {
            /// <summary>Mond</summary>
            public const string Mondstadt = "Map.Area.Mondstadt";

            /// <summary>Liyue</summary>
            public const string Liyue = "Map.Area.Liyue";

            /// <summary>Ina Wife</summary>
            public const string Inazuma = "Map.Area.Inazuma";

            /// <summary>Xumi</summary>
            public const string Sumeru = "Map.Area.Sumeru";

            /// <summary>Fontaine</summary>
            public const string Fontaine = "Map.Area.Fontaine";

            /// <summary>Natta</summary>
            public const string Natlan = "Map.Area.Natlan";

            /// <summary>Nordkalai</summary>
            public const string NodKrai = "Map.Area.NodKrai";

            /// <summary> to winter </summary>
            public const string Snezhnaya = "Map.Area.Snezhnaya";

            /// <summary>Chensong Pot</summary>
            public const string SereniteaPot = "Map.Area.SereniteaPot";
        }
    }

    public static class Rewards
    {
        /// <summary>Today’s reward has been collected</summary>
        public const string DailyClaimed = "Rewards.DailyClaimed";

        /// <summary>Daily commission reward</summary>
        public const string DailyCommissionRewards = "Rewards.DailyCommissionRewards";
    }

    public static class BattlePass
    {
        /// <summary>One click</summary>
        public const string OneClick = "BattlePass.OneClick";

        /// <summary>Receive </summary>
        public const string Claim = "BattlePass.Claim";
    }

    public static class Guild
    {
        /// <summary>Catherine</summary>
        public const string Katheryne = "Guild.Katheryne";

        /// <summary>Daily</summary>
        public const string Daily = "Guild.Daily";

        /// <summary>Explore</summary>
        public const string Expedition = "Guild.Expedition";
    }

    public static class Crafting
    {
        /// <summary>Synthesis of </summary>
        public const string Craft = "Crafting.Craft";
    }

    public static class SereniteaPot
    {
        /// <summary>A Yuan</summary>
        public const string Ayuan = "SereniteaPot.Ayuan";

        /// <summary>Pot Spirit</summary>
        public const string Tubby = "SereniteaPot.Tubby";

        /// <summary>&lt;Pot Spirit&gt;</summary>
        public const string TubbyTitle = "SereniteaPot.TubbyTitle";

        /// <summary>Trust</summary>
        public const string Trust = "SereniteaPot.Trust";

        /// <summary>Hundred Treasures in the Cave</summary>
        public const string RealmDepot = "SereniteaPot.RealmDepot";
    }
}
